import { type Page, type Locator, expect } from '@playwright/test';

/**
 * Simulated interop latency the Demo.Server runs with (mirrors playwright.config.ts). A blocking
 * .NET->JS round trip cannot complete faster than this, so a visual that lands under `deadlineMs`
 * is provably JS-owned (0 blocking round trips).
 */
export const latencyMs = Number(process.env.BB_E2E_LATENCY_MS ?? 700);

/**
 * The timing deadline for a "0 blocking round trip" assertion: comfortably below `latencyMs` (so a
 * genuine round trip would blow it) yet well above the few-ms a JS-owned DOM write takes (so a slow
 * CI machine still passes). Only meaningful for interactions with no built-in delay — Tooltip *open*
 * carries a JS show-delay, so it is proven via its (delay-free) *close* instead.
 */
export const deadlineMs = Math.max(250, Math.floor(latencyMs * 0.6));

/**
 * Navigates and waits for the interactive circuit to be up. Floating portals are rendered by the
 * PortalHost only AFTER the circuit connects (they register in OnAfterRenderAsync, not in prerender),
 * so the presence of a `[data-portal-content]` wrapper is a reliable "circuit connected + engine
 * module loaded" signal — no arbitrary sleep.
 */
export async function gotoInteractive(page: Page, path: string): Promise<void> {
  await page.goto(path, { waitUntil: 'domcontentloaded' });
  // Portals render only after the circuit connects (register in OnAfterRenderAsync, not prerender).
  await page.locator('[data-portal-content]').first().waitFor({ state: 'attached', timeout: 45_000 });
  // ...but the delegated engine's listeners install a bit later still — the manager module is imported
  // via a latency-delayed interop, so under high SimulatedInteropLatencyMs a click fired the instant a
  // portal appears would be dropped (no listener yet). Wait for the engine's readiness beacon so every
  // measured interaction lands on a live engine.
  await page.waitForFunction(
    () => (window as unknown as { __bbFloatingManagerReady?: boolean }).__bbFloatingManagerReady === true,
    undefined,
    { timeout: 45_000 },
  );
}

/** Resolves the portal wrapper a trigger controls, from its click or hover marker. */
export function portalFor(page: Page, trigger: Locator, attr: 'data-bb-trigger' | 'data-bb-trigger-hover') {
  return trigger.getAttribute(attr).then((id) => {
    if (!id) {
      throw new Error(`trigger is missing ${attr}`);
    }
    return page.locator(`#${cssEscapeId(id)}`);
  });
}

/** A portal id is a valid HTML id but can contain characters CSS treats specially; escape for `#id`. */
function cssEscapeId(id: string): string {
  return id.replace(/([^\w-])/g, '\\$1');
}

/**
 * Clicks `trigger` and asserts the controlled portal reaches `data-state=open` within `deadlineMs`
 * — the core 0-RTT proof: under the large simulated latency a server-blocked open could not.
 */
export async function expectOpensInstantly(trigger: Locator, portal: Locator): Promise<number> {
  await expect(portal).toHaveAttribute('data-state', 'closed');
  const started = Date.now();
  await trigger.click();
  await expect(portal).toHaveAttribute('data-state', 'open');
  const elapsed = Date.now() - started;
  expect(elapsed, `open took ${elapsed}ms — must be < ${deadlineMs}ms (latency ${latencyMs}ms) to be 0-RTT`).toBeLessThan(deadlineMs);
  return elapsed;
}

/**
 * Asserts a purely-visual DOM change (e.g. an item's hover highlight) lands within `deadlineMs` of
 * the action — the timing proof that it is JS-owned. Under the large simulated latency a change that
 * required a server round trip could not.
 *
 * Note on measuring "0 interop" directly: Blazor Server's circuit frames are a binary protocol, so
 * substring-sniffing the WebSocket for hub method names is unreliable (it silently matches nothing).
 * The timing gate under high latency is the robust signal we use instead; the exact
 * per-interaction interop *count* is verified separately via the server-side InteropLatencyHubFilter
 * log in the manual gate (MANUAL_TEST.md).
 */
export async function timeUntil(action: () => Promise<void>): Promise<number> {
  const started = Date.now();
  await action();
  return Date.now() - started;
}

/** Small settle used to let a fire-and-forget notify land before the next step. */
export async function quiet(page: Page, ms = 250): Promise<void> {
  await page.waitForTimeout(ms);
}
