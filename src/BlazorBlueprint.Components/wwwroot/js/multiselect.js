// MultiSelect keyboard navigation handler
// Handles navigation in JavaScript with direct DOM manipulation for immediate response
// Key differences from combobox:
// - Space toggles checkbox without closing
// - Enter toggles checkbox and closes
// - Preserves selection state on items
//
// Two engines live here:
//  • The legacy per-instance setup (setupMultiSelectInput/…) kept for EXTERNAL-search MultiSelect,
//    where C# owns filtering/selection.
//  • The delegated, JS-owned engine (P4) below: for local (non-external) MultiSelect it owns
//    filtering, keyboard nav and the checkbox toggle at zero round trips, notifying a JSON array of
//    checked value keys. Installed once on import; BbMultiSelect imports this module to trigger it.

import { matchesQuery, nextNavigableIndex } from '../../BlazorBlueprint.Primitives/js/primitives/command-filter.js';
import { getEnabledOptions, setFocusedOption } from '../../BlazorBlueprint.Primitives/js/primitives/select.js';
import { notifyPortal, closePortalById } from '../../BlazorBlueprint.Primitives/js/primitives/floating-manager.js';
import { selectAllState } from './multiselect-pure.js';

let multiSelectStates = new Map();

/**
 * Sets up keyboard event interception for a multiselect input element
 * @param {HTMLElement} inputElement - The input element to attach the handler to
 * @param {DotNetObject} dotNetRef - Reference to the Blazor component
 * @param {string} inputId - Unique identifier for the input element
 * @param {string} contentId - ID of the listbox content element
 */
export function setupMultiSelectInput(inputElement, dotNetRef, inputId, contentId) {
    if (!inputElement || !(inputElement instanceof HTMLElement) || !dotNetRef) {
        console.error('setupMultiSelectInput: missing required parameters or inputElement is not a DOM element');
        return;
    }

    // State for this multiselect instance
    const state = {
        inputElement,
        dotNetRef,
        contentId,
        focusedIndex: -1
    };

    // Get visible and enabled option elements
    const getVisibleOptions = () => {
        const content = document.getElementById(contentId);
        if (!content) return [];

        // Get all option elements that are visible and not disabled
        return Array.from(content.querySelectorAll('[role="option"]')).filter(el => {
            // Element must be visible and not disabled
            return el.offsetParent !== null && el.getAttribute('aria-disabled') !== 'true';
        });
    };

    // Update focused state in DOM (preserves selection state unlike combobox)
    const updateFocusedItem = (newIndex) => {
        const options = getVisibleOptions();

        // Remove focus from all items (but preserve selection state)
        options.forEach(el => {
            el.setAttribute('data-focused', 'false');
            // Don't change aria-selected - it reflects checkbox state in multiselect
        });

        // Add focus to new item
        if (newIndex >= 0 && newIndex < options.length) {
            const focusedEl = options[newIndex];
            focusedEl.setAttribute('data-focused', 'true');

            // Scroll into view if needed
            focusedEl.scrollIntoView({ block: 'nearest', behavior: 'smooth' });

            state.focusedIndex = newIndex;
        } else {
            state.focusedIndex = -1;
        }
    };

    // Handle keyboard navigation
    const keyHandler = (e) => {
        const options = getVisibleOptions();

        // Only handle keys if there are visible options
        if (options.length === 0 && !['Enter', 'Escape', ' '].includes(e.key)) {
            return;
        }

        switch (e.key) {
            case 'ArrowDown':
                e.preventDefault();
                {
                    const newIndex = state.focusedIndex < options.length - 1
                        ? state.focusedIndex + 1
                        : 0; // Wrap to first
                    updateFocusedItem(newIndex);
                }
                break;

            case 'ArrowUp':
                e.preventDefault();
                {
                    const newIndex = state.focusedIndex > 0
                        ? state.focusedIndex - 1
                        : options.length - 1; // Wrap to last
                    updateFocusedItem(newIndex);
                }
                break;

            case 'Home':
                e.preventDefault();
                updateFocusedItem(0);
                break;

            case 'End':
                e.preventDefault();
                updateFocusedItem(options.length - 1);
                break;

            case ' ': // Space - toggle checkbox, don't close (only when an item is focused)
                if (state.focusedIndex < 0 || state.focusedIndex >= options.length) {
                    // No item focused — let the space character through to the search input
                    return;
                }
                e.preventDefault();
                if (state.focusedIndex >= 0 && state.focusedIndex < options.length) {
                    const focusedEl = options[state.focusedIndex];
                    if (focusedEl.getAttribute('aria-disabled') !== 'true') {
                        // Click the focused item to trigger toggle
                        focusedEl.click();
                        // Call Blazor to handle the toggle
                        dotNetRef.invokeMethodAsync('HandleSpace').catch(err => {
                            console.error('Error invoking HandleSpace:', err);
                        });
                    }
                }
                break;

            case 'Enter':
                e.preventDefault();
                if (state.focusedIndex >= 0 && state.focusedIndex < options.length) {
                    const focusedEl = options[state.focusedIndex];
                    if (focusedEl.getAttribute('aria-disabled') !== 'true') {
                        // Click the focused item to trigger toggle
                        focusedEl.click();
                    }
                }
                // Call Blazor to handle enter (toggle + close)
                dotNetRef.invokeMethodAsync('HandleEnter').catch(err => {
                    console.error('Error invoking HandleEnter:', err);
                });
                break;

            case 'Escape':
                e.preventDefault();
                // Close dropdown via Blazor
                dotNetRef.invokeMethodAsync('HandleEscape').catch(err => {
                    console.error('Error invoking HandleEscape:', err);
                });
                break;
        }
    };

    // Use capture phase (true) to run before browser's default behavior
    inputElement.addEventListener('keydown', keyHandler, true);

    // Reset focused index when search query changes
    const inputHandler = () => {
        // Reset focus when user types
        state.focusedIndex = -1;
        setTimeout(() => {
            // Clear all focused states after a brief delay to let Blazor re-render
            const options = getVisibleOptions();
            options.forEach(el => {
                el.setAttribute('data-focused', 'false');
            });
        }, 50);
    };
    inputElement.addEventListener('input', inputHandler);

    // Store state and handlers for cleanup
    multiSelectStates.set(inputId, {
        state,
        keyHandler,
        inputHandler,
        inputElement
    });

    // Note: Focus is handled by Blazor's OnContentReady event, not here
}

