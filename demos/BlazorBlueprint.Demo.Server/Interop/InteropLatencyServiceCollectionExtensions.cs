using Microsoft.AspNetCore.SignalR;

namespace BlazorBlueprint.Demo.Server.Interop;

public static class InteropLatencyServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="InteropLatencyHubFilter"/> as a global SignalR hub filter that delays
    /// and counts every completed JS interop round trip by <paramref name="latencyMs"/>.
    /// </summary>
    /// <remarks>
    /// A hub filter is not auto-discovered from an <see cref="IHubFilter"/> DI registration —
    /// <c>HubOptions.AddFilter&lt;TFilter&gt;()</c> resolves the filter from DI by its concrete
    /// type, so it must be registered by concrete type and then wired via <c>AddFilter</c> on the
    /// SignalR options.
    /// </remarks>
    public static IServiceCollection AddSimulatedInteropLatency(this IServiceCollection services, int latencyMs)
    {
        services.AddSingleton(sp =>
            new InteropLatencyHubFilter(latencyMs, sp.GetRequiredService<ILogger<InteropLatencyHubFilter>>()));

        services.AddSignalR(o => o.AddFilter<InteropLatencyHubFilter>());

        return services;
    }
}
