import { defineConfig } from 'vitest/config'

// Unit tests, for code that runs without a page; the browser tests are Playwright's, in e2e/.
export default defineConfig({
  test: {
    environment: 'node',
    include: ['src/**/*.test.{ts,tsx}'],
  },
})
