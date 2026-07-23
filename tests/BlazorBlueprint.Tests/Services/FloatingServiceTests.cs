using BlazorBlueprint.Primitives;
using BlazorBlueprint.Primitives.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Services;

public class FloatingServiceTests
{
    private const string ModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-open.js";

    private static FloatingOpenRequest CreateRequest(FloatingBehaviors? behaviors = null, string? contentId = null)
    {
        return new FloatingOpenRequest
        {
            PortalId = "portal-1",
            Anchor = new ElementReference("anchor-1"),
            Floating = new ElementReference("floating-1"),
            ContentId = contentId,
            Positioning = new PositioningOptions
            {
                Placement = "bottom-start",
                Offset = 4,
                Flip = true,
                Shift = true,
                Padding = 8,
                Strategy = PositioningStrategy.Fixed,
                MatchReferenceWidth = true
            },
            Behaviors = behaviors
        };
    }

    [Fact]
    public async Task OpenAsyncImportsModuleOnceAndInvokesOpenFloatingOncePerCall()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);

        await service.OpenAsync(CreateRequest());
        await service.OpenAsync(CreateRequest());

        var imports = jsRuntime.Invocations.Where(i => i.Identifier == "import").ToList();
        Assert.Single(imports);
        Assert.Equal(ModulePath, imports[0].Args[0]);

        var opens = jsRuntime.Module.Invocations.Where(i => i.Identifier == "openFloating").ToList();
        Assert.Equal(2, opens.Count);
    }

    [Fact]
    public async Task OpenAsyncSendsSingleOptionsPayloadWithExpectedShape()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);

        await service.OpenAsync(CreateRequest(contentId: "content-1"));

        var open = Assert.Single(jsRuntime.Module.Invocations, i => i.Identifier == "openFloating");
        var payload = Assert.IsType<Dictionary<string, object?>>(Assert.Single(open.Args));

        Assert.Equal("portal-1", payload["portalId"]);
        Assert.Equal(new ElementReference("anchor-1").Id, Assert.IsType<ElementReference>(payload["anchor"]).Id);
        Assert.Equal(new ElementReference("floating-1").Id, Assert.IsType<ElementReference>(payload["floating"]).Id);
        Assert.Equal("content-1", payload["contentId"]);
        Assert.Null(payload["behaviors"]);

        var positioning = Assert.IsType<Dictionary<string, object?>>(payload["positioning"]);
        Assert.Equal("bottom-start", positioning["placement"]);
        Assert.Equal(4, positioning["offset"]);
        Assert.Equal(true, positioning["flip"]);
        Assert.Equal(true, positioning["shift"]);
        Assert.Equal(8, positioning["padding"]);
        Assert.Equal("fixed", positioning["strategy"]);
        Assert.Equal(true, positioning["matchReferenceWidth"]);
    }

    [Fact]
    public async Task OpenAsyncSerializesBehaviorsAsNestedPayload()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        var clickOutsideRef = new object();
        var keyboardRef = new object();
        var menuRef = new object();

        var behaviors = new FloatingBehaviors
        {
            ClickOutside = new FloatingClickOutsideBehavior
            {
                DotNetRef = clickOutsideRef,
                MethodName = "JsOnClickOutside",
                ExcludeElementId = "trigger-1"
            },
            SelectKeyboard = new FloatingSelectKeyboardBehavior
            {
                DotNetRef = keyboardRef,
                SelectedValue = "value-2"
            },
            MenuKeyboard = new FloatingMenuKeyboardBehavior
            {
                DotNetRef = menuRef,
                Mode = "vertical",
                Loop = false
            },
            FocusSelector = ".search-input"
        };

        await service.OpenAsync(CreateRequest(behaviors, contentId: "content-1"));

        var open = Assert.Single(jsRuntime.Module.Invocations, i => i.Identifier == "openFloating");
        var payload = Assert.IsType<Dictionary<string, object?>>(Assert.Single(open.Args));
        var sent = Assert.IsType<Dictionary<string, object?>>(payload["behaviors"]);

        var clickOutside = Assert.IsType<Dictionary<string, object?>>(sent["clickOutside"]);
        Assert.Same(clickOutsideRef, clickOutside["dotNetRef"]);
        Assert.Equal("JsOnClickOutside", clickOutside["methodName"]);
        Assert.Equal("trigger-1", clickOutside["excludeElementId"]);

        var selectKeyboard = Assert.IsType<Dictionary<string, object?>>(sent["selectKeyboard"]);
        Assert.Same(keyboardRef, selectKeyboard["dotNetRef"]);
        Assert.Equal("value-2", selectKeyboard["selectedValue"]);

        var menuKeyboard = Assert.IsType<Dictionary<string, object?>>(sent["menuKeyboard"]);
        Assert.Same(menuRef, menuKeyboard["dotNetRef"]);
        Assert.Equal("vertical", menuKeyboard["mode"]);
        Assert.Equal(false, menuKeyboard["loop"]);

        Assert.Equal(".search-input", sent["focusSelector"]);
    }

    [Fact]
    public async Task OpenAsyncOmitsUnusedBehaviorEntries()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        var behaviors = new FloatingBehaviors
        {
            ClickOutside = new FloatingClickOutsideBehavior { DotNetRef = new object() }
        };

        await service.OpenAsync(CreateRequest(behaviors, contentId: "content-1"));

        var open = Assert.Single(jsRuntime.Module.Invocations, i => i.Identifier == "openFloating");
        var payload = Assert.IsType<Dictionary<string, object?>>(Assert.Single(open.Args));
        var sent = Assert.IsType<Dictionary<string, object?>>(payload["behaviors"]);

        Assert.NotNull(sent["clickOutside"]);
        Assert.Null(sent["selectKeyboard"]);
        Assert.Null(sent["menuKeyboard"]);
        Assert.Null(sent["focusSelector"]);
    }

    [Fact]
    public async Task OpenAsyncReturnsResultFromJs()
    {
        var jsRuntime = new FakeJSRuntime();
        jsRuntime.Module.NextResult = new FloatingOpenResult
        {
            Succeeded = true,
            Cancelled = false,
            Generation = 3,
            Placement = "top-start",
            X = 12.5,
            Y = 34,
            Strategy = "fixed",
            Width = 240
        };
        var service = new FloatingService(jsRuntime);

        var result = await service.OpenAsync(CreateRequest());

        Assert.True(result.Succeeded);
        Assert.False(result.Cancelled);
        Assert.Equal(3, result.Generation);
        Assert.Equal("top-start", result.Placement);
        Assert.Equal(12.5, result.X);
        Assert.Equal(34, result.Y);
        Assert.Equal("fixed", result.Strategy);
        Assert.Equal(240, result.Width);
    }

    [Fact]
    public async Task CloseAsyncInvokesCloseFloatingWithPortalId()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        await service.OpenAsync(CreateRequest());

        await service.CloseAsync("portal-9");

        var close = Assert.Single(jsRuntime.Module.Invocations, i => i.Identifier == "closeFloating");
        Assert.Equal("portal-9", Assert.Single(close.Args));
    }

    [Fact]
    public async Task CloseAsyncWithGenerationPassesItToCloseFloating()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        await service.OpenAsync(CreateRequest());

        await service.CloseAsync("portal-9", 5);

        var close = Assert.Single(jsRuntime.Module.Invocations, i => i.Identifier == "closeFloating");
        Assert.Equal(2, close.Args.Length);
        Assert.Equal("portal-9", close.Args[0]);
        Assert.Equal(5L, close.Args[1]);
    }

    [Fact]
    public async Task CloseAsyncWithoutPriorOpenDoesNoInterop()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);

        await service.CloseAsync("portal-9");

        Assert.Empty(jsRuntime.Invocations);
        Assert.Empty(jsRuntime.Module.Invocations);
    }

    public static TheoryData<Exception> SwallowedExceptions() => new()
    {
        new JSDisconnectedException("circuit gone"),
        new JSException("js failure"),
        new TaskCanceledException(),
        new ObjectDisposedException("module"),
        new InvalidOperationException("interop unavailable during prerendering")
    };

    [Theory]
    [MemberData(nameof(SwallowedExceptions))]
    public async Task CloseAsyncSwallowsExpectedExceptions(Exception exception)
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        await service.OpenAsync(CreateRequest());
        jsRuntime.Module.ThrowOnInvoke = exception;

        await service.CloseAsync("portal-9");
    }

    [Fact]
    public async Task OpenAsyncAfterDisposeThrows()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        await service.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.OpenAsync(CreateRequest()));
    }

    [Fact]
    public async Task DisposeAsyncDisposesCachedModule()
    {
        var jsRuntime = new FakeJSRuntime();
        var service = new FloatingService(jsRuntime);
        await service.OpenAsync(CreateRequest());

        await service.DisposeAsync();

        Assert.True(jsRuntime.Module.Disposed);
    }

    private sealed class FakeJSRuntime : IJSRuntime
    {
        public List<(string Identifier, object?[] Args)> Invocations { get; } = new();

        public FakeJSObjectReference Module { get; } = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Invocations.Add((identifier, args ?? Array.Empty<object?>()));
            return new ValueTask<TValue>((TValue)(object)Module);
        }
    }

    private sealed class FakeJSObjectReference : IJSObjectReference
    {
        public List<(string Identifier, object?[] Args)> Invocations { get; } = new();

        public object? NextResult { get; set; }

        public Exception? ThrowOnInvoke { get; set; }

        public bool Disposed { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (ThrowOnInvoke != null)
            {
                throw ThrowOnInvoke;
            }

            Invocations.Add((identifier, args ?? Array.Empty<object?>()));

            if (NextResult is TValue value)
            {
                return new ValueTask<TValue>(value);
            }

            return new ValueTask<TValue>(default(TValue)!);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
