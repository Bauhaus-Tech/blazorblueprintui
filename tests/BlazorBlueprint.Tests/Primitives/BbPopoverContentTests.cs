using BlazorBlueprint.Primitives.Popover;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

public class BbPopoverContentTests : TestContext
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly FakeFloatingService _floatingService = new();
    private readonly FakeFocusManager _focusManager = new();

    public BbPopoverContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();
        Services.AddSingleton<IFloatingService>(_floatingService);
        Services.AddSingleton<IFocusManager>(_focusManager);
        Services.AddLogging();
    }

    private (IRenderedComponent<PopoverTestHost> Cut, PopoverContext Context) RenderPopover(
        bool closeOnClickOutside = true, Action? onContentReady = null)
    {
        PopoverContext? context = null;
        var cut = RenderComponent<PopoverTestHost>(parameters => parameters
            .Add(p => p.CloseOnClickOutside, closeOnClickOutside)
            .Add(p => p.OnContentReady, onContentReady is null ? default : EventCallback.Factory.Create(this, onContentReady))
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private void Open(IRenderedComponent<PopoverTestHost> cut, PopoverContext context, int expectedOpens)
    {
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(
            () => Assert.Equal(expectedOpens, _floatingService.OpenRequests.Count),
            WaitTimeout);
    }

    [Fact]
    public void OpenDeclaresClickOutsideBehaviorExcludingTrigger()
    {
        var (cut, context) = RenderPopover();

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.Equal(context.ContentId, request.ContentId);
        Assert.NotNull(request.Behaviors);

        var clickOutside = request.Behaviors!.ClickOutside;
        Assert.NotNull(clickOutside);
        Assert.Equal("JsOnClickOutside", clickOutside!.MethodName);
        Assert.Equal(context.TriggerId, clickOutside.ExcludeElementId);
        Assert.IsType<DotNetObjectReference<BbPopoverContent>>(clickOutside.DotNetRef);

        // Popover has no keyboard behaviors — Escape stays a Blazor @onkeydown on the content
        Assert.Null(request.Behaviors.SelectKeyboard);
        Assert.Null(request.Behaviors.MenuKeyboard);
    }

    [Fact]
    public void OpenWithoutCloseOnClickOutsideDeclaresNoBehaviors()
    {
        var (cut, context) = RenderPopover(closeOnClickOutside: false);

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        // No click-outside wanted → nothing to wire JS-side
        Assert.True(request.Behaviors is null || request.Behaviors.ClickOutside is null);
    }

    [Fact]
    public void OpenMakesNoComponentInitiatedClickOutsideImport()
    {
        var (cut, context) = RenderPopover();

        Open(cut, context, expectedOpens: 1);

        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "onClickOutsideByIds");
    }

    [Fact]
    public void ReopenSuppliesSameLiveDotNetRefEachTime()
    {
        var (cut, context) = RenderPopover();

        for (var openCount = 1; openCount <= 3; openCount++)
        {
            Open(cut, context, expectedOpens: openCount);
            cut.InvokeAsync(() => context.Close());
            cut.WaitForAssertion(
                () => Assert.Equal(openCount, _floatingService.CloseCalls.Count(c => c.Generation == null)),
                WaitTimeout);
        }

        var refs = _floatingService.OpenRequests
            .Select(r => Assert.IsType<DotNetObjectReference<BbPopoverContent>>(r.Behaviors!.ClickOutside!.DotNetRef))
            .ToList();

        Assert.Same(refs[0], refs[1]);
        Assert.Same(refs[1], refs[2]);
        _ = refs[2].Value; // throws ObjectDisposedException if a close path disposed it
    }

    [Fact]
    public void ContentReadyFiresOnContentReadyCallback()
    {
        var ready = 0;
        var (cut, context) = RenderPopover(onContentReady: () => ready++);

        Open(cut, context, expectedOpens: 1);

        cut.WaitForAssertion(() => Assert.Equal(1, ready), WaitTimeout);
    }

    private static bool InvokesModule(JSRuntimeInvocation invocation, string moduleFileName)
        => invocation.Identifier == "import"
            && invocation.Arguments.Count > 0
            && (invocation.Arguments[0] as string ?? string.Empty).Contains(moduleFileName, StringComparison.Ordinal);

    private sealed class FakeFloatingService : IFloatingService
    {
        public List<FloatingOpenRequest> OpenRequests { get; } = new();

        public List<(string PortalId, long? Generation)> CloseCalls { get; } = new();

        public Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
        {
            OpenRequests.Add(request);
            return Task.FromResult(new FloatingOpenResult
            {
                Succeeded = true,
                Generation = OpenRequests.Count,
                Placement = "bottom"
            });
        }

        public ValueTask CloseAsync(string portalId, long? generation = null)
        {
            CloseCalls.Add((portalId, generation));
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeFocusManager : IFocusManager
    {
        public Task<IAsyncDisposable> TrapFocus(ElementReference container)
            => Task.FromResult<IAsyncDisposable>(new NoopAsyncDisposable());

        public Task RestoreFocus(ElementReference? previousElement) => Task.CompletedTask;

        public Task FocusFirst(ElementReference container) => Task.CompletedTask;

        public Task FocusLast(ElementReference container) => Task.CompletedTask;

        private sealed class NoopAsyncDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class ContextProbe : ComponentBase
    {
        [CascadingParameter]
        public PopoverContext? Context { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class PopoverTestHost : ComponentBase
    {
        [Parameter]
        public bool CloseOnClickOutside { get; set; } = true;

        [Parameter]
        public EventCallback OnContentReady { get; set; }

        [Parameter]
        public Action<PopoverContext>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbPopover>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(popoverBuilder =>
            {
                popoverBuilder.OpenComponent<ContextProbe>(0);
                popoverBuilder.AddComponentParameter(1, "OnContext", OnContext);
                popoverBuilder.CloseComponent();

                popoverBuilder.OpenComponent<BbPopoverContent>(2);
                popoverBuilder.AddComponentParameter(3, "CloseOnClickOutside", CloseOnClickOutside);
                popoverBuilder.AddComponentParameter(4, "OnContentReady", OnContentReady);
                popoverBuilder.AddComponentParameter(5, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "popover content")));
                popoverBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
