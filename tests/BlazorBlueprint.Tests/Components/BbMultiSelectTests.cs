using BlazorBlueprint.Components;
using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Components;

public class BbMultiSelectTests : TestContext
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly CapturingNotificationService _notifications = new();

    public BbMultiSelectTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        // MultiSelect pulls in the full styled-component graph (popover, portal, focus,
        // localizer). Register everything, then override the notification service so the test
        // can simulate the JS→C# open notify that drives content-ready under the portal freeze.
        Services.AddBlazorBlueprintComponents();
        Services.AddScoped<IFloatingNotificationService>(_ => _notifications);
    }

    private static readonly SelectOption<string>[] Options =
    [
        new("js", "JavaScript"),
        new("ts", "TypeScript"),
        new("cs", "C#"),
    ];

    [Fact]
    public void TriggerFreezesAriaExpandedAndUsesDataStateAccentVariant()
    {
        // P6a: the MultiSelect trigger no longer emits a live aria-expanded (JS owns it via the
        // frozen marker), and the open accent is a data-[state=open]: CSS variant keyed on the
        // JS-owned trigger data-state — NOT a C#-computed `_isOpen ? ActiveClass`. Both are freeze
        // requirements: a JS-owned 0-RTT open must not be clobbered by a C# re-render.
        var cut = RenderComponent<MultiSelectTestHost>(parameters => parameters
            .Add(p => p.Options, Options));

        var trigger = cut.Find("button[role=combobox]");

        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("closed", trigger.GetAttribute("data-state"));
        var cssClass = trigger.GetAttribute("class") ?? string.Empty;
        Assert.Contains("data-[state=open]:bg-accent", cssClass);
        Assert.Contains("data-[state=open]:text-accent-foreground", cssClass);
    }

    [Fact]
    public void OpenFocusesSearchInputViaSingleDataAutofocus()
    {
        var cut = RenderComponent<MultiSelectTestHost>(parameters => parameters
            .Add(p => p.Options, Options));

        // Open the popover by clicking the trigger (role=combobox).
        // The trigger is JS-owned (P6): it has no C# @onclick, so opening is driven by the delegated
        // engine's openChanged notify (simulated below), not a Blazor click.
        cut.InvokeAsync(() => _notifications.FireNotifyAll("openChanged", "true"));

        // The search input must be the one and only data-autofocus target so the portal.js
        // observer focuses it JS-side on reveal (the zero-interop replacement for the removed
        // Task.Delay(50)+FocusAsync). A regression that drops the attribute would silently
        // leave the search field unfocused on open.
        AssertSingleSearchAutofocus(cut);
    }

    [Fact]
    public async Task ReopenReWiresSearchInputAutofocus()
    {
        // The per-instance keyboard setup (setupMultiSelectInput/removeMultiSelectInput) is retained
        // only for the external (C#-owned) path; JS-owned Options mode uses the delegated engine
        // (P4a) and never wires it. Use external mode so this reopen-rewire path is exercised.
        var cut = RenderComponent<MultiSelectTestHost>(parameters => parameters
            .Add(p => p.Options, Options)
            .Add(p => p.External, true));

        // First open: search input is the sole data-autofocus target and keyboard setup runs
        // from HandleContentReady (which flips _jsSetupDone = true). Under the portal freeze,
        // content-ready fires on the JS open notify, which the test simulates.
        // The trigger is JS-owned (P6): it has no C# @onclick, so opening is driven by the delegated
        // engine's openChanged notify (simulated below), not a Blazor click.
        await cut.InvokeAsync(() => _notifications.FireNotifyAll("openChanged", "true"));
        AssertSingleSearchAutofocus(cut);

        // Close via the real Escape entry point (JSInvokable HandleEscape — what the JS keyboard
        // handler calls). The trigger itself never closes the popover by design, so this is the
        // deterministic close in a unit context. Closing runs CleanupJsAsync, which resets
        // _jsSetupDone so the next open re-runs HandleContentReady — the exact path that regressed
        // during manual testing when keyboard setup lived in OnAfterRenderAsync.
        var multiSelect = cut.FindComponent<BbMultiSelect<string>>();
        await cut.InvokeAsync(multiSelect.Instance.HandleEscape);

        // ForceMount keeps the content (and its data-autofocus search input) mounted after
        // close, so closing is observed via CleanupJsAsync running — it invokes
        // removeMultiSelectInput and resets _jsSetupDone, which is what lets the reopen re-run
        // HandleContentReady and re-wire the input.
        cut.WaitForAssertion(
            () => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "removeMultiSelectInput"),
            WaitTimeout);

        // Reopen: the component-scoped _dotNetRef (not disposed on close) and the cached module
        // are reused, and HandleContentReady must re-wire — so the search input regains its
        // single data-autofocus target rather than staying unfocused.
        // The trigger is JS-owned (P6): it has no C# @onclick, so opening is driven by the delegated
        // engine's openChanged notify (simulated below), not a Blazor click.
        await cut.InvokeAsync(() => _notifications.FireNotifyAll("openChanged", "true"));
        AssertSingleSearchAutofocus(cut);
    }

    private static void AssertSingleSearchAutofocus(IRenderedComponent<MultiSelectTestHost> cut)
        => cut.WaitForAssertion(() =>
        {
            var autofocus = cut.FindAll("[data-autofocus]");
            Assert.Single(autofocus);
            Assert.Equal("input", autofocus[0].TagName, ignoreCase: true);
            Assert.Contains("-search", autofocus[0].Id);
        }, WaitTimeout);

    private sealed class CapturingNotificationService : IFloatingNotificationService
    {
        private readonly Dictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

        public void Register(string portalId, Action<string, string?> handler) => _handlers[portalId] = handler;

        public void Unregister(string portalId) => _handlers.Remove(portalId);

        public Task InitializeAsync() => Task.CompletedTask;

        // Fire to every registered portal — the test does not need to know the popover's portal id.
        public void FireNotifyAll(string kind, string? payload)
        {
            foreach (var handler in _handlers.Values.ToList())
            {
                handler(kind, payload);
            }
        }
    }

    private sealed class MultiSelectTestHost : ComponentBase
    {
        [Parameter]
        public IEnumerable<SelectOption<string>>? Options { get; set; }

        /// <summary>
        /// When true, wires SearchQueryChanged so the MultiSelect uses the external (C#-owned)
        /// path — the per-instance keyboard-setup path (JS-owned Options mode is delegated, P4a).
        /// </summary>
        [Parameter]
        public bool External { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            // Overlay portal host so the popover content (the search input) renders somewhere.
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbMultiSelect<string>>(1);
            builder.AddComponentParameter(2, "Options", Options);
            if (External)
            {
                builder.AddComponentParameter(3, "SearchQueryChanged",
                    EventCallback.Factory.Create<string>(this, _ => { }));
            }
            builder.CloseComponent();
        }
    }
}
