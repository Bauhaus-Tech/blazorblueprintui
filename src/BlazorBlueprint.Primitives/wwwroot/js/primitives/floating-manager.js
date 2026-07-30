// JS-owned floating engine (PLAN-JS-0-RTT.md §2). Makes JS the single authority over
// floating-visual DOM state: trigger clicks, open/close, positioning, click-outside, Escape,
// hover highlight and focus restore all happen locally with zero server round trips. C#
// supplies data + config at render time (the `data-bb-floating` blob) and receives
// fire-and-forget, state-bearing notifies that never block visuals.
//
// This module reuses the shipped batched-open core (floating-open.js) via an injected
// data-state reveal strategy (§2.4/§2.6) — one implementation of the registry / generation /
// positioning / behavior-wiring / autoUpdate logic, two callers differing only in how they
// flip visibility. Pure logic (config parsing, single-open arbitration, notify queue) lives in
// sibling DOM-free modules covered by `node --test`; the DOM orchestration here is covered by
// the demo hosts + interop counter + Playwright, not jsdom.
//
// Loaded once by BbCategoryPortalHost first render (P1c). All init is idempotent, so enhanced
// navigation and SignalR reconnect re-imports are safe.

import { openFloating, closeFloating } from './floating-open.js';
import { parseFloatingConfig } from './floating-config.js';
import { SingleOpenGroups } from './single-open.js';
import { NotifyDispatcher } from './notify-dispatcher.js';
import { getEnabledOptions, setFocusedOption } from './select.js';
// Command filtering + keyboard nav is portal-independent (P3); importing it here installs its
// delegated listeners alongside the engine's, loaded once with this module.
import './command-filter.js';

// portalId -> parsed config, for every portal the engine currently holds open.
const openPortals = new Map();
// portalId -> { openTimer, closeTimer } for hover triggers (Tooltip, P6c). The delays run JS-side
// so a hover open/close is zero round trips; entering cancels a pending close and vice versa.
const hoverTimers = new Map();
// portalId -> cleanups the manager itself owns (e.g. the standalone Escape listener). The
// shared open/close core owns click-outside / keyboard / autoUpdate cleanups separately.
const managerCleanups = new Map();
// Parsed configs cached by wrapper-element identity. A WeakMap keyed on the element means an
// enhanced-nav re-render (new element) misses the cache and re-reads a fresh blob.
const configCache = new WeakMap();

const singleOpen = new SingleOpenGroups();
const dispatcher = new NotifyDispatcher();

// ---------------------------------------------------------------------------
// Visibility strategy: JS writes data-state, CSS does the hiding/animating (§2.6).
// No !important writes — nothing to beat, since C# renders a frozen closed baseline.
// ---------------------------------------------------------------------------

const dataStateRevealStrategy = {
  reveal(floating, contentEl) {
    floating.setAttribute('data-state', 'open');
    if (contentEl) {
      contentEl.setAttribute('data-state', 'open');
    }
    // Dispatch on the next frame (after the just-applied position has painted) so the
    // data-autofocus listener in portal.js focuses the right element without a flash.
    requestAnimationFrame(() => {
      floating.dispatchEvent(new CustomEvent('blazorblueprint:visible', { bubbles: true }));
    });
  },
  conceal(floating, contentEl) {
    hideWithExitAnimation(floating, contentEl);
  }
};

/**
 * Hides a portal, playing the content's exit animation first when there is one (§2.6):
 * set the content data-state="closed" (triggers animate-out), wait for animationend (200 ms
 * fallback), then flip the wrapper data-state="closed" which hides it via the CSS baseline.
 * Guards against a reopen landing during the exit window.
 */
function hideWithExitAnimation(floating, contentEl) {
  // No content element means no exit animation to wait for — hide immediately.
  if (!contentEl) {
    floating.setAttribute('data-state', 'closed');
    return;
  }

  contentEl.setAttribute('data-state', 'closed');

  const finalize = () => {
    // A reopen during the exit window re-set the content data-state="open" — don't clobber it.
    if (contentEl.getAttribute('data-state') === 'open') {
      return;
    }
    floating.setAttribute('data-state', 'closed');
  };

  const duration = parseFloat(getComputedStyle(contentEl).animationDuration) || 0;
  if (duration <= 0) {
    finalize();
    return;
  }

  let done = false;
  const onEnd = () => {
    if (done) {
      return;
    }
    done = true;
    contentEl.removeEventListener('animationend', onEnd);
    finalize();
  };
  contentEl.addEventListener('animationend', onEnd);
  setTimeout(onEnd, 200);
}

