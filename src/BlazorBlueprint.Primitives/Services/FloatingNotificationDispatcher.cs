using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.JSInterop;

namespace BlazorBlueprint.Primitives.Services;

/// <summary>
/// The single JS-invokable target of the JS-owned floating engine's notification channel
/// (PLAN-JS-0-RTT.md §2.7). One instance per circuit is wrapped in a
/// <c>DotNetObjectReference</c> and handed to <c>floating-manager.initDispatcher</c>; JS calls
/// <see cref="Notify"/> fire-and-forget on every open/close/value transition, and this fans the
/// call out to the per-portal handler that content components register. Registering the handlers
/// here (rather than one <c>DotNetObjectReference</c> per portal) keeps interop to a single
/// reference and a single init call per circuit.
/// </summary>
public sealed class FloatingNotificationDispatcher
{
    private readonly ConcurrentDictionary<string, Action<string, string?>> _handlers = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers (or replaces) the handler invoked when JS notifies about <paramref name="portalId"/>.
    /// </summary>
    /// <param name="portalId">The portal whose notifies the handler receives.</param>
    /// <param name="handler">Receives <c>(kind, payload)</c>; must not perform blocking work.</param>
    public void Register(string portalId, Action<string, string?> handler) =>
        _handlers[portalId] = handler;

    /// <summary>
    /// Removes the handler for <paramref name="portalId"/>, if any.
    /// </summary>
    /// <param name="portalId">The portal to stop receiving notifies for.</param>
    public void Unregister(string portalId) =>
        _handlers.TryRemove(portalId, out _);

    /// <summary>
    /// Invoked from JavaScript for every floating-visual transition. Routes to the registered
    /// handler; a notify for an unknown portal is a silent no-op (a state-bearing notify
    /// self-heals on the next interaction, so a race between registration and notify is benign).
    /// </summary>
    /// <param name="portalId">The portal the notify concerns.</param>
    /// <param name="kind">The notify kind, e.g. <c>"openChanged"</c> / <c>"valueChanged"</c>.</param>
    /// <param name="payload">Kind-specific, state-bearing payload, or null.</param>
    [JSInvokable]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void Notify(string portalId, string kind, string? payload)
    {
        if (!_handlers.TryGetValue(portalId, out var handler))
        {
            return;
        }

        try
        {
            handler(kind, payload);
        }
        catch (Exception)
        {
            // A throwing handler must not surface as a rejected JSInvokable call: the JS
            // dispatcher (notify-dispatcher.js) treats any Notify rejection as a failed send
            // and re-enqueues it, so an unguarded handler bug would masquerade as a transport
            // disconnect and retry forever. Notifies are state-bearing and self-heal on the
            // next interaction, so swallowing this one delivery is safe and keeps a genuine
            // handler bug from being mistaken for a reconnect condition.
        }
    }
}
