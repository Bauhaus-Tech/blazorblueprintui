using BlazorBlueprint.Primitives.DropdownMenu;
using BlazorBlueprint.Primitives.Services;
using BlazorBlueprint.Primitives.Utilities;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// P6b freeze contract for the DropdownMenu trigger (PLAN-JS-0-RTT.md P6). The non-AsChild
/// <c>&lt;button&gt;</c> is JS-owned: it carries <c>data-bb-trigger</c> (= the portal id) that the
/// delegated engine keys on, renders frozen <c>aria-expanded="false"</c>/<c>data-state="closed"</c>
/// (JS writes the live values after mount), and has no C# <c>@onclick</c>/<c>@onkeydown</c> —
/// toggling the menu is 0 round trips. The AsChild pattern exposes the same markers via
/// <see cref="TriggerContext.TriggerAttributes"/> so a JS-owned child (BbButton) splats them.
/// </summary>
public class BbDropdownMenuTriggerFreezeTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbDropdownMenuTriggerFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var manager = JSInterop.SetupModule(ManagerModulePath);
        manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<DropdownTriggerTestHost> Cut, DropdownMenuContext Context) RenderDropdown(
        bool asChild = false, bool disabled = false, bool customClickHandling = false, Action? onClick = null,
        Action<TriggerContext>? onTriggerContext = null)
    {
        DropdownMenuContext? context = null;
        var cut = RenderComponent<DropdownTriggerTestHost>(parameters => parameters
            .Add(p => p.AsChild, asChild)
            .Add(p => p.Disabled, disabled)
            .Add(p => p.CustomClickHandling, customClickHandling)
            .Add(p => p.OnClick, onClick is null ? default : EventCallback.Factory.Create<MouseEventArgs>(this, _ => onClick()))
            .Add(p => p.OnTriggerContext, onTriggerContext)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    [Fact]
    public void NonAsChildTriggerRendersFrozenJsMarkers()
    {
        var (cut, context) = RenderDropdown();
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Equal(context.PortalId, trigger.GetAttribute("data-bb-trigger"));
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));

        // Frozen across a C# open (as the JS open notify would flip it) — JS owns the live values.
        cut.InvokeAsync(() => context.Open());
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        trigger = cut.Find("button[data-bb-trigger]");
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
    }

    [Fact]
    public void NonAsChildTriggerHasNoServerSideClickHandlerByDefault()
    {
        var (cut, _) = RenderDropdown();
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Throws<MissingEventHandlerException>(() => trigger.Click());
    }

    [Fact]
    public void NonAsChildTriggerHasNoServerSideKeydownHandlerByDefault()
    {
        var (cut, _) = RenderDropdown();
        var trigger = cut.Find("button[data-bb-trigger]");

        // Arrow/Enter/Space open the menu via the delegated engine's keydown — there is no C#
        // @onkeydown. bUnit throws when dispatching an event the element has no handler for.
        Assert.Throws<MissingEventHandlerException>(() => trigger.KeyDown(Key.Down));
    }

    [Fact]
    public void DisabledTriggerRendersDisabledButKeepsDataBbTrigger()
    {
        var (cut, context) = RenderDropdown(disabled: true);
        var trigger = cut.Find("button[data-bb-trigger]");

        // The defense is double: the `disabled` attribute AND the engine's isDisabled() skip. The
        // trigger stays JS-owned (data-bb-trigger present) — it just carries `disabled` so the engine
        // ignores its clicks/keys.
        Assert.True(trigger.HasAttribute("disabled"));
        Assert.Equal(context.PortalId, trigger.GetAttribute("data-bb-trigger"));
    }

    [Fact]
    public void OnClickWithoutCustomHandlingIsSideEffectOnlyAndNeverToggles()
    {
        // The subtle contract: OnClick present but CustomClickHandling false → the trigger stays
        // JS-owned (data-bb-trigger present) AND wires a side-effect onclick that forwards OnClick but
        // must NOT open/close the menu (the delegated engine owns that) — no double-open.
        var clicks = 0;
        var (cut, context) = RenderDropdown(onClick: () => clicks++);
        var trigger = cut.Find("button[data-bb-trigger]");

        Assert.Equal(context.PortalId, trigger.GetAttribute("data-bb-trigger"));

        trigger.Click();

        Assert.Equal(1, clicks);
        Assert.False(context.IsOpen);
    }

    [Fact]
    public void CustomClickHandlingOmitsDataBbTriggerAndInvokesOnlyOnClick()
    {
        var clicks = 0;
        var (cut, context) = RenderDropdown(customClickHandling: true, onClick: () => clicks++);

        // Not JS-owned: no data-bb-trigger, so a click doesn't open the menu — only OnClick runs.
        var trigger = cut.Find("button[id]");
        Assert.False(trigger.HasAttribute("data-bb-trigger"));

        trigger.Click();

        Assert.Equal(1, clicks);
        Assert.False(context.IsOpen);
    }

    [Fact]
    public void AsChildTriggerContextExposesFrozenTriggerAttributes()
    {
        TriggerContext? captured = null;
        var (_, context) = RenderDropdown(asChild: true, onTriggerContext: tc => captured = tc);

        Assert.NotNull(captured);
        var markers = captured!.TriggerAttributes;
        Assert.NotNull(markers);
        Assert.Equal(context.PortalId, markers!["data-bb-trigger"]);
        Assert.Equal("menu", markers["aria-haspopup"]);
        Assert.Equal("false", markers["aria-expanded"]);
        Assert.Equal("closed", markers["data-state"]);
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;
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

    /// <summary>Captures the cascading TriggerContext an AsChild child would consume.</summary>
    private sealed class TriggerContextProbe : ComponentBase
    {
        [CascadingParameter(Name = "TriggerContext")]
        public TriggerContext? TriggerContext { get; set; }

        [Parameter]
        public Action<TriggerContext>? OnTriggerContext { get; set; }

        protected override void OnParametersSet()
        {
            if (TriggerContext != null)
            {
                OnTriggerContext?.Invoke(TriggerContext);
            }
        }
    }

    private sealed class DropdownTriggerTestHost : ComponentBase
    {
        [Parameter] public bool AsChild { get; set; }
        [Parameter] public bool Disabled { get; set; }
        [Parameter] public bool CustomClickHandling { get; set; }
        [Parameter] public EventCallback<MouseEventArgs> OnClick { get; set; }
        [Parameter] public Action<DropdownMenuContext>? OnContext { get; set; }
        [Parameter] public Action<TriggerContext>? OnTriggerContext { get; set; }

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

                menuBuilder.OpenComponent<BbDropdownMenuTrigger>(2);
                menuBuilder.AddComponentParameter(3, "AsChild", AsChild);
                menuBuilder.AddComponentParameter(4, "Disabled", Disabled);
                menuBuilder.AddComponentParameter(5, "CustomClickHandling", CustomClickHandling);
                menuBuilder.AddComponentParameter(6, "OnClick", OnClick);
                menuBuilder.AddComponentParameter(7, "ChildContent", (RenderFragment)(triggerBuilder =>
                {
                    triggerBuilder.OpenComponent<TriggerContextProbe>(0);
                    triggerBuilder.AddComponentParameter(1, "OnTriggerContext", OnTriggerContext);
                    triggerBuilder.CloseComponent();
                    triggerBuilder.AddContent(2, "menu");
                }));
                menuBuilder.CloseComponent();

                menuBuilder.OpenComponent<BbDropdownMenuContent>(8);
                menuBuilder.AddComponentParameter(9, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "menu item")));
                menuBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