// ---------------------------------------------------------------------------
// Config resolution (§2.1) — lazy, cached by element identity.
// ---------------------------------------------------------------------------

function readConfig(wrapper) {
  if (!wrapper) {
    return null;
  }
  const cached = configCache.get(wrapper);
  if (cached) {
    return cached;
  }
  const config = parseFloatingConfig(wrapper.getAttribute('data-bb-floating'));
  if (config) {
    configCache.set(wrapper, config);
  }
  return config;
}

function readConfigById(portalId) {
  if (!portalId) {
    return null;
  }
  return readConfig(document.getElementById(portalId));
}

// ---------------------------------------------------------------------------
// Behaviors: reuse floating-open's wiring, but every callback is a JS close (a plain
// {invokeMethodAsync} shim), not a .NET round trip (§2.3). click-outside, select-keyboard and
// menu-keyboard are wired here from the config blob (menu-keyboard landed in P1c so DropdownMenu
// arrow-nav survives the portal freeze); only Escape/Tab become JS closes. Hover-*trigger*
// listeners (Tooltip) remain deferred to P6.
// ---------------------------------------------------------------------------

function buildBehaviors(config) {
  const b = config.behaviors;
  const behaviors = {};

  if (b.clickOutside) {
    behaviors.clickOutside = {
      dotNetRef: {
        invokeMethodAsync: () => {
          closePortal(config.portalId, 'click-outside');
          return Promise.resolve();
        }
      },
      methodName: 'JsOnClickOutside',
      excludeElementId: config.triggerId
    };
  }

  if (b.selectKeyboard) {
    behaviors.selectKeyboard = {
      dotNetRef: {
        invokeMethodAsync: (method) => {
          if (method === 'JsOnEscapeKey') {
            closePortal(config.portalId, 'escape');
          } else if (method === 'JsOnTabKey') {
            closePortal(config.portalId, 'tab');
          }
          return Promise.resolve();
        }
      },
      // The pre-reveal scroll-into-view finds the selected option by its aria-selected marker
      // in the DOM, so no value needs to cross from C#.
      selectedValue: null
    };
  }

  if (b.menuKeyboard) {
    behaviors.menuKeyboard = {
      // DropdownMenu arrow-nav is pure JS (menu-keyboard.js moves focus; Enter/Space .click()
      // the still-C# item). Only Escape needs a callback, and it becomes a JS close — no round
      // trip. menubar next/prev are unused by the vertical DropdownMenu this wires.
      dotNetRef: {
        invokeMethodAsync: (method) => {
          if (method === 'JsOnEscapeKey') {
            closePortal(config.portalId, 'escape');
          }
          return Promise.resolve();
        }
      },
      mode: 'vertical',
      loop: config.menuLoop !== false
    };
  }

  if (b.focusSelector) {
    behaviors.focusSelector = b.focusSelector;
  }

  return Object.keys(behaviors).length > 0 ? behaviors : null;
}

function addManagerCleanup(portalId, cleanup) {
  const list = managerCleanups.get(portalId) ?? [];
  list.push(cleanup);
  managerCleanups.set(portalId, list);
}

function runManagerCleanups(portalId) {
  const list = managerCleanups.get(portalId);
  if (!list) {
    return;
  }
  managerCleanups.delete(portalId);
  for (const cleanup of list) {
    try {
      cleanup();
    } catch (error) {
      console.error('floating-manager: cleanup failed:', error);
    }
  }
}

// A standalone Escape listener for kinds whose content has no select/menu keyboard owning it
// (generic Popover). Select/Combobox get Escape through the select-keyboard container handler.
function wireStandaloneEscape(config) {
  const handler = (e) => {
    if (e.key === 'Escape' && openPortals.has(config.portalId)) {
      e.preventDefault();
      closePortal(config.portalId, 'escape');
    }
  };
  document.addEventListener('keydown', handler, true);
  addManagerCleanup(config.portalId, () => document.removeEventListener('keydown', handler, true));
}

// ---------------------------------------------------------------------------
// Open / close pipelines (§2.4 / §2.5).
// ---------------------------------------------------------------------------

