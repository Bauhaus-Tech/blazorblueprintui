# Floating-component DOM authority contract

Full rationale: `PLAN-JS-0-RTT.md` (workspace root) §1. This document is the enforceable contract extracted from §1.3 — every migrated component's visual DOM state must match this table exactly.

## The rule (freeze, not idempotent-convergence)

Every visual-state attribute of a floating component is rendered by C# either (a) not at all, or (b) with a value that is constant for the lifetime of the component instance ("frozen"), initialized from current C# state at instantiation. JS is the only writer after mount. C# state is kept current via JS→C# notifications so that any component re-creation (navigation, `@key` change) renders a correct fresh baseline.

Freeze beats idempotent-convergence ("C# re-renders the attribute, but its state was already updated by the notify, so it writes what JS already wrote") because convergence is correct *at rest* but transiently wrong *in flight* — a transition render for notify *N* can land after JS has already advanced to state *N+1*, visibly regressing the DOM for ~1 RTT. Freeze makes the C# tree transition-free, so nothing can land late.

## Ownership table (exhaustive)

| DOM state | Today | After (owner: JS) | C# renders |
|---|---|---|---|
| Portal wrapper `style` (position/coords/visibility/opacity/pointer-events) | C# style rendered at `BbFloatingPortal.razor:406`, built by `GetMergedStyle()` (`:544-554`) over `GetInitialStyle()` (`:511-542`) + JS `reveal/conceal` `!important` | JS: inline `left/top`; visibility via stylesheet keyed on `data-state` | Constant: user style + z-index only; `bb-floating` class carries the hidden baseline |
| `data-state` open/closed (wrapper/content/trigger) | C# from `IsOpen` (`BbFloatingPortal.razor:405`, `BbSelectContent.razor:123`, `BbSelectTrigger.razor:17`, `BbPopoverContent.razor:196`, `BbDropdownMenuContent.razor:197`) | JS writes on open/close | Frozen `"closed"` |
| `data-side` | C# initial + JS on flips | JS only (already mostly true — `floating-open.js:110,153`) | Not rendered |
| Trigger `aria-expanded` | C# from `IsOpen` | JS | Frozen `"false"` |
| Popover trigger `pointer-events:none` when open (`BbPopoverTrigger.razor:22`; `BbButton.razor.cs:265`) | C# conditional | **Deleted** — JS open-only trigger semantics subsume it | Nothing |
| Item `data-focused` (hover/keyboard highlight; mouse hover = full C# re-render today, `BbSelectItem.razor:189-198`) | C# from `FocusedIndex` + JS during keyboard nav | JS only (`select.js setFocusedOption`, extended to delegated `mouseover`) | Not rendered |
| **Command item** `data-focused` / `aria-selected` (Combobox — separate implementation from Select: own `_isFocused` field + `OnFocusChanged` subscription; `aria-selected` here means **focus**, not selection; mouse hover = full C# re-render via `HandleMouseEnter` → `Context.SetFocusedIndex`, `BbCommandItem.razor:10-12,151-163`) | C# from `CommandContext` focused index | JS only (same `setFocusedOption` pattern, applied to the Command list in P3) | Not rendered |
| **Combobox item selection** (checkmark: C#-computed `opacity-100/opacity-0` SVG class + `aria-label="Selected"` in `BbCombobox.razor`'s `@foreach`) | C# from `Value` | JS via a new `data-bb-selected` marker; checkmark always-rendered, CSS-hidden keyed on `[data-bb-selected]` | Frozen from value-at-creation |
| Listbox `aria-activedescendant` (`BbSelectContent.razor:120`) | C# | JS (written by `setFocusedOption` using item ids) | Not rendered |
| Item `aria-selected` / `data-state=checked` / checkmark | C# `@if (IsSelected)` (Components `BbSelectItem.razor:21-26`) | JS; checkmark becomes **always-rendered, CSS-hidden** via `[data-state=unchecked]` selectors | Frozen from value-at-creation |
| Select trigger label (`BbSelectValue`) | C# from `Context.DisplayText` | JS writes `textContent` of `[data-bb-select-value]`; placeholder toggling via data attribute + CSS | Frozen initial snapshot |
| MultiSelect chips/badges + "+N more" + placeholder + clear button (`BbMultiSelect.razor:17-60`) | C# from `SelectedValues` | JS template cloning | Frozen initial snapshot + hidden `<template>` |
| Filtered item visibility + empty message (Combobox/MultiSelect) | C# re-render per keystroke | JS sets `hidden` per item; toggles `[data-bb-empty]` | All items rendered visible; empty message rendered hidden |
| Enter/exit animations | CSS keyed on C#-rendered `data-state`, racing JS `reveal()` `!important` | CSS keyed on **JS-written** `data-state`; `reveal/conceal` `!important` writes **retired** for JS-owned portals | Classes only |
| DropdownMenu `MatchTriggerWidth` width | JS size middleware + C# reproduces (`BbFloatingPortal.razor:469,531-539` `_matchedWidth`) | JS only; `_matchedWidth` reproduction **deleted** | Nothing |
| Trigger/item metadata (`data-bb-floating` config, `data-bb-trigger`, `data-bb-value-key`, `data-bb-search`) | n/a | — (JS reads) | **C# renders these** — data, constant per instance |
| The item list itself, infinite-scroll appends, disabled states | C# | C# (data authority; JS reads live DOM on every operation) | Normal rendering |

## Enforcement

bUnit tests per migrated component assert:
1. Frozen attributes render identically for `IsOpen=false` vs `IsOpen=true` C# state.
2. `data-bb-*` metadata is present.
3. No visibility/coordinates are rendered in `style`.

These tests are the contract's regression fence for every phase from P1 onward.

## Bridge contract (every `BbFloatingPortal` consumer)

`BbFloatingPortal` runs a bidirectional bridge (§2.4/§2.9). It fires `openPortalById`/`closePortalById` to JS **whenever its `IsOpen` parameter diverges from what JS last reflected** (`_jsOpenState`), and it raises `IsOpenChanged` when JS notifies an `openChanged`. This yields a hard requirement on consumers:

> **Any consumer that wires `IsOpenChanged` MUST drive its `IsOpen` (its context/open state) to match the notified value.** A JS-initiated close notifies `openChanged=false` → `IsOpenChanged(false)`; if the consumer does *not* set its `IsOpen` to false in response, the next render leaves `IsOpen=true` while `_jsOpenState=false`, and the bridge **re-fires `openPortalById`** — a reopen loop.

The portal sets `_jsOpenState` *before* raising `IsOpenChanged`, so a compliant consumer's resulting `IsOpen` change is absorbed by the echo-guard (no echo back to JS). Compliant consumers today: `BbSelectContent`/`BbPopoverContent`/`BbDropdownMenuContent` `OnPortalOpenChanged(open:false)` all call `Context.Close()`. Combobox/MultiSelect/DateRangePicker inherit this requirement when migrated (P3–P6). `BbFloatingPortalTests.NotifyOpenChangedRaisesIsOpenChangedAndEchoGuardSuppressesReBridge` is the regression fence: it asserts a close notify drives neither a `closePortalById` (no echo) nor a second `openPortalById` (no reopen loop).

## Structural-rendering rule (the recreation trap)

Freezing an *attribute* is not enough: a C# `@if` that conditionally **renders the whole element** destroys and recreates the DOM node (and every JS-written attribute on it) each time the condition flips — worse than an attribute-clobber. Two patterns violate this and MUST be converted in their migration phase:

1. **`@if (visibility)` wrappers on filterable items → always-render, JS toggles `hidden`.** Applies to `BbMultiSelectItem.razor:5` and `BbCommandItem.razor:6`.
2. **`@if (IsSelected)` structural checkmarks → always-render + CSS-hidden.** Same rule as the ownership table above.
3. **Unkeyed item lists.** `BbSelect.razor`/`BbMultiSelect.razor` render items via `@foreach` without `@key`. holmyv2 never reorders/shrinks `Options` mid-session, so this plan does not require adding `@key` — but any consumer whose `Options` can reorder or shrink mid-session (a future filtered/sortable Select) requires `@key`. Flag any such usage during migration.
4. **Frozen item text/label (P2).** `BbSelectItem` snapshots its display text at registration (`OnInitialized`) and renders it as both its own text and `data-bb-label` (the text JS writes into the trigger on selection). Same premise as the `@key` rule: a consumer whose item `Text`/`Value` **mutates after mount** would show stale text and a stale trigger label. holmyv2 loads `Options` once, so this is not a concern today — flag any consumer with mutable item text during migration.

## Primitives-only consumers

Primitives is unstyled by design and ships no auto-loaded CSS. Any headless consumer of `BbFloatingPortal` outside the Components bundle must include the closed/open baseline itself:

```css
.bb-floating[data-state=closed] { visibility: hidden; opacity: 0; pointer-events: none; position: fixed; top: -9999px; left: -9999px; }
.bb-floating[data-state=open] { visibility: visible; pointer-events: auto; }
```

Components consumers (including holmyv2) get this for free — it ships in `blazorblueprint-input.css` → `blazorblueprint.css`, the bundle every Components consumer already links.
