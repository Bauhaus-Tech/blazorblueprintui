import { test } from 'node:test';
import assert from 'node:assert/strict';

import { NotifyDispatcher } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/notify-dispatcher.js';

function fakeRef(mode = 'ok') {
  return {
    calls: [],
    mode,
    invokeMethodAsync(...args) {
      this.calls.push(args);
      if (this.mode === 'throw') {
        throw new Error('circuit down (sync)');
      }
      if (this.mode === 'reject') {
        return Promise.reject(new Error('circuit down (async)'));
      }
      return Promise.resolve();
    }
  };
}

test('notifies before the dispatcher is wired are queued, then flushed in order on init', () => {
  const d = new NotifyDispatcher();
  d.notify('p1', 'openChanged', 'true');
  d.notify('p2', 'openChanged', 'false');
  assert.equal(d.pending, 2);

  const ref = fakeRef('ok');
  d.setRef(ref);
  assert.equal(d.pending, 0);
  assert.deepEqual(ref.calls, [
    ['Notify', 'p1', 'openChanged', 'true'],
    ['Notify', 'p2', 'openChanged', 'false']
  ]);
});

test('once wired, a notify is delivered immediately', () => {
  const d = new NotifyDispatcher();
  const ref = fakeRef('ok');
  d.setRef(ref);
  d.notify('p1', 'openChanged', 'true');
  assert.equal(d.pending, 0);
  assert.deepEqual(ref.calls, [['Notify', 'p1', 'openChanged', 'true']]);
});

test('a synchronous send failure re-queues the notify (reconnect window, §2.7)', () => {
  const d = new NotifyDispatcher();
  const down = fakeRef('throw');
  d.setRef(down);

  d.notify('p1', 'openChanged', 'false'); // fired "during a disconnect"
  assert.equal(down.calls.length, 1, 'the failed send was attempted once');
  assert.equal(d.pending, 1, 'the lost notify stayed queued, not dropped');

  // Reconnect: a later interaction (or re-init) drains the backlog to a live ref.
  const up = fakeRef('ok');
  d.setRef(up);
  assert.equal(d.pending, 0);
  assert.deepEqual(up.calls, [['Notify', 'p1', 'openChanged', 'false']]);
});

test('an asynchronous send rejection re-queues the notify', async () => {
  const d = new NotifyDispatcher();
  const flaky = fakeRef('reject');
  d.setRef(flaky);

  d.notify('p1', 'valueChanged', 'x');
  // The rejection is observed on a later microtask, which re-queues.
  await Promise.resolve();
  await Promise.resolve();
  assert.equal(d.pending, 1);
});

test('the backing queue is bounded so a long disconnect cannot grow it unbounded', () => {
  const d = new NotifyDispatcher(2);
  d.notify('p1', 'openChanged', 'true');
  d.notify('p2', 'openChanged', 'true');
  d.notify('p3', 'openChanged', 'true');
  assert.equal(d.pending, 2);
});
