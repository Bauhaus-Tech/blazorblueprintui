// Command filtering + keyboard navigation, JS-owned (PLAN-JS-0-RTT.md P3).
//
// Filtering is a property of the BbCommand root, NOT of any floating portal (review finding #2):
// the same delegated listeners drive a Command inside a Combobox popover, inside a Dialog, or bare
// on the page — no portal dependency, no dual mode. A root opts in by rendering
// data-bb-command="js"; data-bb-command="external" (a custom FilterFunction or consumer-owned
// SearchQueryChanged) keeps the legacy C# path and JS skips it entirely.
//
// Zero round trips: typing filters the rendered items via the `hidden` attribute and arrow/Enter/
// Home/End navigate the visible set locally. Item SELECTION stays as it is per host — bare Command
// and Dialog keep their C# @onclick; the Combobox's JS-owned selection lands in P3b through the
// floating engine. Enter here just .click()s the focused option, so one code path serves mouse and
// keyboard and whatever owns the click handles it.
//
// Pure logic (matchesQuery, nextNavigableIndex) is DOM-free and covered by `node --test`; the DOM
// orchestration is covered by the demo hosts + manual matrix.

import { getEnabledOptions, setFocusedOption } from './select.js';

// ---------------------------------------------------------------------------
// Pure logic (node-tested)
// ---------------------------------------------------------------------------

/**
 * Whether an item's search text matches the query, replicating C#'s default filter
 * (`SearchText.Contains(query, OrdinalIgnoreCase)` with an IsNullOrWhiteSpace short-circuit).
 * @param {string|null} searchText - The item's data-bb-search text.
 * @param {string|null} query - The current input value.
 * @returns {boolean} True when the item should be visible.
 */
export function matchesQuery(searchText, query) {
  const raw = query ?? '';
  // Mirrors C#: IsNullOrWhiteSpace short-circuits to "all visible"; otherwise the raw query (not
  // trimmed) is the substring, case-insensitive.
  if (raw.trim().length === 0) {
    return true;
  }
  return (searchText ?? '').toLowerCase().includes(raw.toLowerCase());
}

/**
 * Next focused index over the already-filtered, enabled option list. Mirrors select.js nav:
 * from no focus, forward → first / backward → last; at an end, loop wraps, otherwise it clamps.
 * @param {number} count - Number of navigable options.
 * @param {number} current - Current focused index, or -1 for none.
 * @param {number} direction - +1 (down) or -1 (up).
 * @param {boolean} loop - Whether to wrap around the ends.
 * @returns {number} The next index, or -1 when there is nothing to focus.
 */
export function nextNavigableIndex(count, current, direction, loop) {
  if (count <= 0) {
    return -1;
  }
  if (current < 0) {
    return direction > 0 ? 0 : count - 1;
  }
  const next = current + direction;
  if (next >= count) {
    return loop ? 0 : count - 1;
  }
  if (next < 0) {
    return loop ? count - 1 : 0;
  }
  return next;
}

// ---------------------------------------------------------------------------
// DOM orchestration
// ---------------------------------------------------------------------------

// root element -> last query applied, so a MutationObserver (OnLoadMore appends) can re-filter.
const lastQuery = new WeakMap();
// roots that already have a re-filter MutationObserver attached (one per root; roots are permanent).
const observed = new WeakSet();

// Resolves the JS-mode BbCommand root for an element, or null when the element belongs to an
// external-filtered command (C# owns it) or no command at all.
function commandRootFor(el) {
  if (!el || !el.closest) {
    return null;
  }
  const root = el.closest('[data-bb-command]');
  if (!root || root.getAttribute('data-bb-command') !== 'js') {
    return null;
  }
  return root;
}

function allItems(root) {
  return Array.from(root.querySelectorAll('[data-bb-search]'));
}

// The list content element (role="listbox") the options scroll within, for scroll-into-view.
function listContainer(root) {
  return root.querySelector('[role="listbox"]') ?? root;
}

// Keeps aria-selected mirroring data-focused (Command expresses focus through aria-selected).
function syncAriaSelected(root) {
  for (const item of allItems(root)) {
    item.setAttribute('aria-selected', item.getAttribute('data-focused') === 'true' ? 'true' : 'false');
  }
}

// Focuses the visible+enabled option at `index` (or clears focus at -1), reusing select.js so the
// scroll-into-view and data-focused handling stay in one place; getEnabledOptions is hidden-aware.
function focusVisibleIndex(root, index, scroll = true) {
  setFocusedOption(listContainer(root), index, false, scroll);
  syncAriaSelected(root);
}

function focusedVisibleIndex(root) {
  const options = getEnabledOptions(listContainer(root));
  return options.findIndex((o) => o.getAttribute('data-focused') === 'true');
}

