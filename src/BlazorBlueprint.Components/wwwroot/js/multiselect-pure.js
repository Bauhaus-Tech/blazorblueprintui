// Pure, DOM-free MultiSelect logic (PLAN-JS-0-RTT.md P4a) — node-testable. Kept import-free so the
// `node --test` runner can import it without resolving the delegated engine's cross-package (_content)
// imports, which only resolve under the runtime asset layout, not the source filesystem.

/**
 * Select-all tri-state over the visible (filtered) item set, mirroring C#'s GetSelectAllState:
 * none when nothing visible is checked, all when every visible item is checked, else indeterminate.
 * @param {number} visibleCount - Number of visible, enabled items.
 * @param {number} checkedCount - How many of those are checked.
 * @returns {'none'|'all'|'indeterminate'}
 */
export function selectAllState(visibleCount, checkedCount) {
  if (visibleCount <= 0 || checkedCount <= 0) {
    return 'none';
  }
  if (checkedCount >= visibleCount) {
    return 'all';
  }
  return 'indeterminate';
}

/**
 * How many selected chips overflow past MaxDisplayTags (the "+N more" count). Mirrors C#'s
 * OverflowCount = Math.Max(0, Selected - MaxDisplayTags). A non-positive max means no cap.
 * @param {number} total - Total selected values.
 * @param {number} maxTags - Maximum chips to display before overflow.
 * @returns {number} The overflow count (0 when nothing overflows).
 */
export function chipOverflowCount(total, maxTags) {
  if (!Number.isFinite(maxTags) || maxTags <= 0) {
    return 0;
  }
  return Math.max(0, total - maxTags);
}
