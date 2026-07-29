using Microsoft.AspNetCore.Components;
using BlazorBlueprint.Primitives.Contexts;

namespace BlazorBlueprint.Primitives.Select;

/// <summary>
/// Non-generic interface exposing the display-only contract of a select context.
/// Used by components that need the selected display text without knowing TValue.
/// </summary>
public interface ISelectDisplayContext
{
    /// <summary>
    /// Gets the display text for the currently selected value.
    /// </summary>
    public string? DisplayText { get; }

    /// <summary>
    /// Gets whether the dropdown is currently open. The JS-owned label uses this to lock its
    /// frozen baseline on the first open (PLAN-JS-0-RTT.md P2): before any open it reflects
    /// mount-time display-text updates (so a preselected compositional value resolves once its
    /// item registers); from the first open, JS owns the label and C# stops rewriting it.
    /// </summary>
    public bool IsOpen { get; }

    /// <summary>
    /// Event that is raised when the state changes.
    /// </summary>
    public event Action? OnStateChanged;
}

/// <summary>
/// State for the Select primitive context.
/// </summary>
/// <typeparam name="TValue">The type of the selected value.</typeparam>
public class SelectState<TValue>
{
    /// <summary>
    /// Gets or sets whether the select dropdown is currently open.
    /// </summary>
    public bool IsOpen { get; set; }

    /// <summary>
    /// Gets or sets the currently selected value.
    /// </summary>
    public TValue? Value { get; set; }

    /// <summary>
    /// Gets or sets the display text for the currently selected value.
    /// </summary>
    public string? DisplayText { get; set; }

    /// <summary>
    /// Gets or sets the element that triggers the select dropdown.
    /// Used for positioning.
    /// </summary>
    public ElementReference? TriggerElement { get; set; }

    /// <summary>
    /// Gets or sets the index of the currently focused item.
    /// Used for keyboard navigation.
    /// </summary>
    public int FocusedIndex { get; set; } = -1;

    /// <summary>
    /// Gets or sets whether the select is disabled.
    /// </summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets whether the select is required.
    /// </summary>
    public bool Required { get; set; }

    /// <summary>
    /// Gets or sets whether focus should be returned to the trigger element when the
    /// dropdown closes. Set to <c>true</c> by intentional close paths (item selection,
    /// Escape) and left <c>false</c> for external dismissals (click-outside, Tab) where
    /// focus is already on whatever the user moved to.
    /// </summary>
    public bool RestoreFocusOnClose { get; set; }
}

/// <summary>
/// Context for Select primitive component and its children.
/// Manages select state, provides IDs for ARIA attributes, and handles keyboard navigation.
/// </summary>
/// <typeparam name="TValue">The type of the selected value.</typeparam>
public class SelectContext<TValue> : PrimitiveContextWithEvents<SelectState<TValue>>, ISelectDisplayContext
{
    /// <summary>
    /// Gets or sets default CSS classes to apply to all items in the select.
    /// Cascaded from the parent Select's ItemClass parameter.
    /// </summary>
    public string? ItemClass { get; set; }

    /// <summary>
    /// Callback invoked when the selected value changes.
    /// </summary>
    public Action<TValue?>? OnValueChange { get; set; }

    /// <summary>
    /// Initializes a new instance of the SelectContext.
    /// </summary>
    public SelectContext() : base(new SelectState<TValue>(), "select")
    {
    }

    /// <summary>
    /// Gets the ID for the select trigger button.
    /// Can be overridden via <see cref="SetTriggerId"/> when the trigger element
    /// uses a custom id (e.g. for label association in form fields).
    ///
    /// Derived on read rather than snapshotted in the constructor: the stable id is assigned during
    /// component initialisation, which happens after construction, so a snapshot would keep the
    /// throwaway id and the two render passes would disagree about this element.
    /// </summary>
    public string TriggerId => explicitTriggerId ?? GetScopedId("trigger");

    private string? explicitTriggerId;

    /// <summary>
    /// Gets the ID for the select content container.
    /// </summary>
    public string ContentId => GetScopedId("content");

    /// <summary>
    /// Gets the DOM id of the JS-owned floating portal wrapper for this select (PLAN-JS-0-RTT.md
    /// P1d). Shared by <c>BbSelectContent</c> (which renders the wrapper) and <c>BbSelectTrigger</c>
    /// (whose <c>data-bb-trigger</c> points at it) so the delegated floating engine resolves the
    /// same portal from either element. Both derive it from <see cref="ContentId"/>, so they always
    /// agree.
    /// </summary>
    internal string PortalId => $"select-portal-{ContentId}";

