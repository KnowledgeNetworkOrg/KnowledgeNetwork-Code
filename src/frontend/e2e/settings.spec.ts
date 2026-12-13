import type { Page } from '@playwright/test'
import { face, openProjectMenu, projectRow } from './support/board'
import {
  agents,
  ownRunProfile,
  projectProfile,
  readBoard,
  runProfileValues,
  runProfiles,
  settings,
} from './support/data'
import { expect, test } from './support/test'

const save = (page: Page) => page.getByRole('button', { name: 'Save', exact: true })
const settingsHeading = (page: Page) => page.getByRole('heading', { name: 'Settings', exact: true })
const toSettings = (page: Page) => page.getByRole('link', { name: 'Settings', exact: true }).click()
const projectHeading = (page: Page, name: string) =>
  page.getByRole('heading', { name, exact: true })
const tab = (page: Page, name: string) => page.getByRole('tab', { name, exact: true })
const atProject = (path = 'C:/kn/one') =>
  `/settings?${new URLSearchParams({ tab: 'project', path }).toString()}`

test('A text field names itself and describes its hint once', async ({ page, app }) => {
  await app.open('/settings?tab=computer')

  const name = page.getByRole('textbox', { name: 'Name', exact: true })
  await expect(name).toHaveAccessibleName('Name')
  await expect(name).toHaveAccessibleDescription(/The name this computer is known by\./)
})

test('The projects are read-only and name the file their board comes from', async ({ page, app }) => {
  await app.open(atProject())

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

  await app.open(atProject())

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
      { key: 'Level', value: 'Strict', source: 'Profile' },
      { key: 'Writer', value: 'claude', source: 'Profile' },
    ],
  })
  app.answer('PUT', '/api/projects/acme/1/active-profile', { json: chosen })
  app.answer('GET', '/api/projects/acme/1', { json: chosen })

  await app.open(atProject())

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

  await app.open(atProject())

  await page.getByLabel('Active profile for acme #1').selectOption('')

  await expect(page.getByText(/Active profile:/)).toContainText('team')
  await expect(page.getByText("— the team's default")).toBeVisible()
  expect(app.sent('DELETE', '/api/projects/acme/1/active-profile')).toHaveLength(1)
})

test('A profile switched in the header shows on the Settings page, and one switched there shows in the header', async ({
  page,
  app,
}) => {
  let active = 'team'
  const profiles = ['team', 'mine', 'default']
  const profile = () => projectProfile({ activeProfile: active, profiles })

  app.answer('GET', '/api/projects/acme/1', () => ({ json: profile() }))
  app.answer('PUT', '/api/projects/acme/1/active-profile', (call) => {
    active = (call.body as { name: string }).name
    return { json: profile() }
  })
  app.answer('GET', '/api/settings', () => {
    const view = settings()
    view.projects[0] = { ...view.projects[0], profile: profile() }
    return { json: view }
  })

  // The header shows the profile of the board last drawn, so the board comes first.
  await app.open()

  const header = page.getByLabel('Active profile', { exact: true })
  await expect(header).toHaveValue('team')

  await toSettings(page)
  await tab(page, 'acme / A project (#1)').click()

  const onSettings = page.getByLabel('Active profile for acme #1', { exact: true })
  await expect(onSettings).toHaveValue('team')

  await header.selectOption('mine')
  await expect(onSettings).toHaveValue('mine')

  await onSettings.selectOption('default')
  await expect(header).toHaveValue('default')
})

test('A profile that cannot be switched has no menu on the Settings page', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = { ...view.projects[0], profile: projectProfile({ canSwitch: false }) }
  app.answer('GET', '/api/settings', { json: view })

  await app.open(atProject())

  await expect(page.getByText(/Active profile:/)).toContainText('team')
  await expect(page.getByLabel('Active profile for acme #1', { exact: true })).toHaveCount(0)
})

