using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

public class BbCalendarTests : TestContext
{
    public BbCalendarTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        // The calendar header renders BbSelect month/year dropdowns, which pull in the
        // full service graph (portal, focus, floating). Register the library's services.
        Services.AddBlazorBlueprintComponents();
    }

    [Fact]
    public void ActiveDayCarriesExactlyOneDataAutofocus()
    {
        var selected = new DateTime(2026, 7, 15);

        var cut = RenderComponent<BbCalendar>(parameters => parameters
            .Add(p => p.Selected, selected));

        // Exactly one element must carry data-autofocus so the portal.js observer focuses
        // a single, unambiguous target on reveal (zero-interop autofocus).
        var autofocus = cut.FindAll("[data-autofocus]");
        Assert.Single(autofocus);

        // It must be the selected day's button
        Assert.Equal("button", autofocus[0].TagName, ignoreCase: true);
        Assert.Contains("20260715", autofocus[0].Id);
        Assert.Equal("0", autofocus[0].GetAttribute("tabindex"));
    }

    [Fact]
    public void NonActiveDaysDoNotCarryDataAutofocus()
    {
        var selected = new DateTime(2026, 7, 15);

        var cut = RenderComponent<BbCalendar>(parameters => parameters
            .Add(p => p.Selected, selected));

        // A different day (the 16th) must not be an autofocus target
        var otherDay = cut.Find($"[id$='day-20260716']");
        Assert.False(otherDay.HasAttribute("data-autofocus"));
    }
}
