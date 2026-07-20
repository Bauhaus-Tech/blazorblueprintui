import { test } from 'node:test';
import assert from 'node:assert/strict';

import { SingleOpenGroups } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/single-open.js';

test('a null group never arbitrates (Popover/DropdownMenu have no mutual exclusion)', () => {
  const groups = new SingleOpenGroups();
  assert.equal(groups.willOpen(null, 'pop-1'), null);
  assert.equal(groups.willOpen(null, 'pop-2'), null);
});

test('opening the first portal in a group closes nothing and records it as open', () => {
  const groups = new SingleOpenGroups();
  assert.equal(groups.willOpen('select', 'a'), null);
  assert.equal(groups.isOpen('select'), 'a');
});

test('opening a second portal in the same group reports the first for closing', () => {
  const groups = new SingleOpenGroups();
  groups.willOpen('select', 'a');
  assert.equal(groups.willOpen('select', 'b'), 'a');
  assert.equal(groups.isOpen('select'), 'b');
});

test('re-opening the already-open portal reports nothing to close', () => {
  const groups = new SingleOpenGroups();
  groups.willOpen('select', 'a');
  assert.equal(groups.willOpen('select', 'a'), null);
  assert.equal(groups.isOpen('select'), 'a');
});

test('closing the current portal clears the group', () => {
  const groups = new SingleOpenGroups();
  groups.willOpen('select', 'a');
  groups.didClose('select', 'a');
  assert.equal(groups.isOpen('select'), null);
});

test('closing a stale (non-current) portal does not clear the current one', () => {
  const groups = new SingleOpenGroups();
  groups.willOpen('select', 'a');
  groups.willOpen('select', 'b'); // b is now current
  groups.didClose('select', 'a'); // stale close from the old portal
  assert.equal(groups.isOpen('select'), 'b');
});

test('distinct groups are independent (no cross-kind exclusivity)', () => {
  const groups = new SingleOpenGroups();
  groups.willOpen('select', 'a');
  assert.equal(groups.willOpen('menu', 'm'), null);
  assert.equal(groups.isOpen('select'), 'a');
  assert.equal(groups.isOpen('menu'), 'm');
});

test('didClose with a null group is a no-op', () => {
  const groups = new SingleOpenGroups();
  assert.doesNotThrow(() => groups.didClose(null, 'x'));
});