test('Adding a project path and saving shows a second block', async ({ page, app }) => {
  await app.open(atProject())

  await expect(projectHeading(page, 'acme / A project (#1)')).toBeVisible()

  await tab(page, 'This computer').click()
  await page.getByRole('button', { name: 'Add a project' }).click()
  await page.getByRole('textbox', { name: 'Project 2 checkout' }).fill('C:/kn/two')
  await save(page).click()

  await expect(page.getByText('Saved at')).toBeVisible()

  await tab(page, 'acme / A project (#2)').click()
  await expect(projectHeading(page, 'acme / A project (#2)')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect((sent[0].body as { computer: { homeRepositories: string[] } }).computer.homeRepositories).toEqual([
    'C:/kn/one',
    'C:/kn/two',
  ])
})

test('The branch picker narrows the list and takes a pick from the keyboard', async ({ page, app }) => {
  await app.open(atProject())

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
  await app.open(atProject())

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
  await app.open(atProject())

  await page.getByRole('button', { name: 'release' }).click()
  await page.clock.runFor(300)
  await page.getByRole('option', { name: 'main' }).click()

  await expect(page.getByRole('button', { name: 'main (default)' })).toBeVisible()
  await expect(save(page)).toBeEnabled()
})

test('A compaction point is saved against the agent it belongs to', async ({ page, app }) => {
  await app.open('/settings?tab=agents')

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

  await app.open('/settings?tab=agents')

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

  await app.open('/settings?tab=agents')

  const claude = page.getByLabel('Claude Code compaction point')
  await expect(claude).toHaveValue('300000')

  const points = await claude.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(points).toEqual(['0', '100000', '200000', '300000', '400000', '600000', '1000000'])

  await tab(page, 'This computer').click()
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

  await app.open('/settings?tab=agents')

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

  await app.open('/settings?tab=agents')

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

  await app.open('/settings?tab=agents')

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

  await app.open('/settings?tab=agents')

  await expect(page.getByLabel('opencode compaction point')).toHaveAccessibleDescription(
    /Not available: opencode is not installed\./,
  )
})

test('Choosing a chat agent offers its models and Save sends the pair', async ({ page, app }) => {
  await app.open('/settings?tab=agents')

  const agent = page.getByLabel('Chat agent')
  const model = page.getByLabel('Chat model')

  await expect(agent).toHaveValue('')
  await expect(model).toBeDisabled()

  await agent.selectOption('claude')
  await expect(model).toHaveValue('claude-sonnet-5-5')

  const models = await model.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(models).toEqual(['claude-sonnet-5-5', 'claude-opus-5-5'])

  await model.selectOption('claude-opus-5-5')
  await expect(save(page)).toBeEnabled()
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect(
    (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
  ).toEqual({
    agent: 'claude',
    model: 'claude-opus-5-5',
    effort: null,
  })

  await expect(agent).toHaveValue('claude')
  await expect(model).toHaveValue('claude-opus-5-5')
  await expect(page.getByText('C:/kn/user/settings.json')).toBeVisible()
})

test('Choosing no chat agent clears both and Save sends an empty pair', async ({ page, app }) => {
  const view = settings()
  view.settings.chat = { agent: 'claude', model: 'claude-opus-5-5', effort: null }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings?tab=agents')

  const agent = page.getByLabel('Chat agent')
  const model = page.getByLabel('Chat model')

  await expect(agent).toHaveValue('claude')
  await expect(model).toHaveValue('claude-opus-5-5')

  await agent.selectOption('')
  await expect(model).toBeDisabled()
  await expect(save(page)).toBeEnabled()
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect(
    (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
  ).toEqual({
    agent: null,
    model: null,
    effort: null,
  })
})

test('Choosing Claude Code for chat offers an effort level and Save sends it', async ({ page, app }) => {
  await app.open('/settings?tab=agents')

  const agent = page.getByLabel('Chat agent')
  const effort = page.getByLabel('Chat effort level')

  await expect(agent).toHaveValue('')
  await expect(effort).toHaveCount(0)

  await agent.selectOption('claude')
  await expect(effort).toHaveValue('')
  await expect(effort.locator('option:checked')).toHaveText("The agent's own default")

  const options = await effort.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(options).toEqual(['', 'low', 'medium', 'high', 'xhigh', 'max'])

  await effort.selectOption('high')
  await expect(save(page)).toBeEnabled()
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
  ).toEqual({
    agent: 'claude',
    model: 'claude-sonnet-5-5',
    effort: 'high',
  })

  await expect(effort).toHaveValue('high')
})

test('Choosing opencode for chat shows no effort level and clears the one that was saved', async ({
  page,
  app,
}) => {
  const view = settings()
  view.settings.chat = { agent: 'claude', model: 'claude-opus-5-5', effort: 'high' }
  app.answer('GET', '/api/settings', { json: view })

  const list = agents()
  list[1] = { ...list[1], efforts: ['variant'], defaultEffort: 'variant' }
  app.answer('GET', '/api/agents', { json: list })

  await app.open('/settings?tab=agents')

  await expect(page.getByLabel('Chat effort level')).toHaveValue('high')

  await page.getByLabel('Chat agent').selectOption('opencode')
  await expect(page.getByLabel('Chat effort level')).toHaveCount(0)

  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
  ).toEqual({
    agent: 'opencode',
    model: 'opencode/big-pickle',
    effort: null,
  })
})

test('A saved chat effort level the agent does not offer is still shown, marked and kept on a save', async ({
  page,
  app,
}) => {
  const view = settings()
  view.settings.chat = { agent: 'claude', model: 'claude-opus-5-5', effort: 'banana' }
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings?tab=agents')

  const effort = page.getByLabel('Chat effort level')

  await expect(effort).toHaveValue('banana')
  await expect(effort.locator('option:checked')).toHaveText('banana (not offered)')

  const options = await effort.locator('option').evaluateAll((all) =>
    all.map((option) => (option as HTMLOptionElement).value),
  )
  expect(options).toEqual(['', 'low', 'medium', 'high', 'xhigh', 'max', 'banana'])

  await tab(page, 'This computer').click()
  await page.getByRole('textbox', { name: 'Name', exact: true }).fill('proof')
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(
    (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
  ).toEqual({
    agent: 'claude',
    model: 'claude-opus-5-5',
    effort: 'banana',
  })
})

test('When the agents cannot be read the chat effort level shows what is saved and cannot be changed', async ({
  page,
  app,
}) => {
  const view = settings()
  view.settings.chat = { agent: 'claude', model: 'claude-opus-5-5', effort: 'high' }
  app.answer('GET', '/api/settings', { json: view })
  app.answer('GET', '/api/agents', { status: 500, json: { error: 'agents are unavailable' } })

  await app.open('/settings?tab=agents')

  const effort = page.getByLabel('Chat effort level')

  await expect(effort).toBeDisabled()
  await expect(effort).toHaveValue('high')
})

for (const [saved, entries, hint] of [
  [
    'opencode',
    () => {
      const list = agents()
      list[1] = {
        ...list[1],
        available: false,
        unavailableReason: 'opencode is not installed',
        models: [],
      }
      return list
    },
    'Not available: opencode is not installed.',
  ],
  ['gone', agents, "This computer's tool does not know this agent."],
] as const) {
  test(`A saved chat agent this computer cannot run, ${saved}, is still shown and marked`, async ({
    page,
    app,
  }) => {
    const view = settings()
    view.settings.chat = { agent: saved, model: 'a-model', effort: null }
    app.answer('GET', '/api/settings', { json: view })
    app.answer('GET', '/api/agents', { json: entries() })

    await app.open('/settings?tab=agents')

    const agent = page.getByLabel('Chat agent')
    await expect(agent).toHaveValue(saved)
    await expect(agent.locator('option:checked')).toHaveText(`${saved} (not available)`)
    await expect(agent).toHaveAccessibleDescription(hint)

    await tab(page, 'This computer').click()
    await page.getByRole('textbox', { name: 'Name', exact: true }).fill('proof')
    await save(page).click()
    await expect(page.getByText('Saved at')).toBeVisible()

    const sent = app.sent('PUT', '/api/settings')
    expect(sent).toHaveLength(1)
    expect(
      (sent[0].body as { chat: { agent: string | null; model: string | null; effort: string | null } }).chat,
    ).toEqual({
      agent: saved,
      model: 'a-model',
      effort: null,
    })
  })
}

test('When the agents cannot be read the chat choice shows what is saved and cannot be changed', async ({
  page,
  app,
}) => {
  const view = settings()
  view.settings.chat = { agent: 'opencode', model: 'opencode/big-pickle', effort: null }
  app.answer('GET', '/api/settings', { json: view })
  app.answer('GET', '/api/agents', { status: 500, json: { error: 'agents are unavailable' } })

  await app.open('/settings?tab=agents')

  await expect(
    page.getByText('The agents could not be read, so the chat choice cannot be changed now.'),
  ).toBeVisible()

  const agent = page.getByLabel('Chat agent')
  const model = page.getByLabel('Chat model')

  await expect(agent).toBeDisabled()
  await expect(model).toBeDisabled()
  await expect(agent).toHaveValue('opencode')
  await expect(model).toHaveValue('opencode/big-pickle')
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

  await app.open(atProject())

  await expect(
    page.getByRole('heading', { name: 'Boards from your old settings file', exact: true }),
  ).toBeVisible()
  await expect(page.getByRole('heading', { name: 'acme #1', exact: true })).toBeVisible()
  await expect(page.getByText('{ "Board": { "Owner": "acme", "ProjectNumber": 1 } }')).toBeVisible()
})

test('The settings tabs are This computer, Agents, You, then each project', async ({ page, app }) => {
  await app.open('/settings?tab=computer')

  await expect(page.getByRole('tab')).toHaveText([
    'This computer',
    'Agents',
    'You',
    'acme / A project (#1)',
  ])
})

test('Each listed project gets its own tab', async ({ page, app }) => {
  const view = settings()
  view.projects = [
    readBoard(),
    readBoard({ path: 'C:/kn/two', number: 2, title: 'Second' }),
  ]
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings?tab=computer')

  await expect(page.getByRole('tab')).toHaveText([
    'This computer',
    'Agents',
    'You',
    'acme / A project (#1)',
    'acme / Second (#2)',
  ])
})

test('The arrow keys move and select the settings tabs', async ({ page, app }) => {
  await app.open('/settings?tab=computer')

  const computer = tab(page, 'This computer')
  await computer.focus()
  await computer.press('ArrowRight')

  await expect(tab(page, 'Agents')).toBeFocused()
  await expect(tab(page, 'Agents')).toHaveAttribute('aria-selected', 'true')

  await tab(page, 'Agents').press('End')

  await expect(tab(page, 'acme / A project (#1)')).toBeFocused()
  await expect(tab(page, 'acme / A project (#1)')).toHaveAttribute('aria-selected', 'true')

  await tab(page, 'acme / A project (#1)').press('Home')

  await expect(computer).toBeFocused()
  await expect(computer).toHaveAttribute('aria-selected', 'true')
})

test('A reload lands on the tab in the address', async ({ page, app }) => {
  await app.open('/settings?tab=you')

  await expect(tab(page, 'You')).toHaveAttribute('aria-selected', 'true')

  await page.reload()

  await expect(tab(page, 'You')).toHaveAttribute('aria-selected', 'true')
  await expect(
    page.getByRole('textbox', { name: 'Say so after this many silent minutes' }),
  ).toBeVisible()
})

test('A tab for a project no longer listed falls back to This computer', async ({ page, app }) => {
  const gone = new URLSearchParams({ tab: 'project', path: 'C:/kn/gone' }).toString()
  await app.open(`/settings?${gone}`)

  await expect(tab(page, 'This computer')).toHaveAttribute('aria-selected', 'true')
  await expect(page).toHaveURL(/\?tab=computer$/)
})

test('A change in one tab is still unsaved after a visit to another, and Save sends it', async ({
  page,
  app,
}) => {
  await app.open('/settings?tab=computer')

  await page.getByRole('textbox', { name: 'Name', exact: true }).fill('workshop')
  await tab(page, 'You').click()

  await expect(save(page)).toBeEnabled()
  await save(page).click()
  await expect(page.getByText('Saved at')).toBeVisible()

  const sent = app.sent('PUT', '/api/settings')
  expect(sent).toHaveLength(1)
  expect((sent[0].body as { computer: { name: string } }).computer.name).toBe('workshop')
})

test('A project checkout with a space still names its panel by its tab', async ({ page, app }) => {
  const view = settings()
  view.settings.computer.homeRepositories = ['C:/kn/my repo']
  view.projects = [readBoard({ path: 'C:/kn/my repo' })]
  app.answer('GET', '/api/settings', { json: view })

  await app.open(
    `/settings?${new URLSearchParams({ tab: 'project', path: 'C:/kn/my repo' }).toString()}`,
  )

  const project = tab(page, 'acme / A project (#1)')
  await expect(project).toHaveAttribute('aria-controls', 'settings-panel')
  await expect(page.getByRole('tabpanel')).toHaveAccessibleName('acme / A project (#1)')
})

test('Save stays on screen while a project tab is taller than the page', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = {
    ...view.projects[0],
    profile: projectProfile({
      unread: Array.from({ length: 40 }, (_, index) => ({
        key: `unread-${index}`,
        file: 'C:/kn/one/.kncode/settings.json',
      })),
    }),
  }
  app.answer('GET', '/api/settings', { json: view })

  await app.open(atProject())

  await expect(page.getByText('unread-0')).toBeVisible()
  await expect(page.getByText('unread-39')).not.toBeInViewport()
  await expect(page.getByRole('button', { name: 'Saved', exact: true })).toBeInViewport()
})

test('A save that removes the open project falls back to This computer', async ({ page, app }) => {
  const after = settings()
  after.settings.computer.homeRepositories = ['C:/kn/two']
  after.projects = [readBoard({ path: 'C:/kn/two', number: 2, title: 'Second' })]
  app.answer('PUT', '/api/settings', { json: after })

  await app.open(atProject())

  await page.getByRole('button', { name: 'main (default)' }).click()
  await page.clock.runFor(300)
  await page.getByRole('option', { name: 'release' }).click()
  await save(page).click()

  await expect(tab(page, 'This computer')).toHaveAttribute('aria-selected', 'true')
  await expect(page).toHaveURL(/\?tab=computer$/)
})

test('The ✕ on the Settings page goes back to the board', async ({ page, app }) => {
  await app.open('/settings?tab=computer')
  await expect(settingsHeading(page)).toBeVisible()

  await page.getByRole('button', { name: 'Back to the board', exact: true }).click()

  await expect(face(page)).toBeVisible()
  await expect(settingsHeading(page)).toHaveCount(0)
})

test('Picking the board you are on in the side menu, from Settings, goes back to the board', async ({
  page,
  app,
}) => {
  // Reached from the board, so the board picked is the one it last drew.
  await app.open()
  await expect(face(page)).toBeVisible()
  await toSettings(page)
  await expect(settingsHeading(page)).toBeVisible()

  await openProjectMenu(page)
  const row = projectRow(page, 'Shop board')
  await expect(row).toHaveAttribute('aria-checked', 'true')
  await row.click()

  await expect(face(page)).toBeVisible()
  await expect(settingsHeading(page)).toHaveCount(0)
})

const MCP_SECRET = `knc_${'0123456789abcdef'.repeat(4)}`
const MCP_CALLER = { id: 'caller-1', name: 'Claude Code', madeAt: '2026-12-06T10:00:00Z' }

test('An AI application is given a secret that is shown once with its header line', async ({
  page,
  app,
}) => {
  app.answer('POST', '/api/mcp-callers', { json: { ...MCP_CALLER, secret: MCP_SECRET } })

  await app.open('/settings?tab=computer')

  await expect(page.getByText('http://127.0.0.1:5000/mcp')).toBeVisible()
  await page.getByRole('textbox', { name: 'AI application name' }).fill('Claude Code')
  await page.getByRole('button', { name: 'Make a secret' }).click()

  await expect(page.getByText(MCP_SECRET, { exact: true })).toBeVisible()
  await expect(
    page.getByText(`Authorization: Bearer ${MCP_SECRET}`, { exact: true }),
  ).toBeVisible()
  await expect(page.getByText(/This secret is shown once\./)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Withdraw Claude Code' })).toBeVisible()

  expect(app.sent('POST', '/api/mcp-callers')[0].body).toEqual({ name: 'Claude Code' })
})

test('A refused name says why under the field', async ({ page, app }) => {
  const sentence = 'A name is needed, so you can tell your AI applications apart.'
  app.answer('POST', '/api/mcp-callers', { status: 400, json: { error: sentence } })

  await app.open('/settings?tab=computer')
  await page.getByRole('button', { name: 'Make a secret' }).click()

  await expect(page.getByText(sentence)).toBeVisible()
})

test('Withdrawing an AI application removes it from the list', async ({ page, app }) => {
  app.answer('GET', '/api/mcp-callers', {
    json: { address: 'http://127.0.0.1:5000/mcp', callers: [MCP_CALLER] },
  })
  app.answer('DELETE', '/api/mcp-callers/caller-1', { status: 204 })

  await app.open('/settings?tab=computer')

  const withdraw = page.getByRole('button', { name: 'Withdraw Claude Code' })
  await expect(withdraw).toBeVisible()
  await withdraw.click()

  await expect(withdraw).toHaveCount(0)
  await expect(page.getByText('No AI application has a secret yet.')).toBeVisible()
  expect(app.sent('DELETE', '/api/mcp-callers/caller-1')).toHaveLength(1)
})

const everydayValues = runProfileValues({
  writer: { agent: 'claude', model: 'claude-opus-5-5', effort: 'high' },
  reviewer: { agent: 'opencode', model: 'opencode/big-pickle', effort: null },
  judge: { agent: 'opencode', model: 'opencode-go/deepseek-v4.1-flash', effort: null },
  level: 'Strict',
  reviewRounds: 3,
  checkFixes: 2,
  conflictRounds: 1,
})

const ownProfiles = () =>
  runProfiles({
    profiles: [
      ownRunProfile('Everyday', { isDefault: true, values: everydayValues }),
      ownRunProfile('Cheap', { values: runProfileValues({ level: 'Light' }) }),
    ],
    defaultProfile: 'Everyday',
  })

test('The You tab lists the person’s profiles, with the default marked', async ({ page, app }) => {
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })

  await app.open('/settings?tab=you')

  const section = page.getByRole('region', { name: 'Run profiles' })
  const everyday = section.getByRole('listitem').filter({ hasText: 'Everyday' })

  await expect(everyday).toContainText('(default)')
  await expect(everyday).toContainText(
    'claude · claude-opus-5-5 · high, reviewed by opencode · opencode/big-pickle · Strict',
  )
  await expect(section.getByRole('listitem').filter({ hasText: 'Cheap' })).toContainText('Light')
})

