# Blazor Blueprint v4 Migration Guide

This guide helps you upgrade from Blazor Blueprint **v3** to **v4**.

v4 moves the entire **visual layer** of every floating component (Select, Combobox, MultiSelect,
DropdownMenu, Popover, DateRangePicker, Tooltip) off the Blazor Server round trip and onto the
client. Under a 100–300 ms link, opening, hovering, filtering, selecting, dismissing, and showing a
tooltip are now **instant** — zero blocking `.NET→JS` interop — and the old flicker/double-paint class
of bug is structurally gone.

> **The good news first:** the **public API of the styled components is unchanged.** `@bind-Value`,
> `ValueChanged`, `@bind-Open` / `OpenChanged`, and `EditContext`/validation integration behave
> exactly as in v3. If your app consumes the styled `Bb…` components with data binding — the common
> case — **you likely have nothing to change.** The breaking changes are confined to the low-level
> **Primitives** layer (two services, a few `BbFloatingPortal` parameters, and one internal JS asset).

---

## Migration Checklist

These are the **breaking changes** that require code updates. Most apps hit **none** of them.

| # | Breaking Change | Severity | Action Required |
|---|---|---|---|
| 1 | `IDropdownManagerService` / `DropdownManagerService` removed | **Low** | Delete any `@inject IDropdownManagerService` / DI registration — single-open is now automatic (JS-side, per component kind). |
| 2 | `BbFloatingPortal.OnPlacementChanged` removed | **Low** | Read the placement from the content element's `data-side` attribute (JS keeps it current) instead of the callback. |
| 3 | `TriggerContext.SuppressPointerEventsWhenOpen` removed | **Low** | Remove it — the JS-owned trigger semantics replace the pointer-events guard. |
| 4 | `match-trigger-width.js` Primitives asset removed | **Low** | Only if you imported the module directly (unusual). Width matching is unchanged via `MatchTriggerWidth`/`MatchAnchorWidth`. |

There is **no** change required for `@bind`, forms, event callbacks, or component markup.

---

## Breaking Changes (detail)

### 1. `IDropdownManagerService` / `DropdownManagerService` removed

"Only one open at a time" is now enforced **in JS, per component kind** (e.g. opening one `BbSelect`
closes another), reproducing v3's behavior without a C# coordinator or a server round trip.

- Remove `services.AddScoped<DropdownManagerService>()` if you registered it yourself (it is no longer
  registered by `AddBlazorBlueprintPrimitives()`).
- Remove any `@inject IDropdownManagerService` and calls to `RegisterOpen`/`Unregister`/`IsOpen`.
- If you relied on it to coordinate a **custom** overlay, coordinate that overlay yourself; the
  built-in components no longer participate in a shared C# manager.

### 2. `BbFloatingPortal.OnPlacementChanged` removed

The portal is frozen; JS writes `data-side` (`top`/`bottom`/`left`/`right`) directly on the content
element and keeps it current on scroll/flip. Style or observe `data-side` instead of the callback.

### 3. `TriggerContext.SuppressPointerEventsWhenOpen` removed

This drove a `pointer-events:none`-while-open guard that the JS-owned open-only trigger semantics now
subsume. Remove any use; there is no replacement parameter (the behavior is automatic).

### 4. `match-trigger-width.js` removed

An internal Primitives JS module with no importer — width matching is owned by the Floating-UI `size`
middleware in the shared engine. The `MatchTriggerWidth` (DropdownMenu/Popover) and `MatchAnchorWidth`
(`BbFloatingPortal`) parameters are unchanged. Only affects code that imported the module by path.

---

## Behavior Changes (no code change required, but worth knowing)

- **Interactions are now instant (0 blocking round trips).** Open/close, item hover-highlight,
  selection feedback, search filtering, click-outside, Escape, and Tooltip show/hide all happen
  locally. Value changes reach C# as a fire-and-forget, state-bearing notification, so `@bind`/forms
  stay correct — a notification that is momentarily lost (e.g. a reconnect) self-heals on the next
  interaction.
- **`OnContentReady` (Popover) fires from the JS open notification** — the content is visible ~1 round
  trip *before* the event. If you used it to run code *before the content painted*, use
  `data-autofocus` (handled JS-side on reveal) instead.
- **Tooltip delays are applied in JS.** `DelayDuration`/`HideDelay` behave the same to the user, but
  the timing runs client-side; there is no server round trip per hover.
- **`BbFloatingPortal` parameters retained but ignored:** `ForceMount`, `BehaviorsProvider`,
  `OnReady`, `AnchorElement`. Existing markup compiles unchanged; these will be removed in a future
  major. Declare behaviors via the new `Config` parameter and position by `TriggerId`.
- **`@key` on reorderable `Options`:** if you drive a component's `Options` such that they can
  **reorder or shrink mid-session**, add `@key` so JS-owned per-item state tracks the right item.
  Static option lists (the common case) need nothing.

---

## New Capabilities (opt-in, for advanced Primitives consumers)

You do not need these to benefit from v4 — they are the mechanism, exposed for headless/custom use:

- **`FloatingConfig`** — declare a floating surface's kind, trigger semantics, single-open group,
  in-popup behaviors, and Tooltip `ShowDelay`/`HideDelay`; passed to `BbFloatingPortal.Config`.
- **`IFloatingNotificationService` / `FloatingNotificationService`** — the per-circuit dispatcher for
  `JS→C#` value/open notifications (registered by `AddBlazorBlueprintPrimitives()`).
- **`TriggerContext.TriggerAttributes`** — frozen JS-owned trigger markers an `AsChild` child splats
  to become a 0-round-trip trigger.
- **`PortalId`** on `PopoverContext` / `DropdownMenuContext` / `TooltipContext`.
- **`BbFloatingPortal`:** `Config`, `IsOpenChanged`, `OnValueNotified`, `RestoreFocusOnClose`,
  `TriggerId`, `ContentId`. **`BbPopoverContent`:** `FloatingKind`, `OnValueNotified`,
  `OnPortalIdReady`.

### Headless (Primitives-only) consumers: ship the baseline CSS

Consumers of the styled **Components** package get the closed-portal baseline automatically (it ships
in `blazorblueprint.css`). If you use **Primitives** without the Components stylesheet, include the
`.bb-floating[data-state]` snippet documented in `docs/floating-authority.md`, or closed portals will
have no functional hiding.

---

## Summary

- **Most apps:** upgrade with no code change.
- **If you touched the Primitives service/portal internals:** apply items 1–4 above.
- **Everyone gets:** instant floating interactions on Blazor Server and the removal of the
  open/close flicker class of bug.
