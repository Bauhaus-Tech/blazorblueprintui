using Microsoft.Extensions.Logging;

namespace BlazorBlueprint.Demo.Server.Interop;

/// <summary>
/// Source-generated log messages for <see cref="InteropLatencyHubFilter"/>.
/// </summary>
internal static partial class InteropLatencyLog
{
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "[interop-latency] circuit {ConnectionId} call #{Count} (+{LatencyMs}ms)")]
    public static partial void SimulatedInteropCall(ILogger logger, string connectionId, int count, int latencyMs);
}