test('Pressing another profile’s mark makes it the default, and the request names it', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })
  app.answer('PUT', '/api/run-profiles/default', {
    json: runProfiles({
      profiles: [
        ownRunProfile('Everyday', { values: everydayValues }),
        ownRunProfile('Cheap', { isDefault: true, values: runProfileValues({ level: 'Light' }) }),
      ],
      defaultProfile: 'Cheap',
    }),
  })

  await app.open('/settings?tab=you')
  await page.getByRole('button', { name: 'Make Cheap the default' }).click()

  expect(app.sent('PUT', '/api/run-profiles/default')[0].body).toEqual({ name: 'Cheap' })

  const section = page.getByRole('region', { name: 'Run profiles' })
  await expect(section.getByRole('listitem').filter({ hasText: 'Cheap' })).toContainText(
    '(default)',
  )
})

test('New profile opens an editor filled from the default, and saving sends the values', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })
  app.answer('PUT', '/api/run-profiles/New%20profile', (call) => ({
    json: runProfiles({
      profiles: [
        ownRunProfile('Everyday', { isDefault: true, values: everydayValues }),
        ownRunProfile('New profile', { values: call.body as typeof everydayValues }),
      ],
      defaultProfile: 'Everyday',
    }),
  }))

  await app.open('/settings?tab=you')
  await page.getByRole('button', { name: 'New profile' }).click()

  await expect(page.getByRole('heading', { name: 'New profile' })).toBeVisible()
  await expect(
    page.getByRole('group', { name: /^Writer/ }).getByRole('radio', { name: 'claude' }),
  ).toBeChecked()
  await expect(page.getByLabel('Writer model')).toHaveValue('claude-opus-5-5')
  await expect(page.getByLabel('Writer effort')).toHaveValue('high')
  await expect(page.getByRole('textbox', { name: 'Review rounds' })).toHaveValue('3')

  await page.getByRole('button', { name: 'Save profile' }).click()

  expect(app.sent('PUT', '/api/run-profiles/New%20profile')[0].body).toEqual(everydayValues)
  await expect(
    page
      .getByRole('region', { name: 'Run profiles' })
      .getByRole('listitem')
      .filter({ hasText: 'New profile' }),
  ).toBeVisible()
})

