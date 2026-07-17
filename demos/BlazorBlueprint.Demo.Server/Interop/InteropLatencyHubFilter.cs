using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace BlazorBlueprint.Demo.Server.Interop;

/// <summary>
/// Delays and counts every JS interop round trip completed on the Blazor Server circuit hub, to
/// reproduce and measure the network round trip Interactive Server pays on each awaited interop
/// call (see PLAN.md P0). Decorating the circuit's <see cref="Microsoft.JSInterop.IJSRuntime"/>
/// directly is not viable: Blazor Server hard-casts the resolved <c>IJSRuntime</c> to the internal
/// concrete <c>RemoteJSRuntime</c> type while creating the circuit, so any wrapper implementing
/// only the interface breaks circuit initialization. <c>EndInvokeJSFromDotNet</c> is the hub
/// method the browser calls to report that a server-initiated JS call finished — the return leg
/// of every such round trip — so delaying it here reproduces the same total elapsed time an
/// awaiting caller would see under real network latency, without touching the JS runtime.
///
/// <c>EndInvokeJSFromDotNet</c> is an internal implementation detail of <c>ComponentHub</c>, not a
/// contracted public API — if a future .NET version renames it, this filter degrades silently
/// (it simply stops matching, so calls pass through with no delay or count, with nothing logged).
/// If baseline counts on a phase gate come back suspiciously low or unchanged, check this name
/// still matches before trusting the number.
/// </summary>
public sealed class InteropLatencyHubFilter : IHubFilter
{
    private const string EndInvokeJSFromDotNetMethodName = "EndInvokeJSFromDotNet";

    private readonly int latencyMs;
    private readonly ILogger<InteropLatencyHubFilter> logger;
    private readonly ConcurrentDictionary<string, int> callCountsByConnectionId = new();

    public InteropLatencyHubFilter(int latencyMs, ILogger<InteropLatencyHubFilter> logger)
    {
        this.latencyMs = latencyMs;
        this.logger = logger;
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (string.Equals(invocationContext.HubMethodName, EndInvokeJSFromDotNetMethodName, StringComparison.Ordinal))
        {
            var connectionId = invocationContext.Context.ConnectionId;
            var count = callCountsByConnectionId.AddOrUpdate(connectionId, 1, static (_, existing) => existing + 1);
            InteropLatencyLog.SimulatedInteropCall(logger, connectionId, count, latencyMs);
            await Task.Delay(latencyMs);
        }

        return await next(invocationContext);
    }

    public Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        callCountsByConnectionId.TryRemove(context.Context.ConnectionId, out _);
        return next(context, exception);
    }
}
