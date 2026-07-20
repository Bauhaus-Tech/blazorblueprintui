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
/// Also counts <c>BeginInvokeDotNetFromJS</c>, the hub method the browser calls for every
/// client-initiated invocation into .NET — this is a wider net than just PLAN-JS-0-RTT.md's future
/// fire-and-forget JS→.NET notifies: today it also carries the client's normal UI event dispatch
/// (<c>DispatchEventAsync</c>, one call per bound DOM event — e.g. a single keystroke fires
/// multiple bound events, which is why "5 keystrokes" measures as more than 5 in the P0 baseline).
/// That is expected and useful, not a measurement bug: once a component's interactions become
/// JS-owned, no Blazor event handler remains wired for them, so <c>DispatchEventAsync</c> stops
/// firing for that interaction — leaving only the deliberate notify calls, which is exactly what
/// later gates ("0 outbound, exactly 1 inbound-notify per transition") need to isolate. This leg is
/// counted but not delayed: both notifies and event dispatch are fire-and-forget from the client's
/// perspective (the client doesn't block its UI on the server's handling), so simulating latency on
/// it isn't needed for gate measurement — only the count is.
///
/// Both hub method names are internal implementation details of <c>ComponentHub</c>, not
/// contracted public API — if a future .NET version renames either, this filter degrades silently
/// for that direction (it simply stops matching, so calls pass through with no count, nothing
/// logged). If baseline counts on a phase gate come back suspiciously low or unchanged, check
/// these names still match before trusting the number.
/// </summary>
public sealed class InteropLatencyHubFilter : IHubFilter
{
    private const string EndInvokeJSFromDotNetMethodName = "EndInvokeJSFromDotNet";
    private const string BeginInvokeDotNetFromJSMethodName = "BeginInvokeDotNetFromJS";

    private readonly int latencyMs;
    private readonly ILogger<InteropLatencyHubFilter> logger;
    private readonly ConcurrentDictionary<string, int> outboundCallCountsByConnectionId = new();
    private readonly ConcurrentDictionary<string, int> inboundNotifyCountsByConnectionId = new();

    public InteropLatencyHubFilter(int latencyMs, ILogger<InteropLatencyHubFilter> logger)
    {
        this.latencyMs = latencyMs;
        this.logger = logger;
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var connectionId = invocationContext.Context.ConnectionId;

        if (string.Equals(invocationContext.HubMethodName, EndInvokeJSFromDotNetMethodName, StringComparison.Ordinal))
        {
            var outboundCount = outboundCallCountsByConnectionId.AddOrUpdate(connectionId, 1, static (_, existing) => existing + 1);
            var inboundCount = inboundNotifyCountsByConnectionId.GetValueOrDefault(connectionId);
            InteropLatencyLog.SimulatedInteropCall(logger, connectionId, outboundCount, inboundCount);
            await Task.Delay(latencyMs);
        }
        else if (string.Equals(invocationContext.HubMethodName, BeginInvokeDotNetFromJSMethodName, StringComparison.Ordinal))
        {
            var inboundCount = inboundNotifyCountsByConnectionId.AddOrUpdate(connectionId, 1, static (_, existing) => existing + 1);
            var outboundCount = outboundCallCountsByConnectionId.GetValueOrDefault(connectionId);
            InteropLatencyLog.SimulatedInteropCall(logger, connectionId, outboundCount, inboundCount);
        }

        return await next(invocationContext);
    }

    public Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        outboundCallCountsByConnectionId.TryRemove(context.Context.ConnectionId, out _);
        inboundNotifyCountsByConnectionId.TryRemove(context.Context.ConnectionId, out _);
        return next(context, exception);
    }
}
