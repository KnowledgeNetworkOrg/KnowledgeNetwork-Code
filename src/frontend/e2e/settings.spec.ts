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
