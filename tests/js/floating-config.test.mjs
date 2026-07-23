import { test } from 'node:test';
import assert from 'node:assert/strict';

import { parseFloatingConfig } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/floating-config.js';

const fullBlob = JSON.stringify({
  portalId: 'select-portal-abc',
  triggerId: 'select-abc-trigger',
  contentId: 'select-abc-content',
  positioning: { placement: 'bottom-start', offset: 6, strategy: 'fixed', matchReferenceWidth: true },
  behaviors: { clickOutside: true, selectKeyboard: true, escape: true, focusSelector: '[data-autofocus]' },
  kind: 'select',
  trigger: 'toggle',
  singleOpenGroup: 'select',
  filter: 'none',
  closeOnSelect: true,
  restoreFocusOnSelect: true
});

test('parses a full valid config blob into a normalized object', () => {
  const cfg = parseFloatingConfig(fullBlob);
  assert.equal(cfg.portalId, 'select-portal-abc');
  assert.equal(cfg.triggerId, 'select-abc-trigger');
  assert.equal(cfg.contentId, 'select-abc-content');
  assert.equal(cfg.kind, 'select');
  assert.equal(cfg.trigger, 'toggle');
  assert.equal(cfg.singleOpenGroup, 'select');
  assert.equal(cfg.filter, 'none');
  assert.equal(cfg.closeOnSelect, true);
  assert.equal(cfg.restoreFocusOnSelect, true);
  assert.equal(cfg.menuLoop, true);
  assert.deepEqual(cfg.positioning, {
    placement: 'bottom-start', offset: 6, strategy: 'fixed',
    matchReferenceWidth: true, flip: true, shift: true, padding: 8
  });
  assert.deepEqual(cfg.behaviors, {
    clickOutside: true, selectKeyboard: true, menuKeyboard: false, escape: true, focusSelector: '[data-autofocus]'
  });
});

test('returns null for non-string / empty / unparseable input', () => {
  assert.equal(parseFloatingConfig(null), null);
  assert.equal(parseFloatingConfig(undefined), null);
  assert.equal(parseFloatingConfig(''), null);
  assert.equal(parseFloatingConfig('{not json'), null);
  assert.equal(parseFloatingConfig('42'), null);
  assert.equal(parseFloatingConfig('null'), null);
});

test('returns null only when portalId is missing (contentId is optional)', () => {
  assert.equal(parseFloatingConfig(JSON.stringify({ contentId: 'c', kind: 'popover', trigger: 'open-only', portalId: '' })), null);
  // Positioning-only (tooltip): no contentId → still a valid config, contentId normalized to null.
  const cfg = parseFloatingConfig(JSON.stringify({ portalId: 'tooltip-portal-1', kind: 'tooltip', trigger: 'hover' }));
  assert.equal(cfg.portalId, 'tooltip-portal-1');
  assert.equal(cfg.contentId, null);
});

test('returns null for an unknown kind or trigger semantics', () => {
  const base = { portalId: 'p', contentId: 'c' };
  assert.equal(parseFloatingConfig(JSON.stringify({ ...base, kind: 'combobox', trigger: 'wobble' })), null);
  assert.equal(parseFloatingConfig(JSON.stringify({ ...base, kind: 'accordion', trigger: 'toggle' })), null);
});

test('applies defaults when optional sections are omitted', () => {
  const cfg = parseFloatingConfig(JSON.stringify({
    portalId: 'pop-1', contentId: 'pop-1-content', kind: 'popover', trigger: 'open-only'
  }));
  assert.equal(cfg.triggerId, null);
  assert.equal(cfg.singleOpenGroup, null);
  assert.equal(cfg.filter, 'none');
  assert.equal(cfg.closeOnSelect, true);
  assert.equal(cfg.restoreFocusOnSelect, true);
  assert.deepEqual(cfg.positioning, {
    placement: 'bottom', offset: 4, strategy: 'absolute',
    matchReferenceWidth: false, flip: true, shift: true, padding: 8
  });
  assert.deepEqual(cfg.behaviors, {
    clickOutside: false, selectKeyboard: false, menuKeyboard: false, escape: false, focusSelector: null
  });
  assert.equal(cfg.menuLoop, true);
});

test('menuKeyboard behavior + menuLoop parse for DropdownMenu', () => {
  const cfg = parseFloatingConfig(JSON.stringify({
    portalId: 'dropdown-portal-1', contentId: 'dropdown-1-content', kind: 'menu', trigger: 'toggle',
    behaviors: { clickOutside: true, menuKeyboard: true }, menuLoop: false
  }));
  assert.equal(cfg.behaviors.menuKeyboard, true);
  assert.equal(cfg.behaviors.clickOutside, true);
  assert.equal(cfg.behaviors.selectKeyboard, false);
  assert.equal(cfg.menuLoop, false);
});

test('normalizes filter to js only when explicitly requested', () => {
  const mk = (filter) => parseFloatingConfig(JSON.stringify({
    portalId: 'p', contentId: 'c', kind: 'combobox', trigger: 'toggle', filter
  }));
  assert.equal(mk('js').filter, 'js');
  assert.equal(mk('none').filter, 'none');
  assert.equal(mk('external').filter, 'none');
  assert.equal(mk(undefined).filter, 'none');
});

test('closeOnSelect / restoreFocusOnSelect are opt-out, defaulting true', () => {
  const cfg = parseFloatingConfig(JSON.stringify({
    portalId: 'p', contentId: 'c', kind: 'select', trigger: 'toggle',
    closeOnSelect: false, restoreFocusOnSelect: false
  }));
  assert.equal(cfg.closeOnSelect, false);
  assert.equal(cfg.restoreFocusOnSelect, false);
});

test('hover show/hide delays parse for Tooltip and default to 0', () => {
  // Tooltip (P6c): JS owns the hover open/close and applies the delays locally, so they ride the blob.
  const withDelays = parseFloatingConfig(JSON.stringify({
    portalId: 'tooltip-portal-1', kind: 'tooltip', trigger: 'hover',
    showDelay: 300, hideDelay: 120
  }));
  assert.equal(withDelays.showDelay, 300);
  assert.equal(withDelays.hideDelay, 120);

  // Omitted → 0 (immediate). Non-finite / negative values fall back to 0 rather than break setTimeout.
  const noDelays = parseFloatingConfig(JSON.stringify({
    portalId: 'tooltip-portal-2', kind: 'tooltip', trigger: 'hover'
  }));
  assert.equal(noDelays.showDelay, 0);
  assert.equal(noDelays.hideDelay, 0);

  const badDelays = parseFloatingConfig(JSON.stringify({
    portalId: 'tooltip-portal-3', kind: 'tooltip', trigger: 'hover',
    showDelay: -5, hideDelay: 'soon'
  }));
  assert.equal(badDelays.showDelay, 0);
  assert.equal(badDelays.hideDelay, 0);
});
