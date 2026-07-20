// Circuit-level JS->C# notify dispatcher (PLAN-JS-0-RTT.md §2.7). Owns the single
// DotNetObjectReference and a bounded queue that buffers notifies whenever the dispatcher
// is unavailable — both before it is first wired AND during a SignalR disconnect: a send
// that fails re-queues the notify, so the backlog flushes when a live ref next drains it
// (a re-init or the next successful notify after reconnect). This is what makes the queue
// "cover the reconnect window".
//
// Fire-and-forget: no send ever blocks a visual, and failures never throw to the caller.
// DOM-free so it can be unit-tested under `node --test`.

import { NotifyQueue } from './notify-queue.js';

export class NotifyDispatcher {
  /**
   * @param {number} maxSize - Bound on buffered notifies (drops oldest past capacity;
   *   state-bearing notifies self-heal, so the newest matter most).
   */
  constructor(maxSize = 100) {
    this._queue = new NotifyQueue(maxSize);
    this._ref = null;
  }

  /** Number of notifies currently buffered (awaiting a live dispatcher). */
  get pending() {
    return this._queue.size;
  }

  /**
   * Wires (or re-wires, on reconnect) the dispatcher reference and drains the backlog.
   * @param {object} ref - DotNetObjectReference of the FloatingNotificationDispatcher.
   */
  setRef(ref) {
    this._ref = ref;
    this._drain();
  }

  /**
   * Queues a state-bearing notify and attempts to drain immediately.
   * @param {string} portalId
   * @param {string} kind - e.g. "openChanged", "valueChanged".
   * @param {string|null} [payload]
   */
  notify(portalId, kind, payload) {
    this._queue.enqueue({ portalId, kind, payload: payload ?? null });
    this._drain();
  }

  _drain() {
    if (!this._ref) {
      return;
    }
    // NotifyQueue.flush swaps its buffer out before delivery, so a re-enqueue from a failed
    // send (below) lands in the fresh buffer and is retried on the next drain, never looping.
    this._queue.flush((n) => this._send(n));
  }

  _send(n) {
    try {
      const result = this._ref.invokeMethodAsync('Notify', n.portalId, n.kind, n.payload);
      if (result && typeof result.catch === 'function') {
        result.catch(() => this._queue.enqueue(n));
      }
    } catch {
      this._queue.enqueue(n);
    }
  }
}