test('A refused value shows the server’s sentence, and the editor keeps what was typed', async ({
  page,
  app,
}) => {
  const sentence = 'ReviewRounds must be a whole number of 1 or more.'
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })
  app.answer('PUT', '/api/run-profiles/Everyday', { status: 400, json: { error: sentence } })

  await app.open('/settings?tab=you')
  await page
    .getByRole('region', { name: 'Run profiles' })
    .getByRole('listitem')
    .filter({ hasText: 'Everyday' })
    .getByRole('button', { name: 'Edit', exact: true })
    .click()

  const rounds = page.getByRole('textbox', { name: 'Review rounds' })
  await rounds.fill('0')
  await page.getByRole('button', { name: 'Save profile' }).click()

  await expect(page.getByText(sentence)).toBeVisible()
  await expect(rounds).toHaveValue('0')
  await expect(page.getByRole('heading', { name: 'Everyday' })).toBeVisible()
})

test('Rename with a taken name shows the sentence, and Escape restores the name', async ({
  page,
  app,
}) => {
  const sentence = "You already have a run profile named 'Cheap'."
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })
  app.answer('POST', '/api/run-profiles/Everyday/rename', {
    status: 409,
    json: { error: sentence },
  })

  await app.open('/settings?tab=you')
  await page.getByRole('button', { name: 'More for Everyday' }).click()
  await page.getByRole('button', { name: 'Rename', exact: true }).click()

  const field = page.getByLabel('Rename Everyday')
  await field.fill('Cheap')
  await field.press('Enter')

  await expect(page.getByText(sentence)).toBeVisible()

  await field.press('Escape')

  await expect(page.getByLabel('Rename Everyday')).toHaveCount(0)
  await expect(
    page
      .getByRole('region', { name: 'Run profiles' })
      .getByRole('listitem')
      .filter({ hasText: 'Everyday' }),
  ).toBeVisible()
})