/**
 * Removes keyboard event handler from a multiselect input
 * @param {string} inputId - Unique identifier for the input element
 */
export function removeMultiSelectInput(inputId) {
    const stored = multiSelectStates.get(inputId);
    if (stored) {
        stored.inputElement.removeEventListener('keydown', stored.keyHandler, true);
        stored.inputElement.removeEventListener('input', stored.inputHandler);
        multiSelectStates.delete(inputId);
    }
}

/**
 * Cleans up all multiselect handlers (useful for debugging)
 */
export function disposeAll() {
    multiSelectStates.forEach((stored, inputId) => {
        stored.inputElement.removeEventListener('keydown', stored.keyHandler, true);
        stored.inputElement.removeEventListener('input', stored.inputHandler);
    });
    multiSelectStates.clear();
}

/**
 * Focuses an element with preventScroll option to avoid page jumping
 * @param {HTMLElement} element - The element to focus
 */
export function focusElementWithPreventScroll(element) {
    if (element) {
        setTimeout(() => {
            element.focus({ preventScroll: true });
        }, 10);
    }
}

// ---------------------------------------------------------------------------
// Delegated JS-owned engine (PLAN-JS-0-RTT.md P4a). Portal-scoped, keyed on data-bb-multiselect="js".
// ---------------------------------------------------------------------------

function msListboxForInput(input) {
  const portal = input.closest('[data-portal-content]');
  return portal ? portal.querySelector('[data-bb-multiselect="js"]') : null;
}

// All selectable item options (excludes the select-all row, which has no search text).
function msItems(root) {
  return Array.from(root.querySelectorAll('[role="option"][data-bb-ms-search]'));
}

