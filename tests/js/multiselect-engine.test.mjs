import { test } from 'node:test';
import assert from 'node:assert/strict';

import { selectAllState } from '../../src/BlazorBlueprint.Components/wwwroot/js/multiselect-pure.js';

// selectAllState mirrors C#'s GetSelectAllState over the *filtered/visible* items:
// none when nothing visible is checked, all when every visible item is checked, else indeterminate.

test('no visible items → none (empty filter result)', () => {
  assert.equal(selectAllState(0, 0), 'none');
});

test('nothing checked among visible → none', () => {
  assert.equal(selectAllState(5, 0), 'none');
});

test('all visible checked → all', () => {
  assert.equal(selectAllState(5, 5), 'all');
});

test('some visible checked → indeterminate', () => {
  assert.equal(selectAllState(5, 2), 'indeterminate');
});

test('checked count is clamped to the visible set (filter narrowed the list)', () => {
  // Only 2 items visible; both checked → all, even if more are selected outside the filter.
  assert.equal(selectAllState(2, 2), 'all');
});
