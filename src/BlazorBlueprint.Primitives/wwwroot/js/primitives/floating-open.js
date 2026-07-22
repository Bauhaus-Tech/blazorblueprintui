// Batched floating-content open engine.
// Performs the entire open sequence (position -> reveal -> focus -> wire behaviors ->
// auto-update) in ONE interop call, and owns all cleanups JS-side so close is a
// fire-and-forget message with zero awaited round trips.
//
// Static imports load the whole behavior module graph once with this module, so no
// per-open dynamic import cost remains. The relative imports resolve to the same
// _content/ URLs the C# services use, so shared module state stays consistent.

import { loadFloatingUI, isElementReady, waitForElement, computePosition, applyPosition, reveal, conceal } from './positioning.js';
import { onClickOutsideByIds } from './click-outside.js';
import { focusInitialOption, setupKeyboardNavigation, cleanupKeyboardNavigation } from './select.js';
import * as menuKeyboard from './menu-keyboard.js';

// portalId -> { generation: number, cleanups: (() => void)[], floating, contentId, revealStrategy }
// Absence of an entry means closed/cancelled; closeFloating deletes the entry.
const registry = new Map();

// Visibility is the one step that differs between the two callers of the open/close core
// below (PLAN-JS-0-RTT.md §2.4 "reuse mechanism"). The legacy IFloatingService path uses
// positioning.js reveal()/conceal() (visibility/opacity/pointer-events with !important, to
// beat C#-rendered CSS). The JS-owned engine (floating-manager.js) injects a data-state
// strategy instead (§2.6) — no !important, CSS keyed on the JS-written attribute. Everything
// else (registry, generation counter, positioning, behavior wiring, cleanups, autoUpdate) is
// shared, so there is a single implementation of that logic.
const legacyRevealStrategy = {
  reveal: (floating) => reveal(floating),
  conceal: (floating) => conceal(floating)
};

function runCleanups(cleanups) {
  for (const cleanup of cleanups) {
    try {
      cleanup();
    } catch (error) {
      console.error('floating-open: cleanup failed:', error);
    }
  }
}

function baseSide(placement) {
  return (placement || 'bottom').split('-')[0];
}

/**
 * Opens floating content in a single call: waits for the content element, computes and
 * applies the position, pre-focuses (select), reveals, writes data-side, wires the
 * declared behaviors, and subscribes auto-update.
 *
 * Cancellation: after every await the registry entry is checked; if it is missing or its
 * generation changed (a close raced in), the open self-cancels and reports cancelled.
 *
 * @param {Object} options - { portalId, anchor, floating, contentId, positioning, behaviors }
 *   anchor/floating are DOM elements (Blazor ElementReferences); contentId may be null
 *   (e.g. Tooltip) which skips content-element steps and behavior wiring entirely.
 * @returns {Promise<Object>} { succeeded, cancelled, placement, x, y, strategy, width }
 */