async function openPortal(config, initialFocus = null, anchorOverride = null) {
  if (openPortals.has(config.portalId)) {
    return;
  }

  const wrapper = document.getElementById(config.portalId);
  if (!wrapper) {
    return;
  }
  // Positioning anchor. Normally the element with id === config.triggerId, but a composite hover
  // trigger (a Tooltip wrapping e.g. a DropdownMenu button, P6c) shares one element that renders the
  // ANCESTOR's trigger id — so the tooltip's own triggerId matches nothing. The hover listeners pass
  // the actual element carrying data-bb-trigger-hover as the override, which is always the true anchor.
  const trigger = anchorOverride ?? (config.triggerId ? document.getElementById(config.triggerId) : null);

  // Single-open arbitration (§2.2), per-kind: close whatever else is open in this group first.
  const toClose = singleOpen.willOpen(config.singleOpenGroup, config.portalId);
  if (toClose) {
    closePortal(toClose, 'single-open');
  }

  const behaviors = buildBehaviors(config);
  // WAI-ARIA menu-button: a keyboard open focuses the first (ArrowDown/Enter/Space) or last
  // (ArrowUp) item. Only menu-kind portals carry menuKeyboard, so this is a no-op for every other
  // kind (a mouse open passes null → the content's data-autofocus focuses the container instead).
  if (initialFocus && behaviors && behaviors.menuKeyboard) {
    behaviors.menuKeyboard.initialFocus = initialFocus;
  }

  const result = await openFloating({
    portalId: config.portalId,
    anchor: trigger,
    floating: wrapper,
    contentId: config.contentId,
    positioning: { ...config.positioning },
    behaviors,
    revealStrategy: dataStateRevealStrategy
  });

  if (!result.succeeded) {
    // Cancelled (a close raced in) or a real positioning failure — do not finalize as open,
    // and release the single-open slot we optimistically claimed.
    singleOpen.didClose(config.singleOpenGroup, config.portalId);
    if (!result.cancelled) {
      console.warn(`floating-manager: open failed for portal '${config.portalId}'`);
    }
    return;
  }

  openPortals.set(config.portalId, config);

  // A hover trigger (Tooltip) is not a disclosure control and, in a composite trigger, shares its
  // element with a click portal that owns aria-expanded/data-state — so the tooltip must not write
  // them (it would announce a false "expanded" and clobber the click portal's markers).
  if (trigger && config.trigger !== 'hover') {
    trigger.setAttribute('aria-expanded', 'true');
    trigger.setAttribute('data-state', 'open');
  }

  if (config.behaviors.escape && !config.behaviors.selectKeyboard) {
    wireStandaloneEscape(config);
  }

  notify(config.portalId, 'openChanged', 'true');
}

function closePortal(portalId, reason = 'programmatic') {
  const config = openPortals.get(portalId) ?? null;

  // A close settles any pending hover timers for this portal (the open we might have been waiting
  // on is moot; the close we might have scheduled is happening now).
  clearHoverTimers(portalId);

  // Idempotent JS-side teardown — safe even if the portal is already closed.
  closeFloating(portalId);
  runManagerCleanups(portalId);

  if (!config) {
    return;
  }

  openPortals.delete(portalId);

  const trigger = config.triggerId ? document.getElementById(config.triggerId) : null;
  // See openPortal: a hover trigger owns neither aria-expanded nor data-state.
  if (trigger && config.trigger !== 'hover') {
    trigger.setAttribute('aria-expanded', 'false');
    trigger.setAttribute('data-state', 'closed');
  }

  singleOpen.didClose(config.singleOpenGroup, portalId);

  if (trigger && shouldRestoreFocus(reason, config)) {
    trigger.focus();
  }

  notify(portalId, 'openChanged', 'false');
}

// Intentional dismissals (Escape, selection, an explicit restore request from the C# bridge)
// return focus to the trigger; external dismissals (click-outside, Tab, a force-close from
// single-open, a plain programmatic close) leave focus where the user moved it (§2.3).
const RESTORING_REASONS = new Set(['escape', 'restore']);

function shouldRestoreFocus(reason, config) {
  // A hover portal (Tooltip) never pulls focus to its trigger: a keyboard open already has focus on
  // the trigger (a restore would be a no-op), while a mouse open has focus elsewhere — restoring on an
  // Escape then would yank it off whatever the user is actually using. Both cases: leave focus alone.
  if (config.trigger === 'hover') {
    return false;
  }
  if (reason === 'select') {
    return config.restoreFocusOnSelect;
  }
  return RESTORING_REASONS.has(reason);
}

