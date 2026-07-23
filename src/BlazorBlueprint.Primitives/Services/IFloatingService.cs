using Microsoft.AspNetCore.Components;

namespace BlazorBlueprint.Primitives.Services;

/// <summary>
/// Service that opens floating content (popovers, selects, menus, tooltips) with a single
/// batched JavaScript interop call. Positioning, reveal, focus, and behavior wiring all
/// happen JS-side inside one round trip; close is a fire-and-forget message whose cleanup
/// runs entirely in JavaScript.
/// </summary>
public interface IFloatingService
{
    /// <summary>
    /// Opens floating content: positions it, reveals it, and wires the requested behaviors,
    /// all in one JavaScript interop round trip.
    /// </summary>
    /// <param name="request">The open request describing elements, positioning, and behaviors.</param>
    /// <returns>The outcome, including the final placement and coordinates.</returns>
    public Task<FloatingOpenResult> OpenAsync(FloatingOpenRequest request);

    /// <summary>
    /// Closes floating content previously opened with <see cref="OpenAsync"/>, running all
    /// JS-side cleanups (auto-update, listeners). Fire-and-forget semantics: swallows
    /// disconnect/dispose exceptions and never throws.
    /// </summary>
    /// <param name="portalId">The portal identifier passed to <see cref="OpenAsync"/>.</param>
    /// <param name="generation">
    /// When set, closes only if the currently open content still belongs to this open
    /// generation (see <see cref="FloatingOpenResult.Generation"/>) — a stale close can then
    /// never tear down a newer open on the same portal. Null closes unconditionally.
    /// </param>
    public ValueTask CloseAsync(string portalId, long? generation = null);
}

/// <summary>
/// Describes a floating-content open operation for <see cref="IFloatingService.OpenAsync"/>.
/// </summary>
public sealed class FloatingOpenRequest
{
    /// <summary>
    /// Unique identifier of the portal instance; keys the JS-side cleanup registry.
    /// </summary>
    public required string PortalId { get; init; }

    /// <summary>
    /// The element the floating content is positioned relative to.
    /// </summary>
    public required ElementReference Anchor { get; init; }

    /// <summary>
    /// The floating element to position and reveal (the portal content wrapper).
    /// </summary>
    public required ElementReference Floating { get; init; }

    /// <summary>
    /// ID of the inner content element that receives <c>data-side</c> and hosts behaviors.
    /// Null for positioning-only content (e.g. tooltips); behavior wiring is skipped then.
    /// </summary>
    public string? ContentId { get; init; }

    /// <summary>
    /// Positioning options (placement, offset, flip, shift, strategy, width matching).
    /// </summary>
    public PositioningOptions Positioning { get; init; } = new();

    /// <summary>
    /// Behaviors to wire JS-side after the content is revealed, or null for none.
    /// </summary>
    public FloatingBehaviors? Behaviors { get; init; }
}

/// <summary>
/// Result of a floating-content open operation.
/// </summary>
public sealed class FloatingOpenResult
{
    /// <summary>
    /// True when the content was positioned and revealed.
    /// </summary>
    public bool Succeeded { get; set; }

    /// <summary>
    /// True when the open was cancelled by a concurrent close — expected during rapid
    /// open/close; callers should stay silent. When <see cref="Succeeded"/> is false and
    /// this is also false, a real positioning failure occurred.
    /// </summary>
    public bool Cancelled { get; set; }

    /// <summary>
    /// The open generation allocated JS-side for this call. Pass it to
    /// <see cref="IFloatingService.CloseAsync"/> to scope a close to exactly this open,
    /// making it a no-op if a newer open has since taken over the portal.
    /// </summary>
    public long Generation { get; set; }

    /// <summary>
    /// Final placement after flip/shift adjustments (e.g. "top-start").
    /// </summary>
    public string Placement { get; set; } = "bottom";

    /// <summary>
    /// Final X coordinate of the floating element.
    /// </summary>
    public double X { get; set; }

