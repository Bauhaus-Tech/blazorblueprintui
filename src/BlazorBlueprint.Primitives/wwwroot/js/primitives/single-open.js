// Per-kind single-open arbitration (PLAN-JS-0-RTT.md §2.2). Reproduces exactly today's
// Select-only mutual exclusion: Select's config emits singleOpenGroup "select";
// DropdownMenu/Popover emit null (no arbitration). No unified cross-kind exclusivity.
//
// Pure state (a Map keyed by group) so it can be unit-tested under `node --test`.

export class SingleOpenGroups {
  constructor() {
    // group -> currently open portalId
    this._openByGroup = new Map();
  }

  /**
   * Records that `portalId` is opening in `group` and reports which portal (if any)
   * must be closed first to honor single-open.
   * @param {string|null} group - The single-open group, or null for no arbitration.
   * @param {string} portalId - The portal being opened.
   * @returns {string|null} The portalId to close, or null if nothing must close.
   */
  willOpen(group, portalId) {
    if (group == null) {
      return null;
    }
    const current = this._openByGroup.get(group) ?? null;
    this._openByGroup.set(group, portalId);
    return (current && current !== portalId) ? current : null;
  }

  /**
   * Records that `portalId` has closed. Only clears the group when this portal is the
   * one currently recorded — a stale close from a superseded portal is ignored.
   * @param {string|null} group - The single-open group, or null.
   * @param {string} portalId - The portal being closed.
   */
  didClose(group, portalId) {
    if (group == null) {
      return;
    }
    if (this._openByGroup.get(group) === portalId) {
      this._openByGroup.delete(group);
    }
  }

  /**
   * @param {string} group - The single-open group.
   * @returns {string|null} The portalId currently open in the group, or null.
   */
  isOpen(group) {
    return this._openByGroup.get(group) ?? null;
  }
}
