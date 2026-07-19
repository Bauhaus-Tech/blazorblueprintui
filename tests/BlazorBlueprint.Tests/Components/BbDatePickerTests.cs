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
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly FakeFloatingService _floatingService = new();

    public BbDatePickerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddSingleton<IFloatingService>(_floatingService);
    }

    // Under ForceMount the calendar stays mounted across close, so the month-reset that used to
    // come "for free" from a re-mount is gone. HandleOpenChanged bumps the calendar's @key on
    // each open to recreate it with its month reset to the selected date. Without that, reopening
    // after navigating months would show the navigated month instead of the selected one.
    [Fact]
    public void ReopenResetsCalendarMonthToSelectedDate()
    {
        var cut = RenderComponent<DatePickerTestHost>(parameters => parameters
            .Add(p => p.Value, new DateTime(2026, 7, 15)));

        // Trigger only opens (never toggles closed), so each reopen needs a real close first.
        cut.Find("button[class*='280px']").Click();
        cut.WaitForAssertion(
            () => Assert.NotEmpty(cut.FindAll("[id$='-day-20260715']")), WaitTimeout);

        // Navigate one month forward — July 15 leaves the visible grid.
        cut.Find("[role=grid]").KeyDown(key: "PageDown");
        cut.WaitForAssertion(
            () => Assert.Empty(cut.FindAll("[id$='-day-20260715']")), WaitTimeout);

        // Close via Escape on the popover content, then reopen.
        cut.Find("div[data-side]").KeyDown(key: "Escape");
        cut.WaitForAssertion(
            () => Assert.Empty(cut.FindAll("div[data-side][data-state=open]")), WaitTimeout);
        cut.Find("button[class*='280px']").Click();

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

    private sealed class FakeFloatingService : IFloatingService
    {
        public Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
            => Task.FromResult(new FloatingOpenResult { Succeeded = true, Placement = "bottom" });

        public ValueTask CloseAsync(string portalId, long? generation = null) => ValueTask.CompletedTask;
    }
}
