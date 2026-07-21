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
/// P2 freeze enforcement for the styled Components SelectItem (PLAN-JS-0-RTT.md §1.5.2, §1.3
/// Enforcement). The checkmark must be ALWAYS rendered (never structurally added/removed by an
/// <c>@if (IsSelected)</c>, which would recreate the node under the freeze contract) and hidden via
/// CSS keyed on the JS-owned option <c>data-state</c>; the selected-row background is likewise CSS
/// keyed, never a C#-computed class. This is the per-component fence the plan requires for the
/// Components layer (the primitive layer is covered by BbSelectSelectionTests).
/// </summary>
public class BbSelectItemComponentsTests : TestContext
{
    private readonly CapturingNotificationService _notifications = new();

    public BbSelectItemComponentsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js")
            .Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    private static readonly SelectOption<string>[] Options =
    [
        new("apple", "Apple"),
        new("banana", "Banana"),
    ];

    [Fact]
    public void CheckmarkIsAlwaysRenderedForBothCheckedAndUncheckedItems()
    {
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Value, "apple")
            .Add(p => p.Options, Options));

        var options = cut.FindAll("[role='option']");
        Assert.Equal(2, options.Count);

        // Every option — selected or not — has the checkmark node in the render tree. A structural
        // @if would drop it from the unchecked one, recreating the node on selection.
        foreach (var option in options)
        {
            Assert.NotEmpty(option.QuerySelectorAll("svg polyline"));
        }
    }

    [Fact]
    public void SelectionIsCssKeyedOnDataStateNotAComputedClass()
    {
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Value, "apple")
            .Add(p => p.Options, Options));

        var apple = cut.FindAll("[role='option']").Single(o => o.GetAttribute("data-bb-value-key") != null
            && o.GetAttribute("data-state") == "checked");
        var cls = apple.GetAttribute("class") ?? "";

        // The selected background/checkmark are keyed on data-state (JS-owned), so the class string
        // is identical for checked and unchecked items — it carries the data-[state=checked] variant
        // and the group marker, never a bare computed "bg-accent/50" applied by C#.
        Assert.Contains("data-[state=checked]:bg-accent/50", cls);
        Assert.Contains("group-data-[state=unchecked]:hidden",
            apple.QuerySelector("svg")!.GetAttribute("class") ?? "");

        var banana = cut.FindAll("[role='option']").Single(o => o.GetAttribute("data-state") == "unchecked");
        // The unchecked item carries the exact same class list (frozen; nothing computed from value).
        Assert.Equal(cls, banana.GetAttribute("class"));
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
        public string? Value { get; set; }

        [Parameter]
        public SelectOption<string>[] Options { get; set; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "Value", Value);
            builder.AddComponentParameter(3, "ValueChanged",
                EventCallback.Factory.Create<string?>(this, _ => { }));
            builder.AddComponentParameter(4, "Options", (IEnumerable<SelectOption<string>>)Options);
            builder.AddComponentParameter(5, "Placeholder", "Pick one");
            builder.CloseComponent();
        }
    }
}
