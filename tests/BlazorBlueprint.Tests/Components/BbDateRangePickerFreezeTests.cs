using AngleSharp.Dom;
using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

/// <summary>
/// P5 fence (PLAN-JS-0-RTT.md §2.2): the DateRangePicker's popover trigger is a JS-owned AsChild
/// BbButton. It renders the delegated engine's <c>data-bb-trigger</c> marker (= the portal id) and
/// the <c>aria-expanded</c>/<c>data-state</c> that vary with open state as their FROZEN closed
/// values — JS overwrites them after mount, so C# re-renders (day clicks, month nav, value changes
/// inside the open panel) never clobber the live open state. There is no Blazor click handler on the
/// trigger; opening is zero round trips.
/// </summary>
public class BbDateRangePickerFreezeTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";

    private readonly CapturingNotificationService _notifications = new();

    public BbDateRangePickerFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule(ManagerModulePath).Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    private static IElement Trigger(IRenderedComponent<DateRangePickerHost> cut) =>
        cut.Find("button[data-bb-trigger]");

    [Fact]
    public void TriggerRendersFrozenJsOwnedMarkers()
    {
        var cut = RenderComponent<DateRangePickerHost>();

        var trigger = Trigger(cut);

        // data-bb-trigger is the portal id the delegated engine keys on; it must equal
        // "popover-portal-{contentId}", and aria-controls carries that content id.
        var contentId = trigger.GetAttribute("aria-controls");
        Assert.False(string.IsNullOrEmpty(contentId));
        Assert.Equal($"popover-portal-{contentId}", trigger.GetAttribute("data-bb-trigger"));

        // Open-state attributes render FROZEN closed — JS owns them after mount.
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
        Assert.Equal("true", trigger.GetAttribute("aria-haspopup"));
        // The trigger id (positioning anchor) matches the config's triggerId contract.
        Assert.False(string.IsNullOrEmpty(trigger.GetAttribute("id")));
    }

    [Fact]
    public void TriggerHasNoBlazorClickHandler()
    {
        var cut = RenderComponent<DateRangePickerHost>();

        // The delegated JS engine owns the click via data-bb-trigger — no @onclick round trip.
        Assert.Throws<Bunit.MissingEventHandlerException>(() => Trigger(cut).Click());
    }

    [Fact]
    public void TriggerMarkersStayFrozenAcrossInteriorReRender()
    {
        var cut = RenderComponent<DateRangePickerHost>();

        // A value change re-renders the whole component (and the popover's ChildContent, exactly the
        // path a day-click inside the open panel takes). The freeze contract must keep the trigger's
        // JS-owned attributes at their closed baseline so a JS-open isn't clobbered.
        cut.SetParametersAndRender(p => p.Add(x => x.Value, new DateRange(DateTime.Today, DateTime.Today.AddDays(3))));

        var trigger = Trigger(cut);
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
    }

    [Fact]
    public void JsOwnedTriggerStillFiresConsumerOnClickWithoutToggling()
    {
        // OnClick is a documented public BbButton param. On a JS-owned popover AsChild trigger it must
        // still fire (the delegated engine owns opening separately), so a consumer side-effect isn't
        // silently dropped. The click must NOT throw (a handler is wired) and must invoke OnClick.
        var clicked = 0;
        var cut = RenderComponent<PopoverButtonTriggerHost>(p => p
            .Add(x => x.OnClick, EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs>(this, () => clicked++)));

        cut.Find("button[data-bb-trigger]").Click();

        Assert.Equal(1, clicked);
    }

    [Fact]
    public void JsOwnedTriggerWithoutOnClickHasNoBlazorHandler()
    {
        // The 0-RTT default: with no OnClick, the trigger wires no Blazor click handler at all.
        var cut = RenderComponent<PopoverButtonTriggerHost>();

        Assert.Throws<Bunit.MissingEventHandlerException>(() => cut.Find("button[data-bb-trigger]").Click());
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);
        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;
        public void Unregister(string portalId) => _handlers.Remove(portalId);
        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class DateRangePickerHost : ComponentBase
    {
        [Parameter] public DateRange? Value { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbDateRangePicker>(1);
            builder.AddComponentParameter(2, "Value", Value);
            builder.CloseComponent();
        }
    }

    // A minimal Popover with an AsChild BbButton trigger — the general JS-owned trigger shape
    // DateRangePicker (and the other 8 consumers) share, used to exercise the OnClick contract.
    private sealed class PopoverButtonTriggerHost : ComponentBase
    {
        [Parameter] public EventCallback<Microsoft.AspNetCore.Components.Web.MouseEventArgs> OnClick { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbPopover>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(popover =>
            {
                popover.OpenComponent<BbPopoverTrigger>(0);
                popover.AddComponentParameter(1, "AsChild", true);
                popover.AddComponentParameter(2, "ChildContent", (RenderFragment)(trigger =>
                {
                    trigger.OpenComponent<BbButton>(0);
                    trigger.AddComponentParameter(1, "OnClick", OnClick);
                    trigger.AddComponentParameter(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, "Open")));
                    trigger.CloseComponent();
                }));
                popover.CloseComponent();

                popover.OpenComponent<BbPopoverContent>(3);
                popover.AddComponentParameter(4, "ChildContent", (RenderFragment)(b => b.AddContent(0, "content")));
                popover.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
