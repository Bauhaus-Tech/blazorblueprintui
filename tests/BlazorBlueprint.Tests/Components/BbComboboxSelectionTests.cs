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
/// P3b enforcement: Combobox (Options mode) item selection is JS-owned and frozen
/// (PLAN-JS-0-RTT.md §295–300, §1.2). Each option carries the JS-readable markers
/// (data-bb-value-key / data-bb-label / data-bb-selected); the checkmark is ALWAYS rendered and
/// CSS-keyed on the JS-owned data-bb-selected (never a C#-computed opacity), so the class list is
/// frozen and identical across selected/unselected items; and the trigger label is the JS-owned
/// data-bb-combobox-value span. This is the per-component fence the freeze contract requires.
/// </summary>
public class BbComboboxSelectionTests : TestContext
{
    private readonly CapturingNotificationService _notifications = new();

    public BbComboboxSelectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js")
            .Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    private static readonly SelectOption<string>[] Fruits =
    [
        new("apple", "Apple"),
        new("banana", "Banana"),
    ];

    [Fact]
    public void OptionsCarryJsSelectionMarkersWithFrozenInitialSelected()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits));

        var options = cut.FindAll("[role='option']");
        Assert.Equal(2, options.Count);

        foreach (var option in options)
        {
            Assert.NotNull(option.GetAttribute("data-bb-value-key"));
            Assert.NotNull(option.GetAttribute("data-bb-label"));
            // Checkmark always present (a structural @if would recreate it on selection).
            Assert.NotEmpty(option.QuerySelectorAll("svg path"));
        }

        var apple = options.Single(o => o.GetAttribute("data-bb-label") == "Apple");
        var banana = options.Single(o => o.GetAttribute("data-bb-label") == "Banana");

        // Frozen initial selection snapshot (from the pre-bound Value), not live state.
        Assert.Equal("true", apple.GetAttribute("data-bb-selected"));
        Assert.Equal("false", banana.GetAttribute("data-bb-selected"));
    }

    [Fact]
    public void CheckmarkIsCssKeyedOnDataSelectedNotAComputedOpacity()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits));

        var options = cut.FindAll("[role='option']");
        var appleCheck = options.Single(o => o.GetAttribute("data-bb-selected") == "true").QuerySelector("svg")!;
        var bananaCheck = options.Single(o => o.GetAttribute("data-bb-selected") == "false").QuerySelector("svg")!;

        // Visibility is keyed on the JS-owned data-bb-selected via a group-data variant, so the
        // checkmark class list is identical for selected and unselected — nothing computed from Value.
        var cls = appleCheck.GetAttribute("class") ?? "";
        Assert.Contains("group-data-[bb-selected=true]:opacity-100", cls);
        Assert.DoesNotContain("opacity-100 ", cls.Replace("group-data-[bb-selected=true]:opacity-100", ""));
        Assert.Equal(cls, bananaCheck.GetAttribute("class"));
    }

    [Fact]
    public void TriggerLabelIsTheJsOwnedComboboxValueSpan()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits));

        var label = cut.Find("[data-bb-combobox-value]");
        Assert.Equal("Apple", label.TextContent.Trim());
        Assert.Equal("false", label.GetAttribute("data-bb-placeholder-shown"));
    }

    [Fact]
    public void CommandRootAdvertisesJsFilteringForOptionsMode()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, (string?)null)
            .Add(x => x.Options, Fruits));

        Assert.Equal("js", cut.Find("[data-bb-command]").GetAttribute("data-bb-command"));
        // No selection → placeholder shown.
        Assert.Equal("true", cut.Find("[data-bb-combobox-value]").GetAttribute("data-bb-placeholder-shown"));
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class ComboboxHost : ComponentBase
    {
        [Parameter]
        public string? Value { get; set; }

        [Parameter]
        public SelectOption<string>[] Options { get; set; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbCombobox<string>>(1);
            builder.AddComponentParameter(2, "Value", Value);
            builder.AddComponentParameter(3, "ValueChanged",
                EventCallback.Factory.Create<string?>(this, v => Value = v));
            builder.AddComponentParameter(4, "Options", (IEnumerable<SelectOption<string>>)Options);
            builder.AddComponentParameter(5, "Placeholder", "Select fruit...");
            builder.CloseComponent();
        }
    }
}
