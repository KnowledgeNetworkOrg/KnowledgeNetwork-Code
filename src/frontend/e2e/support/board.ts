/**
 * Finding things on the board, and getting a card's popup open the way a keyboard does it.
 */
import { expect, type Locator, type Page } from '@playwright/test'
import { CARD_TITLE } from './data'

// The app's own intervals, repeated: importing the app's files would load React into Playwright.
/** `UNDO_MS`, in `UndoNotice`. */
export const UNDO_MS = 5_000
/** `REFRESH_MS`, in `BoardPage`. */
export const REFRESH_MS = 30_000
/** The runs poll while the board shows, in `App`. */
export const POLL_MS = 5_000
/** The runs poll while the Runs page shows, in `App`. */
export const RUNS_POLL_MS = 2_000

/** The card as the board draws it, until it is grown. */
export const face = (page: Page) => page.getByRole('button', { name: CARD_TITLE })

/** The card grown in its column, whose frame takes focus. */
export const grown = (page: Page) => page.locator('[data-open]')

/** The square that opens the popup, on a grown card: the second corner button, after minimize. */
export const maximize = (page: Page) => page.getByRole('button', { name: 'maximize', exact: true })

export const dialog = (page: Page) => page.getByRole('dialog')

export const column = (page: Page, name: string) =>
  page.locator('section').filter({ has: page.getByRole('heading', { name }) })

/** The same element when it, or something in it, has focus; nothing otherwise. */
export const holdsFocus = (page: Page, element: Locator) => element.and(page.locator(':focus-within'))

/**
 * Opens the card's popup with the keyboard: focus the card, Enter to grow it, then Tab past
 * minimize to the maximize square, Enter to press it. Not a click, because Safari gives a pressed
 * button no focus, which is the very thing the popup is meant to hand back.
 */
export async function openPopup(page: Page) {
  await face(page).focus()
  await page.keyboard.press('Enter')
  await expect(grown(page)).toBeFocused()

  await page.keyboard.press('Tab')
  await page.keyboard.press('Tab')
  await expect(maximize(page)).toBeFocused()

  await page.keyboard.press('Enter')
  await expect(dialog(page)).toBeVisible()
}
