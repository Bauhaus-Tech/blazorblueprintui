using System.Text.Json;
using BlazorBlueprint.Primitives.Popover;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// Popover under the frozen portal (PLAN-JS-0-RTT.md P1c). Click-outside is declared in the config
/// blob and wired JS-side; open/close flows through the bridge (openPortalById + openChanged
/// notify). Escape stays a Blazor @onkeydown whose Context.Close(restoreFocus) reaches JS as the
/// bridge close reason. The old FloatingService.OpenAsync request path is gone.
/// </summary>
public class BbPopoverContentTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbPopoverContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<PopoverTestHost> Cut, PopoverContext Context) RenderPopover(
        bool closeOnClickOutside = true, Action? onContentReady = null, Action? onEscapeKeyDown = null)
    {
        PopoverContext? context = null;
        var cut = RenderComponent<PopoverTestHost>(parameters => parameters
            .Add(p => p.CloseOnClickOutside, closeOnClickOutside)
            .Add(p => p.OnContentReady, onContentReady is null ? default : EventCallback.Factory.Create(this, onContentReady))
            .Add(p => p.OnEscapeKeyDown, onEscapeKeyDown is null ? default : EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.KeyboardEventArgs>(this, _ => onEscapeKeyDown()))
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private static JsonElement Blob(IRenderedComponent<PopoverTestHost> cut)
    {
        JsonElement blob = default;
        cut.WaitForAssertion(() =>
        {
            var raw = cut.Find("[data-bb-floating]").GetAttribute("data-bb-floating");
            blob = JsonDocument.Parse(raw!).RootElement;
        }, WaitTimeout);
        return blob;
    }

    [Fact]
    public void BlobDeclaresPopoverKindToggleTriggerAndClickOutside()
    {
        var (cut, context) = RenderPopover();

        var blob = Blob(cut);
        Assert.Equal("popover", blob.GetProperty("kind").GetString());
        // Toggle: a JS-owned trigger click while open closes it (restores close-on-trigger-click).
        Assert.Equal("toggle", blob.GetProperty("trigger").GetString());
        Assert.Equal(context.TriggerId, blob.GetProperty("triggerId").GetString());

        var behaviors = blob.GetProperty("behaviors");
        Assert.True(behaviors.GetProperty("clickOutside").GetBoolean());
        // Popover has no select/menu keyboard, but Escape is now JS-owned (P6): the engine wires a
        // standalone Escape-to-close listener on open, so no Blazor @onkeydown for the default case.
        Assert.False(behaviors.GetProperty("selectKeyboard").GetBoolean());
        Assert.False(behaviors.GetProperty("menuKeyboard").GetBoolean());
        Assert.True(behaviors.GetProperty("escape").GetBoolean());
    }

    [Fact]
    public void BlobDisablesJsEscapeWhenConsumerSuppliesOnEscapeKeyDown()
    {
        // A consumer OnEscapeKeyDown callback needs C#, so Escape falls back to the Blazor @onkeydown
        // and JS escape is NOT wired (otherwise the portal would close twice).
        var (cut, _) = RenderPopover(onEscapeKeyDown: () => { });

        Assert.False(Blob(cut).GetProperty("behaviors").GetProperty("escape").GetBoolean());
    }

    [Fact]
    public void BlobOmitsClickOutsideWhenDisabled()
    {
        var (cut, _) = RenderPopover(closeOnClickOutside: false);

        Assert.False(Blob(cut).GetProperty("behaviors").GetProperty("clickOutside").GetBoolean());
    }

    [Fact]
    public void ContentDataStateIsFrozenClosedEvenWhenContextOpen()
    {
        var (cut, context) = RenderPopover();

        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        // The content data-state is FROZEN "closed" (§1.2/§2.9): JS owns it on open/close, and the
        // enter/exit animate classes key on it. C# rendering the live Context.IsOpen here would
        // double-write the attribute and fire the animation out of sync with JS on a real circuit —
        // the open/close flicker. So even with the context open, C# still emits "closed".
        var content = cut.Find("[data-side]");
        Assert.Equal("closed", content.GetAttribute("data-state"));
        // data-side is frozen too (JS owns placement); C# renders the constant.
        Assert.Equal("bottom", content.GetAttribute("data-side"));
    }

    [Fact]
    public void ContentHasNoServerKeydownHandlerWhenNoOnEscapeCallback()
    {
        // Escape is JS-owned by default (P6): the content div wires NO Blazor @onkeydown, so
        // keystrokes in the content cost 0 round trips. bUnit throws when dispatching an event the
        // element has no handler for — the proof that no server-side keydown handler exists.
        var (cut, _) = RenderPopover();
        var content = cut.Find("[data-side]");

        Assert.Throws<MissingEventHandlerException>(() => content.KeyDown(Key.Escape));
    }

    [Fact]
    public void ContentWiresServerKeydownHandlerWhenOnEscapeCallbackSupplied()
    {
        // A consumer OnEscapeKeyDown needs C#, so the Blazor @onkeydown is wired (and JS escape is
        // disabled — see BlobDisablesJsEscapeWhenConsumerSuppliesOnEscapeKeyDown). Dispatching a
        // keydown must therefore NOT throw.
        var escaped = 0;
        var (cut, _) = RenderPopover(onEscapeKeyDown: () => escaped++);
        var content = cut.Find("[data-side]");

        content.KeyDown(Key.Escape);

        Assert.Equal(1, escaped);
    }

    [Fact]
    public void OpenDrivesOpenPortalByIdBridge()
    {
        var (cut, context) = RenderPopover();
        var portalId = $"popover-portal-{context.ContentId}";

        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId),
            WaitTimeout);
    }

    [Fact]
    public void JsCloseNotifySyncsContextClosed()
    {
        var (cut, context) = RenderPopover();
        var portalId = $"popover-portal-{context.ContentId}";
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        // JS dismissed (click-outside) → openChanged=false notify must close the C# context.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "false"));

        cut.WaitForAssertion(() => Assert.False(context.IsOpen), WaitTimeout);
    }

    [Fact]
    public void JsOpenNotifyFiresOnContentReadyCallback()
    {
        var ready = 0;
        var (cut, context) = RenderPopover(onContentReady: () => ready++);
        var portalId = $"popover-portal-{context.ContentId}";

        // The ready hook now fires when JS reports the portal open (replaces the old OnReady path).
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "true"));

        cut.WaitForAssertion(() => Assert.Equal(1, ready), WaitTimeout);
    }

    [Fact]
    public void NoComponentInitiatedClickOutsideImport()
    {
        var (cut, context) = RenderPopover();
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));

        // Click-outside is wired JS-side from the blob; C# never imports click-outside.js.
        cut.WaitForAssertion(
            () => Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js")),
            WaitTimeout);
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "onClickOutsideByIds");
    }

    private static bool InvokesModule(JSRuntimeInvocation invocation, string moduleFileName)
        => invocation.Identifier == "import"
            && invocation.Arguments.Count > 0
            && (invocation.Arguments[0] as string ?? string.Empty).Contains(moduleFileName, StringComparison.Ordinal);

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;

        public void FireNotify(string portalId, string kind, string? payload)
        {
            if (_handlers.TryGetValue(portalId, out var handler))
            {
                handler(kind, payload);
            }
        }
    }

    private sealed class ContextProbe : ComponentBase
    {
        [CascadingParameter]
        public PopoverContext? Context { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class PopoverTestHost : ComponentBase
    {
        [Parameter]
        public bool CloseOnClickOutside { get; set; } = true;

        [Parameter]
        public EventCallback OnContentReady { get; set; }

        [Parameter]
        public EventCallback<Microsoft.AspNetCore.Components.Web.KeyboardEventArgs> OnEscapeKeyDown { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbPopover>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(popoverBuilder =>
            {
                popoverBuilder.OpenComponent<ContextProbe>(0);
                popoverBuilder.AddComponentParameter(1, "OnContext", OnContext);
                popoverBuilder.CloseComponent();

                popoverBuilder.OpenComponent<BbPopoverContent>(2);
                popoverBuilder.AddComponentParameter(3, "CloseOnClickOutside", CloseOnClickOutside);
                popoverBuilder.AddComponentParameter(4, "OnContentReady", OnContentReady);
                popoverBuilder.AddComponentParameter(6, "OnEscapeKeyDown", OnEscapeKeyDown);
                popoverBuilder.AddComponentParameter(5, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "popover content")));
                popoverBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
