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
/// How a rendered option keeps — or loses — its identity when the options list changes.
///
/// An item freezes its display text in <c>OnInitialized</c> and its <c>ShouldRender</c> tracks only
/// <c>Disabled</c>, because JS owns that markup after mount. Without a <c>@key</c> Blazor matches items
/// by position, so replacing the list reuses each slot for a different option and the original text
/// stays on screen. Keying on the option value makes a changed option a different item, built fresh.
///
/// The cost of keying is that duplicate keys among siblings are fatal: the renderer throws the moment
/// such a list is diffed rather than built. Consumers can and do supply options whose value keys
/// collide, so the fallback to positional keys is as important as the keying itself — and only a
/// re-render exposes it.
/// </summary>
public class BbSelectItemKeyingTests : TestContext
{
    private readonly CapturingNotificationService _notifications = new();

    public BbSelectItemKeyingTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js")
            .Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    [Fact]
    public void ReplacingTheOptionsRendersTheNewTextRatherThanReusingTheOldItem()
    {
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Options, [new SelectOption<string>("a", "First wave")]));

        Assert.Contains("First wave", cut.Markup, StringComparison.Ordinal);

        cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.Options, [new SelectOption<string>("b", "Second wave")]));

        // Before keying, the slot was reused and kept "First wave" — the data had changed and the DOM
        // had not.
        Assert.Contains("Second wave", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("First wave", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptionThatSurvivesTheReplacementKeepsItsText()
    {
        // Keying on the value means unchanged options are matched to their existing item rather than
        // being rebuilt because a neighbour moved.
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Options,
            [
                new SelectOption<string>("a", "Alpha"),
                new SelectOption<string>("b", "Beta"),
            ]));

        cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.Options,
            [
                new SelectOption<string>("b", "Beta"),
                new SelectOption<string>("c", "Gamma"),
            ]));

        Assert.Contains("Beta", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Gamma", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Alpha", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void CollidingOptionValuesStillRender()
    {
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Options,
            [
                new SelectOption<string>("x", "First"),
                new SelectOption<string>("x", "Second"),
            ]));

        Assert.Contains("First", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Second", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void CollidingOptionValuesSurviveARerender()
    {
        // The case keying could have broken. Duplicate value keys must not become duplicate @keys:
        // building the list once hides the problem, and diffing it is what throws. Any re-render does
        // that — a portal content refresh, a selection change, an appended page of options.
        var colliding = new[]
        {
            new SelectOption<string>("x", "First"),
            new SelectOption<string>("x", "Second"),
        };

        var cut = RenderComponent<SelectHost>(parameters => parameters.Add(p => p.Options, colliding));

        var exception = Record.Exception(() => cut.Render());

        Assert.Null(exception);
        Assert.Contains("Second", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void CollidingOptionValuesKeepTheStaleTextLimitationWhenReplaced()
    {
        // The limit of the fallback, pinned deliberately rather than left to be discovered.
        //
        // A list whose value keys collide cannot be keyed on the value, so it falls back to positional
        // identity — which is precisely the matching that leaves a frozen item showing the option it was
        // first built for. So colliding lists keep the pre-existing staleness: replacing them does not
        // crash, but the text does not update either.
        //
        // Not a regression (this is how every list behaved before keying), and not reachable through a
        // well-formed Select, where two options sharing a value are indistinguishable to the binding
        // anyway. Fixing it would mean letting the item re-render on a parameter change, which is the
        // freeze contract the JS-owned markup depends on.
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Options,
            [
                new SelectOption<string>("x", "First"),
                new SelectOption<string>("x", "Second"),
            ]));

        var exception = Record.Exception(() => cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.Options,
            [
                new SelectOption<string>("y", "Third"),
                new SelectOption<string>("y", "Fourth"),
            ])));

        Assert.Null(exception);
        Assert.Contains("First", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Third", cut.Markup, StringComparison.Ordinal);
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class SelectHost : ComponentBase
    {
        [Parameter]
        public SelectOption<string>[] Options { get; set; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "ValueChanged",
                EventCallback.Factory.Create<string?>(this, _ => { }));
            builder.AddComponentParameter(3, "Options", (IEnumerable<SelectOption<string>>)Options);
            builder.AddComponentParameter(4, "Placeholder", "Pick one");
            builder.CloseComponent();
        }
    }
}
