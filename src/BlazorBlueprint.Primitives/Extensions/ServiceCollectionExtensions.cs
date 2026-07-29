using Microsoft.Extensions.DependencyInjection;
using BlazorBlueprint.Primitives.Services;
using BlazorBlueprint.Primitives.Utilities;

namespace BlazorBlueprint.Primitives.Extensions;

/// <summary>
/// Extension methods for registering BlazorBlueprint.Primitives services with dependency injection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds all BlazorBlueprint.Primitives primitive services to the service collection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddBlazorBlueprintPrimitives(this IServiceCollection services)
    {
        // Register PortalService as scoped for user isolation in Blazor Server
        // Each user session gets its own portal registry
        services.AddScoped<IPortalService, PortalService>();

        // Register FocusManager as scoped (component-specific state)
        services.AddScoped<IFocusManager, FocusManager>();

        // Register PositioningService as scoped (component-specific state)
        services.AddScoped<IPositioningService, PositioningService>();

        // Register FloatingService as scoped (per-circuit JS module cache)
        services.AddScoped<IFloatingService, FloatingService>();

        // Register FloatingNotificationService as scoped (per-circuit dispatcher + DotNetObjectReference)
        services.AddScoped<IFloatingNotificationService, FloatingNotificationService>();

        // Register KeyboardShortcutService as scoped (per user session for global keyboard shortcuts)
        services.AddScoped<IKeyboardShortcutService, KeyboardShortcutService>();

        // Scoped so the prerender pass and the circuit that replaces it generate matching ids —
        // both get their own scope and both count from zero over the same component tree.
        services.AddScoped<ComponentIdProvider>();

        return services;
    }
}
