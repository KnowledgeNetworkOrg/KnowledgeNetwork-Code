import type { Page } from '@playwright/test'
import type { ToolSettings } from '../src/api/settings'
import { readBoard, settings } from './support/data'
import { expect, test } from './support/test'

const NOT_READ = 'Not read yet. Save to read this board.'

const owners = (page: Page) => page.getByRole('textbox', { name: /^Owner/ })
const numbers = (page: Page) => page.getByRole('textbox', { name: /^Project number/ })
const blockTitle = (page: Page, number: number) =>
  page.getByRole('heading', { name: `Board ${number}`, exact: true })
const save = (page: Page) => page.getByRole('button', { name: 'Save', exact: true })

/** Settings as the server serves them with a second board already saved. */
function twoBoards() {
  const view = settings()
  view.settings.boards.push({
    board: { owner: 'beta', projectNumber: 7 },
    statusMapping: {
      runStarted: null,
      pullRequestOpened: null,
      pullRequestMerged: null,
      runFailed: null,
    },
  })
  view.boards.push(readBoard())
  return view
}

test('Adding a board and saving shows both boards, each read', async ({ page, app }) => {
  await app.open('/settings')

  await expect(blockTitle(page, 1)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Remove this board' })).toHaveCount(0)

  await page.getByRole('button', { name: 'Add a board' }).click()
  await expect(blockTitle(page, 2)).toBeVisible()
  await expect(page.getByText(NOT_READ)).toBeVisible()

  await owners(page).nth(1).fill('beta')
  await numbers(page).nth(1).fill('7')
  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()
  await expect(page.getByText(NOT_READ)).toHaveCount(0)
  await expect(page.getByText(/Read this board — 3 columns/)).toHaveCount(2)

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect((sent[0].body as ToolSettings).boards.map((one) => one.board)).toEqual([
    { owner: 'acme', projectNumber: 1 },
    { owner: 'beta', projectNumber: 7 },
  ])
})

test('Removing a board and saving leaves the other one', async ({ page, app }) => {
  app.answer('GET', '/api/settings', { json: twoBoards() })
  await app.open('/settings')

  await expect(blockTitle(page, 2)).toBeVisible()
  await page.getByRole('button', { name: 'Remove this board' }).first().click()

  await expect(blockTitle(page, 2)).toHaveCount(0)
  await expect(owners(page)).toHaveCount(1)
  await expect(owners(page).first()).toHaveValue('beta')
  await expect(page.getByRole('button', { name: 'Remove this board' })).toHaveCount(0)

  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()
  const sent = app.sent('PUT', '/api/settings')
  expect((sent[0].body as ToolSettings).boards.map((one) => one.board)).toEqual([
    { owner: 'beta', projectNumber: 7 },
  ])
})

test('A board whose number was edited says it is not read until it is saved', async ({ page, app }) => {
  // Its columns were read for the number that was saved, so they must not stay on screen under another.
  await app.open('/settings')
  await expect(page.getByText(/Read this board — 3 columns/)).toBeVisible()

  await numbers(page).first().fill('9')

  await expect(page.getByText(NOT_READ)).toBeVisible()
  await expect(page.getByText(/Read this board/)).toHaveCount(0)
})
