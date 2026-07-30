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
    private readonly BunitJSModuleInterop _multiSelectModule;

    public BbMultiSelectItemFreezeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _multiSelectModule = JSInterop.SetupModule("./_content/BlazorBlueprint.Components/js/multiselect.js");
        _multiSelectModule.Mode = JSRuntimeMode.Loose;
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

    [Fact]
    public void JsOwnedListboxCarriesDelegatedMarkersWithFrozenState()
    {
        var cut = RenderComponent<MultiSelectHost>(p => p
            .Add(x => x.Values, AppleSelected)
            .Add(x => x.Options, Fruits));

        // Listbox advertises JS ownership; the search input carries the delegated-engine marker.
        Assert.Equal("js", cut.Find("[data-bb-multiselect]").GetAttribute("data-bb-multiselect"));
        Assert.Single(cut.FindAll("[data-bb-ms-input]"));
        Assert.Single(cut.FindAll("[data-bb-ms-selectall]"));

        // Every option is always rendered with its search text + value key; data-state is the FROZEN
        // initial selection (JS owns it after mount).
        var items = cut.FindAll("[role='option'][data-bb-ms-search]");
        Assert.Equal(2, items.Count);
        var apple = items.Single(i => i.GetAttribute("data-bb-value-key") == "apple");
        var banana = items.Single(i => i.GetAttribute("data-bb-value-key") == "banana");
        Assert.Equal("Apple", apple.GetAttribute("data-bb-ms-search"));
        Assert.Equal("checked", apple.GetAttribute("data-state"));
        Assert.Equal("unchecked", banana.GetAttribute("data-state"));
        // No per-item C# click handler — selection is delegated to the JS engine.
        Assert.Throws<Bunit.MissingEventHandlerException>(() => apple.Click());

        // Empty state always rendered with a hidden baseline; JS reveals it when nothing matches.
        var empty = cut.Find("[data-bb-ms-empty]");
        Assert.True(empty.HasAttribute("hidden"));
    }

    [Fact]
    public void ChipsRenderFrozenSnapshotAndCloneTemplateWithMatchingStructure()
    {
        var cut = RenderComponent<MultiSelectHost>(p => p
            .Add(x => x.Values, AppleSelected)
            .Add(x => x.Options, Fruits));

        var chipList = cut.Find("[data-bb-chip-list]");
        Assert.False(string.IsNullOrEmpty(chipList.GetAttribute("data-bb-ms-listbox")));
        Assert.Equal("3", chipList.GetAttribute("data-bb-max-tags"));

        // The clone prototype (hidden) and the frozen snapshot chip must be structurally identical —
        // same badge class — so JS clones produce the same chip C# rendered.
        var prototype = cut.Find("[data-bb-chip-template] [data-bb-chip]");
        var frozenChip = chipList.Children.Single(c => c.HasAttribute("data-bb-chip"));
        Assert.Equal(prototype.GetAttribute("class"), frozenChip.GetAttribute("class"));

        // The frozen chip reflects the initial selection; its remove button carries the value key.
        Assert.Equal("Apple", frozenChip.QuerySelector("[data-bb-chip-label]")!.TextContent.Trim());
        Assert.Equal("apple", frozenChip.QuerySelector("[data-bb-chip-remove]")!.GetAttribute("data-bb-value-key"));

        // Placeholder hidden (selection present); clear button visible; JS owns them thereafter.
        Assert.True(cut.Find("[data-bb-chip-placeholder]").HasAttribute("hidden"));
        Assert.False(cut.Find("[data-bb-chip-clear]").HasAttribute("hidden"));
    }

    [Fact]
    public void ExternalValuesChangeReconcilesJsCheckboxesViaDownwardPush()
    {
        var cut = RenderComponent<MultiSelectHost>(p => p
            .Add(x => x.Values, AppleSelected)
            .Add(x => x.Options, Fruits));

        // A C#-side selection change (here a programmatic Values change; the same path as a footer
        // clear or chip remove) must reconcile the JS-owned checkboxes with one applyMultiSelectState.
        cut.SetParametersAndRender(p => p.Add(x => x.Values, Array.Empty<string>()));

        cut.WaitForAssertion(
            () => Assert.Contains(_multiSelectModule.Invocations,
                i => i.Identifier == "applyMultiSelectState"),
            TimeSpan.FromSeconds(3));

        // Freeze proof (§1.2): C# does NOT re-render the item's data-state to "unchecked" — it emits
        // the frozen snapshot, so the reconciliation is the JS push's job (asserted above), not a
        // C# re-render that would clobber whatever JS holds.
        var apple = cut.FindAll("[role='option'][data-bb-ms-search]")
            .Single(i => i.GetAttribute("data-bb-value-key") == "apple");
        Assert.Equal("checked", apple.GetAttribute("data-state"));
    }

    [Fact]
    public void CollidingItemKeysFallBackToTheCsharpPath()
    {
        // Two options whose value keys (value.ToString()) collide — a single JS toggle couldn't be
        // resolved to one value, so the component must NOT be JS-owned (uses the C# path instead).
        var colliding = new[]
        {
            new SelectOption<string>("x", "First"),
            new SelectOption<string>("x", "Second"),
        };

        var cut = RenderComponent<MultiSelectHost>(p => p.Add(x => x.Options, colliding));

        Assert.Equal("external", cut.Find("[data-bb-multiselect]").GetAttribute("data-bb-multiselect"));
    }

    [Fact]
    public void CollidingItemKeysSurviveARerender()
    {
        // Colliding value keys must not be used as the Blazor @key: duplicate keys among siblings
        // make the renderer throw the moment the list is diffed rather than built from scratch —
        // which any re-render does (a refresh of the portal content, an appended page of items, a
        // selection change). Rendering once hid this; re-rendering is what exposes it.
        var colliding = new[]
        {
            new SelectOption<string>("x", "First"),
            new SelectOption<string>("x", "Second"),
        };

        var cut = RenderComponent<MultiSelectHost>(p => p.Add(x => x.Options, colliding));

        cut.Render();

        Assert.Equal("external", cut.Find("[data-bb-multiselect]").GetAttribute("data-bb-multiselect"));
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
