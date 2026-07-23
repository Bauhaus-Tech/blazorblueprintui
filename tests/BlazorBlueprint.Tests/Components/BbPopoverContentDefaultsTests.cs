using Xunit;

namespace BlazorBlueprint.Tests.Components;

public class BbPopoverContentDefaultsTests
{
    // ForceMount defaults to true so every popover-based component (Combobox, MultiSelect,
    // DatePicker, DateRangePicker, DateTimePicker, plain Popover) keeps its content mounted
    // and opens without the extra portal-registration render round trip.
    [Fact]
    public void ForceMountDefaultsToTrue()
    {
        var content = new BlazorBlueprint.Components.BbPopoverContent();

        Assert.True(content.ForceMount);
    }
}