test('Deleting the default asks about the team default, and the list then has no default', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })
  app.answer('DELETE', '/api/run-profiles/Everyday', {
    json: runProfiles({
      profiles: [ownRunProfile('Cheap', { values: runProfileValues({ level: 'Light' }) })],
      defaultProfile: null,
    }),
  })

  await app.open('/settings?tab=you')
  await page.getByRole('button', { name: 'More for Everyday' }).click()
  await page.getByRole('button', { name: 'Delete', exact: true }).click()

  await expect(
    page.getByText(
      "Delete Everyday? It is your default, so runs will use the team's default until you pick another.",
    ),
  ).toBeVisible()

  const section = page.getByRole('region', { name: 'Run profiles' })
  await section
    .getByRole('listitem')
    .filter({ hasText: 'Everyday' })
    .getByRole('button', { name: 'Delete', exact: true })
    .click()

  await expect(section.getByText('(default)')).toHaveCount(0)
  await expect(section.getByRole('listitem').filter({ hasText: 'Everyday' })).toHaveCount(0)
})

test('Copy a team profile names it for the team and its project, with its values', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles/team/team', { json: everydayValues })
  app.answer('PUT', '/api/run-profiles/team%20(acme%20%231)', {
    json: runProfiles({
      profiles: [ownRunProfile('team (acme #1)', { values: everydayValues })],
      defaultProfile: null,
    }),
  })

  await app.open('/settings?tab=you')
  await page.getByRole('button', { name: 'Copy a team profile ▾' }).click()
  await page.getByRole('button', { name: 'team', exact: true }).click()

  await expect
    .poll(() => app.sent('PUT', '/api/run-profiles/team%20(acme%20%231)')[0]?.body)
    .toEqual(everydayValues)
  await expect(
    page
      .getByRole('region', { name: 'Run profiles' })
      .getByRole('listitem')
      .filter({ hasText: 'team (acme #1)' }),
  ).toBeVisible()
})