// ---------------------------------------------------------------------------
// Delegated trigger interactions (§2.2) — one set of document-level capture listeners.
// ---------------------------------------------------------------------------

function triggerPortalId(el) {
  const match = el.closest('[data-bb-trigger-click], [data-bb-trigger]');
  if (!match) {
    return null;
  }
  return match.getAttribute('data-bb-trigger-click') ?? match.getAttribute('data-bb-trigger');
}

function isDisabled(el) {
  return el.hasAttribute('disabled') || el.getAttribute('aria-disabled') === 'true';
}

/**
 * Whether what the open registry records has been contradicted by the DOM.
 *
 * The registry is keyed by portal id, and portal ids are deliberately stable across the prerender and
 * the circuit that replaces it — which means an entry can outlive the element it was recorded against.
 * When the circuit attaches, Blazor destroys the whole prerendered DOM and renders it again from
 * scratch, frozen closed, and nothing tells the engine. A surface the user had open is therefore
 * closed on screen while still recorded as open.
 *
 * That desync costs the user a click: the trigger's next click reads "open", takes the toggle branch,
 * closes something that is already closed, and looks like it did nothing. The DOM is the authority
 * here — it is what the user can see.
 *
 * @param {boolean} hasRegistryEntry - Whether the registry considers the portal open.
 * @param {string|null} wrapperState - The live wrapper's data-state, or null when it is gone.
 * @returns {boolean} True when the entry describes a surface that is not actually open.
 */
export function isRecordedOpenStale(hasRegistryEntry, wrapperState) {
  return hasRegistryEntry && wrapperState !== 'open';
}

/**
 * Drops a registry entry the DOM has contradicted, so the interaction that follows is judged against
 * what is really on screen. Goes through the normal close so listeners and cleanups registered against
 * the replaced element are torn down rather than leaked.
 */
function reconcileRecordedOpen(portalId) {
  if (!openPortals.has(portalId)) {
    return;
  }

  const wrapper = document.getElementById(portalId);
  if (!isRecordedOpenStale(true, wrapper ? wrapper.getAttribute('data-state') : null)) {
    return;
  }

  closePortal(portalId, 'dom-replaced');
}

function onDocumentClick(e) {
  const target = e.target;
  if (!target || !target.closest) {
    return;
  }

  // Item selection inside a JS-owned open portal (P2). A keyboard Enter/Space also lands here:
  // select.js's selectFocusedOption calls the focused option's .click(), which dispatches a
  // click this delegated capture listener handles — one selection path for mouse and keyboard.
  const option = target.closest('[role="option"]');
  if (option && handleOptionClick(option)) {
    return;
  }

  const trigger = target.closest('[data-bb-trigger-click], [data-bb-trigger]');
  if (!trigger || isDisabled(trigger)) {
    return;
  }
  // Interactive controls nested inside a JS-owned trigger (e.g. a MultiSelect chip's remove button
  // or the clear-all button) opt out of toggling the portal by carrying data-bb-no-trigger; their
  // own delegated handler owns the click. Without this a chip-remove click would also toggle the
  // panel: the trigger is the delegated engine's now, so a bubble-phase stopPropagation in the
  // consumer's handler can't cancel this capture-phase listener.
  if (target.closest('[data-bb-no-trigger]')) {
    return;
  }
  const portalId = triggerPortalId(trigger);
  const config = readConfigById(portalId);
  if (!config) {
    return;
  }

  // Before deciding whether this click opens or closes, make sure the registry still agrees with the
  // screen. A circuit attaching mid-session leaves it claiming a surface is open that has just been
  // rendered away.
  reconcileRecordedOpen(portalId);

  if (config.trigger === 'open-only') {
    if (!openPortals.has(portalId)) {
      openPortal(config);
    }
  } else if (openPortals.has(portalId)) {
    // toggle — a trigger click while open closes; focus is already on the trigger.
    closePortal(portalId, 'toggle');
  } else {
    openPortal(config);
  }
}

