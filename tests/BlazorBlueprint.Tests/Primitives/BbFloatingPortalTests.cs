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
    public void CloseInvokesCloseAsyncOnFloatingService()
    {
        var cut = RenderComponent<PortalTestHost>(parameters => parameters
            .Add(p => p.PortalId, "portal-close")
            .Add(p => p.IsOpen, true));

        _floatingService.WaitForOpen(WaitTimeout);

        cut.SetParametersAndRender(parameters => parameters.Add(p => p.IsOpen, false));

        cut.WaitForAssertion(
            () => Assert.Contains("portal-close", _floatingService.CloseCalls),
            WaitTimeout);
    }

    private sealed class FakeFloatingService : IFloatingService, IDisposable
    {
        private readonly SemaphoreSlim _openSignal = new(0);

        public void Dispose() => _openSignal.Dispose();

        public List<FloatingOpenRequest> OpenRequests { get; } = new();

        public List<string> CloseCalls { get; } = new();

        public FloatingOpenResult NextResult { get; set; } = new()
        {
            Succeeded = true,
            Placement = "bottom"
        };

        public Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
        {
            OpenRequests.Add(request);
            _openSignal.Release();
            return Task.FromResult(NextResult);
        }

        public ValueTask CloseAsync(string portalId)
        {
            CloseCalls.Add(portalId);
            return ValueTask.CompletedTask;
        }

        public void WaitForOpen(TimeSpan timeout)
        {
            Assert.True(_openSignal.Wait(timeout), "FloatingService.OpenAsync was not called");
        }
    }

    private sealed class PortalTestHost : ComponentBase
    {
        [Parameter]
        public bool IsOpen { get; set; }

        [Parameter]
        public string PortalId { get; set; } = "test-portal";

        [Parameter]
        public string? ContentId { get; set; }

        [Parameter]
        public Func<FloatingBehaviors?>? BehaviorsProvider { get; set; }

        [Parameter]
        public EventCallback<string> OnPlacementChanged { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbFloatingPortal>(1);
            builder.AddComponentParameter(2, "PortalId", PortalId);
            builder.AddComponentParameter(3, "IsOpen", IsOpen);
            builder.AddComponentParameter(4, "AnchorElement", (ElementReference?)new ElementReference($"anchor-{PortalId}"));
            builder.AddComponentParameter(5, "ContentId", ContentId);
            builder.AddComponentParameter(6, "BehaviorsProvider", BehaviorsProvider);
            builder.AddComponentParameter(7, "OnPlacementChanged", OnPlacementChanged);
            builder.AddComponentParameter(8, "ChildContent", (RenderFragment)(b => b.AddContent(0, "portal content")));
            builder.CloseComponent();
        }
    }
}