    /// <summary>
    /// Gets the ID for the select value display.
    /// </summary>
    public string ValueId => GetScopedId("value");

    /// <summary>
    /// Gets whether the select is currently open.
    /// </summary>
    public bool IsOpen => State.IsOpen;

    /// <summary>
    /// Gets the currently focused item index.
    /// </summary>
    public int FocusedIndex => State.FocusedIndex;

    /// <summary>
    /// Gets the currently selected value.
    /// </summary>
    public TValue? Value => State.Value;

    /// <summary>
    /// Gets the display text for the currently selected value.
    /// </summary>
    public string? DisplayText => State.DisplayText;

    /// <summary>
    /// Gets whether the select is disabled.
    /// </summary>
    public bool Disabled => State.Disabled;

    /// <summary>
    /// Gets whether the select is required.
    /// </summary>
    public bool Required => State.Required;

    /// <summary>
    /// Sets the required state.
    /// </summary>
    /// <param name="required">Whether the select is required.</param>
    public void SetRequired(bool required)
    {
        if (State.Required != required)
        {
            UpdateState(state => state.Required = required);
        }
    }

    /// <summary>
    /// Opens the select dropdown.
    /// </summary>
    /// <param name="triggerElement">Optional element that triggered the dropdown.</param>
    public void Open(ElementReference? triggerElement = null)
    {
        if (State.Disabled)
        {
            return;
        }

        // Items are registered once when the content first mounts and stay registered across
        // open/close (ForceMount=true keeps the listbox in the DOM). Do NOT clear them here —
        // the content never re-mounts, so a clear would leave the item list permanently empty.

        UpdateState(state =>
        {
            state.IsOpen = true;
            state.TriggerElement = triggerElement;
            state.FocusedIndex = -1; // Reset focus on open
            state.RestoreFocusOnClose = false; // Cleared so the next Close() decides afresh
        });
    }

    /// <summary>
    /// Closes the select dropdown.
    /// </summary>
    /// <param name="restoreFocus">
    /// When <c>true</c>, signals that focus should be returned to the trigger element
    /// after the content tears down. Pass <c>true</c> for intentional close paths
    /// (Escape, keyboard activation) and leave <c>false</c> for external dismissals
    /// (click-outside, Tab) where focus is already where the user wants it.
    /// </param>
    public void Close(bool restoreFocus = false)
    {
        UpdateState(state =>
        {
            state.IsOpen = false;
            state.FocusedIndex = -1;
            state.RestoreFocusOnClose = restoreFocus;
        });
    }

    /// <summary>
    /// Toggles the select dropdown open/closed state.
    /// </summary>
    /// <param name="triggerElement">Optional element that triggered the toggle.</param>
    public void Toggle(ElementReference? triggerElement = null)
    {
        if (State.Disabled)
        {
            return;
        }

        if (State.IsOpen)
        {
            Close();
        }
        else
        {
            Open(triggerElement);
        }
    }

    /// <summary>
    /// Selects a value and updates the display text.
    /// </summary>
    /// <param name="value">The value to select.</param>
    /// <param name="displayText">The display text for the selected value.</param>
    public void SelectValue(TValue? value, string? displayText)
    {
        UpdateState(state =>
        {
            state.Value = value;
            state.DisplayText = displayText;
            state.IsOpen = false; // Close after selection
            state.FocusedIndex = -1;
            // Selection is an intentional close — return focus to the trigger so
            // keyboard navigation (Tab) continues from the right place.
            state.RestoreFocusOnClose = true;
        });

        // Invoke value change callback
        OnValueChange?.Invoke(value);
    }

    /// <summary>
    /// Applies a selection reported by the JS-owned floating engine (PLAN-JS-0-RTT.md P2, §2.7).
    /// JS has already updated the item markers, trigger label and closed the panel; this only
    /// mirrors the authoritative value/display-text into C# and fires <see cref="OnValueChange"/>
    /// (which drives <c>ValueChanged</c>/<c>EditContext</c>). It performs no open/close/focus churn —
    /// the <c>openChanged</c> notify owns the close, and focus restore is JS-owned — so the resulting
    /// re-render is a no-op diff over the frozen visual attributes.
    /// </summary>
    /// <param name="registrationId">The item's value key (the id returned by <see cref="RegisterItem"/>).</param>
    /// <returns><c>true</c> when the id resolved to a registered item; otherwise <c>false</c>.</returns>
    internal bool SelectValueFromNotification(string registrationId)
    {
        var item = Items.FirstOrDefault(i => i.Id == registrationId);
        if (item == null)
        {
            return false;
        }

        UpdateState(state =>
        {
            state.Value = item.Value;
            state.DisplayText = item.DisplayText;
        });

        OnValueChange?.Invoke(item.Value);
        return true;
    }

