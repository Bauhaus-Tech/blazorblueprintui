using BlazorBlueprint.Primitives.DropdownMenu;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

public class BbDropdownMenuContentTests : TestContext
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly FakeFloatingService _floatingService = new();
    private readonly FakeFocusManager _focusManager = new();

    public BbDropdownMenuContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();
        Services.AddSingleton<IFloatingService>(_floatingService);
        Services.AddSingleton<IFocusManager>(_focusManager);
        Services.AddLogging();
    }

    private (IRenderedComponent<DropdownTestHost> Cut, DropdownMenuContext Context) RenderDropdown(
        bool closeOnClickOutside = true, bool loop = true, bool matchTriggerWidth = false)
    {
        DropdownMenuContext? context = null;
        var cut = RenderComponent<DropdownTestHost>(parameters => parameters
            .Add(p => p.CloseOnClickOutside, closeOnClickOutside)
            .Add(p => p.Loop, loop)
            .Add(p => p.MatchTriggerWidth, matchTriggerWidth)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private void Open(IRenderedComponent<DropdownTestHost> cut, DropdownMenuContext context, int expectedOpens)
    {
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(
            () => Assert.Equal(expectedOpens, _floatingService.OpenRequests.Count),
            WaitTimeout);
    }

    [Fact]
    public void OpenDeclaresClickOutsideAndMenuKeyboardBehaviors()
    {
        var (cut, context) = RenderDropdown();

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.Equal(context.ContentId, request.ContentId);
        Assert.NotNull(request.Behaviors);

        var clickOutside = request.Behaviors!.ClickOutside;
        Assert.NotNull(clickOutside);
        Assert.Equal("JsOnClickOutside", clickOutside!.MethodName);
        Assert.Equal(context.TriggerId, clickOutside.ExcludeElementId);
        Assert.IsType<DotNetObjectReference<BbDropdownMenuContent>>(clickOutside.DotNetRef);

        var menuKeyboard = request.Behaviors.MenuKeyboard;
        Assert.NotNull(menuKeyboard);
        Assert.Equal("vertical", menuKeyboard!.Mode);
        Assert.True(menuKeyboard.Loop);
        Assert.IsType<DotNetObjectReference<BbDropdownMenuContent>>(menuKeyboard.DotNetRef);

        // DropdownMenu uses menu-style navigation, not the Select options list
        Assert.Null(request.Behaviors.SelectKeyboard);
    }

    [Fact]
    public void OpenWithoutCloseOnClickOutsideStillDeclaresMenuKeyboard()
    {
        var (cut, context) = RenderDropdown(closeOnClickOutside: false);

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.NotNull(request.Behaviors);
        // No click-outside wanted, but keyboard navigation is always wired
        Assert.Null(request.Behaviors!.ClickOutside);
        Assert.NotNull(request.Behaviors.MenuKeyboard);
    }

    [Fact]
    public void LoopFalsePropagatesToMenuKeyboard()
    {
        var (cut, context) = RenderDropdown(loop: false);

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.False(request.Behaviors!.MenuKeyboard!.Loop);
    }

    [Fact]
    public void MatchTriggerWidthRequestsMatchReferenceWidth()
    {
        var (cut, context) = RenderDropdown(matchTriggerWidth: true);

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.True(request.Positioning.MatchReferenceWidth);
    }

    [Fact]
    public void OpenMakesNoComponentInitiatedImports()
    {
        var (cut, context) = RenderDropdown();

        Open(cut, context, expectedOpens: 1);

        // All behavior wiring moved into the single batched open — no per-open module imports
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "menu-keyboard.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "match-trigger-width.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "onClickOutside");
    }

    [Fact]
    public void ReopenSuppliesSameLiveDotNetRefEachTime()
    {
        var (cut, context) = RenderDropdown();

        for (var openCount = 1; openCount <= 3; openCount++)
        {
            Open(cut, context, expectedOpens: openCount);
            cut.InvokeAsync(() => context.Close());
            cut.WaitForAssertion(
                () => Assert.Equal(openCount, _floatingService.CloseCalls.Count(c => c.Generation == null)),
                WaitTimeout);
        }

        var refs = _floatingService.OpenRequests
            .Select(r => Assert.IsType<DotNetObjectReference<BbDropdownMenuContent>>(r.Behaviors!.ClickOutside!.DotNetRef))
            .ToList();

        Assert.Same(refs[0], refs[1]);
        Assert.Same(refs[1], refs[2]);
        _ = refs[2].Value; // throws ObjectDisposedException if a close path disposed it
    }

    [Fact]
    public void OpenRendersExactlyOneDataAutofocusTarget()
    {
        var (cut, context) = RenderDropdown();

        Open(cut, context, expectedOpens: 1);

        // The portal.js observer focuses the single [data-autofocus] on reveal — a second
        // target would make first-item focus ambiguous (§7 invariant). It must be the menu.
        var autofocus = cut.FindAll("[data-autofocus]");
        Assert.Single(autofocus);
        Assert.Equal("menu", autofocus[0].GetAttribute("role"));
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
        public DropdownMenuContext? Context { get; set; }

        [Parameter]
        public Action<DropdownMenuContext>? OnContext { get; set; }

        protected override void OnInitialized()
        {
            if (Context != null)
            {
                OnContext?.Invoke(Context);
            }
        }
    }

    private sealed class DropdownTestHost : ComponentBase
    {
        [Parameter]
        public bool CloseOnClickOutside { get; set; } = true;

        [Parameter]
        public bool Loop { get; set; } = true;

        [Parameter]
        public bool MatchTriggerWidth { get; set; }

        [Parameter]
        public Action<DropdownMenuContext>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbDropdownMenu>(1);
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(menuBuilder =>
            {
                menuBuilder.OpenComponent<ContextProbe>(0);
                menuBuilder.AddComponentParameter(1, "OnContext", OnContext);
                menuBuilder.CloseComponent();

                menuBuilder.OpenComponent<BbDropdownMenuContent>(2);
                menuBuilder.AddComponentParameter(3, "CloseOnClickOutside", CloseOnClickOutside);
                menuBuilder.AddComponentParameter(4, "Loop", Loop);
                menuBuilder.AddComponentParameter(5, "MatchTriggerWidth", MatchTriggerWidth);
                menuBuilder.AddComponentParameter(6, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "menu item")));
                menuBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
