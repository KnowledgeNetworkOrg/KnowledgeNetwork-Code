import { defineConfig, devices } from '@playwright/test'

const ORIGIN = 'http://localhost:4173'

// Safari is a later `webkit` project here, with no change to the tests: nothing in e2e/ may use
// what only one engine has.
export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  // Four browsers at once, not Playwright's default of half the cores: a run's Check runs this
  // suite beside the .NET tests and other runs, and with eight browsers a starved Firefox missed
  // the 30 s timeout closing its context, on tests that pass alone (#817's run, PR #854).
  workers: 4,
  forbidOnly: true,
  retries: 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: ORIGIN,
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
    { name: 'firefox', use: { ...devices['Desktop Firefox'] } },
  ],
  // One built app, served once for every worker. `test:browser` builds it first.
  webServer: {
    command: 'npm run preview -- --port 4173 --strictPort',
    url: ORIGIN,
    reuseExistingServer: true,
  },
})