    /// <summary>
    /// Final Y coordinate of the floating element.
    /// </summary>
    public double Y { get; set; }

    /// <summary>
    /// Positioning strategy used: "absolute" or "fixed".
    /// </summary>
    public string Strategy { get; set; } = "absolute";

    /// <summary>
    /// Final floating element width in pixels when width matching was requested, else null.
    /// Callers rendering their own width style should use this so Blazor re-renders
    /// reproduce the JS-applied width instead of clobbering it.
    /// </summary>
    public double? Width { get; set; }
}

/// <summary>
/// Behaviors wired JS-side during a floating-content open, declared as data so the JS
/// engine owns sequencing. All behaviors attach to the element identified by
/// <see cref="FloatingOpenRequest.ContentId"/> and are cleaned up on close.
/// </summary>
public sealed class FloatingBehaviors
{
    /// <summary>
    /// Click-outside dismissal, or null when not wanted.
    /// </summary>
    public FloatingClickOutsideBehavior? ClickOutside { get; set; }

    /// <summary>
    /// Select-style keyboard navigation (options list), or null when not wanted.
    /// </summary>
    public FloatingSelectKeyboardBehavior? SelectKeyboard { get; set; }

    /// <summary>
    /// Menu-style keyboard navigation (menu items), or null when not wanted.
    /// </summary>
    public FloatingMenuKeyboardBehavior? MenuKeyboard { get; set; }

    /// <summary>
    /// CSS selector of an element inside the content to focus after reveal. Explicit
    /// fallback for cases where a <c>data-autofocus</c> attribute is unsuitable.
    /// </summary>
    public string? FocusSelector { get; set; }
}

/// <summary>
/// Click-outside dismissal behavior. Uses pointerdown/pointerup pair validation and
/// nested-portal awareness.
/// </summary>
public sealed class FloatingClickOutsideBehavior
{
    /// <summary>
    /// The <c>DotNetObjectReference</c> invoked when a click lands outside. Declared as
    /// <c>object</c> so the JS interop serializer resolves the reference by runtime type.
    /// Must be component-scoped: created once, disposed only in the component's DisposeAsync.
    /// </summary>
    public required object DotNetRef { get; init; }

    /// <summary>
    /// The [JSInvokable] method name invoked on the reference.
    /// </summary>
    public string MethodName { get; init; } = "JsOnClickOutside";

    /// <summary>
    /// ID of an element excluded from outside detection (typically the trigger), or null.
    /// </summary>
    public string? ExcludeElementId { get; init; }
}

/// <summary>
/// Select-style keyboard navigation behavior. Also pre-focuses the selected option
/// before reveal so it is scrolled into view without flicker.
/// </summary>
public sealed class FloatingSelectKeyboardBehavior
{
    /// <summary>
    /// The <c>DotNetObjectReference</c> receiving Escape/Tab callbacks. Declared as
    /// <c>object</c> so the JS interop serializer resolves the reference by runtime type.
    /// </summary>
    public required object DotNetRef { get; init; }

    /// <summary>
    /// The currently selected value, used to pre-focus its option, or null.
    /// </summary>
    public string? SelectedValue { get; init; }
}

/// <summary>
/// Menu-style keyboard navigation behavior (DropdownMenu, ContextMenu, Menubar).
/// </summary>
public sealed class FloatingMenuKeyboardBehavior
{
    /// <summary>
    /// The <c>DotNetObjectReference</c> receiving Escape/menu-switch callbacks. Declared as
    /// <c>object</c> so the JS interop serializer resolves the reference by runtime type.
    /// </summary>
    public required object DotNetRef { get; init; }

    /// <summary>
    /// Navigation mode: "vertical" (DropdownMenu, ContextMenu) or "menubar".
    /// </summary>
    public string Mode { get; init; } = "vertical";

    /// <summary>
    /// Whether arrow-key navigation loops from last to first item.
    /// </summary>
    public bool Loop { get; init; } = true;
}
