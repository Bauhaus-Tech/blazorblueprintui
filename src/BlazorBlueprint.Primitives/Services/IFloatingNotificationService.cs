namespace BlazorBlueprint.Primitives.Services;

/// <summary>
/// Circuit-scoped channel carrying fire-and-forget notifications from the JS-owned floating
/// engine back to C# (PLAN-JS-0-RTT.md §2.7). Content components register a per-portal handler
/// to keep their value/open bookkeeping current from JS-initiated transitions; the host wires
/// the underlying dispatcher into JS once per circuit via <see cref="InitializeAsync"/>.
/// </summary>
public interface IFloatingNotificationService
{
    /// <summary>
    /// Registers (or replaces) the handler invoked when JS notifies about a portal.
    /// </summary>
    /// <param name="portalId">The portal whose notifies the handler receives.</param>
    /// <param name="handler">Receives <c>(kind, payload)</c>; must not perform blocking work.</param>
    public void Register(string portalId, Action<string, string?> handler);

    /// <summary>
    /// Removes the handler for <paramref name="portalId"/>, if any.
    /// </summary>
    /// <param name="portalId">The portal to stop receiving notifies for.</param>
    public void Unregister(string portalId);

    /// <summary>
    /// Imports the floating engine module and hands it this circuit's notification dispatcher —
    /// one interop call per circuit, off any interaction path. Idempotent: safe to call from
    /// every portal-host first render; only the first call performs interop.
    /// </summary>
    public Task InitializeAsync();
}
