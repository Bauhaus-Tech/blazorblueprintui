// Bounded FIFO queue for JS->C# notifies that arrive before the dispatcher is wired
// (or during a reconnect window) (PLAN-JS-0-RTT.md §2.7). Notifies are state-bearing,
// so a dropped oldest entry self-heals on the next interaction — hence drop-oldest when
// past capacity rather than blocking or growing unbounded.
//
// Pure (no DOM/interop) so it can be unit-tested under `node --test`.

export class NotifyQueue {
  /**
   * @param {number} maxSize - Maximum retained items before the oldest is dropped.
   */
  constructor(maxSize = 100) {
    this._items = [];
    this._maxSize = maxSize;
  }

  get size() {
    return this._items.length;
  }

  /**
   * Appends an item, dropping the oldest if capacity is exceeded.
   * @param {*} item - The queued notify.
   */
  enqueue(item) {
    this._items.push(item);
    if (this._items.length > this._maxSize) {
      this._items.shift();
    }
  }

  /**
   * Delivers every currently-queued item to `sink` in FIFO order, then empties the
   * queue. Items enqueued *during* the flush are retained for a later flush (the queue
   * is swapped out before delivery), so a re-queue in the sink cannot loop.
   * @param {(item: *) => void} sink - Receives each item.
   */
  flush(sink) {
    const items = this._items;
    this._items = [];
    for (const item of items) {
      sink(item);
    }
  }

  /**
   * Discards all queued items without delivering them.
   */
  clear() {
    this._items = [];
  }
}
