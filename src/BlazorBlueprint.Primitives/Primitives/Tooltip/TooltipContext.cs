using Microsoft.AspNetCore.Components;
using BlazorBlueprint.Primitives.Contexts;

namespace BlazorBlueprint.Primitives.Tooltip;

/// <summary>
/// Holds the state for a Tooltip primitive component.
/// </summary>
public class TooltipState
{
    /// <summary>
    /// Whether the tooltip is currently visible.
    /// </summary>
    public bool IsOpen { get; set; }

    /// <summary>
    /// The trigger element reference for positioning.
    /// </summary>
    public ElementReference? TriggerElement { get; set; }

    /// <summary>
    /// The placement position for the tooltip.
    /// </summary>
    public string Placement { get; set; } = "top";

    /// <summary>
    /// Milliseconds to wait after hover/focus before showing the tooltip. JS-owned delay (P6c).
    /// </summary>
    public int ShowDelay { get; set; }

    /// <summary>
    /// Milliseconds to wait after leave/blur before hiding the tooltip. JS-owned delay (P6c).
    /// </summary>
    public int HideDelay { get; set; }
}

/// <summary>
/// Context for the Tooltip primitive component system.
/// Manages tooltip visibility state, timing delays, and provides scoped IDs for ARIA.
/// </summary>
public class TooltipContext : PrimitiveContextWithEvents<TooltipState>
{
    /// <summary>
    /// Initializes a new instance of the TooltipContext.
    /// </summary>
    public TooltipContext() : base(new TooltipState(), "tooltip")
    {
    }

    /// <summary>
    /// Gets a value indicating whether the tooltip is currently open.
    /// </summary>
    public bool IsOpen => State.IsOpen;

    /// <summary>
    /// Gets the placement position for the tooltip.
    /// </summary>
    public string Placement => State.Placement;

    /// <summary>
    /// Gets the scoped ID for the trigger element.
    /// </summary>
    public string TriggerId => GetScopedId("trigger");

    /// <summary>
    /// Gets the scoped ID for the tooltip content.
    /// </summary>
    public string TooltipId => GetScopedId("content");

    /// <summary>
    /// Gets the DOM id of the JS-owned floating portal wrapper (P6c). Single id source shared by the
    /// trigger (its <c>data-bb-trigger-hover</c> marker) and the content (its <c>BbFloatingPortal</c>),
    /// mirroring <c>PopoverContext.PortalId</c>.
    /// </summary>
    public string PortalId => $"tooltip-portal-{TooltipId}";

    /// <summary>
    /// Gets the JS-owned show delay in milliseconds (P6c).
    /// </summary>
    public int ShowDelay => State.ShowDelay;

    /// <summary>
    /// Gets the JS-owned hide delay in milliseconds (P6c).
    /// </summary>
    public int HideDelay => State.HideDelay;

    /// <summary>
    /// Sets the JS-owned hover show/hide delays (P6c). Called by the root <see cref="BbTooltip"/> from
    /// its delay parameters so the content can serialize them into the config blob JS reads.
    /// </summary>
    /// <param name="showDelay">Milliseconds before showing on hover/focus.</param>
    /// <param name="hideDelay">Milliseconds before hiding on leave/blur.</param>
    public void SetDelays(int showDelay, int hideDelay)
    {
        State.ShowDelay = showDelay;
        State.HideDelay = hideDelay;
    }

    /// <summary>
    /// Signals intent to open the tooltip (without immediately updating IsOpen).
    /// The Tooltip component will apply the delay before actually opening.
    /// </summary>
    /// <param name="triggerElement">Optional trigger element reference for positioning.</param>
    public void Open(ElementReference? triggerElement = null)
    {
        UpdateState(state =>
        {
            // Store trigger element but don't change IsOpen yet
            // The Tooltip component will handle the delay
            if (triggerElement.HasValue)
            {
                state.TriggerElement = triggerElement.Value;
            }
            // Set a flag to signal open intent
            state.IsOpen = true; // This will trigger the delay logic in Tooltip component
        });
    }

    /// <summary>
    /// Signals intent to close the tooltip (without immediately updating IsOpen).
    /// The Tooltip component will apply the delay before actually closing.
    /// </summary>
    // Signal close intent - this will trigger the delay logic in Tooltip component
    public void Close() =>
        UpdateState(state => state.IsOpen = false);

    /// <summary>
    /// Sets the placement for the tooltip.
    /// </summary>
    /// <param name="placement">The placement position ("top", "bottom", "left", "right").</param>
    public void SetPlacement(string placement) =>
        UpdateState(state => state.Placement = placement);

    /// <summary>
    /// Sets the trigger element reference for positioning.
    /// This is called by TooltipTrigger to ensure the element is available
    /// even when the tooltip is opened programmatically.
    /// </summary>
    /// <param name="triggerElement">The trigger element reference.</param>
    public void SetTriggerElement(ElementReference triggerElement)
    {
        // Only update and notify if the element reference actually changed
        // This prevents infinite re-render loops while ensuring the content
        // gets notified when the trigger element becomes available
        if (State.TriggerElement?.Id != triggerElement.Id)
        {
            UpdateState(state => state.TriggerElement = triggerElement);
        }
    }
}
