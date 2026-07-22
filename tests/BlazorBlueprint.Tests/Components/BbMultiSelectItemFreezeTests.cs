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
/// P4a §1.5.2 fence (prerequisite restructure): the MultiSelect item's check icon is ALWAYS
/// rendered and its visibility is CSS-keyed on the checkbox's <c>data-state</c> — never added/removed
/// by an <c>@if (IsSelected)</c>, which would recreate the node when JS owns the toggle (P4). This is
/// behavior-preserving today (C# still drives <c>data-state</c>) and the fence the JS-owned toggle
/// builds on. Select-all's minus icon (indeterminate) gets the same treatment.
/// </summary>
public class BbMultiSelectItemFreezeTests : TestContext
{
    private readonly CapturingNotificationService _notifications = new();

    public BbMultiSelectItemFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./_content/BlazorBlueprint.Components/js/multiselect.js").Mode = JSRuntimeMode.Loose;
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    private static readonly SelectOption<string>[] Fruits =
    [
        new("apple", "Apple"),
        new("banana", "Banana"),
    ];

    private static readonly string[] AppleSelected = ["apple"];

    [Fact]
    public void CheckIconIsAlwaysRenderedAndCssKeyedForBothCheckedAndUncheckedItems()
    {
        var cut = RenderComponent<MultiSelectHost>(p => p
            .Add(x => x.Values, AppleSelected)
            .Add(x => x.Options, Fruits));

        // The item checkboxes (exclude the select-all one by its aria-label).
        var itemCheckboxes = cut.FindAll("[role='checkbox']")
            .Where(c => c.GetAttribute("aria-label") is "Apple" or "Banana")
            .ToList();
        Assert.Equal(2, itemCheckboxes.Count);

        foreach (var checkbox in itemCheckboxes)
        {
            // Check icon present regardless of state (a structural @if would drop it when unchecked).
            var icon = checkbox.QuerySelector("svg");
            Assert.NotNull(icon);
            // Visibility is CSS-keyed on the checkbox's JS-ownable data-state, not a C# @if.
            Assert.Contains("group-data-[state=checked]", icon!.GetAttribute("class") ?? "");
            Assert.Contains("group", checkbox.GetAttribute("class") ?? "");
        }

        // The checked and unchecked checkboxes carry an identical check-icon class list (nothing
        // computed from selection) — only their own data-state differs.
        var apple = itemCheckboxes.Single(c => c.GetAttribute("aria-label") == "Apple");
        var banana = itemCheckboxes.Single(c => c.GetAttribute("aria-label") == "Banana");
        Assert.Equal("checked", apple.GetAttribute("data-state"));
        Assert.Equal("unchecked", banana.GetAttribute("data-state"));
        Assert.Equal(
            apple.QuerySelector("svg")!.GetAttribute("class"),
            banana.QuerySelector("svg")!.GetAttribute("class"));
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);
        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;
        public void Unregister(string portalId) => _handlers.Remove(portalId);
        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class MultiSelectHost : ComponentBase
    {
        [Parameter] public string[] Values { get; set; } = [];
        [Parameter] public SelectOption<string>[] Options { get; set; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbMultiSelect<string>>(1);
            builder.AddComponentParameter(2, "Values", (IEnumerable<string>)Values);
            builder.AddComponentParameter(3, "ValuesChanged",
                EventCallback.Factory.Create<IEnumerable<string>?>(this, v => Values = v?.ToArray() ?? []));
            builder.AddComponentParameter(4, "Options", (IEnumerable<SelectOption<string>>)Options);
            builder.CloseComponent();
        }
    }
}
