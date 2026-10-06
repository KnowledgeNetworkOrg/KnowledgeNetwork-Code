import { defineConfig, devices } from '@playwright/test'

const ORIGIN = 'http://localhost:4173'

// Safari is a later `webkit` project here, with no change to the tests: nothing in e2e/ may use
// what only one engine has.
export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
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