function onDocumentKeydown(e) {
  const target = e.target;
  if (!target || !target.closest) {
    return;
  }

  // Escape dismisses any open hover portal (Tooltip, P6c) — APG: a tooltip is dismissible with
  // Escape even while its trigger holds focus. Hover triggers carry data-bb-trigger-hover, not the
  // click markers the lookup below keys on, so this must run first.
  if (e.key === 'Escape') {
    const hoverPortals = [];
    for (const [portalId, config] of openPortals) {
      if (config.trigger === 'hover') {
        hoverPortals.push(portalId);
      }
    }
    for (const portalId of hoverPortals) {
      closePortal(portalId, 'escape');
    }
  }

  const trigger = target.closest('[data-bb-trigger-click], [data-bb-trigger]');
  if (!trigger || isDisabled(trigger)) {
    return;
  }
  // Same opt-out as onDocumentClick: a keyboard activation (Enter/Space/Arrow) on an interactive
  // control nested in the trigger (e.g. a MultiSelect chip's remove/clear span, which stays nested
  // because it is a role=button span, not a real button) must not open the portal. Its own keydown
  // handler owns the key; this capture-phase listener would otherwise open the panel and steal focus.
  if (target.closest('[data-bb-no-trigger]')) {
    return;
  }
  const portalId = triggerPortalId(trigger);
  const config = readConfigById(portalId);
  if (!config) {
    return;
  }

  switch (e.key) {
    case 'Enter':
    case ' ':
    case 'ArrowDown':
      // Opening via keyboard focuses the FIRST item (menu-button pattern; ignored by non-menu kinds).
      // preventDefault also suppresses the native <button> activation click so a toggle trigger does
      // not open-then-close on one Enter/Space press.
      e.preventDefault();
      if (!openPortals.has(portalId)) {
        openPortal(config, 'first');
      }
      break;
    case 'ArrowUp':
      // ArrowUp opens and focuses the LAST item (menu-button pattern).
      e.preventDefault();
      if (!openPortals.has(portalId)) {
        openPortal(config, 'last');
      }
      break;
    case 'Escape':
      if (openPortals.has(portalId)) {
        e.preventDefault();
        closePortal(portalId, 'escape');
      }
      break;
    default:
      break;
  }
}

// Hover highlight (§2.3): mousing over an option in a JS-owned open portal moves the visual
// focus with zero round trips — replaces the per-hover C# re-render.
function onDocumentMouseover(e) {
  const target = e.target;
  if (!target || !target.closest) {
    return;
  }
  const option = target.closest('[role="option"]');
  if (!option) {
    return;
  }
  // Command options never take their hover highlight from here: JS-mode commands own it in
  // command-filter.js (single owner, also serving bare Commands with no portal), and external
  // commands own it in C# (HandleMouseEnter). Skipping both avoids a double data-focused write.
  if (option.closest('[data-bb-command]')) {
    return;
  }
  // JS-owned MultiSelect options own their hover in multiselect.js (P4).
  if (option.closest('[data-bb-multiselect="js"]')) {
    return;
  }
  const wrapper = option.closest('[data-portal-content]');
  if (!wrapper || !openPortals.has(wrapper.id)) {
    return;
  }
  if (option.getAttribute('data-disabled') === 'true' || option.getAttribute('aria-disabled') === 'true') {
    return;
  }
  const config = openPortals.get(wrapper.id);
  const content = document.getElementById(config.contentId) ?? wrapper;
  const index = getEnabledOptions(content).indexOf(option);
  if (index >= 0) {
    // Mouse hover: move the highlight but do NOT scroll — the pointer is already on the item, so
    // auto-scrolling the list under it (which happens when hovering a partially-visible lower item)
    // is jarring. Keyboard nav still scrolls to keep the highlight visible.
    setFocusedOption(content, index, false, false);
  }
}

// ---------------------------------------------------------------------------
// Hover triggers (§2.2, P6c) — Tooltip. A single element carries data-bb-trigger-hover; it may
// ALSO carry data-bb-trigger-click for an ancestor (composite trigger, e.g. a DropdownMenu button
// wrapped in a Tooltip), each wiring its portal independently. Open/close delays run JS-side so the
// tooltip is 0 round trips; mouse-enter/focus opens after showDelay, mouse-leave/blur closes after
// hideDelay, and entering during a pending close (or leaving during a pending open) cancels it.
// ---------------------------------------------------------------------------

function hoverTriggerPortalId(el) {
  if (!el || !el.closest) {
    return null;
  }
  const match = el.closest('[data-bb-trigger-hover]');
  return match ? match.getAttribute('data-bb-trigger-hover') : null;
}

function clearHoverTimers(portalId) {
  const timers = hoverTimers.get(portalId);
  if (!timers) {
    return;
  }
  if (timers.openTimer) {
    clearTimeout(timers.openTimer);
  }
  if (timers.closeTimer) {
    clearTimeout(timers.closeTimer);
  }
  hoverTimers.delete(portalId);
}

