using BlazorBlueprint.Primitives.Floating;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

public class BbFloatingPortalTests : TestContext
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly FakeFloatingService _floatingService = new();

    public BbFloatingPortalTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();
        Services.AddScoped<IPositioningService, PositioningService>();
        Services.AddSingleton<IFloatingService>(_floatingService);
        Services.AddLogging();
    }

    [Fact]
    public void PortalContentWrapperCarriesPortalIdAsElementId()
    {
        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-under-test")
            .Add(p => p.IsOpen, false));

        cut.WaitForAssertion(() =>
        {
            var wrapper = cut.Find("[data-portal-content]");
            Assert.Equal("portal-under-test", wrapper.Id);
        }, WaitTimeout);
    }

    [Fact]
    public void OpenPassesRequestToFloatingService()
    {
        var behaviors = new FloatingBehaviors
        {
            ClickOutside = new FloatingClickOutsideBehavior { DotNetRef = new object() }
        };

        RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-open")
            .Add(p => p.ContentId, "content-open")
            .Add(p => p.BehaviorsProvider, () => behaviors)
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.Equal("portal-open", request.PortalId);
        Assert.Equal("content-open", request.ContentId);
        Assert.Same(behaviors, request.Behaviors);
        Assert.Equal("bottom", request.Positioning.Placement);
        Assert.Equal(4, request.Positioning.Offset);
        Assert.True(request.Positioning.Flip);
        Assert.True(request.Positioning.Shift);
        Assert.False(request.Positioning.MatchReferenceWidth);
    }

    [Fact]
    public void OpenAppliesPlacementFromResult()
    {
        _floatingService.NextResult = new FloatingOpenResult
        {
            Succeeded = true,
            Placement = "top",
            X = 11,
            Y = 22
        };
        var placements = new List<string>();

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-placement")
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnPlacementChanged, placements.Add));

        _floatingService.WaitForOpen(WaitTimeout);

        cut.WaitForAssertion(() => Assert.Contains("top", placements), WaitTimeout);
    }

    [Fact]
    public void ExplicitWrapperIdWinsOverSplattedId()
    {
        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-id-precedence")
            .Add(p => p.SplattedId, "user-supplied-id")
            .Add(p => p.IsOpen, false));

        cut.WaitForAssertion(() =>
        {
            var wrapper = cut.Find("[data-portal-content]");
            Assert.Equal("portal-id-precedence", wrapper.Id);
        }, WaitTimeout);
    }

    [Fact]
    public void RaceGuardClosesWhenOpenCompletesAfterClose()
    {
        _floatingService.HoldOpen = true;
        _floatingService.NextResult = new FloatingOpenResult
        {
            Succeeded = true,
            Generation = 7,
            Placement = "bottom"
        };

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-race")
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        // Close while OpenAsync is still in flight, then let it complete
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        _floatingService.ReleaseOpen();

        // The race-guard close must be scoped to the generation this open created,
        // so a hypothetical newer open on the same portal can never be torn down
        cut.WaitForAssertion(
            () => Assert.Contains(("portal-race", (long?)7), _floatingService.CloseCalls),
            WaitTimeout);
    }

    [Fact]
    public void CancelledOpenDoesNotFireOnReadyAndAllowsReopen()
    {
        // ForceMount=true is the path where a dormant _isPositioned=true would block reopen
        _floatingService.HoldOpen = true;
        _floatingService.NextResult = new FloatingOpenResult { Succeeded = true, Generation = 1 };
        var readyCount = 0;

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-cancel-reopen")
            .Add(p => p.ForceMount, true)
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => { readyCount++; }));

        _floatingService.WaitForOpen(WaitTimeout);

        // Close while the first open is in flight, then let it complete → race guard fires
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        _floatingService.ReleaseOpen();

        cut.WaitForAssertion(
            () => Assert.Contains(_floatingService.CloseCalls, c => c.PortalId == "portal-cancel-reopen"),
            WaitTimeout);

        // A cancelled open must not be finalized: OnReady never fired for invisible content
        Assert.Equal(0, readyCount);

        // Reopen must actually position again (not be blocked by a dormant _isPositioned)
        _floatingService.HoldOpen = false;
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));

        cut.WaitForAssertion(
            () =>
            {
                Assert.Equal(2, _floatingService.OpenRequests.Count);
                Assert.Equal(1, readyCount);
            },
            WaitTimeout);
    }

    [Fact]
    public void ForceMountReopenAfterCloseRunsSetupAgain()
    {
        // C# contract check (not the staging regression itself, which is JS/latency-only): a
        // finalized ForceMount open, then a settled close, then reopen must issue a fresh
        // OpenAsync and fire OnReady again — i.e. the close resets _isPositioned so the reopen
        // re-runs setup. The concurrent-close/reveal race is covered by
        // CloseDuringPlacementNotificationResetsSoReopenReSetsUp and the P0 latency simulator.
        var readyCount = 0;

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-reopen")
            .Add(p => p.ForceMount, true)
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => { readyCount++; }));

        cut.WaitForAssertion(() => Assert.Single(_floatingService.OpenRequests), WaitTimeout);

        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        cut.WaitForAssertion(
            () => Assert.Contains(_floatingService.CloseCalls, c => c.PortalId == "portal-reopen"),
            WaitTimeout);

        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));

        cut.WaitForAssertion(
            () =>
            {
                Assert.Equal(2, _floatingService.OpenRequests.Count);
                Assert.Equal(2, readyCount);
            },
            WaitTimeout);
    }

    [Fact]
    public void CloseDuringPlacementNotificationResetsSoReopenReSetsUp()
    {
        // Exercises the _closeGeneration guard. The flicker fix sets _isPositioned=true BEFORE
        // awaiting OnPlacementChanged, opening a window where a close (HideAsync, which bumps
        // _closeGeneration) can land mid-setup. SetupAsync must then NOT finalize as positioned
        // (OnReady must not fire, _isPositioned must reset) so a reopen re-runs OpenAsync and the
        // JS re-reveals — otherwise the content is stranded open-but-unwired (the staging bug).
        var placementGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;
        var placementCallback = EventCallback.Factory.Create<string>(this, (string _) => placementGate.Task);

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-close-midplacement")
            .Add(p => p.ForceMount, true)
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => { readyCount++; })
            .Add(p => p.OnPlacementChanged, placementCallback));

        // Open reaches OpenAsync, then parks awaiting the (gated) OnPlacementChanged callback.
        _floatingService.WaitForOpen(WaitTimeout);

        // Close while the setup is parked → HideAsync bumps _closeGeneration.
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        cut.WaitForAssertion(
            () => Assert.Contains(_floatingService.CloseCalls, c => c.PortalId == "portal-close-midplacement"),
            WaitTimeout);

        // Let the parked setup resume — it must see the bumped generation and bail without
        // finalizing, so OnReady never fired for this cancelled-mid-flight open.
        placementGate.SetResult();
        cut.WaitForAssertion(() => Assert.Equal(0, readyCount), WaitTimeout);

        // Reopen must re-run setup (a second OpenAsync) and only now fire OnReady.
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));
        cut.WaitForAssertion(
            () =>
            {
                Assert.Equal(2, _floatingService.OpenRequests.Count);
                Assert.Equal(1, readyCount);
            },
            WaitTimeout);
    }

    [Fact]
    public void ForceMountOpenIssuesSingleFloatingOpenAcrossExtraRenders()
    {
        // Re-entrancy guard: under ForceMount the open branch (`IsOpen && !_isPositioned`) yields
        // before _isPositioned is set, so extra render passes while the first open is still in
        // flight must NOT fire a second openFloating. Holding the open lets extra renders land
        // during the window the guard protects.
        _floatingService.HoldOpen = true;

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-single-open")
            .Add(p => p.ForceMount, true)
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        // Force extra render/OnAfterRenderAsync passes while the open is still awaiting.
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));

        _floatingService.ReleaseOpen();

        cut.WaitForAssertion(() => Assert.Single(_floatingService.OpenRequests), WaitTimeout);
    }

    [Fact]
    public void RealOpenFailureRunsShowElementFallback()
    {
        _floatingService.NextResult = new FloatingOpenResult { Succeeded = false, Cancelled = false };

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-fallback")
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        // The fallback imports element-utils.js to run showElement
        cut.WaitForAssertion(
            () => Assert.Contains(JSInterop.Invocations, ImportsElementUtils),
            WaitTimeout);
    }

    [Fact]
    public async Task CancelledOpenStaysSilent()
    {
        _floatingService.NextResult = new FloatingOpenResult { Succeeded = false, Cancelled = true };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-cancelled")
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => ready.TrySetResult()));

        _floatingService.WaitForOpen(WaitTimeout);

        // OnReady fires after the whole setup path ran — the fallback would have run by now
        await ready.Task.WaitAsync(WaitTimeout);

        // A cancelled open (close raced in) must not trigger the showElement fallback
        Assert.DoesNotContain(JSInterop.Invocations, ImportsElementUtils);
    }

    private static bool ImportsElementUtils(JSRuntimeInvocation invocation)
        => invocation.Identifier == "import"
            && invocation.Arguments.Count > 0
            && (invocation.Arguments[0] as string ?? string.Empty).Contains("element-utils", StringComparison.Ordinal);

    [Fact]
    public void RendersDuringInFlightCloseDoNotDuplicateTheCloseCall()
    {
        _floatingService.HoldClose = true;

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-close-once")
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        // Close, then force extra renders while CloseAsync is still awaited —
        // each render's OnAfterRenderAsync must NOT start another close
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        _floatingService.WaitForClose(WaitTimeout);
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        _floatingService.ReleaseClose();

        cut.WaitForAssertion(
            () => Assert.Single(_floatingService.CloseCalls, c => c.PortalId == "portal-close-once"),
            WaitTimeout);
    }

    [Fact]
    public void ReopenDuringInFlightCloseKeepsPortalContentMounted()
    {
        _floatingService.HoldClose = true;

        // ForceMount=false — the unmount-on-close path (Select's mode): closing runs
        // CleanupAsync, which unregisters the portal from PortalService
        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-reopen-mid-close")
            .Add(p => p.ForceMount, false)
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        // Close, then reopen while CloseAsync is still awaited. The close continuation
        // must not unregister the portal the reopen just registered.
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));
        _floatingService.WaitForClose(WaitTimeout);
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));
        _floatingService.WaitForOpen(WaitTimeout);
        _floatingService.ReleaseClose();

        cut.WaitForAssertion(
            () => Assert.NotNull(cut.Find("[data-portal-content]")),
            WaitTimeout);
    }

    [Fact]
    public async Task MatchAnchorWidthRendersResultWidthIntoStyle()
    {
        _floatingService.NextResult = new FloatingOpenResult
        {
            Succeeded = true,
            Placement = "bottom",
            X = 10,
            Y = 20,
            Width = 250
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-width")
            .Add(p => p.MatchAnchorWidth, true)
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => ready.TrySetResult()));

        _floatingService.WaitForOpen(WaitTimeout);
        await ready.Task.WaitAsync(WaitTimeout);

        // The clobber scenario: a Blazor re-render after the JS size middleware wrote width
        // inline on the wrapper. C# must reproduce the result width or that re-render wipes it.
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));

        var wrapper = cut.Find("[data-portal-content]");
        var style = wrapper.GetAttribute("style");
        // All three properties the size middleware writes must be reproduced, not just width
        Assert.Contains("width: 250px", style);
        Assert.Contains("min-width: 250px", style);
        Assert.Contains("max-width: 250px", style);
    }

    [Fact]
    public async Task WithoutMatchAnchorWidthNoWidthInStyle()
    {
        // A width is returned but not requested — it must not leak into the style
        _floatingService.NextResult = new FloatingOpenResult
        {
            Succeeded = true,
            Placement = "bottom",
            X = 10,
            Y = 20,
            Width = 250
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-nowidth")
            .Add(p => p.MatchAnchorWidth, false)
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnReady, () => ready.TrySetResult()));

        _floatingService.WaitForOpen(WaitTimeout);
        await ready.Task.WaitAsync(WaitTimeout);
        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, true));

        var wrapper = cut.Find("[data-portal-content]");
        Assert.DoesNotContain("width:", wrapper.GetAttribute("style"));
    }

    [Fact]
    public void CloseInvokesCloseAsyncOnFloatingService()
    {
        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-close")
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));

        // The normal close path stays generation-agnostic: it must always tear down
        // whatever is currently open for the portal
        cut.WaitForAssertion(
            () => Assert.Contains(("portal-close", (long?)null), _floatingService.CloseCalls),
            WaitTimeout);
    }

    private sealed class FakeFloatingService : IFloatingService, IDisposable
    {
        private readonly SemaphoreSlim _openSignal = new(0);
        private readonly SemaphoreSlim _closeSignal = new(0);
        private readonly TaskCompletionSource _openGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _closeGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose()
        {
            _openSignal.Dispose();
            _closeSignal.Dispose();
        }

        public List<FloatingOpenRequest> OpenRequests { get; } = new();

        public List<(string PortalId, long? Generation)> CloseCalls { get; } = new();

        public FloatingOpenResult NextResult { get; set; } = new()
        {
            Succeeded = true,
            Placement = "bottom"
        };

        /// <summary>When true, OpenAsync stalls until <see cref="ReleaseOpen"/> is called.</summary>
        public bool HoldOpen { get; set; }

        /// <summary>When true, CloseAsync stalls until <see cref="ReleaseClose"/> is called.</summary>
        public bool HoldClose { get; set; }

        public void ReleaseOpen() => _openGate.TrySetResult();

        public void ReleaseClose() => _closeGate.TrySetResult();

        public async Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
        {
            OpenRequests.Add(request);
            _openSignal.Release();
            if (HoldOpen)
            {
                await _openGate.Task;
            }
            return NextResult;
        }

        public async ValueTask CloseAsync(string portalId, long? generation = null)
        {
            CloseCalls.Add((portalId, generation));
            _closeSignal.Release();
            if (HoldClose)
            {
                await _closeGate.Task;
            }
        }

        public void WaitForOpen(TimeSpan timeout)
        {
            Assert.True(_openSignal.Wait(timeout), "FloatingService.OpenAsync was not called");
        }

        public void WaitForClose(TimeSpan timeout)
        {
            Assert.True(_closeSignal.Wait(timeout), "FloatingService.CloseAsync was not called");
        }
    }

    private sealed class PortalTestHost : ComponentBase
    {
        [Parameter]
        public bool IsOpen { get; set; }

        [Parameter]
        public string PortalId { get; set; } = "test-portal";

        [Parameter]
        public bool ForceMount { get; set; } = true;

        [Parameter]
        public bool MatchAnchorWidth { get; set; }

        [Parameter]
        public string? ContentId { get; set; }

        [Parameter]
        public Func<FloatingBehaviors?>? BehaviorsProvider { get; set; }

        [Parameter]
        public EventCallback<string> OnPlacementChanged { get; set; }

        [Parameter]
        public EventCallback OnReady { get; set; }

        /// <summary>Rendered as a splatted `id` attribute to test explicit-id precedence.</summary>
        [Parameter]
        public string? SplattedId { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbFloatingPortal>(1);
            builder.AddComponentParameter(2, "PortalId", PortalId);
            builder.AddComponentParameter(3, "IsOpen", IsOpen);
            builder.AddComponentParameter(11, "ForceMount", ForceMount);
            builder.AddComponentParameter(12, "MatchAnchorWidth", MatchAnchorWidth);
            builder.AddComponentParameter(4, "AnchorElement", (ElementReference?)new ElementReference($"anchor-{PortalId}"));
            builder.AddComponentParameter(5, "ContentId", ContentId);
            builder.AddComponentParameter(6, "BehaviorsProvider", BehaviorsProvider);
            builder.AddComponentParameter(7, "OnPlacementChanged", OnPlacementChanged);
            builder.AddComponentParameter(8, "OnReady", OnReady);
            if (SplattedId != null)
            {
                builder.AddAttribute(9, "id", SplattedId);
            }
            builder.AddComponentParameter(10, "ChildContent", (RenderFragment)(b => b.AddContent(0, "portal content")));
            builder.CloseComponent();
        }
    }
}
