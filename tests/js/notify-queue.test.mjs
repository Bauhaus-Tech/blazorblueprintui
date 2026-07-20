import { test } from 'node:test';
import assert from 'node:assert/strict';

import { NotifyQueue } from '../../src/BlazorBlueprint.Primitives/wwwroot/js/primitives/notify-queue.js';

test('flush delivers queued items in FIFO order and empties the queue', () => {
  const q = new NotifyQueue();
  q.enqueue('a');
  q.enqueue('b');
  q.enqueue('c');
  assert.equal(q.size, 3);

  const seen = [];
  q.flush((item) => seen.push(item));
  assert.deepEqual(seen, ['a', 'b', 'c']);
  assert.equal(q.size, 0);
});

test('flush on an empty queue never calls the sink', () => {
  const q = new NotifyQueue();
  let calls = 0;
  q.flush(() => calls++);
  assert.equal(calls, 0);
});

test('the queue is bounded — the oldest item is dropped past capacity', () => {
  const q = new NotifyQueue(2);
  q.enqueue('a');
  q.enqueue('b');
  q.enqueue('c'); // 'a' dropped (state-bearing notifies self-heal; newest matters)
  assert.equal(q.size, 2);

  const seen = [];
  q.flush((item) => seen.push(item));
  assert.deepEqual(seen, ['b', 'c']);
});

test('clear discards without delivering', () => {
  const q = new NotifyQueue();
  q.enqueue('a');
  q.clear();
  let calls = 0;
  q.flush(() => calls++);
  assert.equal(calls, 0);
  assert.equal(q.size, 0);
});

test('a flush that itself enqueues does not reprocess the new item in the same pass', () => {
  const q = new NotifyQueue();
  q.enqueue('a');
  const seen = [];
  q.flush((item) => {
    seen.push(item);
    if (item === 'a') {
      q.enqueue('b'); // re-queued (e.g. dispatcher still not ready) — must not loop
    }
  });
  assert.deepEqual(seen, ['a']);
  assert.equal(q.size, 1);
});