export async function openFloating(options) {
  const { portalId, anchor, floating, contentId = null, positioning = {}, behaviors = null,
    revealStrategy = legacyRevealStrategy } = options;

  // Bump generation; a stale in-flight open for the same portal sees the change and
  // self-cancels. Any cleanups from a previous open that was never closed are run now.
  const previous = registry.get(portalId);
  if (previous) {
    runCleanups(previous.cleanups);
  }
  const generation = (previous?.generation ?? 0) + 1;
  // Store the floating element so closeFloating can conceal it even if Blazor's close re-render
  // is dropped mid-portal-render (ForceMount): the reveal() !important styles would otherwise
  // survive and strand the content visible.
  registry.set(portalId, { generation, cleanups: [], floating, contentId, revealStrategy });

  const isCancelled = () => {
    const entry = registry.get(portalId);
    return !entry || entry.generation !== generation;
  };

  const resultBase = { succeeded: false, cancelled: false, generation, placement: 'bottom', x: 0, y: 0, strategy: 'absolute', width: null };

  // Collected outside the try so the catch can dispose partially-wired behaviors
  const cleanups = [];

  try {
    if (contentId) {
      // Cheap safety: the element is normally already in the DOM after the portal render.
      // waitForElement returns a boolean — a timeout must be a real failure, otherwise the
      // open would report success with every behavior silently skipped.
      if (!(await waitForElement(contentId, 200))) {
        throw new Error(`content element '${contentId}' not found within 200ms`);
      }
      if (isCancelled()) {
        return { ...resultBase, cancelled: true };
      }
    }

    const position = await computePosition(anchor, floating, positioning);
    if (isCancelled()) {
      return { ...resultBase, cancelled: true };
    }

    // Resolves instantly here (computePosition already loaded the lib); awaited before
    // any behavior wiring so everything after this point is synchronous and cannot race
    // with a concurrent close.
    const lib = await loadFloatingUI();
    if (isCancelled()) {
      return { ...resultBase, cancelled: true };
    }

    // Position only — reveal comes after the pre-reveal hooks below
    applyPosition(floating, position, false);

    const contentEl = contentId ? document.getElementById(contentId) : null;

    // Pre-reveal: scroll the selected option into view before first visible paint (no flicker)
    if (contentEl && behaviors?.selectKeyboard) {
      focusInitialOption(contentId, behaviors.selectKeyboard.selectedValue ?? null);
    }

    revealStrategy.reveal(floating, contentEl);

    if (contentEl) {
      contentEl.setAttribute('data-side', baseSide(position.placement));
    }

    if (contentEl && behaviors) {
      if (behaviors.clickOutside) {
        const handle = onClickOutsideByIds(
          contentId,
          behaviors.clickOutside.dotNetRef,
          behaviors.clickOutside.methodName ?? 'JsOnClickOutside',
          behaviors.clickOutside.excludeElementId ?? null);
        cleanups.push(() => handle.dispose());
      }

      if (behaviors.selectKeyboard) {
        setupKeyboardNavigation(contentId, behaviors.selectKeyboard.dotNetRef);
        cleanups.push(() => cleanupKeyboardNavigation(contentId));
      }

      if (behaviors.menuKeyboard) {
        menuKeyboard.initialize(contentEl, behaviors.menuKeyboard.dotNetRef, contentId, {
          mode: behaviors.menuKeyboard.mode ?? 'vertical',
          loop: behaviors.menuKeyboard.loop !== false,
          // WAI-ARIA menu-button: a keyboard open (ArrowDown/Enter/Space → "first", ArrowUp →
          // "last") focuses the item directly; a mouse open leaves this null so the container's
          // data-autofocus takes focus and the first ArrowDown then moves to the first item.
          initialFocus: behaviors.menuKeyboard.initialFocus ?? null
        });
        cleanups.push(() => menuKeyboard.dispose(contentId));
      }

      if (behaviors.focusSelector) {
        contentEl.querySelector(behaviors.focusSelector)?.focus();
      }
    }

    // Own update callback (not positioning.js's exported autoUpdate, which public
    // IPositioningService consumers depend on): recompute -> apply -> refresh data-side
    // when the placement flips during scroll/resize.
    const update = async () => {
      if (!isElementReady(anchor) || !isElementReady(floating)) {
        return;
      }
      try {
        const updated = await computePosition(anchor, floating, positioning);
        applyPosition(floating, updated, false);
        const el = contentId ? document.getElementById(contentId) : null;
        if (el) {
          el.setAttribute('data-side', baseSide(updated.placement));
        }
      } catch {
        // Transient failures while scrolling (e.g. element detached mid-update) are benign
      }
    };
    const stopAutoUpdate = lib.autoUpdate(anchor, floating, update);
    cleanups.push(stopAutoUpdate);

    // Everything since the last await is synchronous, so the entry is still ours here
    registry.get(portalId).cleanups.push(...cleanups);

    const width = positioning.matchReferenceWidth
      ? floating.getBoundingClientRect().width
      : null;

    return {
      succeeded: true,
      cancelled: false,
      generation,
      placement: position.placement,
      x: position.x,
      y: position.y,
      strategy: position.strategy,
      width
    };
  } catch (error) {
    console.error(`floating-open: open failed for portal '${portalId}':`, error);
    // Dispose everything wired so far — the local array holds cleanups that were
    // never transferred to the registry entry
    runCleanups(cleanups);
    const entry = registry.get(portalId);
    if (entry && entry.generation === generation) {
      registry.delete(portalId);
    }
    return resultBase;
  }
}

/**
 * Closes floating content: runs and clears all cleanups registered by openFloating.
 * Idempotent — closing an unknown or already-closed portal is a no-op. Deleting the
 * entry is what cancels any still-in-flight open for the same portal.
 * @param {string} portalId - The portal identifier passed to openFloating
 * @param {number|null} generation - When provided, close only if the current entry still
 *   belongs to this open generation (returned by openFloating). A stale close scoped this
 *   way can never tear down a newer open that has since taken over the portal.
 */
export function closeFloating(portalId, generation = null) {
  const entry = registry.get(portalId);
  if (!entry) {
    return;
  }
  if (generation !== null && entry.generation !== generation) {
    return;
  }
  registry.delete(portalId);
  // Hide the element JS-side (via the same strategy that revealed it) so the close is reliable
  // even if Blazor's re-render — which would otherwise apply the hidden style — is dropped
  // mid-portal-render under ForceMount. Legacy path: conceal() !important writes. JS-owned
  // engine: animation-aware data-state hide (§2.6).
  const contentEl = entry.contentId ? document.getElementById(entry.contentId) : null;
  entry.revealStrategy.conceal(entry.floating, contentEl);
  runCleanups(entry.cleanups);
}
