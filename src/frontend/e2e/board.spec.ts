import type { Page } from '@playwright/test'
import { UNDO_MS, face, grown } from './support/board'
import { expect, test } from './support/test'

// Press ▶ run on the card, then Start in the panel that opens where the card was.
async function startFromBoard(page: Page) {
  await face(page).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Start', exact: true }).click()
}

const startNotice = (page: Page) => page.getByRole('status').filter({ hasText: 'Started #101' })

test('Pressing ▶ run shows the undo notice, and undo inside the five seconds sends no start', async ({
  page,
  app,
}) => {
  // The notice is the one chance to take a start back, so a start sent anyway is a run nobody wanted.
  await app.open()
  await startFromBoard(page)

  await expect(startNotice(page)).toContainText('Started #101 with claude.')

  await page.clock.runFor(UNDO_MS - 2_000)
  await page.getByRole('button', { name: 'undo' }).click()
  await expect(startNotice(page)).toBeHidden()

  await page.clock.runFor(UNDO_MS * 2)
  await app.settle()

  expect(app.sent('POST', '/api/runs')).toEqual([])
})

test('Pressing ▶ run sends the start once the five seconds are up', async ({ page, app }) => {
  // Undo costs nothing only because nothing is sent until the notice lets go, and it has to let go.
  await app.open()
  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()

  await page.clock.runFor(UNDO_MS - 100)
  await app.settle()
  expect(app.sent('POST', '/api/runs'), 'A start sent before the five seconds were up').toEqual([])

  // The expiry is a timer set as the countdown ends, so it takes a step or two past the five seconds.
  for (let past = -100; app.sent('POST', '/api/runs').length === 0 && past < 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  expect(app.sent('POST', '/api/runs'), 'No start within half a second of the five').toHaveLength(1)
  await expect(startNotice(page)).toBeHidden()
})

test('Esc on a grown card shrinks it, and focus returns to its face', async ({ page, app }) => {
  // A card grown from the keyboard has to shrink back to where Tab and the arrow keys start from.
  await app.open()
  await face(page).focus()
  await page.keyboard.press('Enter')
  await expect(grown(page)).toBeFocused()

  await page.keyboard.press('Escape')

  await expect(grown(page)).toHaveCount(0)
  await expect(face(page)).toBeFocused()
})