function msSelectAll(root) {
  return root.querySelector('[role="option"][data-bb-ms-selectall]');
}

function msVisibleItems(root) {
  return msItems(root).filter((i) =>
    !i.hasAttribute('hidden') && i.getAttribute('aria-disabled') !== 'true');
}

function msIsChecked(item) {
  return item.getAttribute('data-state') === 'checked';
}

// Writes the checked marker on an item: its own data-state/aria-selected and its checkbox visual.
function msSetChecked(item, checked) {
  item.setAttribute('data-state', checked ? 'checked' : 'unchecked');
  item.setAttribute('aria-selected', checked ? 'true' : 'false');
  const checkbox = item.querySelector('[role="checkbox"]');
  if (checkbox) {
    checkbox.setAttribute('data-state', checked ? 'checked' : 'unchecked');
    checkbox.setAttribute('aria-checked', checked ? 'true' : 'false');
  }
}

function msSelectedKeys(root) {
  return msItems(root).filter(msIsChecked).map((i) => i.getAttribute('data-bb-value-key'));
}

// Reflects the tri-state select-all row from the visible+checked counts (respects the filter).
function msRefreshSelectAll(root) {
  const selectAll = msSelectAll(root);
  if (!selectAll) {
    return;
  }
  const visible = msVisibleItems(root);
  const checked = visible.filter(msIsChecked).length;
  const state = selectAllState(visible.length, checked);
  const dataState = state === 'all' ? 'checked' : (state === 'indeterminate' ? 'indeterminate' : 'unchecked');
  const checkbox = selectAll.querySelector('[role="checkbox"]');
  if (checkbox) {
    checkbox.setAttribute('data-state', dataState);
    checkbox.setAttribute('aria-checked', state === 'all' ? 'true' : (state === 'indeterminate' ? 'mixed' : 'false'));
  }
  selectAll.setAttribute('aria-selected', state === 'all' ? 'true' : 'false');
}

function msNotify(root) {
  const portal = root.closest('[data-portal-content]');
  if (portal) {
    notifyPortal(portal.id, 'valueChanged', JSON.stringify(msSelectedKeys(root)));
  }
}

// Filters items via the `hidden` attribute, toggles the empty state, resets focus, refreshes
// select-all. Matches C#'s SetSearchQuery (focus reset) and GetSelectAllState (visible-scoped).
function msApplyFilter(root, query) {
  let anyVisible = false;
  for (const item of msItems(root)) {
    const match = matchesQuery(item.getAttribute('data-bb-ms-search'), query);
    item.toggleAttribute('hidden', !match);
    if (match) {
      anyVisible = true;
    }
  }
  root.querySelectorAll('[data-bb-ms-empty]').forEach((e) => e.toggleAttribute('hidden', anyVisible));
  setFocusedOption(root, -1);
  msRefreshSelectAll(root);
}

function msToggleSelectAll(root) {
  const visible = msVisibleItems(root);
  const allChecked = visible.length > 0 && visible.every(msIsChecked);
  visible.forEach((i) => msSetChecked(i, !allChecked));
  msRefreshSelectAll(root);
}

function msClose(root, reason) {
  const portal = root.closest('[data-portal-content]');
  if (portal) {
    closePortalById(portal.id, reason);
  }
}

function onMsInput(e) {
  const input = e.target;
  if (!input || !input.matches || !input.matches('[data-bb-ms-input]')) {
    return;
  }
  const root = msListboxForInput(input);
  if (root) {
    msApplyFilter(root, input.value ?? '');
  }
}

