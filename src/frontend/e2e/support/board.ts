/**
 * Finding things on the board, and getting a card's popup open the way a keyboard does it.
 */
import { expect, type Locator, type Page } from '@playwright/test'
import { CARD_TITLE } from './data'

// The app's own intervals, repeated: importing the app's files would load React into Playwright.
/** `UNDO_MS`, in `UndoNotice`. */
export const UNDO_MS = 5_000
/** `REFRESH_MS`, in `useBoardRead`. */
export const REFRESH_MS = 30_000
/** The runs poll while the board shows, in `App`. */
export const POLL_MS = 5_000

/** The card as the board draws it, until it is grown. */
export const face = (page: Page) => page.getByRole('button', { name: CARD_TITLE })

/** The card grown in its column, whose frame takes focus. */
export const grown = (page: Page) => page.locator('[data-open]')

/** The open pill in a grown card's foot: the quiet button that opens the popup. */
export const openButton = (page: Page) => page.getByRole('button', { name: 'open', exact: true })

export const dialog = (page: Page) => page.getByRole('dialog')

export const column = (page: Page, name: string) =>
  page.locator('section').filter({ has: page.getByRole('heading', { name }) })

/** The same element when it, or something in it, has focus; nothing otherwise. */
export const holdsFocus = (page: Page, element: Locator) => element.and(page.locator(':focus-within'))

/**
 * Opens the card's popup with the keyboard: focus the card, Enter to grow it, then focus the open
 * pill in its foot and Enter to press it. Not a click, because Safari gives a pressed button no
 * focus, which is the very thing the popup is meant to hand back.
 */
export async function openPopup(page: Page) {
  await face(page).focus()
  await page.keyboard.press('Enter')
  await expect(grown(page)).toBeFocused()

  await openButton(page).focus()
  await page.keyboard.press('Enter')
  await expect(dialog(page)).toBeVisible()
}
