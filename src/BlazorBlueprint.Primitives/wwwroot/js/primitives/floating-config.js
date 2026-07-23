// Pure parsing/validation of the `data-bb-floating` config blob a BbFloatingPortal
// renders (PLAN-JS-0-RTT.md §2.1). DOM-free so it can be unit-tested under `node --test`;
// the DOM read (`element.getAttribute('data-bb-floating')`) lives in floating-manager.js.

const KINDS = new Set(['select', 'multiselect', 'combobox', 'popover', 'menu', 'tooltip']);
const TRIGGERS = new Set(['toggle', 'open-only', 'hover']);

function isNonEmptyString(value) {
  return typeof value === 'string' && value.length > 0;
}

/**
 * Parses and normalizes a `data-bb-floating` JSON blob.
 * @param {string} json - The raw attribute value.
 * @returns {Object|null} A normalized config, or null when the blob is missing,
 *   unparseable, or lacks the required identifiers / valid kind / valid trigger.
 */
export function parseFloatingConfig(json) {
  if (!isNonEmptyString(json)) {
    return null;
  }

  let raw;
  try {
    raw = JSON.parse(json);
  } catch {
    return null;
  }

  if (!raw || typeof raw !== 'object') {
    return null;
  }

  const { portalId, triggerId, contentId, kind, trigger } = raw;
  // contentId is optional: positioning-only kinds (tooltip, hovercard-as-popover) have no inner
  // content element, so JS shows/hides the wrapper directly and skips content-element steps.
  if (!isNonEmptyString(portalId)) {
    return null;
  }
  if (!KINDS.has(kind) || !TRIGGERS.has(trigger)) {
    return null;
  }

  const positioning = raw.positioning ?? {};
  const behaviors = raw.behaviors ?? {};

  return {
    portalId,
    triggerId: isNonEmptyString(triggerId) ? triggerId : null,
    contentId: isNonEmptyString(contentId) ? contentId : null,
    kind,
    trigger,
    singleOpenGroup: isNonEmptyString(raw.singleOpenGroup) ? raw.singleOpenGroup : null,
    filter: raw.filter === 'js' ? 'js' : 'none',
    // Opt-out flags: anything other than an explicit `false` keeps the default `true`.
    closeOnSelect: raw.closeOnSelect !== false,
    restoreFocusOnSelect: raw.restoreFocusOnSelect !== false,
    // Menu (DropdownMenu) arrow-key loop wrapping — opt-out, defaults true.
    menuLoop: raw.menuLoop !== false,
    // Hover (Tooltip, P6c) show/hide delays in ms — JS applies them locally so the open/close is
    // 0 round trips. Non-finite or negative values fall back to 0 (immediate) so setTimeout is safe.
    showDelay: Number.isFinite(raw.showDelay) && raw.showDelay > 0 ? raw.showDelay : 0,
    hideDelay: Number.isFinite(raw.hideDelay) && raw.hideDelay > 0 ? raw.hideDelay : 0,
    positioning: {
      placement: isNonEmptyString(positioning.placement) ? positioning.placement : 'bottom',
      offset: Number.isFinite(positioning.offset) ? positioning.offset : 4,
      strategy: positioning.strategy === 'fixed' ? 'fixed' : 'absolute',
      matchReferenceWidth: positioning.matchReferenceWidth === true,
      flip: positioning.flip !== false,
      shift: positioning.shift !== false,
      padding: Number.isFinite(positioning.padding) ? positioning.padding : 8
    },
    behaviors: {
      clickOutside: behaviors.clickOutside === true,
      selectKeyboard: behaviors.selectKeyboard === true,
      menuKeyboard: behaviors.menuKeyboard === true,
      escape: behaviors.escape === true,
      focusSelector: isNonEmptyString(behaviors.focusSelector) ? behaviors.focusSelector : null
    }
  };
}
