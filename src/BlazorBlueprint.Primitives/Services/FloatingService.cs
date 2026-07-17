using Microsoft.JSInterop;

namespace BlazorBlueprint.Primitives.Services;

/// <summary>
/// Implementation of <see cref="IFloatingService"/> backed by the floating-open.js module.
/// The options payload is built as nested dictionaries with <c>object</c>-typed values so
/// System.Text.Json serializes <c>ElementReference</c>/<c>DotNetObjectReference</c> values
/// by runtime type through the JSRuntime-registered converters.
/// </summary>
public class FloatingService : IFloatingService, IAsyncDisposable
{
    private readonly IJSRuntime _jsRuntime;
    private readonly SemaphoreSlim _moduleLock = new(1, 1);
    private IJSObjectReference? _module;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="FloatingService"/> class.
    /// </summary>
    /// <param name="jsRuntime">The JavaScript runtime for invoking the floating-open module.</param>
    public FloatingService(IJSRuntime jsRuntime)
    {
        _jsRuntime = jsRuntime;
    }

    private async Task<IJSObjectReference> GetModuleAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(FloatingService));

        await _moduleLock.WaitAsync();
        try
        {
            if (_module == null)
            {
                _module = await _jsRuntime.InvokeAsync<IJSObjectReference>(
                    "import", "./_content/BlazorBlueprint.Primitives/js/primitives/floating-open.js");
            }
            return _module;
        }
        finally
        {
            _moduleLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request)
    {
        var module = await GetModuleAsync();

        var options = new Dictionary<string, object?>
        {
            ["portalId"] = request.PortalId,
            ["anchor"] = request.Anchor,
            ["floating"] = request.Floating,
            ["contentId"] = request.ContentId,
            ["positioning"] = new Dictionary<string, object?>
            {
                ["placement"] = request.Positioning.Placement,
                ["offset"] = request.Positioning.Offset,
                ["flip"] = request.Positioning.Flip,
                ["shift"] = request.Positioning.Shift,
                ["padding"] = request.Positioning.Padding,
                ["strategy"] = request.Positioning.Strategy.ToValue(),
                ["matchReferenceWidth"] = request.Positioning.MatchReferenceWidth
            },
            ["behaviors"] = BuildBehaviorsPayload(request.Behaviors)
        };

        return await module.InvokeAsync<FloatingOpenResult>("openFloating", options);
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(string portalId, long? generation = null)
    {
        // If the module was never loaded in this circuit, nothing was ever opened —
        // avoids importing the module just to close (e.g. disposal after prerender)
        var module = _module;
        if (module == null)
        {
            return;
        }

        try
        {
            if (generation.HasValue)
            {
                await module.InvokeVoidAsync("closeFloating", portalId, generation.Value);
            }
            else
            {
                await module.InvokeVoidAsync("closeFloating", portalId);
            }
        }
        catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // Fire-and-forget: close must never throw — disconnects, disposal, and
            // prerendering (interop unavailable) are all expected here
        }
    }

    private static Dictionary<string, object?>? BuildBehaviorsPayload(FloatingBehaviors? behaviors)
    {
        if (behaviors == null)
        {
            return null;
        }

        return new Dictionary<string, object?>
        {
            ["clickOutside"] = behaviors.ClickOutside == null ? null : new Dictionary<string, object?>
            {
                ["dotNetRef"] = behaviors.ClickOutside.DotNetRef,
                ["methodName"] = behaviors.ClickOutside.MethodName,
                ["excludeElementId"] = behaviors.ClickOutside.ExcludeElementId
            },
            ["selectKeyboard"] = behaviors.SelectKeyboard == null ? null : new Dictionary<string, object?>
            {
                ["dotNetRef"] = behaviors.SelectKeyboard.DotNetRef,
                ["selectedValue"] = behaviors.SelectKeyboard.SelectedValue
            },
            ["menuKeyboard"] = behaviors.MenuKeyboard == null ? null : new Dictionary<string, object?>
            {
                ["dotNetRef"] = behaviors.MenuKeyboard.DotNetRef,
                ["mode"] = behaviors.MenuKeyboard.Mode,
                ["loop"] = behaviors.MenuKeyboard.Loop
            },
            ["focusSelector"] = behaviors.FocusSelector
        };
    }

    /// <summary>
    /// Disposes the floating service, releasing JavaScript module resources.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        GC.SuppressFinalize(this);
        _disposed = true;

        if (_module != null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or ObjectDisposedException)
            {
                // Expected during circuit disconnect
            }
        }

        _moduleLock.Dispose();
    }
}
