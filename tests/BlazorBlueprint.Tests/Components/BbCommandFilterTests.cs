using BlazorBlueprint.Components;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

/// <summary>
/// P3a enforcement: Command filtering is JS-owned and portal-independent (PLAN-JS-0-RTT.md §1.5,
/// P3). Items are ALWAYS rendered (the <c>@if (_isVisible)</c> recreation trap is gone) and carry
/// <c>data-bb-search</c>; the root advertises its filtering mode via <c>data-bb-command</c> so the
/// delegated JS listeners know whether to own it. In JS mode C# never writes <c>hidden</c> (JS owns
/// it); in external mode (a custom FilterFunction / consumer-owned search) C# keeps filtering and
/// expresses invisibility through <c>hidden</c> on the still-rendered node.
/// </summary>
public class BbCommandFilterTests : TestContext
{
    public BbCommandFilterTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
    }

    [Fact]
    public void JsModeRootAdvertisesJsFilteringAndInputCarriesTheMarker()
    {
        var cut = RenderComponent<CommandHost>();

        Assert.Equal("js", cut.Find("[data-bb-command]").GetAttribute("data-bb-command"));
        Assert.Single(cut.FindAll("[data-bb-command-input]"));
    }

    [Fact]
    public void ItemsAreAlwaysRenderedWithSearchTextAndNoCsharpHiddenInJsMode()
    {
        var cut = RenderComponent<CommandHost>();

        var options = cut.FindAll("[role='option']");
        Assert.Equal(2, options.Count);
        Assert.Equal("Calendar", options[0].GetAttribute("data-bb-search"));
        Assert.Equal("Search Emoji", options[1].GetAttribute("data-bb-search"));

        // JS owns visibility — C# must not stamp `hidden` in JS mode (it would clobber the engine).
        foreach (var option in options)
        {
            Assert.False(option.HasAttribute("hidden"));
        }
    }

    [Fact]
    public void CsharpSearchQueryDoesNotHideItemsInJsMode()
    {
        var cut = RenderComponent<CommandHost>();

        // Driving the C# query in JS mode is inert (the input's @oninput is gone) — items stay
        // present and unhidden; the browser-side filter is the single authority.
        cut.SetParametersAndRender(p => p.Add(x => x.SearchQuery, "zzz"));

        var options = cut.FindAll("[role='option']");
        Assert.Equal(2, options.Count);
        foreach (var option in options)
        {
            Assert.False(option.HasAttribute("hidden"));
        }
    }

    [Fact]
    public void EmptyStateIsAlwaysRenderedHiddenInJsMode()
    {
        var cut = RenderComponent<CommandHost>();

        var empty = cut.Find("[data-bb-empty]");
        // Rendered once with a `hidden` baseline (items exist); JS reveals it when nothing matches.
        Assert.True(empty.HasAttribute("hidden"));
    }

    [Fact]
    public void ExternalModeRootAdvertisesExternalAndHidesViaCsharpHidden()
    {
        var cut = RenderComponent<CommandHost>(p => p.Add(x => x.External, true));

        Assert.Equal("external", cut.Find("[data-bb-command]").GetAttribute("data-bb-command"));

        cut.SetParametersAndRender(p => p.Add(x => x.SearchQuery, "cal"));

        // Both nodes remain in the tree (always-render), but C# expresses the filter via `hidden`.
        var options = cut.FindAll("[role='option']");
        Assert.Equal(2, options.Count);
        var calendar = options.Single(o => o.GetAttribute("data-bb-search") == "Calendar");
        var emoji = options.Single(o => o.GetAttribute("data-bb-search") == "Search Emoji");
        Assert.False(calendar.HasAttribute("hidden"));
        Assert.True(emoji.HasAttribute("hidden"));
    }

    private sealed class CommandHost : ComponentBase
    {
        [Parameter]
        public string SearchQuery { get; set; } = string.Empty;

        [Parameter]
        public bool External { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbCommand>(0);
            builder.AddComponentParameter(1, "SearchQuery", SearchQuery);
            if (External)
            {
                builder.AddComponentParameter(2, "FilterFunction",
                    (Func<CommandItemMetadata, string, bool>)((item, query) =>
                        (item.SearchText ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase)));
            }
            builder.AddComponentParameter(3, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<BbCommandInput>(0);
                b.CloseComponent();

                b.OpenComponent<BbCommandList>(1);
                b.AddComponentParameter(2, "ChildContent", (RenderFragment)(lb =>
                {
                    lb.OpenComponent<BbCommandEmpty>(0);
                    lb.AddComponentParameter(1, "ChildContent", (RenderFragment)(eb => eb.AddContent(0, "No results")));
                    lb.CloseComponent();

                    lb.OpenComponent<BbCommandGroup>(2);
                    lb.AddComponentParameter(3, "ChildContent", (RenderFragment)(gb =>
                    {
                        gb.OpenComponent<BbCommandItem>(0);
                        gb.AddComponentParameter(1, "Value", "calendar");
                        gb.AddComponentParameter(2, "SearchText", "Calendar");
                        gb.AddComponentParameter(3, "ChildContent", (RenderFragment)(ib => ib.AddContent(0, "Calendar")));
                        gb.CloseComponent();

                        gb.OpenComponent<BbCommandItem>(3);
                        gb.AddComponentParameter(4, "Value", "search");
                        gb.AddComponentParameter(5, "SearchText", "Search Emoji");
                        gb.AddComponentParameter(6, "ChildContent", (RenderFragment)(ib => ib.AddContent(0, "Search Emoji")));
                        gb.CloseComponent();
                    }));
                    lb.CloseComponent();
                }));
                b.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
