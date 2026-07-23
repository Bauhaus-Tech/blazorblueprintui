import { test } from 'node:test';
import assert from 'node:assert/strict';

import { matchesQuery, nextNavigableIndex } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/command-filter.js';

// ── matchesQuery: replicates C#'s default filter (SearchText.Contains(query, OrdinalIgnoreCase)) ──

test('an empty query matches every item (nothing filtered on initial open)', () => {
  assert.equal(matchesQuery('Calendar', ''), true);
  assert.equal(matchesQuery('', ''), true);
  assert.equal(matchesQuery(null, ''), true);
});

test('a whitespace-only query matches everything (mirrors IsNullOrWhiteSpace short-circuit)', () => {
  assert.equal(matchesQuery('Calendar', '   '), true);
});

test('substring match is case-insensitive', () => {
  assert.equal(matchesQuery('Calendar', 'cal'), true);
  assert.equal(matchesQuery('Calendar', 'LEN'), true);
  assert.equal(matchesQuery('Calendar', 'dar'), true);
});

test('a non-substring query does not match', () => {
  assert.equal(matchesQuery('Calendar', 'xyz'), false);
});

test('an item with no search text is hidden by any non-empty query', () => {
  // C#: (SearchText ?? "").Contains("a") is false when SearchText is empty.
  assert.equal(matchesQuery('', 'a'), false);
  assert.equal(matchesQuery(null, 'a'), false);
});

test('a whitespace-padded query matches on the raw substring (parity with C# Contains)', () => {
  // C# matches the raw query, so surrounding spaces are significant once the query is non-blank.
  assert.equal(matchesQuery('a Calendar b', ' cal '), false);
  assert.equal(matchesQuery('my calendar', 'y cal'), true);
});

// ── nextNavigableIndex: pure keyboard-nav math over the already-visible, enabled option list ──

test('no navigable options yields -1 regardless of direction', () => {
  assert.equal(nextNavigableIndex(0, -1, 1, true), -1);
  assert.equal(nextNavigableIndex(0, -1, -1, true), -1);
});

test('from no focus, ArrowDown focuses the first and ArrowUp the last', () => {
  assert.equal(nextNavigableIndex(3, -1, 1, true), 0);
  assert.equal(nextNavigableIndex(3, -1, -1, true), 2);
});

test('ArrowDown advances and ArrowUp retreats within range', () => {
  assert.equal(nextNavigableIndex(3, 0, 1, true), 1);
  assert.equal(nextNavigableIndex(3, 2, -1, true), 1);
});

test('with loop, past the last wraps to first and before the first wraps to last', () => {
  assert.equal(nextNavigableIndex(3, 2, 1, true), 0);
  assert.equal(nextNavigableIndex(3, 0, -1, true), 2);
});

test('without loop, the ends clamp instead of wrapping', () => {
  assert.equal(nextNavigableIndex(3, 2, 1, false), 2);
  assert.equal(nextNavigableIndex(3, 0, -1, false), 0);
});
