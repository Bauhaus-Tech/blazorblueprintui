using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

public class BbDatePickerTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbDatePickerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule(ManagerModulePath).Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    // Under ForceMount the calendar stays mounted across close, so the month-reset that used to
    // come "for free" from a re-mount is gone. HandleOpenChanged bumps the calendar's @key on
    // each open to recreate it with its month reset to the selected date. Without that, reopening
    // after navigating months would show the navigated month instead of the selected one.
    // The trigger is JS-owned (PLAN-JS-0-RTT.md §2.2), so opening is simulated via the openChanged
    // notify the JS engine fires — the same path a real delegated click drives.
    [Fact]
    public void ReopenResetsCalendarMonthToSelectedDate()
    {
        var cut = RenderComponent<DatePickerTestHost>(parameters => parameters
            .Add(p => p.Value, new DateTime(2026, 7, 15)));

        // The picker's popover trigger (the JS-owned outer button); its data-bb-trigger is the popover
        // portal id. (The calendar's own month/year Select trigger also carries data-bb-trigger, so
        // scope to the outer w-[280px] trigger.)
        var portalId = cut.Find("button[class*='280px']").GetAttribute("data-bb-trigger")!;

        // Open/close are driven by the openChanged notify (the JS engine's channel) — the content
        // data-state is frozen (JS-owned), so there is no DOM open/closed signal in bUnit. The
        // calendar days are always mounted (ForceMount), so their presence tracks the visible month,
        // which the reset-on-open must restore to the selected date.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "true"));
        cut.WaitForAssertion(
            () => Assert.NotEmpty(cut.FindAll("[id$='-day-20260715']")), WaitTimeout);

        // Navigate one month forward — July 15 leaves the visible grid.
        cut.Find("[role=grid]").KeyDown(key: "PageDown");
        cut.WaitForAssertion(
            () => Assert.Empty(cut.FindAll("[id$='-day-20260715']")), WaitTimeout);

        // Close, then reopen — the reset-on-open fires only on a false→true transition.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "false"));
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "true"));

        // The @key bump recreated the calendar with the month reset to the selected date.
        cut.WaitForAssertion(
            () => Assert.NotEmpty(cut.FindAll("[id$='-day-20260715']")), WaitTimeout);
    }

    private sealed class DatePickerTestHost : ComponentBase
    {
        [Parameter]
        public DateTime? Value { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbDatePicker>(1);
            builder.AddComponentParameter(2, "Value", Value);
            builder.CloseComponent();
        }
    }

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
}
