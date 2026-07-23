using Microsoft.JSInterop;

namespace BlazorBlueprint.Primitives.Services;

/// <summary>
/// Default <see cref="IFloatingNotificationService"/>. Owns this circuit's single
/// <see cref="FloatingNotificationDispatcher"/> (and its <c>DotNetObjectReference</c>), forwards
/// handler registration to it, and performs the one-time <c>initDispatcher</c> interop that
/// wires the dispatcher into the JS floating engine (PLAN-JS-0-RTT.md §2.7).
/// </summary>
public sealed class FloatingNotificationService : IFloatingNotificationService, IAsyncDisposable
{
    private const string ModulePath = "./_content/BlazorBlueprint.Primitives/js/primitives/floating-manager.js";

    private readonly IJSRuntime _jsRuntime;
    private readonly FloatingNotificationDispatcher _dispatcher = new();
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private DotNetObjectReference<FloatingNotificationDispatcher>? _dispatcherRef;
    private IJSObjectReference? _module;
    private bool _initialized;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="FloatingNotificationService"/> class.
    /// </summary>
    /// <param name="jsRuntime">The JavaScript runtime used to import the engine and wire the dispatcher.</param>
    public FloatingNotificationService(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    /// <inheritdoc />
    public void Register(string portalId, Action<string, string?> handler) =>
        _dispatcher.Register(portalId, handler);

    /// <inheritdoc />
    public void Unregister(string portalId) =>
        _dispatcher.Unregister(portalId);

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        if (_initialized || _disposed)
        {
            return;
        }

        await _initLock.WaitAsync();
        try
        {
            if (_initialized || _disposed)
            {
                return;
            }

            // Reuse an existing reference if a prior init attempt created one but failed before
            // completing, so a retry cannot orphan the earlier DotNetObjectReference.
            _dispatcherRef ??= DotNetObjectReference.Create(_dispatcher);
            _module = await _jsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath);
            await _module.InvokeVoidAsync("initDispatcher", _dispatcherRef);
            _initialized = true;
        }
        catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // Interop unavailable (prerender/disconnect/module-load failure): leave uninitialized.
            // Notifies queue JS-side until a live dispatcher drains them (§2.7), so a missed init
            // is not fatal. The reference we created but never handed off is disposed on disposal.
        }
        finally
        {
            // Skip the release if the service was disposed while this init was suspended at the
            // interop await — DisposeAsync would have already disposed the semaphore, and both run
            // on the circuit's synchronization context so this check and the release are atomic.
            if (!_disposed)
            {
                _initLock.Release();
            }
        }
    }

    /// <summary>
    /// Disposes the JS module reference and the dispatcher's <c>DotNetObjectReference</c>.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_module != null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException)
            {
                // Expected during circuit disconnect.
            }
        }

        _dispatcherRef?.Dispose();
        _initLock.Dispose();
    }
}