test('With no profiles, the sentence and the two buttons show', async ({ page, app }) => {
  await app.open('/settings?tab=you')

  await expect(
    page.getByText("You have no run profiles; runs use each project's team default."),
  ).toBeVisible()
  await expect(page.getByRole('button', { name: 'New profile' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Copy a team profile ▾' })).toBeVisible()
})

test('A project tab’s menu offers the default, Yours and Team', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = {
    ...view.projects[0],
    profile: projectProfile({ activeProfileFrom: "the team's default" }),
  }
  app.answer('GET', '/api/settings', { json: view })
  app.answer('GET', '/api/run-profiles', { json: ownProfiles() })

  await app.open(atProject())

  const menu = page.getByLabel('Active profile for acme #1')
  await expect(menu).toHaveValue('')
  await expect(menu.locator('option').first()).toHaveText('Use my default (Everyday)')

  const groups = menu.locator('optgroup')
  await expect(groups).toHaveCount(2)
  await expect(groups.nth(0)).toHaveAttribute('label', 'Yours')
  await expect(groups.nth(1)).toHaveAttribute('label', 'Team')
  await expect(groups.nth(0).getByRole('option')).toHaveText(['Everyday', 'Cheap'])
})

test('A row from the person’s own profile says so, with no caret', async ({ page, app }) => {
  const view = settings()
  view.projects[0] = {
    ...view.projects[0],
    profile: projectProfile({
      profileName: 'Everyday',
      profileIsOwn: true,
      values: [
        { key: 'Writer', value: 'claude / claude-opus-5-5 / high', source: 'OwnProfile' },
      ],
    }),
  }
  app.answer('GET', '/api/settings', { json: view })

  await app.open(atProject())

  await expect(page.getByText("from your profile 'Everyday'")).toBeVisible()
  await expect(page.getByRole('button', { name: /^Writer:/ })).toHaveCount(0)
  await expect(page.getByText(/holds its own copy of this profile/)).toHaveCount(0)
})

test('A personal file still holding Overrides reports it as ignored', async ({ page, app }) => {
  const sentence =
    'Overrides are no longer read; your own values live in your run profiles.'
  const view = settings()
  view.ignored = [{ key: 'Overrides', file: view.userFilePath, why: sentence }]
  app.answer('GET', '/api/settings', { json: view })

  await app.open('/settings?tab=you')

  await expect(page.getByRole('heading', { name: 'Ignored values' })).toBeVisible()
  await expect(page.getByText('Overrides', { exact: true })).toBeVisible()
  await expect(page.getByText(sentence)).toBeVisible()
})
