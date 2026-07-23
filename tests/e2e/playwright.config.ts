import { defineConfig, devices } from '@playwright/test';

// The floating engine's whole premise (PLAN-JS-0-RTT.md) is that a visual interaction never blocks
// on the server. We prove that by running Demo.Server with a *large* simulated interop latency: a
// blocking .NET->JS round trip cannot complete faster than that latency, so any interaction that
// still lands well under it is provably JS-owned (0 blocking round trips). The latency is injected
// by InteropLatencyHubFilter on EndInvokeJSFromDotNet (the return leg of every server-initiated JS
// call). Startup pays this latency on each init interop leg, hence the generous webServer timeout.
const LATENCY_MS = Number(process.env.BB_E2E_LATENCY_MS ?? 700);
const PORT = Number(process.env.BB_E2E_PORT ?? 7172);

export default defineConfig({
  testDir: './specs',
  fullyParallel: false, // one Demo.Server circuit; keep interactions serial for clean frame counts
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : [['list'], ['html', { open: 'never' }]],
  timeout: 60_000,
  expect: { timeout: 15_000 },
  use: {
    baseURL: `http://localhost:${PORT}`,
    trace: 'on-first-retry',
    // Deadline used by the timing assertions: a visual that lands under this is provably not a
    // blocking round trip (LATENCY_MS). Kept a comfortable margin below LATENCY_MS so a slow CI
    // machine still passes on a genuinely JS-owned interaction.
    actionTimeout: 15_000,
  },
  metadata: { latencyMs: LATENCY_MS },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    // The Demo.Server binds :7172 from its own config regardless of ASPNETCORE_URLS. It MUST run in
    // the Development environment: static web assets from referenced projects (the Primitives JS
    // engine at _content/BlazorBlueprint.Primitives/…) are only served when `UseStaticWebAssets()`
    // runs, which WebApplication does automatically only in Development. Under Production (the default
    // with --no-launch-profile) those assets 404 and the floating engine never loads.
    command:
      'dotnet run --project ../../demos/BlazorBlueprint.Demo.Server/BlazorBlueprint.Demo.Server.csproj --no-launch-profile',
    url: `http://localhost:${PORT}`,
    reuseExistingServer: !process.env.CI,
    timeout: 180_000,
    env: {
      ASPNETCORE_ENVIRONMENT: 'Development',
      SimulatedInteropLatencyMs: String(LATENCY_MS),
    },
    stdout: 'pipe',
    stderr: 'pipe',
  },
});