// Store the portal's timers only while at least one is live; otherwise drop the entry so the map
// never accumulates empty {} records (e.g. after an immediate open/close with no delay).
function commitHoverTimers(portalId, timers) {
  if (timers.openTimer || timers.closeTimer) {
    hoverTimers.set(portalId, timers);
  } else {
    hoverTimers.delete(portalId);
  }
}

function scheduleHoverOpen(config, anchorEl) {
  const timers = hoverTimers.get(config.portalId) ?? {};
  // Re-entering cancels a pending close.
  if (timers.closeTimer) {
    clearTimeout(timers.closeTimer);
    timers.closeTimer = null;
  }
  // Already open or already scheduled to open — nothing to do.
  if (openPortals.has(config.portalId) || timers.openTimer) {
    commitHoverTimers(config.portalId, timers);
    return;
  }
  const delay = config.showDelay ?? 0;
  if (delay <= 0) {
    commitHoverTimers(config.portalId, timers);
    openPortal(config, null, anchorEl);
    return;
  }
  timers.openTimer = setTimeout(() => {
    const t = hoverTimers.get(config.portalId) ?? {};
    t.openTimer = null;
    commitHoverTimers(config.portalId, t);
    openPortal(config, null, anchorEl);
  }, delay);
  commitHoverTimers(config.portalId, timers);
}

function scheduleHoverClose(config) {
  const timers = hoverTimers.get(config.portalId) ?? {};
  // Leaving cancels a pending open.
  if (timers.openTimer) {
    clearTimeout(timers.openTimer);
    timers.openTimer = null;
  }
  // Not open (and no open pending) — nothing to close.
  if (!openPortals.has(config.portalId)) {
    commitHoverTimers(config.portalId, timers);
    return;
  }
  const delay = config.hideDelay ?? 0;
  if (delay <= 0) {
    commitHoverTimers(config.portalId, timers);
    closePortal(config.portalId, 'hover-out');
    return;
  }
  timers.closeTimer = setTimeout(() => {
    const t = hoverTimers.get(config.portalId) ?? {};
    t.closeTimer = null;
    commitHoverTimers(config.portalId, t);
    closePortal(config.portalId, 'hover-out');
  }, delay);
  commitHoverTimers(config.portalId, timers);
}

function onHoverEnter(e) {
  const portalId = hoverTriggerPortalId(e.target);
  if (!portalId) {
    return;
  }
  const trigger = e.target.closest('[data-bb-trigger-hover]');
  if (isDisabled(trigger)) {
    return;
  }
  const config = readConfigById(portalId);
  if (config) {
    // The hovered trigger element IS the positioning anchor — correct even for a composite trigger
    // whose element carries an ancestor's id rather than the tooltip's own triggerId.
    scheduleHoverOpen(config, trigger);
  }
}

function onHoverLeave(e) {
  const trigger = e.target && e.target.closest ? e.target.closest('[data-bb-trigger-hover]') : null;
  if (!trigger) {
    return;
  }
  // mouseout/focusout fire when moving between descendants of the trigger — ignore those; only a
  // move to somewhere OUTSIDE the trigger subtree counts as leaving.
  const related = e.relatedTarget;
  if (related && trigger.contains(related)) {
    return;
  }
  const portalId = trigger.getAttribute('data-bb-trigger-hover');
  const config = readConfigById(portalId) ?? openPortals.get(portalId);
  if (config) {
    scheduleHoverClose(config);
  }
}

// ---------------------------------------------------------------------------
// Item selection (§P2) — JS owns the selected-item markers, the trigger label, and the value
// notify. Only Select participates here; Combobox/MultiSelect selection lands in P3/P4.
// ---------------------------------------------------------------------------

function optionIsDisabled(option) {
  return option.getAttribute('data-disabled') === 'true' || option.getAttribute('aria-disabled') === 'true';
}

