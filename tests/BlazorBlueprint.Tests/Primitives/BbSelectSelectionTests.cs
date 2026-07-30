using AngleSharp.Dom;
using BlazorBlueprint.Primitives.Select;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

/// <summary>
/// P2 — Select selection JS-owned (PLAN-JS-0-RTT.md P2). Item selection markers
/// (<c>aria-selected</c>/<c>data-state</c>), the trigger label and the value notify are owned by
/// the JS engine; C# renders the selection attributes as their FROZEN value-at-creation baseline
/// (§1.2) and holds authoritative value state updated from the <c>valueChanged</c> notify. This
/// covers: the freeze (attributes don't move when C# value changes), the JS→C# value bridge, and
/// the downward push echo-guard (only an external value change reconciles JS).
///
/// The host models @bind (controlled mode): it holds the value, feeds it to the Select, and its
/// ValueChanged writes it back — exactly what the styled Components layer does.
/// </summary>
public class BbSelectSelectionTests : TestContext
{
    private const string ManagerModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();
    private readonly BunitJSModuleInterop _manager;

    public BbSelectSelectionTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _manager = JSInterop.SetupModule(ManagerModulePath);
        _manager.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
        Services.AddLogging();
    }

    private (IRenderedComponent<SelectHost> Cut, SelectContext<string> Context) RenderSelect(
        string? value = null, Action<string?>? onValueChanged = null)
    {
        SelectContext<string>? context = null;
        var cut = RenderComponent<SelectHost>(parameters => parameters
            .Add(p => p.Value, value)
            .Add(p => p.OnValueChanged, onValueChanged)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private static IElement Option(IRenderedComponent<SelectHost> cut, string label) =>
        cut.FindAll("[role='option']").Single(o => o.GetAttribute("data-bb-label") == label);

    // ---- Freeze contract -----------------------------------------------------

    [Fact]
    public void ItemsRenderStableValueKeyAndLabelMetadata()
    {
        var (cut, _) = RenderSelect();

        var apple = Option(cut, "Apple");
        Assert.False(string.IsNullOrEmpty(apple.GetAttribute("data-bb-value-key")));
        Assert.Equal("Apple", apple.GetAttribute("data-bb-label"));
    }

    [Fact]
    public void ItemSelectionAttributesReflectInitialValueAtCreation()
    {
        var (cut, _) = RenderSelect(value: "banana");

        var apple = Option(cut, "Apple");
        var banana = Option(cut, "Banana");

        Assert.Equal("false", apple.GetAttribute("aria-selected"));
        Assert.Equal("unchecked", apple.GetAttribute("data-state"));
        Assert.Equal("true", banana.GetAttribute("aria-selected"));
        Assert.Equal("checked", banana.GetAttribute("data-state"));
    }

    [Fact]
    public void ItemSelectionAttributesAreFrozenWhenCSharpValueChanges()
    {
        var (cut, context) = RenderSelect(value: "banana");

        // Flip the authoritative value in C# (as a stray SelectValue or a late render would). The
        // rendered markers must NOT move — JS owns them live; a changing C# value would clobber.
        cut.InvokeAsync(() => context.SelectValue("apple", "Apple"));
        cut.WaitForAssertion(() => Assert.Equal("apple", context.Value), WaitTimeout);
        cut.Render();

        var apple = Option(cut, "Apple");
        var banana = Option(cut, "Banana");
        Assert.Equal("unchecked", apple.GetAttribute("data-state"));
        Assert.Equal("checked", banana.GetAttribute("data-state"));
    }

    [Fact]
    public void ItemHasNoServerSideClickHandler()
    {
        var (cut, _) = RenderSelect();

        // Selection is delegated to the JS engine; the option carries no C# @onclick. bUnit throws
        // when asked to dispatch an event the element has no handler for — the proof no handler exists.
        Assert.Throws<MissingEventHandlerException>(() => Option(cut, "Apple").Click());
    }

    [Fact]
    public void TriggerLabelSpanIsFrozenAfterOpenWhenCSharpValueChanges()
    {
        var (cut, context) = RenderSelect();
        var portalId = $"select-portal-{context.ContentId}";

        var label = cut.Find("[data-bb-select-value]");
        Assert.Equal("true", label.GetAttribute("data-bb-placeholder-shown"));
        Assert.Equal("Pick one", label.GetAttribute("data-bb-placeholder"));
        // The span's initial content is the placeholder text (JS restores it from data-bb-placeholder
        // on clear; CSS keyed on data-bb-placeholder-shown dims it).
        Assert.Equal("Pick one", label.TextContent.Trim());

        // Opening hands the label to JS (locks the frozen baseline). A subsequent C# value change
        // must NOT rewrite the label — JS owns textContent/placeholder-shown live in the browser.
        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "openChanged", "true"));
        cut.WaitForAssertion(() => Assert.True(context.IsOpen), WaitTimeout);

        cut.InvokeAsync(() => context.SelectValue("apple", "Apple"));
        cut.WaitForAssertion(() => Assert.Equal("apple", context.Value), WaitTimeout);
        cut.Render();

        label = cut.Find("[data-bb-select-value]");
        Assert.Equal("true", label.GetAttribute("data-bb-placeholder-shown"));
        Assert.Equal("Pick one", label.TextContent.Trim());
    }

    [Fact]
    public void PreselectedTriggerLabelShowsFrozenDisplayText()
    {
        var (cut, _) = RenderSelect(value: "banana");

        var label = cut.Find("[data-bb-select-value]");
        Assert.Equal("false", label.GetAttribute("data-bb-placeholder-shown"));
        Assert.Equal("Banana", label.TextContent.Trim());
    }

    // ---- JS→C# value bridge --------------------------------------------------

    [Fact]
    public void JsValueChangedNotifyUpdatesContextValueAndFiresValueChanged()
    {
        string? bound = null;
        var (cut, context) = RenderSelect(onValueChanged: v => bound = v);
        var portalId = $"select-portal-{context.ContentId}";
        var bananaKey = Option(cut, "Banana").GetAttribute("data-bb-value-key");

        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "valueChanged", bananaKey));

        cut.WaitForAssertion(() => Assert.Equal("banana", context.Value), WaitTimeout);
        Assert.Equal("Banana", context.DisplayText);
        Assert.Equal("banana", bound);
    }

    [Fact]
    public void JsValueChangedNotifyDoesNotPushBackToJs()
    {
        var (cut, context) = RenderSelect(onValueChanged: _ => { });
        var portalId = $"select-portal-{context.ContentId}";
        var bananaKey = Option(cut, "Banana").GetAttribute("data-bb-value-key");

        cut.InvokeAsync(() => _notifications.FireNotify(portalId, "valueChanged", bananaKey));
        cut.WaitForAssertion(() => Assert.Equal("banana", context.Value), WaitTimeout);

        // The echo-guard must suppress the corrective push for JS's own selection.
        Assert.DoesNotContain(_manager.Invocations, i => i.Identifier == "applyValueState");
    }

    // ---- Downward push (echo-guard) -----------------------------------------

    [Fact]
    public void ExternalValueChangePushesDownToJs()
    {
        var (cut, context) = RenderSelect(value: "apple", onValueChanged: _ => { });
        var portalId = $"select-portal-{context.ContentId}";
        var bananaKey = Option(cut, "Banana").GetAttribute("data-bb-value-key");

        // A programmatic/parameter value change (not a JS notify) must reconcile JS.
        cut.InvokeAsync(() => cut.Instance.SetExternalValue("banana"));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "applyValueState"
                    && (string)i.Arguments[0]! == portalId
                    && (string?)i.Arguments[1] == bananaKey
                    && (string?)i.Arguments[2] == "Banana"),
            WaitTimeout);
    }

    [Fact]
    public void ExternalClearPushesNullSelectionDownToJs()
    {
        var (cut, context) = RenderSelect(value: "apple", onValueChanged: _ => { });
        var portalId = $"select-portal-{context.ContentId}";

        cut.InvokeAsync(() => cut.Instance.SetExternalValue(""));

        cut.WaitForAssertion(
            () => Assert.Contains(_manager.Invocations,
                i => i.Identifier == "applyValueState"
                    && (string)i.Arguments[0]! == portalId
                    && i.Arguments[1] == null),
            WaitTimeout);
    }

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;

        public void FireNotify(string portalId, string kind, string? payload)
        {
            if (_handlers.TryGetValue(portalId, out var handler))
            {
                handler(kind, payload);
            }
        }
    }

    private sealed class ContextProbe : ComponentBase
    {
        [CascadingParameter]
        public SelectContext<string>? Context { get; set; }

        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class SelectHost : ComponentBase
    {
        [Parameter]
        public string? Value { get; set; }

        [Parameter]
        public Action<string?>? OnValueChanged { get; set; }

        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        private string? _value;

        protected override void OnInitialized() => _value = Value;

        // Simulates the app/form-reset changing the bound value from outside (no JS notify).
        public void SetExternalValue(string? value)
        {
            _value = value;
            StateHasChanged();
        }

        private void HandleValueChanged(string? value)
        {
            // @bind write-back: keeps the fed Value consistent with the JS-reported selection.
            _value = value;
            OnValueChanged?.Invoke(value);
            StateHasChanged();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "Value", _value);
            builder.AddComponentParameter(3, "ValueChanged",
                EventCallback.Factory.Create<string?>(this, HandleValueChanged));
            builder.AddComponentParameter(4, "ChildContent", (RenderFragment)(selectBuilder =>
            {
                selectBuilder.OpenComponent<ContextProbe>(0);
                selectBuilder.AddComponentParameter(1, "OnContext", OnContext);
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectTrigger<string>>(2);
                selectBuilder.AddComponentParameter(3, "ChildContent", (RenderFragment)(triggerBuilder =>
                {
                    triggerBuilder.OpenComponent<BbSelectValue<string>>(0);
                    triggerBuilder.AddComponentParameter(1, "Placeholder", "Pick one");
                    triggerBuilder.CloseComponent();
                }));
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectContent<string>>(4);
                selectBuilder.AddComponentParameter(5, "ChildContent", (RenderFragment)(contentBuilder =>
                {
                    AddItem(contentBuilder, 0, "apple", "Apple");
                    AddItem(contentBuilder, 3, "banana", "Banana");
                }));
                selectBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }

        private static void AddItem(RenderTreeBuilder builder, int seq, string value, string text)
        {
            builder.OpenComponent<BbSelectItem<string>>(seq);
            builder.AddComponentParameter(seq + 1, "Value", value);
            builder.AddComponentParameter(seq + 2, "Text", text);
            builder.CloseComponent();
        }
    }
}
