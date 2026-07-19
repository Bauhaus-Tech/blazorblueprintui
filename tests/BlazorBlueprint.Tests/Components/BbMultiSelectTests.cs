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

    private readonly FakeFloatingService _floatingService = new();

    public BbMultiSelectTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        // MultiSelect pulls in the full styled-component graph (popover, portal, focus,
        // localizer). Register everything, then override the floating service with a fake
        // so opening the popover completes deterministically without real JS positioning.
        Services.AddBlazorBlueprintComponents();
        Services.AddSingleton<IFloatingService>(_floatingService);
    }

    private static readonly SelectOption<string>[] Options =
    [
        new("js", "JavaScript"),
        new("ts", "TypeScript"),
        new("cs", "C#"),
    ];

    [Fact]
    public void OpenFocusesSearchInputViaSingleDataAutofocus()
    {
        var cut = RenderComponent<MultiSelectTestHost>(parameters => parameters
            .Add(p => p.Options, Options));

        // Open the popover by clicking the trigger (role=combobox).
        cut.Find("[role=combobox]").Click();

        // The search input must be the one and only data-autofocus target so the portal.js
        // observer focuses it JS-side on reveal (the zero-interop replacement for the removed
        // Task.Delay(50)+FocusAsync). A regression that drops the attribute would silently
        // leave the search field unfocused on open.
        AssertSingleSearchAutofocus(cut);
    }

    [Fact]
    public async Task ReopenReWiresSearchInputAutofocus()
    {
        var cut = RenderComponent<MultiSelectTestHost>(parameters => parameters
            .Add(p => p.Options, Options));

        // First open: search input is the sole data-autofocus target and keyboard setup runs
        // from HandleContentReady (which flips _jsSetupDone = true).
        cut.Find("[role=combobox]").Click();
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
        cut.Find("[role=combobox]").Click();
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

    private sealed class FakeFloatingService : IFloatingService
    {
        public Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
            => Task.FromResult(new FloatingOpenResult { Succeeded = true, Placement = "bottom" });

        public ValueTask CloseAsync(string portalId, long? generation = null) => ValueTask.CompletedTask;
    }

    private sealed class MultiSelectTestHost : ComponentBase
    {
        [Parameter]
        public IEnumerable<SelectOption<string>>? Options { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            // Overlay portal host so the popover content (the search input) renders somewhere.
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbMultiSelect<string>>(1);
            builder.AddComponentParameter(2, "Options", Options);
            builder.CloseComponent();
        }
    }
}
