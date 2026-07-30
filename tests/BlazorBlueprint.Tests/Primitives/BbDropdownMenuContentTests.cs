using System.Text.Json;
using BlazorBlueprint.Primitives.DropdownMenu;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// DropdownMenu under the frozen portal (PLAN-JS-0-RTT.md P1c). Click-outside and menu-keyboard
/// are declared in the config blob and wired JS-side (arrow-nav survives the freeze); open/close
/// flows through the bridge. The old FloatingService.OpenAsync request path is gone.
/// </summary>
public class BbDropdownMenuContentTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbDropdownMenuContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<DropdownTestHost> Cut, DropdownMenuContext Context) RenderDropdown(
        bool closeOnClickOutside = true, bool loop = true, bool matchTriggerWidth = false)
    {
        DropdownMenuContext? context = null;
        var cut = RenderComponent<DropdownTestHost>(parameters => parameters
            .Add(p => p.CloseOnClickOutside, closeOnClickOutside)
            .Add(p => p.Loop, loop)
            .Add(p => p.MatchTriggerWidth, matchTriggerWidth)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private static JsonElement Blob(IRenderedComponent<DropdownTestHost> cut, TimeSpan timeout)
    {
        JsonElement blob = default;
        cut.WaitForAssertion(() =>
        {
            var raw = cut.Find("[data-bb-floating]").GetAttribute("data-bb-floating");
            blob = JsonDocument.Parse(raw!).RootElement;
        }, timeout);
        return blob;
    }

    [Fact]
    public void BlobDeclaresMenuKindClickOutsideAndMenuKeyboard()
    {
        var (cut, _) = RenderDropdown();

        var blob = Blob(cut, WaitTimeout);
        Assert.Equal("menu", blob.GetProperty("kind").GetString());
        Assert.Equal("toggle", blob.GetProperty("trigger").GetString());

        var behaviors = blob.GetProperty("behaviors");
        Assert.True(behaviors.GetProperty("clickOutside").GetBoolean());
        Assert.True(behaviors.GetProperty("menuKeyboard").GetBoolean());
        // DropdownMenu uses menu-style navigation, not the Select options list.
        Assert.False(behaviors.GetProperty("selectKeyboard").GetBoolean());
    }

    [Fact]
    public void BlobOmitsClickOutsideButKeepsMenuKeyboardWhenDisabled()
    {
        var (cut, _) = RenderDropdown(closeOnClickOutside: false);

        var behaviors = Blob(cut, WaitTimeout).GetProperty("behaviors");
        Assert.False(behaviors.GetProperty("clickOutside").GetBoolean());
        Assert.True(behaviors.GetProperty("menuKeyboard").GetBoolean());
    }

    [Fact]
    public void LoopFalseSetsMenuLoopFalse()
    {
        var (cut, _) = RenderDropdown(loop: false);

        Assert.False(Blob(cut, WaitTimeout).GetProperty("menuLoop").GetBoolean());
    }

    [Fact]
    public void MatchTriggerWidthSetsMatchReferenceWidth()
    {
        var (cut, _) = RenderDropdown(matchTriggerWidth: true);

        Assert.True(Blob(cut, WaitTimeout).GetProperty("positioning").GetProperty("matchReferenceWidth").GetBoolean());
    }

    [Fact]
    public void ContentDataStateAndSideAreFrozenEvenWhenContextOpen()
    {
        var (cut, context) = RenderDropdown();

        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        // data-state/data-side are FROZEN (§1.2/§2.9): JS owns them on open/close; a live
        // Context.IsOpen value would double-write and fire the animate classes out of sync with JS on
        // a real circuit — the open/close flicker. So even with the context open, C# emits the frozen
        // closed/bottom values (the diff no-ops; JS drives the animation/placement).
        var menu = cut.Find("[role='menu']");
        Assert.Equal("closed", menu.GetAttribute("data-state"));
        Assert.Equal("bottom", menu.GetAttribute("data-side"));
    }

    [Fact]
    public void ContentRendersNoWidthJsSizeMiddlewareOwnsIt()
    {
        // MatchTriggerWidth de-ownership (§4): C# renders NO width anywhere; the JS size middleware
        // (via BbFloatingPortal → MatchReferenceWidth) is the sole width writer, so a re-render can
        // never wipe a JS-applied width. The menu div has no style, and the frozen portal wrapper's
        // style carries only z-index.
        var (cut, _) = RenderDropdown(matchTriggerWidth: true);

        var menu = cut.Find("[role='menu']");
        Assert.DoesNotContain("width", menu.GetAttribute("style") ?? string.Empty);

        var wrapper = cut.Find("[data-bb-floating]");
        Assert.DoesNotContain("width", wrapper.GetAttribute("style") ?? string.Empty);
    }

    [Fact]
    public void OpenDrivesOpenPortalByIdBridge()
    {
        var (cut, context) = RenderDropdown();
        var portalId = $"dropdown-portal-{context.ContentId}";

        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId),
            WaitTimeout);
    }

    [Fact]
    public void JsCloseNotifySyncsContextClosed()
    {
        var (cut, context) = RenderDropdown();
        var portalId = $"dropdown-portal-{context.ContentId}";
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "false"));

        cut.WaitForAssertion(() => Assert.False(context.IsOpen), WaitTimeout);
    }

    [Fact]
    public void RendersExactlyOneDataAutofocusTarget()
    {
        var (cut, _) = RenderDropdown();

        // The portal.js observer focuses the single [data-autofocus] on reveal — a second target
        // would make first-item focus ambiguous. It must be the menu. Content is permanently
        // mounted under the freeze, so it is present without opening.
        cut.WaitForAssertion(() =>
        {
            var autofocus = cut.FindAll("[data-autofocus]");
            Assert.Single(autofocus);
            Assert.Equal("menu", autofocus[0].GetAttribute("role"));
        }, WaitTimeout);
    }

    [Fact]
    public void NoComponentInitiatedBehaviorImports()
    {
        var (cut, context) = RenderDropdown();
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        var portalId = $"dropdown-portal-{context.ContentId}";
        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations, i => i.Identifier == "openPortalById" && (string)i.Arguments[0]! == portalId),
            WaitTimeout);

        // All behavior wiring is JS-side from the blob — no per-open C# module imports.
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "menu-keyboard.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "onClickOutside");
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
        public DropdownMenuContext? Context { get; set; }

        [Parameter]
        public Action<DropdownMenuContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class DropdownTestHost : ComponentBase
    {
        [Parameter]
        public bool CloseOnClickOutside { get; set; } = true;

        [Parameter]
        public bool Loop { get; set; } = true;

        [Parameter]
        public bool MatchTriggerWidth { get; set; }

        [Parameter]
        public Action<DropdownMenuContext>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbDropdownMenu>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(menuBuilder =>
            {
                menuBuilder.OpenComponent<ContextProbe>(0);
                menuBuilder.AddComponentParameter(1, "OnContext", OnContext);
                menuBuilder.CloseComponent();

                menuBuilder.OpenComponent<BbDropdownMenuContent>(2);
                menuBuilder.AddComponentParameter(3, "CloseOnClickOutside", CloseOnClickOutside);
                menuBuilder.AddComponentParameter(4, "Loop", Loop);
                menuBuilder.AddComponentParameter(5, "MatchTriggerWidth", MatchTriggerWidth);
                menuBuilder.AddComponentParameter(6, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "menu item")));
                menuBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