    /// <summary>
    /// Applies a value + display text pushed from the controlling <c>Value</c> parameter and always
    /// raises a state change — even when the display text is unchanged. This keeps the JS downward
    /// push keyed on the <b>value</b> (§2.7): two distinct values sharing a display text still
    /// trigger the echo-guard's value comparison, so the JS markers reconcile.
    /// </summary>
    /// <param name="value">The new authoritative value.</param>
    /// <param name="displayText">The display text for the value.</param>
    internal void SetValueFromParameter(TValue? value, string? displayText)
    {
        UpdateState(state =>
        {
            state.Value = value;
            state.DisplayText = displayText;
        });
    }

    /// <summary>
    /// Gets the value key (registration id) of the registered item whose value equals
    /// <paramref name="value"/>, or null when none matches. Used by the downward push
    /// (§2.7) to tell JS which option to mark selected for a programmatic value change.
    /// </summary>
    /// <param name="value">The value to look up.</param>
    internal string? GetRegistrationIdForValue(TValue? value)
    {
        var item = Items.FirstOrDefault(i => EqualityComparer<TValue?>.Default.Equals(i.Value, value));
        return item?.Id;
    }

    /// <summary>
    /// Updates the display text for the currently selected value.
    /// Only fires a state change notification when the text actually changes.
    /// </summary>
    /// <param name="displayText">The new display text.</param>
    public void SetDisplayText(string? displayText)
    {
        if (State.DisplayText != displayText)
        {
            UpdateState(state => state.DisplayText = displayText);
        }
    }

    /// <summary>
    /// Sets the disabled state.
    /// </summary>
    /// <param name="disabled">Whether the select is disabled.</param>
    public void SetDisabled(bool disabled)
    {
        UpdateState(state =>
        {
            state.Disabled = disabled;
            if (disabled && state.IsOpen)
            {
                state.IsOpen = false;
            }
        });
    }

    /// <summary>
    /// Overrides the auto-generated trigger ID with a custom value.
    /// Used when the trigger element has a custom <c>id</c> attribute
    /// (e.g. for label association in form fields). Ensures click-outside
    /// detection and ARIA references use the correct ID.
    /// </summary>
    /// <param name="id">The custom trigger element ID.</param>
    public void SetTriggerId(string id) =>
        explicitTriggerId = id;

    /// <summary>
    /// Sets the focused item index for keyboard navigation.
    /// </summary>
    /// <param name="index">The index of the item to focus.</param>
    public void SetFocusedIndex(int index) => UpdateState(state => state.FocusedIndex = index);

    /// <summary>
    /// Gets the list of registered items for keyboard navigation.
    /// </summary>
    private List<SelectItemMetadata<TValue>> Items { get; } = new List<SelectItemMetadata<TValue>>();

    // Monotonic, never reused: registration order is what makes an item's key reproducible in the
    // second render pass, so it must not shift when an item unregisters.
    private int registeredItemCount;

    /// <summary>
    /// Registers an item with the select context for keyboard navigation.
    /// </summary>
    /// <param name="value">The value of the item.</param>
    /// <param name="disabled">Whether the item is disabled.</param>
    /// <param name="displayText">The display text for the item.</param>
    /// <returns>A stable identifier for the registered item.</returns>
    public string RegisterItem(TValue? value, bool disabled, string? displayText = null)
    {
        // Positional, not random: this id is the value key JS sends back when the user picks an
        // item, and a selection made before the circuit connects is only resolvable afterwards if
        // the interactive pass derives the same key. Items register in render order, so the
        // position is the same in both passes.
        var id = $"{Id}-item-{registeredItemCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        registeredItemCount++;
        var metadata = new SelectItemMetadata<TValue>
        {
            Id = id,
            Value = value,
            Disabled = disabled,
            DisplayText = displayText
        };
        Items.Add(metadata);

        // If this item's value matches the currently selected value,
        // update the DisplayText to show the proper display name
        if (displayText != null && EqualityComparer<TValue>.Default.Equals(State.Value, value))
        {
            UpdateState(state => state.DisplayText = displayText);
        }

        return id;
    }

