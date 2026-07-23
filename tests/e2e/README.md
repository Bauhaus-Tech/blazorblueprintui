# Floating-engine e2e (Playwright) — PLAN-JS-0-RTT.md P7

Proves the JS-owned floating engine is **0 blocking server round trips** for every visual
interaction (open / close / hover-highlight / selection / Tooltip / composite trigger) and that it
**never blinks**, driving the real Demo.Server over an Interactive Server circuit.

## How it measures "0 RTT"

The suite runs Demo.Server with a **large simulated interop latency** (`SimulatedInteropLatencyMs`,
injected by `InteropLatencyHubFilter` on the return leg of every server-initiated JS call). A
blocking `.NET→JS` round trip therefore cannot complete faster than that latency, so any visual that
lands well under it is provably JS-owned. Two signals:

- **Timing** (primary): each interaction's DOM result must appear within `deadlineMs` (≈60 % of the
  latency) — a genuine round trip would blow the deadline. Tooltip *open* carries a JS show-delay, so
  it is proven via its delay-free *close* instead.
- **WebSocket interop-frame counting** (corroborating): a pure hover-highlight causes **zero**
  server↔client interop frames; a selection sends exactly one fire-and-forget value notify.

## Run it

```bash
cd tests/e2e
npm install
npm run install-browser        # one-time: downloads Chromium (needs network)
npm test                       # boots Demo.Server (Release) itself, runs the suite
```

Config knobs (env): `BB_E2E_LATENCY_MS` (default 700), `BB_E2E_PORT` (default 7172). The Playwright
`webServer` block builds+runs Demo.Server automatically; set `reuseExistingServer` behaviour via
`CI`. Reports: `npm run report`.

## Files
- `playwright.config.ts` — one Chromium project, serial (single circuit), auto-starts Demo.Server.
- `helpers/floating.ts` — circuit-ready wait, timing gate, interop-frame recorder.
- `specs/floating-0rtt.spec.ts` — the assertions.

## Scope
Deterministic 0-RTT + no-blink on the shared engine. It does **not** replace the manual matrix
(`MANUAL_TEST.md §P1–§P6d`) on Wasm/Auto hosts, nor the staging deploy.
