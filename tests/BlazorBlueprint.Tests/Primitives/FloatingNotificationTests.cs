using BlazorBlueprint.Primitives.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace BlazorBlueprint.Tests.Primitives;

public class FloatingNotificationTests : TestContext
{
    private const string ModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";

    // --- FloatingNotificationDispatcher: registration / dispatch fan-out (§2.7) ---

    [Fact]
    public void NotifyFansOutToTheRegisteredHandler()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        (string Kind, string? Payload)? received = null;
        dispatcher.Register("portal-a", (kind, payload) => received = (kind, payload));

        dispatcher.Notify("portal-a", "openChanged", "true");

        Assert.Equal(("openChanged", (string?)"true"), received);
    }

    [Fact]
    public void NotifyForAnUnregisteredPortalIsANoOp()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        var ex = Record.Exception(() => dispatcher.Notify("nobody", "openChanged", "false"));
        Assert.Null(ex);
    }

    [Fact]
    public void NotifyRoutesEachPortalToItsOwnHandler()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        string? a = null;
        string? b = null;
        dispatcher.Register("a", (_, payload) => a = payload);
        dispatcher.Register("b", (_, payload) => b = payload);

        dispatcher.Notify("b", "valueChanged", "x");

        Assert.Null(a);
        Assert.Equal("x", b);
    }

    [Fact]
    public void UnregisterStopsDelivery()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        var calls = 0;
        dispatcher.Register("a", (_, _) => calls++);
        dispatcher.Unregister("a");

        dispatcher.Notify("a", "openChanged", "true");

        Assert.Equal(0, calls);
    }

    [Fact]
    public void RegisterReplacesAPriorHandlerForTheSamePortal()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        var firstCalls = 0;
        var secondCalls = 0;
        dispatcher.Register("a", (_, _) => firstCalls++);
        dispatcher.Register("a", (_, _) => secondCalls++);

        dispatcher.Notify("a", "openChanged", "true");

        Assert.Equal(0, firstCalls);
        Assert.Equal(1, secondCalls);
    }

    [Fact]
    public void NotifyIsolatesAThrowingHandlerAndKeepsLaterDispatchWorking()
    {
        var dispatcher = new FloatingNotificationDispatcher();
        string? good = null;
        dispatcher.Register("bad", (_, _) => throw new InvalidOperationException("handler bug"));
        dispatcher.Register("good", (_, payload) => good = payload);

        // A throwing handler must not cross the [JSInvokable] boundary: a rejected Notify would be
        // re-enqueued by the JS dispatcher as a failed send and retried forever (§2.7).
        var ex = Record.Exception(() => dispatcher.Notify("bad", "valueChanged", "x"));
        Assert.Null(ex);

        // A prior handler throw leaves the dispatcher able to route subsequent notifies.
        dispatcher.Notify("good", "valueChanged", "y");
        Assert.Equal("y", good);
    }

    // --- FloatingNotificationService: init interop (§2.7) ---

    [Fact]
    public async Task InitializeImportsTheEngineAndWiresTheDispatcherOnce()
    {
        var module = JSInterop.SetupModule(ModulePath);
        module.Mode = JSRuntimeMode.Loose;

        var service = new FloatingNotificationService(JSInterop.JSRuntime);
        await service.InitializeAsync();

        var invocation = module.VerifyInvoke("initDispatcher");
        Assert.Single(invocation.Arguments);
        Assert.IsType<DotNetObjectReference<FloatingNotificationDispatcher>>(invocation.Arguments[0]);
    }

    [Fact]
    public async Task InitializeIsIdempotent()
    {
        var module = JSInterop.SetupModule(ModulePath);
        module.Mode = JSRuntimeMode.Loose;

        var service = new FloatingNotificationService(JSInterop.JSRuntime);
        await service.InitializeAsync();
        await service.InitializeAsync();
        await service.InitializeAsync();

        module.VerifyInvoke("initDispatcher", calledTimes: 1);
    }

    // --- Host wiring: the portal host initializes the dispatcher once per circuit ---

    [Fact]
    public void CategoryPortalHostInitializesTheNotificationServiceOnFirstRender()
    {
        JSInterop.Mode = JSRuntimeMode.Loose; // the host imports portal.js on first render
        var spy = new SpyNotificationService();
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<BlazorBlueprint.Primitives.Utilities.ComponentIdProvider>();
        Services.AddScoped<IFloatingNotificationService>(_ => spy);

        RenderComponent<BbOverlayPortalHost>();

        Assert.Equal(1, spy.InitializeCalls);
    }

    [Fact]
    public void BothPortalHostsShareOneCircuitInitAndOnlyTheFirstDoesInterop()
    {
        var module = JSInterop.SetupModule(ModulePath);
        module.Mode = JSRuntimeMode.Loose;
        JSInterop.Mode = JSRuntimeMode.Loose; // the hosts import portal.js on first render
        Services.AddScoped<IPortalService, PortalService>();
        Services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();

        // Both hosts resolve the same scoped service from the one test scope, so the second
        // host's first-render init is the idempotent no-op the §2.7 wiring relies on.
        RenderComponent<BbOverlayPortalHost>();
        RenderComponent<BbContainerPortalHost>();

        module.VerifyInvoke("initDispatcher", calledTimes: 1);
    }

    private sealed class SpyNotificationService : IFloatingNotificationService
    {
        public int InitializeCalls { get; private set; }

        public void Register(string portalId, Action<string, string?> handler)
        {
        }

        public void Unregister(string portalId)
        {
        }

        public Task InitializeAsync()
        {
            InitializeCalls++;
            return Task.CompletedTask;
        }
    }
}
