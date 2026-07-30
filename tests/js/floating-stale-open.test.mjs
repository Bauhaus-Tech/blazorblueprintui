import { test } from 'node:test';
import assert from 'node:assert/strict';

import { isRecordedOpenStale } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/floating-manager.js';

// Portal ids are stable across the prerender and the circuit that replaces it, so an entry in the open
// registry can outlive the element it was recorded against. When Blazor Server rebuilds the prerendered
// DOM on attach, a surface the user had open is rendered away frozen closed while the registry still
// says open — and the trigger's next click then toggles something already closed and appears to do
// nothing. Measured before the fix: with the surface open at the rebuild, the following click was
// swallowed 6 times out of 6; with it closed, it worked 6 out of 6.

test('a recorded open contradicted by a closed wrapper is stale', () => {
  assert.equal(isRecordedOpenStale(true, 'closed'), true);
});

test('a recorded open whose wrapper is gone entirely is stale', () => {
  // The rebuild can remove the element before rendering its replacement.
  assert.equal(isRecordedOpenStale(true, null), true);
});

test('a recorded open the DOM still shows as open is not stale', () => {
  // The ordinary case: a genuinely open surface must keep toggling closed on a trigger click.
  assert.equal(isRecordedOpenStale(true, 'open'), false);
});

test('nothing recorded is never stale, whatever the DOM says', () => {
  assert.equal(isRecordedOpenStale(false, 'closed'), false);
  assert.equal(isRecordedOpenStale(false, 'open'), false);
  assert.equal(isRecordedOpenStale(false, null), false);
});

test('an unexpected wrapper state is treated as not open rather than assumed open', () => {
  // Only "open" means open. Anything else — a state we do not recognise, a half-applied transition —
  // resolves toward letting the next click open the surface, which is recoverable; the alternative
  // silently eats the click.
  assert.equal(isRecordedOpenStale(true, ''), true);
  assert.equal(isRecordedOpenStale(true, 'opening'), true);
});
