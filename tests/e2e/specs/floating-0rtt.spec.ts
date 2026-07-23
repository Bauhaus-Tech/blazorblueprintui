import { test, expect, type Page } from '@playwright/test';
import {
  gotoInteractive,
  portalFor,
  expectOpensInstantly,
  timeUntil,
  deadlineMs,
  latencyMs,
} from '../helpers/floating';

// PLAN-JS-0-RTT.md P7: prove every visual interaction on the shared floating engine is instant —
// 0 blocking server round trips — under a large simulated interop latency, and that the engine
// never blinks. The whole suite runs against Demo.Server with SimulatedInteropLatencyMs set high
// (see playwright.config.ts); the timing assertions are only meaningful because a real round trip
// could not beat that latency.

test.describe(`floating engine is 0-RTT (latency=${latencyMs}ms, deadline=${deadlineMs}ms)`, () => {
  test('Select opens instantly and toggles closed instantly', async ({ page }) => {
    await gotoInteractive(page, '/components/select');
    const trigger = page.locator('[data-bb-trigger^="select-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');

    await expectOpensInstantly(trigger, portal);

    // Toggle-close on a second trigger click is JS-owned too.
    const started = Date.now();
    await trigger.click();
    await expect(portal).toHaveAttribute('data-state', 'closed');
    expect(Date.now() - started).toBeLessThan(deadlineMs);
  });

  test('Popover opens instantly', async ({ page }) => {
    await gotoInteractive(page, '/components/popover');
    const trigger = page.locator('[data-bb-trigger^="popover-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');
    await expectOpensInstantly(trigger, portal);
  });

  test('DropdownMenu opens instantly and Escape closes instantly', async ({ page }) => {
    await gotoInteractive(page, '/components/dropdown-menu');
    const trigger = page.locator('[data-bb-trigger^="dropdown-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');

    await expectOpensInstantly(trigger, portal);

    const started = Date.now();
    await page.keyboard.press('Escape');
    await expect(portal).toHaveAttribute('data-state', 'closed');
    expect(Date.now() - started).toBeLessThan(deadlineMs);
  });

  test('Select item hover-highlight moves instantly (JS-owned, no round trip)', async ({ page }) => {
    await gotoInteractive(page, '/components/select');
    const trigger = page.locator('[data-bb-trigger^="select-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');
    await expectOpensInstantly(trigger, portal);

    const options = portal.locator('[role="option"]');
    const n = Math.min(4, await options.count());
    // Each hover moves the visual focus within the deadline — a per-hover server re-render (the old
    // behavior) could not beat the latency. In P1d the Blazor @onmouseenter was deleted, so this is
    // pure JS.
    for (let i = 0; i < n; i++) {
      const elapsed = await timeUntil(async () => {
        await options.nth(i).hover();
        await expect(options.nth(i)).toHaveAttribute('data-focused', 'true');
      });
      expect(elapsed, `hover highlight took ${elapsed}ms — must be < ${deadlineMs}ms`).toBeLessThan(deadlineMs);
    }
  });

  test('Select selection updates the trigger label instantly and closes', async ({ page }) => {
    await gotoInteractive(page, '/components/select');
    const trigger = page.locator('[data-bb-trigger^="select-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');
    await expectOpensInstantly(trigger, portal);

    const option = portal.locator('[role="option"]').first();
    const valueSpan = trigger.locator('[data-bb-select-value]');

    const elapsed = await timeUntil(async () => {
      await option.click();
      // The label is JS-written on click, before any server round trip: the placeholder flag flips
      // and the text becomes the option's label — both without a round trip.
      await expect(valueSpan).toHaveAttribute('data-bb-placeholder-shown', 'false');
    });
    expect(elapsed, 'trigger label must update within one frame, not a round trip').toBeLessThan(deadlineMs);
    // closeOnSelect is JS-owned too.
    await expect(portal).toHaveAttribute('data-state', 'closed');
  });

  test('Tooltip shows on hover and hides instantly on leave (delay-free hide is JS-owned)', async ({ page }) => {
    await gotoInteractive(page, '/components/tooltip');
    // A standalone (non-composite) hover trigger.
    const trigger = page.locator('[data-bb-trigger-hover]:not([data-bb-trigger])').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger-hover');

    await expect(portal).toHaveAttribute('data-state', 'closed');
    await trigger.hover();
    await expect(portal).toHaveAttribute('data-state', 'open'); // appears after the JS show-delay

    // Hide has no delay (HideDelay=0) and is JS-owned, so leaving hides it well under one round trip.
    const started = Date.now();
    await page.mouse.move(0, 0);
    await expect(portal).toHaveAttribute('data-state', 'closed');
    expect(Date.now() - started, 'tooltip hide must be instant, not a round trip').toBeLessThan(deadlineMs);
  });

  test('Composite trigger: hover shows tooltip AND click opens menu, independently', async ({ page }) => {
    await gotoInteractive(page, '/components/tooltip');
    // The one element that is BOTH a tooltip hover trigger and a DropdownMenu click trigger.
    const composite = page.locator('button[data-bb-trigger][data-bb-trigger-hover]').first();
    await expect(composite).toHaveCount(1);

    const tooltip = await portalFor(page, composite, 'data-bb-trigger-hover');
    const menu = await portalFor(page, composite, 'data-bb-trigger');

    // Hover: tooltip opens, menu stays closed.
    await composite.hover();
    await expect(tooltip).toHaveAttribute('data-state', 'open');
    await expect(menu).toHaveAttribute('data-state', 'closed');

    // Click: menu opens (independently of the tooltip).
    await expectOpensInstantly(composite, menu);
    await page.keyboard.press('Escape');
    await expect(menu).toHaveAttribute('data-state', 'closed');
  });

  test('Hovering a lower option moves the highlight but does NOT auto-scroll the list (b2)', async ({ page }) => {
    await gotoInteractive(page, '/components/combobox');
    // The country combobox has a long, scrollable list.
    const trigger = page.locator('button[data-bb-trigger]', { hasText: 'Select country' }).first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');
    await expectOpensInstantly(trigger, portal);

    const outcome = await portal.evaluate((wrapper: HTMLElement) => {
      const options = Array.from(wrapper.querySelectorAll<HTMLElement>('[role="option"]'));
      if (options.length === 0) {
        return { ok: false, reason: 'no options' };
      }
      // The option's scrollable ancestor.
      let sc: HTMLElement | null = options[0].parentElement;
      while (sc && sc.scrollHeight <= sc.clientHeight) {
        sc = sc.parentElement;
      }
      if (!sc) {
        return { ok: false, reason: 'list does not overflow (not scrollable)' };
      }
      sc.scrollTop = 0;
      const scBottom = sc.getBoundingClientRect().bottom;
      // An option straddling / below the bottom fold — hovering it used to scroll the list up to reveal it.
      const belowFold = options.find((o) => o.getBoundingClientRect().bottom > scBottom + 5);
      if (!belowFold) {
        return { ok: false, reason: 'no below-fold option' };
      }
      belowFold.dispatchEvent(new MouseEvent('mouseover', { bubbles: true }));
      // scrollIntoContainerView sets scrollTop synchronously, so this reads the post-hover state.
      return { ok: true, scrollTop: sc.scrollTop, focused: belowFold.getAttribute('data-focused') };
    });

    expect(outcome.ok, `precondition: ${outcome.reason}`).toBe(true);
    // Hover still moves the visual highlight...
    expect(outcome.focused).toBe('true');
    // ...but the list must NOT auto-scroll under the pointer.
    expect(outcome.scrollTop, 'hovering an option must not auto-scroll the list').toBe(0);
  });

  test('Opening never blinks: 8 open/close cycles write data-state exactly once per transition', async ({ page }) => {
    await gotoInteractive(page, '/components/select');
    const trigger = page.locator('[data-bb-trigger^="select-portal"]').first();
    const portal = await portalFor(page, trigger, 'data-bb-trigger');
    await portal.waitFor({ state: 'attached' });

    // Record every data-state the wrapper takes, from now on — evaluate on the resolved element so
    // there is no id-lookup race.
    await portal.evaluate((el) => {
      const w = window as unknown as { __bbStates: (string | null)[] };
      w.__bbStates = [el.getAttribute('data-state')];
      new MutationObserver(() => w.__bbStates.push(el.getAttribute('data-state'))).observe(el, {
        attributes: true,
        attributeFilter: ['data-state'],
      });
    });

    for (let i = 0; i < 8; i++) {
      await trigger.click();
      await expect(portal).toHaveAttribute('data-state', 'open');
      await trigger.click();
      await expect(portal).toHaveAttribute('data-state', 'closed');
    }

    const states = await page.evaluate(() => (window as unknown as { __bbStates: string[] }).__bbStates);
    // A clean run is: closed, then (open, closed) x8 = 17 entries, strictly alternating. Any extra
    // entry is a redundant write — the two-authority double-paint (blink) this architecture removes.
    expect(states, `data-state sequence had a bounce/double-write: ${states.join(',')}`).toHaveLength(17);
    for (let i = 1; i < states.length; i++) {
      expect(states[i], `consecutive duplicate at ${i}: ${states.join(',')}`).not.toBe(states[i - 1]);
    }
  });
});

// Guard against the harness silently measuring nothing (e.g. a route/selector drift): every spec
// above depends on the interactive circuit being reachable.
test('sanity: the demo circuit becomes interactive', async ({ page }: { page: Page }) => {
  await gotoInteractive(page, '/components/select');
  await expect(page.locator('[data-bb-trigger^="select-portal"]').first()).toBeVisible();
});