function handleOptionClick(option) {
  const wrapper = option.closest('[data-portal-content]');
  if (!wrapper || !openPortals.has(wrapper.id)) {
    return false;
  }
  const config = openPortals.get(wrapper.id);

  // An option inside an external-filtered command keeps C#-owned selection end to end (§294) —
  // never JS-select it, or a click would fire both the engine and the C# @onclick.
  if (option.closest('[data-bb-command="external"]')) {
    return false;
  }

  if (config.kind === 'select') {
    if (!optionIsDisabled(option)) {
      selectOption(config, wrapper, option);
    }
    return true;
  }

  if (config.kind === 'combobox') {
    // Only JS-owned (Options-mode) items carry a value key; compositional items have none, so let
    // their click fall through to the C# @onclick that still owns compositional selection.
    if (option.getAttribute('data-bb-value-key') == null) {
      return false;
    }
    if (!optionIsDisabled(option)) {
      selectComboboxOption(config, wrapper, option);
    }
    return true;
  }

  // Not JS-owned selection — let the event fall through to whatever else handles it.
  return false;
}

function selectOption(config, wrapper, option) {
  const content = config.contentId ? document.getElementById(config.contentId) : wrapper;
  const valueKey = option.getAttribute('data-bb-value-key');
  markSelected(content, valueKey);
  updateTriggerLabel(config, option.getAttribute('data-bb-label'), valueKey != null);
  // State-bearing notify: the item's value key (its registration id); C# resolves it to TValue.
  notify(config.portalId, 'valueChanged', valueKey);
  if (config.closeOnSelect) {
    // reason "select" applies the config-driven focus restore (restoreFocusOnSelect).
    closePortal(config.portalId, 'select');
  }
}

// Combobox selection (P3b) — a per-item toggle. Reads the JS-owned data-bb-selected marker (NOT
// aria-selected, which on Command items is focus) to choose select-vs-clear: re-clicking the
// selected item clears to the placeholder. JS owns the marker, the trigger label and the close; C#
// mirrors the result via the valueChanged notify (the clicked item's key, or null to clear) and the
// value-comparison echo-guard reconciles any divergence.
function selectComboboxOption(config, wrapper, option) {
  const content = config.contentId ? document.getElementById(config.contentId) : wrapper;
  const wasSelected = option.getAttribute('data-bb-selected') === 'true';

  if (wasSelected) {
    markComboboxSelected(content, null);
    updateTriggerLabel(config, null, false);
    notify(config.portalId, 'valueChanged', null);
  } else {
    const valueKey = option.getAttribute('data-bb-value-key');
    markComboboxSelected(content, valueKey);
    updateTriggerLabel(config, option.getAttribute('data-bb-label'), true);
    notify(config.portalId, 'valueChanged', valueKey);
  }

  if (config.closeOnSelect) {
    closePortal(config.portalId, 'select');
  }
}

// Writes the Combobox single-selection marker: exactly the option whose value key matches carries
// data-bb-selected="true", everything else "false". A null key clears the selection. The checkmark
// visibility is CSS keyed on this attribute (group-data-[bb-selected=true]).
function markComboboxSelected(content, valueKey) {
  if (!content) {
    return;
  }
  content.querySelectorAll('[role="option"][data-bb-value-key]').forEach((o) => {
    const selected = valueKey != null && o.getAttribute('data-bb-value-key') === valueKey;
    o.setAttribute('data-bb-selected', selected ? 'true' : 'false');
  });
}

// Writes the single-selection markers CSS/ARIA key on: exactly the option whose value key matches
// is aria-selected/checked, everything else unchecked. A null key clears the selection.
function markSelected(content, valueKey) {
  if (!content) {
    return;
  }
  content.querySelectorAll('[role="option"]').forEach((o) => {
    const selected = valueKey != null && o.getAttribute('data-bb-value-key') === valueKey;
    o.setAttribute('aria-selected', selected ? 'true' : 'false');
    o.setAttribute('data-state', selected ? 'checked' : 'unchecked');
  });
}

// Writes the trigger label span JS owns (§1.3) — the Select's data-bb-select-value or the
// Combobox's data-bb-combobox-value. When the span is absent (a rich-template SelectValue), the
// label stays C#-owned and JS leaves it alone.
function updateTriggerLabel(config, label, hasValue) {
  const trigger = config.triggerId ? document.getElementById(config.triggerId) : null;
  if (!trigger) {
    return;
  }
  const labelEl = trigger.querySelector('[data-bb-select-value], [data-bb-combobox-value]');
  if (!labelEl) {
    return;
  }
  if (hasValue) {
    labelEl.textContent = label ?? '';
    labelEl.setAttribute('data-bb-placeholder-shown', 'false');
  } else {
    labelEl.textContent = labelEl.getAttribute('data-bb-placeholder') ?? '';
    labelEl.setAttribute('data-bb-placeholder-shown', 'true');
  }
}

let listenersInstalled = false;

