import type { Page } from '@playwright/test'
import { readBoard, settings } from './support/data'
import { expect, test } from './support/test'

const save = (page: Page) => page.getByRole('button', { name: 'Save', exact: true })
const projectHeading = (page: Page, name: string) =>
  page.getByRole('heading', { name, exact: true })

test('The projects are read-only and name the file their board comes from', async ({ page, app }) => {
  await app.open('/settings')

  await expect(projectHeading(page, 'acme / A project (#1)')).toBeVisible()
  await expect(page.getByText('C:/kn/one/.kncode/settings.json')).toBeVisible()
  await expect(page.getByText('acme/one')).toBeVisible()

  // Nothing here edits a board: it belongs to the project's committed file.
  await expect(page.getByRole('textbox', { name: /^Owner/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Remove this board' })).toHaveCount(0)
})

test('A board that cannot be read is headed by its owner and number', async ({ page, app }) => {
  const view = settings()
  view.projects = [
    readBoard({
      key: 'beta #7',
      owner: 'beta',
      number: 7,
      title: null,
      sharedFile: 'C:/kn/two/.kncode/settings.json',
      availableStatuses: [],
      boardError: 'beta cannot be reached',
      statusMapping: null,
    }),
  ]
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  await expect(projectHeading(page, 'beta #7')).toBeVisible()
  await expect(page.getByText('beta cannot be reached')).toBeVisible()
})

test('Adding a project path and saving shows a second block', async ({ page, app }) => {
  await app.open('/settings')

  await expect(projectHeading(page, 'acme / A project (#1)')).toBeVisible()

  await page.getByRole('button', { name: 'Add a project' }).click()
  await page.getByRole('textbox', { name: 'Project 2 checkout' }).fill('C:/kn/two')
  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()
  await expect(projectHeading(page, 'acme / A project (#2)')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect((sent[0].body as { computer: { homeRepositories: string[] } }).computer.homeRepositories).toEqual([
    'C:/kn/one',
    'C:/kn/two',
  ])
})

test('The branch picker narrows the list and takes a pick from the keyboard', async ({ page, app }) => {
  await app.open('/settings')

  await page.getByRole('button', { name: 'main (default)' }).click()

  const search = page.getByRole('combobox', { name: 'Search branches' })
  await expect(search).toBeFocused()

  await search.fill('rel')
  await page.clock.runFor(300)
  await expect(page.getByRole('option', { name: 'release' })).toBeVisible()
  await expect(page.getByRole('option', { name: 'main' })).toHaveCount(0)

  await search.press('ArrowDown')
  await search.press('Enter')

  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { computer: { pickedBranches: { path: string; branch: string }[] } }).computer
      .pickedBranches,
  ).toEqual([{ path: 'C:/kn/one', branch: 'release' }])
})

test('A branch list GitHub cut short ends by asking to type more', async ({ page, app }) => {
  app.answer('GET', '/api/settings/branches', {
    json: { defaultBranch: 'main', branches: ['main', 'release'], more: true },
  })
  await app.open('/settings')

  await page.getByRole('button', { name: 'main (default)' }).click()
  await page.clock.runFor(300)

  await expect(page.getByRole('option', { name: 'release' })).toBeVisible()
  await expect(page.getByText('Type to narrow the list.')).toBeVisible()
})

test('Picking the default branch over a saved pick shows the default at once', async ({ page, app }) => {
  const view = settings()
  view.settings.computer.pickedBranches = [{ path: 'C:/kn/one', branch: 'release' }]
  view.projects[0] = { ...view.projects[0], branch: 'release' }
  app.answer('GET', '/api/settings', { json: view })
  await app.open('/settings')

  await page.getByRole('button', { name: 'release' }).click()
  await page.clock.runFor(300)
  await page.getByRole('option', { name: 'main' }).click()

  await expect(page.getByRole('button', { name: 'main (default)' })).toBeVisible()
  await expect(save(page)).toBeEnabled()
})

test('The first-start panel shows an old board with its file text', async ({ page, app }) => {
  const view = settings()
  view.oldBoards = [
    {
      board: 'acme #1',
      settingsText: '{ "Board": { "Owner": "acme", "ProjectNumber": 1 } }',
      projectPath: 'C:/kn/one',
      advice: null,
    },
  ]
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  await expect(
    page.getByRole('heading', { name: 'Boards from your old settings file', exact: true }),
  ).toBeVisible()
  await expect(page.getByRole('heading', { name: 'acme #1', exact: true })).toBeVisible()
  await expect(page.getByText('{ "Board": { "Owner": "acme", "ProjectNumber": 1 } }')).toBeVisible()
})