// Applies the query to one command: items toggle `hidden`, groups hide when empty, the empty-state
// shows when nothing matches, and focus resets — matching C#'s SetSearchQuery (focus → -1).
function applyFilter(root, query) {
  lastQuery.set(root, query);

  let anyVisible = false;
  for (const item of allItems(root)) {
    const match = matchesQuery(item.getAttribute('data-bb-search'), query);
    item.toggleAttribute('hidden', !match);
    if (match) {
      anyVisible = true;
    }
  }

  root.querySelectorAll('[data-bb-command-group]').forEach((group) => {
    const hasVisible = Array.from(group.querySelectorAll('[data-bb-search]'))
      .some((i) => !i.hasAttribute('hidden'));
    group.toggleAttribute('hidden', !hasVisible);
  });

  root.querySelectorAll('[data-bb-empty]').forEach((empty) => {
    empty.toggleAttribute('hidden', anyVisible);
  });

  focusVisibleIndex(root, -1);
  ensureObserved(root);
}

// Re-applies the active query when items are appended (Combobox OnLoadMore) so lazily-loaded rows
// respect the current filter. One observer per root; roots are permanently mounted.
function ensureObserved(root) {
  if (observed.has(root)) {
    return;
  }
  observed.add(root);
  const container = listContainer(root);
  let scheduled = false;
  const observer = new MutationObserver(() => {
    if (scheduled) {
      return;
    }
    scheduled = true;
    requestAnimationFrame(() => {
      scheduled = false;
      const query = lastQuery.get(root) ?? '';
      if (query) {
        applyFilter(root, query);
      }
    });
  });
  observer.observe(container, { childList: true, subtree: true });
}

// Resets a command to its unfiltered state (used when its portal opens). Clears the input, unhides
// everything and drops focus so every open starts fresh — the JS-side equivalent of the Combobox's
// C# search reset on close.
function resetCommand(root) {
  const input = root.querySelector('[data-bb-command-input]');
  if (input) {
    input.value = '';
  }
  applyFilter(root, '');
}

// ---------------------------------------------------------------------------
// Delegated listeners (one set, document-level, capture) — installed once on import.
// ---------------------------------------------------------------------------

function onInput(e) {
  const input = e.target;
  if (!input || !input.matches || !input.matches('[data-bb-command-input]')) {
    return;
  }
  const root = commandRootFor(input);
  if (root) {
    applyFilter(root, input.value ?? '');
  }
}

function onKeydown(e) {
  const input = e.target;
  if (!input || !input.matches || !input.matches('[data-bb-command-input]')) {
    return;
  }
  const root = commandRootFor(input);
  if (!root) {
    return;
  }

  const options = getEnabledOptions(listContainer(root));
  const current = focusedVisibleIndex(root);

  switch (e.key) {
    case 'ArrowDown':
      e.preventDefault();
      focusVisibleIndex(root, nextNavigableIndex(options.length, current, 1, true));
      break;
    case 'ArrowUp':
      e.preventDefault();
      focusVisibleIndex(root, nextNavigableIndex(options.length, current, -1, true));
      break;
    case 'Home':
      e.preventDefault();
      focusVisibleIndex(root, options.length > 0 ? 0 : -1);
      break;
    case 'End':
      e.preventDefault();
      focusVisibleIndex(root, options.length - 1);
      break;
    case 'Enter':
      if (current >= 0 && current < options.length) {
        e.preventDefault();
        // .click() routes through whatever owns selection (C# @onclick today, the JS engine for
        // the Combobox in P3b) — one selection path for mouse and keyboard.
        options[current].click();
      }
      break;
    default:
      break;
  }
}

// Mouse hover moves the visual focus (JS-owned data-focused), same as Select. Scoped to js-mode
// command roots; floating-manager's own option-hover skips these so there is a single owner.
function onMouseover(e) {
  const option = e.target?.closest?.('[role="option"][data-bb-search]');
  if (!option) {
    return;
  }
  const root = commandRootFor(option);
  if (!root) {
    return;
  }
  if (option.getAttribute('data-disabled') === 'true' || option.getAttribute('aria-disabled') === 'true') {
    return;
  }
  const options = getEnabledOptions(listContainer(root));
  const index = options.indexOf(option);
  if (index >= 0) {
    // Hover: move the highlight but don't scroll (see the note in select.js setFocusedOption).
    focusVisibleIndex(root, index, false);
  }
}

// A portal opening dispatches blazorblueprint:visible (bubbling); reset any js-mode command inside
// it so each open starts unfiltered even though the content is permanently mounted.
function onVisible(e) {
  const wrapper = e.target;
  if (!wrapper || !wrapper.querySelectorAll) {
    return;
  }
  wrapper.querySelectorAll('[data-bb-command="js"]').forEach((root) => resetCommand(root));
}

let listenersInstalled = false;

function installListeners() {
  if (listenersInstalled) {
    return;
  }
  listenersInstalled = true;
  document.addEventListener('input', onInput, true);
  document.addEventListener('keydown', onKeydown, true);
  document.addEventListener('mouseover', onMouseover, true);
  document.addEventListener('blazorblueprint:visible', onVisible, true);
}

// Idempotent install; guarded for non-DOM (node --test) contexts.
if (typeof document !== 'undefined') {
  installListeners();
}