function installListeners() {
  if (listenersInstalled) {
    return;
  }
  listenersInstalled = true;
  // Readiness beacon: the delegated engine's listeners are now live. Set once the module is imported
  // (BbCategoryPortalHost wires it via a latency-delayed interop), so tooling/tests can wait for the
  // engine to be interactive rather than racing the module import. Harmless, behavior-neutral.
  if (typeof window !== 'undefined') {
    window.__bbFloatingManagerReady = true;
  }
  document.addEventListener('click', onDocumentClick, true);
  document.addEventListener('keydown', onDocumentKeydown, true);
  document.addEventListener('mouseover', onDocumentMouseover, true);
  // Hover triggers (Tooltip, P6c). mouseover/focusin open; mouseout/focusout close. focusin/focusout
  // (not focus/blur) bubble, so they delegate from document like the rest.
  document.addEventListener('mouseover', onHoverEnter, true);
  document.addEventListener('mouseout', onHoverLeave, true);
  document.addEventListener('focusin', onHoverEnter, true);
  document.addEventListener('focusout', onHoverLeave, true);
}

// ---------------------------------------------------------------------------
// Notification channel (§2.7) — one circuit-level dispatcher, fire-and-forget. Buffering
// (incl. the reconnect window) lives in NotifyDispatcher.
// ---------------------------------------------------------------------------

function notify(portalId, kind, payload) {
  dispatcher.notify(portalId, kind, payload);
}

/**
 * Fire-and-forget notify for sibling engines that own their own kind's DOM but share this circuit's
 * dispatcher (e.g. the Components-layer MultiSelect engine, P4). Same channel as internal notifies.
 * @param {string} portalId
 * @param {string} kind
 * @param {string|null} payload
 */
export function notifyPortal(portalId, kind, payload) {
  notify(portalId, kind, payload);
}

// ---------------------------------------------------------------------------
// Public API — the C# side calls these (P1b wires initDispatcher; P1c wires the bridge).
// ---------------------------------------------------------------------------

/**
 * Registers the circuit's notification dispatcher and flushes any notifies buffered before it
 * was available (initial load or reconnect window). One interop call per circuit (§2.7).
 * @param {object} ref - DotNetObjectReference of the FloatingNotificationDispatcher.
 */
export function initDispatcher(ref) {
  dispatcher.setRef(ref);
}

/**
 * Programmatic open from C# (§2.4/§2.9): the un-migrated components' transitional bridge and
 * `@bind-Open` set by app code both route here. Resolves the config from the portal's blob.
 * @param {string} portalId - The portal to open.
 */
export function openPortalById(portalId) {
  const config = readConfigById(portalId);
  if (config) {
    openPortal(config);
  }
}

/**
 * Programmatic close from C# (§2.4/§2.9). The `reason` drives focus restore: "escape"/"restore"
 * return focus to the trigger; anything else leaves focus alone.
 * @param {string} portalId - The portal to close.
 * @param {string} [reason] - The close reason.
 */
export function closePortalById(portalId, reason) {
  closePortal(portalId, reason ?? 'programmatic');
}

/**
 * Programmatic value push from C# (§2.7 downward push): reconciles the JS-owned selection markers
 * and trigger label to an authoritative value set outside JS (form reset, programmatic SetValue).
 * Works whether the portal is open or closed — it reads config from the wrapper's blob, not the
 * live open registry. Fire-and-forget; the C# echo-guard only calls this when the authoritative
 * value diverges from what JS last reflected.
 * @param {string} portalId - The portal to reconcile.
 * @param {string|null} selectedKey - The value key (registration id) to mark selected, or null to clear.
 * @param {string|null} label - The display text for the trigger label, or null when clearing.
 */
export function applyValueState(portalId, selectedKey, label) {
  const wrapper = document.getElementById(portalId);
  if (!wrapper) {
    return;
  }
  const config = readConfig(wrapper);
  if (!config) {
    return;
  }
  const content = config.contentId ? document.getElementById(config.contentId) : wrapper;
  if (config.kind === 'combobox') {
    markComboboxSelected(content, selectedKey ?? null);
  } else {
    markSelected(content, selectedKey ?? null);
  }
  updateTriggerLabel(config, label ?? null, selectedKey != null);
}

// Install the delegated listeners on load (idempotent). Guarded for non-DOM contexts so the
// module never touches `document` at import time outside a browser.
if (typeof document !== 'undefined') {
  installListeners();
}
