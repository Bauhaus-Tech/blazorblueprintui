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
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbComboboxSelectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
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
    public void TriggerFreezesAriaExpandedAndUsesDataStateAccentVariant()
    {
        // P6a: the Combobox trigger no longer emits a live aria-expanded (JS owns it via the frozen
        // marker), and the open accent is a data-[state=open]: CSS variant keyed on the JS-owned
        // trigger data-state — NOT a C#-computed `_isOpen ? ActiveClass`. Both are freeze
        // requirements: a JS-owned 0-RTT open must not be clobbered by a C# re-render.
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Options, Fruits));

        var trigger = cut.Find("button[role='combobox']");

        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
        var cssClass = trigger.GetAttribute("class") ?? string.Empty;
        Assert.Contains("data-[state=open]:bg-accent", cssClass);
        Assert.Contains("data-[state=open]:text-accent-foreground", cssClass);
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
    public void TriggerLabelIsFrozenAfterAJsValueNotify()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits)
            .Add(x => x.OnValueChanged, _ => { }));

        var portalId = _notifications.PopoverPortalId;
        var bananaKey = cut.FindAll("[role='option']")
            .Single(o => o.GetAttribute("data-bb-label") == "Banana").GetAttribute("data-bb-value-key");

        // JS owns the label live; C# must emit the FROZEN baseline forever so a re-render (here
        // driven by the notify updating Value) never re-writes the span and clobbers what JS wrote.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "valueChanged", bananaKey));
        cut.WaitForAssertion(() => Assert.Equal("Apple", cut.Find("[data-bb-combobox-value]").TextContent.Trim()), WaitTimeout);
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

    [Fact]
    public void ExternalSearchModeKeepsSelectionCsharpOwned()
    {
        // MAJOR-1 regression fence: Options + SearchQueryChanged (external search) must NOT be
        // JS-owned selection — otherwise a click fires both the JS engine and the C# @onclick
        // (double selection + checkmark clobber). The command root advertises "external", options
        // carry NO JS value key, and the checkmark is C#-computed (opacity differs by selection).
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits)
            .Add(x => x.External, true));

        Assert.Equal("external", cut.Find("[data-bb-command]").GetAttribute("data-bb-command"));

        var options = cut.FindAll("[role='option']");
        Assert.All(options, o => Assert.Null(o.GetAttribute("data-bb-value-key")));

        // C#-computed checkmark: the selected item shows opacity-100, the other opacity-0.
        var appleCheck = options.Single(o => o.QuerySelector("svg")!.GetAttribute("aria-label") == "Selected");
        Assert.Contains("opacity-100", appleCheck.QuerySelector("svg")!.GetAttribute("class") ?? "");
        Assert.Equal(1, options.Count(o => (o.QuerySelector("svg")!.GetAttribute("class") ?? "").Contains("opacity-100")));
    }

    [Fact]
    public void JsValueNotifyMirrorsSelectionAndClearsOnNull()
    {
        string? bound = "apple";
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits)
            .Add(x => x.OnValueChanged, v => bound = v));

        var portalId = _notifications.PopoverPortalId;
        var bananaKey = cut.FindAll("[role='option']")
            .Single(o => o.GetAttribute("data-bb-label") == "Banana").GetAttribute("data-bb-value-key");

        // JS selected Banana → mirror into Value.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "valueChanged", bananaKey));
        cut.WaitForAssertion(() => Assert.Equal("banana", bound), WaitTimeout);
        // The mirror must not push back to JS (echo-guard).
        Assert.DoesNotContain(_manager.Invocations, i => i.Identifier == "applyValueState");

        // JS re-clicked the selected item (toggle) → null clears to placeholder/default.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "valueChanged", null));
        cut.WaitForAssertion(() => Assert.Null(bound), WaitTimeout);
    }

    [Fact]
    public void ExternalValueChangePushesDownToJs()
    {
        var cut = RenderComponent<ComboboxHost>(p => p
            .Add(x => x.Value, "apple")
            .Add(x => x.Options, Fruits)
            .Add(x => x.OnValueChanged, _ => { }));

        var portalId = _notifications.PopoverPortalId;
        var bananaKey = cut.FindAll("[role='option']")
            .Single(o => o.GetAttribute("data-bb-label") == "Banana").GetAttribute("data-bb-value-key");

        // A programmatic/parameter value change (not a JS notify) reconciles JS once.
        cut.SetParametersAndRender(p => p.Add(x => x.Value, "banana"));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "applyValueState"
                    && (string?)i.Arguments[0] == portalId
                    && (string?)i.Arguments[1] == bananaKey
                    && (string?)i.Arguments[2] == "Banana"),
            WaitTimeout);
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public void FireNotify(string portalId, string kind, string? payload)
        {
            if (_handlers.TryGetValue(portalId, out var handler))
            {
                handler(kind, payload);
            }
        }

        public string PopoverPortalId => _handlers.Keys.Single(k => k.StartsWith("popover-portal-", StringComparison.Ordinal));

        public Task InitializeAsync() => Task.CompletedTask;
    }

    private sealed class ComboboxHost : ComponentBase
    {
        [Parameter]
        public string? Value { get; set; }

        [Parameter]
        public SelectOption<string>[] Options { get; set; } = [];

        [Parameter]
        public bool External { get; set; }

        [Parameter]
        public Action<string?>? OnValueChanged { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbCombobox<string>>(1);
            builder.AddComponentParameter(2, "Value", Value);
            builder.AddComponentParameter(3, "ValueChanged",
                EventCallback.Factory.Create<string?>(this, v =>
                {
                    Value = v;
                    OnValueChanged?.Invoke(v);
                }));
            builder.AddComponentParameter(4, "Options", (IEnumerable<SelectOption<string>>)Options);
            builder.AddComponentParameter(5, "Placeholder", "Select fruit...");
            if (External)
            {
                builder.AddComponentParameter(6, "SearchQueryChanged",
                    EventCallback.Factory.Create<string>(this, _ => { }));
            }
            builder.CloseComponent();
        }
    }
}
