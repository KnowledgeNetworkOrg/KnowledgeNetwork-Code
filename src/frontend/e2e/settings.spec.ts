import type { Page } from '@playwright/test'
import { agents, projectProfile, readBoard, settings } from './support/data'
import { expect, test } from './support/test'

const save = (page: Page) => page.getByRole('button', { name: 'Save', exact: true })
const projectHeading = (page: Page, name: string) =>
  page.getByRole('heading', { name, exact: true })

test('A text field names itself and describes its hint once', async ({ page, app }) => {
  await app.open('/settings')

  const name = page.getByRole('textbox', { name: 'Name', exact: true })
  await expect(name).toHaveAccessibleName('Name')
  await expect(name).toHaveAccessibleDescription(/The name this computer is known by\./)
})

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

test('Switching a project’s profile shows the new name and its rows', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = {
    ...view.projects[0],
    profile: projectProfile({ profiles: ['team', 'mine', 'default'] }),
  }
  app.answer('GET', '/api/settings', { json: view })

  const chosen = projectProfile({
    activeProfile: 'mine',
    profiles: ['team', 'mine', 'default'],
    values: [
      { key: 'Level', value: 'Strict', source: 'Profile', profileValue: null },
      { key: 'Writer', value: 'claude', source: 'Profile', profileValue: null },
    ],
  })
  app.answer('PUT', '/api/projects/acme/1/active-profile', { json: chosen })
  app.answer('GET', '/api/projects/acme/1', { json: chosen })

  await app.open('/settings')

  const menu = page.getByLabel('Active profile for acme #1')
  await expect(menu).toHaveValue('team')
  await menu.selectOption('mine')

  await expect(menu).toHaveValue('mine')
  await expect(page.getByText(/Active profile:/)).toContainText('mine')
  await expect(page.getByText(/Strict from the profile/)).toBeVisible()

  expect(app.sent('PUT', '/api/projects/acme/1/active-profile')[0].body).toEqual({ name: 'mine' })
})

test('Use the team’s default removes the person’s choice', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = {
    ...view.projects[0],
    profile: projectProfile({
      activeProfile: 'mine',
      activeProfileFrom: 'your choice',
      profiles: ['team', 'mine', 'default'],
    }),
  }
  app.answer('GET', '/api/settings', { json: view })
  const cleared = projectProfile({
    activeProfile: 'team',
    activeProfileFrom: "the team's default",
    profiles: ['team', 'default'],
  })
  app.answer('DELETE', '/api/projects/acme/1/active-profile', { json: cleared })
  app.answer('GET', '/api/projects/acme/1', { json: cleared })

  await app.open('/settings')

  await page.getByLabel('Active profile for acme #1').selectOption('')

  await expect(page.getByText(/Active profile:/)).toContainText('team')
  await expect(page.getByText("— the team's default")).toBeVisible()
  expect(app.sent('DELETE', '/api/projects/acme/1/active-profile')).toHaveLength(1)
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

test('A compaction point is saved against the agent it belongs to', async ({ page, app }) => {
  await app.open('/settings')

  const claude = page.getByLabel('Claude Code compaction point')
  await expect(claude).toHaveValue('0')
  await expect(claude).toHaveAccessibleDescription(/Claude caps this/)
  await expect(page.getByRole('button', { name: 'Saved', exact: true })).toBeDisabled()

  const points = await claude.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(points).toEqual(['0', '100000', '200000', '400000', '600000', '1000000'])

  await claude.selectOption('200000')
  await expect(save(page)).toBeEnabled()
  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()
  await expect(claude).toHaveValue('200000')

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect(
    (sent[0].body as { harnesses: { compactAt: Record<string, number> } }).harnesses.compactAt,
  ).toEqual({ claude: 200000 })
})

test('Choosing Auto removes a saved compaction point', async ({ page, app }) => {
  const view = settings()
  view.settings.harnesses.compactAt = { claude: 200000 }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  const claude = page.getByLabel('Claude Code compaction point')
  await expect(claude).toHaveValue('200000')

  await claude.selectOption('0')
  await expect(save(page)).toBeEnabled()
  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()
  await expect(claude).toHaveValue('0')

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect(
    (sent[0].body as { harnesses: { compactAt: Record<string, number> } }).harnesses.compactAt,
  ).toEqual({})
})

test('A saved compaction point the page does not offer is still shown', async ({ page, app }) => {
  const view = settings()
  view.settings.harnesses.compactAt = { claude: 300000 }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  const claude = page.getByLabel('Claude Code compaction point')
  await expect(claude).toHaveValue('300000')

  const points = await claude.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(points).toEqual(['0', '100000', '200000', '300000', '400000', '600000', '1000000'])

  await page.getByRole('textbox', { name: 'Name', exact: true }).fill('proof')
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { harnesses: { compactAt: Record<string, number> } }).harnesses.compactAt,
  ).toEqual({ claude: 300000 })
})

test('A saved compaction point written in another case is one agent row and keeps its spelling', async ({
  page,
  app,
}) => {
  const view = settings()
  view.settings.harnesses.compactAt = { Claude: 200000, opencode: 400000 }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  const claude = page.getByLabel('Claude Code compaction point')

  await expect(claude).toHaveCount(1)
  await expect(claude).toHaveValue('200000')

  await claude.selectOption('400000')
  await expect(save(page)).toBeEnabled()
  await claude.selectOption('200000')
  await expect(page.getByRole('button', { name: 'Saved', exact: true })).toBeDisabled()

  await claude.selectOption('0')
  await expect(save(page)).toBeEnabled()
  await claude.selectOption('200000')
  await expect(page.getByRole('button', { name: 'Saved', exact: true })).toBeDisabled()

  await claude.selectOption('400000')
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { harnesses: { compactAt: Record<string, number> } }).harnesses.compactAt,
  ).toEqual({ Claude: 400000, opencode: 400000 })
})

test('When the agents cannot be read, the usual rows and saved points remain', async ({ page, app }) => {
  const view = settings()
  view.settings.harnesses.compactAt = { third: 400000 }
  app.answer('GET', '/api/settings', { json: view })
  app.answer('GET', '/api/agents', { status: 500, json: { error: 'agents are unavailable' } })

  await app.open('/settings')

  await expect(page.getByText('The agents could not be read.')).toBeVisible()
  await expect(page.getByLabel('Claude Code compaction point')).toHaveValue('0')
  await expect(page.getByLabel('opencode compaction point')).toHaveValue('0')
  await expect(page.getByLabel('third compaction point')).toHaveValue('400000')
  await expect(page.getByLabel('third compaction point')).toHaveAccessibleDescription(
    /Leave Auto for the agent's own choice\./,
  )
})

test('A saved point with no agent says no agent reads it', async ({ page, app }) => {
  const view = settings()
  view.settings.harnesses.compactAt = { third: 400000 }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings')

  await expect(page.getByLabel('third compaction point')).toHaveAccessibleDescription(
    /No agent this tool knows reads this point\./,
  )
})

test('An unavailable agent is marked beside its compaction point', async ({ page, app }) => {
  const entries = agents()
  entries[1] = {
    ...entries[1],
    available: false,
    unavailableReason: 'opencode is not installed',
    models: [],
  }
  app.answer('GET', '/api/agents', { json: entries })

  await app.open('/settings')

  await expect(page.getByLabel('opencode compaction point')).toHaveAccessibleDescription(
    /Not available: opencode is not installed\./,
  )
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