function onMsKeydown(e) {
  const input = e.target;
  if (!input || !input.matches || !input.matches('[data-bb-ms-input]')) {
    return;
  }
  const root = msListboxForInput(input);
  if (!root) {
    return;
  }
  const options = getEnabledOptions(root);
  const current = options.findIndex((o) => o.getAttribute('data-focused') === 'true');

  switch (e.key) {
    case 'ArrowDown':
      e.preventDefault();
      setFocusedOption(root, nextNavigableIndex(options.length, current, 1, true));
      break;
    case 'ArrowUp':
      e.preventDefault();
      setFocusedOption(root, nextNavigableIndex(options.length, current, -1, true));
      break;
    case 'Home':
      e.preventDefault();
      setFocusedOption(root, options.length > 0 ? 0 : -1);
      break;
    case 'End':
      e.preventDefault();
      setFocusedOption(root, options.length - 1);
      break;
    case ' ':
      // Toggle the focused item and stay open; with no focus, let the space type in the input.
      if (current < 0 || current >= options.length) {
        return;
      }
      e.preventDefault();
      options[current].click();
      break;
    case 'Enter':
      // Toggle the focused item, then close.
      e.preventDefault();
      if (current >= 0 && current < options.length) {
        options[current].click();
      }
      msClose(root, 'escape');
      break;
    case 'Escape':
      e.preventDefault();
      msClose(root, 'escape');
      break;
    default:
      break;
  }
}

function onMsClick(e) {
  const option = e.target && e.target.closest ? e.target.closest('[role="option"]') : null;
  if (!option) {
    return;
  }
  const root = option.closest('[data-bb-multiselect="js"]');
  if (!root || option.getAttribute('aria-disabled') === 'true') {
    return;
  }
  if (option.hasAttribute('data-bb-ms-selectall')) {
    msToggleSelectAll(root);
  } else if (option.hasAttribute('data-bb-ms-search')) {
    msSetChecked(option, !msIsChecked(option));
    msRefreshSelectAll(root);
  } else {
    return;
  }
  msNotify(root);
}

function onMsMouseover(e) {
  const option = e.target && e.target.closest ? e.target.closest('[role="option"]') : null;
  if (!option) {
    return;
  }
  const root = option.closest('[data-bb-multiselect="js"]');
  if (!root || option.getAttribute('aria-disabled') === 'true') {
    return;
  }
  const options = getEnabledOptions(root);
  const index = options.indexOf(option);
  if (index >= 0) {
    setFocusedOption(root, index);
  }
}

// A portal opening resets the enclosed JS-owned MultiSelect to unfiltered, so every open starts
// fresh even though the content is permanently mounted.
function onMsVisible(e) {
  const wrapper = e.target;
  if (!wrapper || !wrapper.querySelectorAll) {
    return;
  }
  wrapper.querySelectorAll('[data-bb-multiselect="js"]').forEach((root) => {
    const input = root.closest('[data-portal-content]')?.querySelector('[data-bb-ms-input]');
    if (input) {
      input.value = '';
    }
    msApplyFilter(root, '');
  });
}

/**
 * Downward push (P4a, §2.7): reconciles the JS-owned checkboxes to an authoritative selection set
 * from C# (footer/chip clear, chip remove, form reset, programmatic Values) — the set of checked
 * value keys as a JSON array. Works whether the portal is open or closed (content is force-mounted).
 * @param {string} portalId - The floating portal wrapper id.
 * @param {string} checkedKeysJson - JSON array of the value keys that should be checked.
 */
export function applyMultiSelectState(portalId, checkedKeysJson) {
  const wrapper = document.getElementById(portalId);
  if (!wrapper) {
    return;
  }
  const root = wrapper.querySelector('[data-bb-multiselect="js"]');
  if (!root) {
    return;
  }
  let keys;
  try {
    keys = JSON.parse(checkedKeysJson);
  } catch {
    return;
  }
  const set = new Set(keys);
  msItems(root).forEach((item) => msSetChecked(item, set.has(item.getAttribute('data-bb-value-key'))));
  msRefreshSelectAll(root);
}

let delegatedInstalled = false;

/** Installs the delegated engine's document listeners once (idempotent). Called on import. */
export function installMultiSelectEngine() {
  if (delegatedInstalled) {
    return;
  }
  delegatedInstalled = true;
  document.addEventListener('input', onMsInput, true);
  document.addEventListener('keydown', onMsKeydown, true);
  document.addEventListener('click', onMsClick, true);
  document.addEventListener('mouseover', onMsMouseover, true);
  document.addEventListener('blazorblueprint:visible', onMsVisible, true);
}

if (typeof document !== 'undefined') {
  installMultiSelectEngine();
}

