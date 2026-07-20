using BlazorBlueprint.Primitives.Select;
using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

public class BbSelectContentTests : TestContext
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(3);

    private readonly FakeFloatingService _floatingService = new();
    private readonly FakeFocusManager _focusManager = new();

    public BbSelectContentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();
        Services.AddScoped<DropdownManagerService>();
        Services.AddSingleton<IFloatingService>(_floatingService);
        Services.AddSingleton<IFocusManager>(_focusManager);
        Services.AddLogging();
    }

    private (IRenderedComponent<SelectTestHost> Cut, SelectContext<string> Context) RenderSelect(string? defaultValue = null)
    {
        SelectContext<string>? context = null;
        var cut = RenderComponent<SelectTestHost>(parameters => parameters
            .Add(p => p.DefaultValue, defaultValue)
            .Add(p => p.OnContext, ctx => context = ctx));

        Assert.NotNull(context);
        return (cut, context);
    }

    private void Open(IRenderedComponent<SelectTestHost> cut, SelectContext<string> context, int expectedOpens)
    {
        cut.InvokeAsync(() => context.Open(new ElementReference("trigger-el")));
        cut.WaitForAssertion(
            () => Assert.Equal(expectedOpens, _floatingService.OpenRequests.Count),
            WaitTimeout);
    }

    [Fact]
    public void OpenDeclaresSelectBehaviorsInSingleFloatingRequest()
    {
        var (cut, context) = RenderSelect(defaultValue: "banana");

        Open(cut, context, expectedOpens: 1);

        var request = Assert.Single(_floatingService.OpenRequests);
        Assert.Equal($"select-portal-{context.ContentId}", request.PortalId);
        Assert.Equal(context.ContentId, request.ContentId);

        Assert.NotNull(request.Behaviors);
        var clickOutside = request.Behaviors!.ClickOutside;
        Assert.NotNull(clickOutside);
        Assert.Equal("JsOnClickOutside", clickOutside!.MethodName);
        Assert.Equal(context.TriggerId, clickOutside.ExcludeElementId);
        Assert.IsType<DotNetObjectReference<BbSelectContent<string>>>(clickOutside.DotNetRef);

        var selectKeyboard = request.Behaviors.SelectKeyboard;
        Assert.NotNull(selectKeyboard);
        Assert.Equal("banana", selectKeyboard!.SelectedValue);
        Assert.Same(clickOutside.DotNetRef, selectKeyboard.DotNetRef);

        Assert.Null(request.Behaviors.MenuKeyboard);
        Assert.Null(request.Behaviors.FocusSelector);
    }

    [Fact]
    public void OpenMakesNoComponentInitiatedJsInteropBesidesTheBatchedCall()
    {
        var (cut, context) = RenderSelect();

        Open(cut, context, expectedOpens: 1);

        // The whole open must be the single FloatingService call — the component must no
        // longer import select.js / click-outside.js or invoke their functions per open
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "select.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => InvokesModule(i, "click-outside.js"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "focusInitialOption");
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "setupKeyboardNavigation");
    }

    [Fact]
    public void ReopenSuppliesSameLiveDotNetRefEachTime()
    {
        var (cut, context) = RenderSelect();

        for (var openCount = 1; openCount <= 3; openCount++)
        {
            Open(cut, context, expectedOpens: openCount);
            cut.InvokeAsync(() => context.Close());
            cut.WaitForAssertion(
                () => Assert.Equal(openCount, _floatingService.CloseCalls.Count(c => c.Generation == null)),
                WaitTimeout);
        }

        Assert.Equal(3, _floatingService.OpenRequests.Count);
        var refs = _floatingService.OpenRequests
            .Select(r => Assert.IsType<DotNetObjectReference<BbSelectContent<string>>>(r.Behaviors!.ClickOutside!.DotNetRef))
            .ToList();

        // Component-scoped lifetime: same instance every open, still usable after closes
        Assert.Same(refs[0], refs[1]);
        Assert.Same(refs[1], refs[2]);
        _ = refs[2].Value; // throws ObjectDisposedException if a close path disposed it
    }

    [Fact]
    public void IntentionalCloseRestoresFocusToTrigger()
    {
        var (cut, context) = RenderSelect();

        Open(cut, context, expectedOpens: 1);
        cut.InvokeAsync(() => context.Close(restoreFocus: true));

        cut.WaitForAssertion(
            () => Assert.Contains(_focusManager.RestoredElements, e => e?.Id == "trigger-el"),
            WaitTimeout);
    }

    [Fact]
    public void CloseWithoutRestoreFlagLeavesFocusAlone()
    {
        var (cut, context) = RenderSelect();

        Open(cut, context, expectedOpens: 1);
        cut.InvokeAsync(() => context.Close());

        cut.WaitForAssertion(
            () => Assert.Contains(_floatingService.CloseCalls, c => c.Generation == null),
            WaitTimeout);
        Assert.Empty(_focusManager.RestoredElements);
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
                Placement = "bottom-start"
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
        public List<ElementReference?> RestoredElements { get; } = new();

        public Task<IAsyncDisposable> TrapFocus(ElementReference container)
            => Task.FromResult<IAsyncDisposable>(new NoopAsyncDisposable());

        public Task RestoreFocus(ElementReference? previousElement)
        {
            RestoredElements.Add(previousElement);
            return Task.CompletedTask;
        }

        public Task FocusFirst(ElementReference container) => Task.CompletedTask;

        public Task FocusLast(ElementReference container) => Task.CompletedTask;

        private sealed class NoopAsyncDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>Captures the cascading SelectContext so tests can drive open/close directly.</summary>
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

    private sealed class SelectTestHost : ComponentBase
    {
        [Parameter]
        public string? DefaultValue { get; set; }

        [Parameter]
        public Action<SelectContext<string>>? OnContext { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<BbOverlayPortalHost>(0);
            builder.CloseComponent();

            builder.OpenComponent<BbSelect<string>>(1);
            builder.AddComponentParameter(2, "DefaultValue", DefaultValue);
            builder.AddComponentParameter(3, "ChildContent", (RenderFragment)(selectBuilder =>
            {
                selectBuilder.OpenComponent<ContextProbe>(0);
                selectBuilder.AddComponentParameter(1, "OnContext", OnContext);
                selectBuilder.CloseComponent();

                selectBuilder.OpenComponent<BbSelectContent<string>>(2);
                selectBuilder.AddComponentParameter(3, "ChildContent",
                    (RenderFragment)(b => b.AddContent(0, "select content")));
                selectBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
