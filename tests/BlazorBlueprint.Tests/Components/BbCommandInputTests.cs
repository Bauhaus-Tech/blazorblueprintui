using BlazorBlueprint.Components;
using Bunit;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

public class BbCommandInputTests : TestContext
{
    public BbCommandInputTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void SplatsDataAutofocusOntoInput()
    {
        var cut = RenderComponent<BbCommandInput>(parameters => parameters
            .AddUnmatched("data-autofocus", "true"));

        // The unmatched-attribute passthrough must land data-autofocus on exactly one
        // element — the search <input> — so the portal.js observer focuses it JS-side on
        // reveal. This is the zero-interop replacement for the removed 50 ms Task.Delay +
        // FocusAsync in the Combobox open path; if the splat ever regresses, the Combobox
        // would open with no focused search field and nothing else would fail.
        var autofocus = cut.FindAll("[data-autofocus]");
        Assert.Single(autofocus);
        Assert.Equal("input", autofocus[0].TagName, ignoreCase: true);
        Assert.Equal("combobox", autofocus[0].GetAttribute("role"));
    }

    [Fact]
    public void WithoutUnmatchedAttributesInputHasNoDataAutofocus()
    {
        var cut = RenderComponent<BbCommandInput>();

        // No passthrough supplied → no autofocus target, so a portal hosting a plain
        // command input never grabs focus unexpectedly.
        Assert.Empty(cut.FindAll("[data-autofocus]"));
    }
}
