namespace BlazorBlueprint.Primitives.Floating;

/// <summary>
/// Declarative behavior/semantics for a JS-owned floating portal (PLAN-JS-0-RTT.md §2.1).
/// A content component (Select, Popover, DropdownMenu, …) supplies this to
/// <see cref="BbFloatingPortal"/>, which merges it with its own positioning parameters and the
/// portal/trigger/content ids to render the constant <c>data-bb-floating</c> config blob the
/// JS engine reads on first interaction. Everything here is constant for the component
/// instance's lifetime — the freeze contract: C# declares intent once, JS owns the DOM after.
/// </summary>
public sealed record FloatingConfig
{
    /// <summary>Component kind: <c>select|multiselect|combobox|popover|menu|tooltip</c>.</summary>
    public string Kind { get; init; } = "popover";

    /// <summary>Trigger semantics: <c>toggle|open-only|hover</c>.</summary>
    public string Trigger { get; init; } = "toggle";

    /// <summary>
    /// Per-kind single-open group (e.g. <c>"select"</c>) or null for no mutual exclusion.
    /// Kept kind-scoped so the freeze introduces no cross-type exclusivity (§2.2).
    /// </summary>
    public string? SingleOpenGroup { get; init; }

    /// <summary>Whether JS wires click-outside dismissal.</summary>
    public bool ClickOutside { get; init; }

    /// <summary>Whether JS wires a standalone Escape-to-close listener (generic Popover).</summary>
    public bool Escape { get; init; }

    /// <summary>Whether JS wires select-style keyboard navigation (Select/Combobox/MultiSelect).</summary>
    public bool SelectKeyboard { get; init; }

    /// <summary>Whether JS wires menu keyboard navigation (DropdownMenu).</summary>
    public bool MenuKeyboard { get; init; }

    /// <summary>Whether menu arrow-key navigation wraps from last to first. Default true.</summary>
    public bool MenuLoop { get; init; } = true;

    /// <summary>Optional CSS selector JS focuses after open (e.g. a search input).</summary>
    public string? FocusSelector { get; init; }

    /// <summary>Filtering mode: <c>js|none</c>. Non-Combobox/MultiSelect kinds use <c>none</c>.</summary>
    public string Filter { get; init; } = "none";

    /// <summary>Whether selecting an item closes the portal. Default true.</summary>
    public bool CloseOnSelect { get; init; } = true;

    /// <summary>Whether selecting an item returns focus to the trigger. Default true.</summary>
    public bool RestoreFocusOnSelect { get; init; } = true;

    /// <summary>
    /// For <c>hover</c> triggers (Tooltip): milliseconds to wait after mouse-enter/focus before
    /// opening. JS applies the delay locally so the open is zero round trips. Default 0 (immediate).
    /// </summary>
    public int ShowDelay { get; init; }

    /// <summary>
    /// For <c>hover</c> triggers (Tooltip): milliseconds to wait after mouse-leave/blur before
    /// closing. JS applies the delay locally so the close is zero round trips. Default 0 (immediate).
    /// </summary>
    public int HideDelay { get; init; }
}
