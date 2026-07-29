using System.Text.Json;
using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Services;
using BlazorBlueprint.Primitives.Tooltip;
using BlazorBlueprint.Primitives.Utilities;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// P6c freeze contract for the Tooltip (PLAN-JS-0-RTT.md P6). Hover/focus open+close and the
/// show/hide delays are JS-owned: the non-AsChild <c>&lt;span&gt;</c> carries
/// <c>data-bb-trigger-hover</c> (= the portal id) that the delegated engine keys on, freezes
/// <c>aria-describedby</c> always-set (valid ARIA), and has no C# hover handler by default — hovering
/// is 0 round trips. The config blob carries <c>kind=tooltip</c>/<c>trigger=hover</c> and the delays.
/// The AsChild pattern exposes the hover marker via <see cref="TriggerContext.TriggerAttributes"/>,
/// merging a JS-owned ancestor's click markers for the composite trigger case.
/// </summary>
public class BbTooltipTriggerFreezeTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbTooltipTriggerFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var manager = JSInterop.SetupModule(ManagerModulePath);
        manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddScoped<IPositioningService, PositioningService>();
        Services.AddLogging();
    }

    [Fact]
    public void NonAsChildSpanCarriesHoverMarkerAndFrozenAriaDescribedby()
    {
        var (cut, context) = RenderTooltip();
        var trigger = cut.Find("span[data-bb-trigger-hover]");

        Assert.Equal(context.PortalId, trigger.GetAttribute("data-bb-trigger-hover"));
        // aria-describedby is frozen always-set (NOT conditional on open) — valid ARIA even hidden.
        Assert.Equal(context.TooltipId, trigger.GetAttribute("aria-describedby"));
    }

    [Fact]
    public void NonAsChildSpanHasNoServerSideHoverHandlerByDefault()
    {
        var (cut, _) = RenderTooltip();
        var trigger = cut.Find("span[data-bb-trigger-hover]");

        // Opening is the delegated engine's job (data-bb-trigger-hover); there is no C# @onmouseenter.
        // bUnit throws when dispatching an event the element has no handler for.
        Assert.Throws<MissingEventHandlerException>(() => trigger.MouseOver());
        Assert.Throws<MissingEventHandlerException>(() => trigger.MouseOut());
        Assert.Throws<MissingEventHandlerException>(() => trigger.Focus());
        Assert.Throws<MissingEventHandlerException>(() => trigger.Blur());
    }

    [Fact]
    public void AriaDescribedbyStaysFrozenAcrossAContextOpen()
    {
        var (cut, context) = RenderTooltip();

        cut.InvokeAsync(() => context.Open());
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        var trigger = cut.Find("span[data-bb-trigger-hover]");
        // Frozen: an open must not add/remove aria-describedby (JS owns visuals; C# never re-renders it).
        Assert.Equal(context.TooltipId, trigger.GetAttribute("aria-describedby"));
    }

    [Fact]
    public void ConfigBlobDeclaresTooltipHoverKindAndDelays()
    {
        var (cut, context) = RenderTooltip(showDelay: 250, hideDelay: 90);

        cut.WaitForAssertion(() =>
        {
            var wrapper = cut.Find($"#{context.PortalId}");
            var blob = wrapper.GetAttribute("data-bb-floating");
            Assert.False(string.IsNullOrEmpty(blob));

            using var doc = JsonDocument.Parse(blob!);
            var root = doc.RootElement;
            Assert.Equal("tooltip", root.GetProperty("kind").GetString());
            Assert.Equal("hover", root.GetProperty("trigger").GetString());
            Assert.Equal(250, root.GetProperty("showDelay").GetInt32());
            Assert.Equal(90, root.GetProperty("hideDelay").GetInt32());
            Assert.Equal(context.TriggerId, root.GetProperty("triggerId").GetString());
        }, WaitTimeout);
    }

    [Fact]
    public void AsChildStandaloneExposesHoverMarkerAndNoCSharpHoverPath()
    {
        TriggerContext? captured = null;
        var (_, context) = RenderTooltip(asChild: true, onTriggerContext: tc => captured = tc);

        Assert.NotNull(captured);
        var markers = captured!.TriggerAttributes;
        Assert.NotNull(markers);
        Assert.Equal(context.PortalId, markers!["data-bb-trigger-hover"]);
        Assert.Equal(context.TooltipId, markers["aria-describedby"]);
        // No click marker — a tooltip trigger is not a click/expand trigger.
        Assert.False(markers.ContainsKey("data-bb-trigger"));
        Assert.False(markers.ContainsKey("data-bb-trigger-click"));
        // JS owns hover, so the C# hover callbacks are NOT wired (BbButton's JS-owned branch ignores
        // them; leaving them null keeps a stray C# handler off the button).
        Assert.Null(captured.OnMouseEnter);
        Assert.Null(captured.OnFocus);
    }

    [Fact]
    public void AsChildOverJsOwnedAncestorMergesClickAndHoverMarkers()
    {
        // Composite trigger (finding #7): the ancestor (e.g. DropdownMenu after P6b) exposes click
        // markers via TriggerAttributes; the tooltip merges its hover marker so ONE element wires both
        // portals independently.
        var parent = new TriggerContext
        {
            TriggerId = "ancestor-trigger",
            TriggerAttributes = new Dictionary<string, object>
            {
                ["data-bb-trigger"] = "dropdown-portal-xyz",
                ["aria-haspopup"] = "menu",
                ["aria-expanded"] = "false",
                ["data-state"] = "closed"
            }
        };

        TriggerContext? captured = null;
        var (_, context) = RenderTooltip(asChild: true, parentTriggerContext: parent,
            onTriggerContext: tc => captured = tc);

        Assert.NotNull(captured);
        var markers = captured!.TriggerAttributes;
        Assert.NotNull(markers);
        // Ancestor's click portal preserved AND this tooltip's hover portal added — both present.
        Assert.Equal("dropdown-portal-xyz", markers!["data-bb-trigger"]);
        Assert.Equal(context.PortalId, markers["data-bb-trigger-hover"]);
        Assert.Equal("menu", markers["aria-haspopup"]);
    }

    [Fact]
    public void AsChildOverStillCSharpAncestorKeepsLegacyCSharpHoverPath()
    {
        // A still-C# ancestor (Dialog/Sheet) exposes Toggle but NO TriggerAttributes. The tooltip must
        // NOT JS-own hover for that combo (no data-bb-trigger-hover) — it keeps the legacy C# hover
        // path so the untested composite is unchanged (no regression).
        var toggled = false;
        var parent = new TriggerContext
        {
            TriggerId = "dialog-trigger",
            Toggle = () => toggled = true
        };

        TriggerContext? captured = null;
        RenderTooltip(asChild: true, parentTriggerContext: parent, onTriggerContext: tc => captured = tc);

        Assert.NotNull(captured);
        Assert.Null(captured!.TriggerAttributes);
        // C# hover callbacks are present (the fallback path).
        Assert.NotNull(captured.OnMouseEnter);
        Assert.NotNull(captured.OnFocus);
        // Ancestor's click toggle is still reachable.
        captured.Toggle!.Invoke();
        Assert.True(toggled);
    }

    private (IRenderedComponent<TooltipTriggerTestHost> Cut, TooltipContext Context) RenderTooltip(
        bool asChild = false, int showDelay = 0, int hideDelay = 0,
        TriggerContext? parentTriggerContext = null,
        Action<TriggerContext>? onTriggerContext = null)
    {
        TooltipContext? context = null;
        var cut = RenderComponent<TooltipTriggerTestHost>(parameters => parameters
            .Add(p => p.AsChild, asChild)
            .Add(p => p.ShowDelay, showDelay)
            .Add(p => p.HideDelay, hideDelay)
            .Add(p => p.ParentTriggerContext, parentTriggerContext)
            .Add(p => p.OnTriggerContext, onTriggerContext)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context!);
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
        public TooltipContext? Context { get; set; }

        [Parameter]
        public Action<TooltipContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    /// <summary>Captures the cascading TriggerContext an AsChild child (BbButton) would consume.</summary>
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

    private sealed class TooltipTriggerTestHost : ComponentBase
    {
        [Parameter] public bool AsChild { get; set; }
        [Parameter] public int ShowDelay { get; set; }
        [Parameter] public int HideDelay { get; set; }
        [Parameter] public TriggerContext? ParentTriggerContext { get; set; }
        [Parameter] public Action<TooltipContext>? OnContext { get; set; }
        [Parameter] public Action<TriggerContext>? OnTriggerContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            // An ancestor TriggerContext (composite trigger) is cascaded around the tooltip so its
            // trigger reads it as ParentTriggerContext.
            builder.OpenComponent<CascadingValue<TriggerContext?>>(1);
            builder.AddComponentParameter(2, "Name", "TriggerContext");
            builder.AddComponentParameter(3, "Value", ParentTriggerContext);
            builder.AddComponentParameter(4, "IsFixed", true);
            builder.AddComponentParameter(5, "ChildContent", (RenderFragment)(tooltipBuilder =>
            {
                tooltipBuilder.OpenComponent<BbTooltip>(0);
                tooltipBuilder.AddComponentParameter(1, "DelayDuration", ShowDelay);
                tooltipBuilder.AddComponentParameter(2, "HideDelay", HideDelay);
                tooltipBuilder.AddComponentParameter(3, "ChildContent", (RenderFragment)(inner =>
                {
                    inner.OpenComponent<ContextProbe>(0);
                    inner.AddComponentParameter(1, "OnContext", OnContext);
                    inner.CloseComponent();

                    inner.OpenComponent<BbTooltipTrigger>(2);
                    inner.AddComponentParameter(3, "AsChild", AsChild);
                    inner.AddComponentParameter(4, "ChildContent", (RenderFragment)(triggerBuilder =>
                    {
                        triggerBuilder.OpenComponent<TriggerContextProbe>(0);
                        triggerBuilder.AddComponentParameter(1, "OnTriggerContext", OnTriggerContext);
                        triggerBuilder.CloseComponent();
                        triggerBuilder.AddContent(2, "trigger");
                    }));
                    inner.CloseComponent();

                    inner.OpenComponent<BbTooltipContent>(5);
                    inner.AddComponentParameter(6, "ChildContent",
                        (RenderFragment)(b => b.AddContent(0, "tooltip body")));
                    inner.CloseComponent();
                }));
                tooltipBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