    /// <summary>
    /// Unregisters an item from the select context by its stable identifier.
    /// Safe to call during disposal — does not corrupt other items' indices.
    /// </summary>
    /// <param name="id">The stable identifier returned by <see cref="RegisterItem"/>.</param>
    public void UnregisterItem(string id)
    {
        var index = Items.FindIndex(i => i.Id == id);
        if (index >= 0)
        {
            Items.RemoveAt(index);

            // Adjust focused index if needed
            if (State.FocusedIndex >= Items.Count)
            {
                SetFocusedIndex(Items.Count - 1);
            }
        }
    }

    /// <summary>
    /// Gets the current index of an item by its stable identifier.
    /// Returns -1 if the item is not found.
    /// </summary>
    /// <param name="id">The stable identifier returned by <see cref="RegisterItem"/>.</param>
    /// <returns>The current index in the items list, or -1 if not found.</returns>
    public int GetItemIndex(string id) =>
        Items.FindIndex(i => i.Id == id);

    /// <summary>
    /// Gets the stable identifier of the currently focused item.
    /// Returns null if no item is focused.
    /// </summary>
    public string? GetFocusedItemId()
    {
        if (State.FocusedIndex >= 0 && State.FocusedIndex < Items.Count)
        {
            return Items[State.FocusedIndex].Id;
        }
        return null;
    }

    /// <summary>
    /// Moves focus to the next item that is not disabled.
    /// </summary>
    /// <param name="direction">1 for next, -1 for previous.</param>
    public void MoveFocus(int direction)
    {
        if (Items.Count == 0)
        {
            return;
        }

        var startIndex = State.FocusedIndex;
        var newIndex = startIndex;

        // Find next non-disabled item
        do
        {
            newIndex += direction;

            // Wrap around
            if (newIndex < 0)
            {
                newIndex = Items.Count - 1;
            }
            else if (newIndex >= Items.Count)
            {
                newIndex = 0;
            }


            // Avoid infinite loop if all items are disabled
            if (newIndex == startIndex)
            {
                break;
            }


        } while (newIndex >= 0 && newIndex < Items.Count && Items[newIndex].Disabled);

        SetFocusedIndex(newIndex);
    }

    /// <summary>
    /// Moves focus to the first enabled item.
    /// </summary>
    public void FocusFirst()
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (!Items[i].Disabled)
            {
                SetFocusedIndex(i);
                return;
            }
        }
    }

    /// <summary>
    /// Moves focus to the currently selected item, or the first enabled item if none is selected.
    /// </summary>
    public void FocusSelectedOrFirst()
    {
        // Try to find and focus the selected item
        if (State.Value != null)
        {
            for (var i = 0; i < Items.Count; i++)
            {
                if (!Items[i].Disabled && EqualityComparer<TValue>.Default.Equals(Items[i].Value, State.Value))
                {
                    SetFocusedIndex(i);
                    return;
                }
            }
        }

        // Fall back to focusing the first item
        FocusFirst();
    }

    /// <summary>
    /// Moves focus to the last enabled item.
    /// </summary>
    public void FocusLast()
    {
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!Items[i].Disabled)
            {
                SetFocusedIndex(i);
                return;
            }
        }
    }

    /// <summary>
    /// Selects the currently focused item.
    /// </summary>
    public void SelectFocusedItem()
    {
        if (State.FocusedIndex >= 0 && State.FocusedIndex < Items.Count)
        {
            var item = Items[State.FocusedIndex];
            if (!item.Disabled)
            {
                SelectValue(item.Value, item.DisplayText);
            }
        }
    }

    /// <summary>
    /// Gets the display text for a given value by looking up registered items.
    /// </summary>
    /// <param name="value">The value to look up.</param>
    /// <returns>The display text if found, otherwise null.</returns>
    public string? GetDisplayTextForValue(TValue? value)
    {
        if (value == null)
        {
            return null;
        }


        var item = Items.FirstOrDefault(i => EqualityComparer<TValue>.Default.Equals(i.Value, value));
        return item?.DisplayText;
    }

}

/// <summary>
/// Metadata for a registered select item.
/// </summary>
/// <typeparam name="TValue">The type of the item value.</typeparam>
public class SelectItemMetadata<TValue>
{
    /// <summary>
    /// Gets or sets the stable identifier for this item registration.
    /// Used for safe unregistration without index corruption.
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>
    /// Gets or sets the value of the select item.
    /// </summary>
    public TValue? Value { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the item is disabled.
    /// </summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets the display text for the item.
    /// </summary>
    public string? DisplayText { get; set; }
}
