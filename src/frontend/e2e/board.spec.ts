import type { Page } from '@playwright/test'
import {
  REFRESH_MS,
  UNDO_MS,
  column,
  dialog,
  face,
  grown,
  openButton,
  openPopup,
  pickProject,
} from './support/board'
import {
  askingRun,
  board,
  cancelledRun,
  card,
  CARD_TITLE,
  decidingRun,
  failedRun,
  finishedRun,
  mergeableRun,
  NOW,
  ownRunProfile,
  pausedRun,
  progress,
  projectProfile,
  remoteRun,
  run,
  runDefaults,
  runProfileValues,
  runProfiles,
  settings,
  step,
  twoReviewerRun,
  workflow,
} from './support/data'
import { expect, test, type App } from './support/test'

// Press ▶ run on the card, then Start in the panel that opens where the card was.
async function startFromBoard(page: Page, title = CARD_TITLE) {
  await page.getByRole('button', { name: title }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Start', exact: true }).click()
}

const startNotice = (page: Page) => page.getByRole('status').filter({ hasText: 'Started #101' })

const everydayProfiles = () =>
  runProfiles({
    profiles: [
      ownRunProfile('Everyday', {
        isDefault: true,
        values: runProfileValues({ level: 'Strict' }),
      }),
      ownRunProfile('Cheap', { values: runProfileValues({ level: 'Light' }) }),
    ],
    defaultProfile: 'Everyday',
  })

async function startedRequest(page: Page, app: App) {
  // One move past the notice's five seconds, then one round trip: settling every tenth of a second
  // spends the test's time on round trips and can leave one hanging.
  await page.clock.runFor(UNDO_MS + 500)
  await app.settle()

  expect(app.sent('POST', '/api/runs')).toHaveLength(1)
  return app.sent('POST', '/api/runs')[0].body as Record<string, unknown>
}

test('The header shows the shown board’s active profile and switches it', async ({ page, app }) => {
  let active = 'team'
  const profiles = ['team', 'mine', 'default']

  app.answer('GET', '/api/projects/acme/1', () => ({
    json: projectProfile({ activeProfile: active, profiles }),
  }))
  app.answer('PUT', '/api/projects/acme/1/active-profile', (call) => {
    active = (call.body as { name: string }).name
    return { json: projectProfile({ activeProfile: active, profiles }) }
  })

  await app.open()

  const menu = page.getByLabel('Active profile')
  await expect(menu).toHaveValue('team')

  await menu.selectOption('mine')

  await expect(menu).toHaveValue('mine')
  expect(app.sent('PUT', '/api/projects/acme/1/active-profile')[0].body).toEqual({ name: 'mine' })
})

test('The header’s profile menu offers the default, Yours and Team, and switches', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', {
    json: runProfiles({
      profiles: [
        ownRunProfile('Everyday', {
          isDefault: true,
          values: runProfileValues({ level: 'Strict' }),
        }),
        ownRunProfile('Cheap', { values: runProfileValues({ level: 'Light' }) }),
      ],
      defaultProfile: 'Everyday',
    }),
  })

  await app.open()

  const menu = page.getByLabel('Active profile', { exact: true })
  await expect(menu.locator('option').first()).toHaveText('Use my default (Everyday)')

  const groups = menu.locator('optgroup')
  await expect(groups).toHaveCount(2)
  await expect(groups.nth(0)).toHaveAttribute('label', 'Yours')
  await expect(groups.nth(1)).toHaveAttribute('label', 'Team')

  await menu.selectOption('Cheap')

  // The write leaves on a later tick, so wait for it rather than read the list before it arrives.
  await expect
    .poll(() => app.sent('PUT', '/api/projects/acme/1/active-profile').length)
    .toBe(1)
  expect(app.sent('PUT', '/api/projects/acme/1/active-profile')[0].body).toEqual({
    name: 'Cheap',
  })
})

test('The header says Profile unavailable when the profile cannot be read, and nothing on a board with no profile', async ({
  page,
  app,
}) => {
  // A board that is no project's key has no profile, so only a read that failed is worth a word.
  const sentence = 'GitHub could not be reached.'
  const beta = board(
    {
      Ready: [
        card({
          itemId: 'card-b',
          number: 7,
          title: 'A card on the beta board',
          boardOwner: 'beta',
          boardNumber: 7,
          repository: 'beta/web',
        }),
      ],
      'In progress': [],
      Done: [],
    },
    { projectId: 'project-7', title: 'Beta board', owner: 'beta', number: 7 },
  )
  app.answer('GET', '/api/board/projects', {
    json: [
      { id: 'project-1', title: 'Shop board', owner: 'acme', layout: 'board', repository: 'acme/shop', open: 1 },
      { id: 'project-7', title: 'Beta board', owner: 'beta', layout: 'board', repository: 'beta/web', open: 1 },
    ],
  })
  app.answer('GET', '/api/board', (call) => ({
    json: new URLSearchParams(call.query).get('project') === 'project-7' ? beta : app.board,
  }))
  app.answer('GET', '/api/projects/acme/1', { status: 500, json: { error: sentence } })
  app.answer('GET', '/api/projects/beta/7', { status: 404, json: { error: 'beta #7 is no project’s board.' } })

  await app.open()

  const unavailable = page.getByText('Profile unavailable', { exact: true })
  await expect(unavailable).toHaveAttribute('title', sentence)

  // Ends on the board with no profile, so the line going away is a change to wait for.
  await pickProject(page, 'Beta board')

  await expect(page.getByRole('button', { name: 'A card on the beta board' })).toBeVisible()
  await expect(unavailable).toHaveCount(0)
  await expect(page.getByLabel('Active profile', { exact: true })).toHaveCount(0)
})

test('A profile that cannot be switched shows its menu in the header, disabled', async ({ page, app }) => {
  app.answer('GET', '/api/projects/acme/1', { json: projectProfile({ canSwitch: false }) })

  await app.open()

  const menu = page.getByLabel('Active profile', { exact: true })
  await expect(menu).toHaveValue('team')
  await expect(menu).toBeDisabled()
})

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

test('A grown card shows the default profile, its summary and a closed Change for this run', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', {
    json: runDefaults({ profile: 'Everyday', profileIsOwn: true }),
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()

  const menu = page.getByLabel('Profile for this run')
  await expect(menu).toHaveValue('Everyday')
  await expect(menu.locator('option:checked')).toHaveText('Everyday (yours, default)')
  await expect(
    page.getByText('claude · claude-sonnet-5-5 · xhigh, reviewed by opencode · opencode/big-pickle · Balanced'),
  ).toBeVisible()

  const change = page.getByRole('button', { name: 'Change for this run' })
  await expect(change).toHaveAttribute('aria-expanded', 'false')
  await expect(page.getByRole('group', { name: /^Agent/ })).toHaveCount(0)
})

test('One press on Start sends a start with no profile and no choices', async ({ page, app }) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', {
    json: runDefaults({ profile: 'Everyday', profileIsOwn: true }),
  })

  await app.open()
  await startFromBoard(page)
  const body = await startedRequest(page, app)

  expect(body).not.toHaveProperty('profile')
  expect(body).not.toHaveProperty('agent')
  expect(body).not.toHaveProperty('reviewer')
  expect(body).not.toHaveProperty('level')
})

test('Picking another profile asks only for its defaults, changes the summary, and sends its name', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', (call) => {
    const picked = new URLSearchParams(call.query).get('profile')

    return {
      json:
        picked === 'Cheap'
          ? runDefaults({
              profile: 'Cheap',
              profileIsOwn: true,
              writer: {
                agent: 'claude',
                model: 'claude-opus-5-5',
                effort: 'high',
                from: 'OwnProfile',
              },
              reviewer: {
                agent: 'opencode',
                model: 'opencode/big-pickle',
                effort: '',
                from: 'OwnProfile',
              },
              level: 'Minimal',
              levelFrom: 'OwnProfile',
            })
          : runDefaults({ profile: 'Everyday', profileIsOwn: true }),
    }
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()

  expect(app.sent('GET', '/api/runs/defaults')).toHaveLength(1)
  expect(app.sent('GET', '/api/agents')).toHaveLength(1)

  await page.getByLabel('Profile for this run').selectOption('Cheap')

  await expect(
    page.getByText('claude · claude-opus-5-5 · high, reviewed by opencode · opencode/big-pickle · Minimal'),
  ).toBeVisible()
  expect(app.sent('GET', '/api/runs/defaults')).toHaveLength(2)
  expect(new URLSearchParams(app.sent('GET', '/api/runs/defaults')[1].query).get('profile')).toBe(
    'Cheap',
  )
  expect(app.sent('GET', '/api/agents')).toHaveLength(1)

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  const body = await startedRequest(page, app)

  expect(body).toMatchObject({ profile: 'Cheap' })
  expect(body).not.toHaveProperty('agent')
  expect(body).not.toHaveProperty('reviewer')
})

test('Change for this run shows the choices filled from the picked profile, and a change there is sent with it', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', (call) => {
    const picked = new URLSearchParams(call.query).get('profile')

    return {
      json:
        picked === 'Cheap'
          ? runDefaults({
              profile: 'Cheap',
              profileIsOwn: true,
              writer: {
                agent: 'claude',
                model: 'claude-opus-5-5',
                effort: 'high',
                from: 'OwnProfile',
              },
              level: 'Minimal',
              levelFrom: 'OwnProfile',
            })
          : runDefaults({ profile: 'Everyday', profileIsOwn: true }),
    }
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByLabel('Profile for this run').selectOption('Cheap')
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const agentModel = page.getByLabel('Agent model', { exact: true })
  await expect(agentModel).toHaveValue('claude-opus-5-5')

  await agentModel.selectOption('claude-sonnet-5-5')
  await expect(page.getByText('Changed for this run only; your profile is unchanged.')).toBeVisible()

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  const body = await startedRequest(page, app)

  expect(body).toMatchObject({ profile: 'Cheap', agent: 'claude', model: 'claude-sonnet-5-5' })
})

test('Picking another profile after a change clears it and says so', async ({ page, app }) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', (call) => {
    const picked = new URLSearchParams(call.query).get('profile')

    return {
      json:
        picked === 'Cheap'
          ? runDefaults({
              profile: 'Cheap',
              profileIsOwn: true,
              writer: {
                agent: 'claude',
                model: 'claude-opus-5-5',
                effort: 'high',
                from: 'OwnProfile',
              },
            })
          : runDefaults({ profile: 'Everyday', profileIsOwn: true }),
    }
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByLabel('Profile for this run').selectOption('Cheap')
  await expect(
    page.getByText('claude · claude-opus-5-5 · high, reviewed by opencode · opencode/big-pickle · Balanced'),
  ).toBeVisible()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const level = page.getByRole('group', { name: /^Review level/ })
  await level.getByRole('radio', { name: 'Strict' }).check()
  await expect(page.getByText('Changed for this run only; your profile is unchanged.')).toBeVisible()

  await page.getByLabel('Profile for this run').selectOption('Everyday')

  await expect(page.getByText('Your changes for this run were cleared.')).toBeVisible()
  await expect(level.getByRole('radio', { name: 'Balanced' })).toBeChecked()
  await expect(
    page.getByText('Changed for this run only; your profile is unchanged.'),
  ).toHaveCount(0)

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  const body = await startedRequest(page, app)

  expect(body).not.toHaveProperty('profile')
  expect(body).not.toHaveProperty('level')
})

test('A refused profile shows its sentence and disables Start', async ({ page, app }) => {
  app.answer('GET', '/api/run-profiles', { json: everydayProfiles() })
  app.answer('GET', '/api/runs/defaults', (call) => {
    const picked = new URLSearchParams(call.query).get('profile')

    return {
      json:
        picked === 'Cheap'
          ? runDefaults({ profile: 'Cheap', refusal: "'Cheap' cannot be read." })
          : runDefaults({ profile: 'Everyday', profileIsOwn: true }),
    }
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByLabel('Profile for this run').selectOption('Cheap')

  await expect(page.getByText("'Cheap' cannot be read.")).toBeVisible()
  await expect(page.getByRole('button', { name: 'Start', exact: true })).toBeDisabled()
})

test('The run panel offers a second reviewer that follows the other choices until it is picked, and the start sends it', async ({
  page,
  app,
}) => {
  // The second reviewer signs off every review, so it starts on a model neither the agent nor the reviewer runs.
  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  await expect(page.getByRole('group', { name: /^Agent/ })).toBeVisible()
  await expect(page.getByRole('group', { name: /^Reviewer/ })).toBeVisible()
  await expect(page.getByRole('group', { name: /^Second reviewer/ })).toContainText('signs off')

  const agentModel = page.getByLabel('Agent model', { exact: true })
  const secondModel = page.getByLabel('Second reviewer model', { exact: true })
  await expect(secondModel).toHaveValue('claude-opus-5-5')

  await agentModel.selectOption('claude-opus-5-5')
  await expect(secondModel).toHaveValue('claude-sonnet-5-5')

  await secondModel.selectOption('claude-opus-5-5')
  await agentModel.selectOption('claude-sonnet-5-5')
  await expect(secondModel).toHaveValue('claude-opus-5-5')

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  expect(app.sent('POST', '/api/runs')).toHaveLength(1)
  expect(app.sent('POST', '/api/runs')[0].body).toMatchObject({
    secondReviewer: 'claude',
    secondReviewerModel: 'claude-opus-5-5',
    secondReviewerEffort: 'xhigh',
  })
})

test('The run panel shows the writer’s and reviewer’s harness points, and the start sends the points chosen', async ({
  page,
  app,
}) => {
  // The default names the harness's own setting, so a person knows what leaving it alone means.
  app.answer('GET', '/api/settings', () => {
    const read = settings()

    return {
      json: {
        ...read,
        settings: {
          ...read.settings,
          harnesses: { compactAt: { claude: 200_000, opencode: 400_000 } },
        },
      },
    }
  })

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const writerCompact = page.getByLabel('Agent compaction point', { exact: true })
  const reviewerCompact = page.getByLabel('Reviewer compaction point', { exact: true })

  await expect(writerCompact).toHaveValue('')
  await expect(writerCompact.locator('option[value=""]')).toHaveText('The harness default (200k)')
  await expect(reviewerCompact.locator('option[value=""]')).toHaveText('The harness default (400k)')

  await writerCompact.selectOption('400000')
  await reviewerCompact.selectOption('0')

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  expect(app.sent('POST', '/api/runs')).toHaveLength(1)

  const body = app.sent('POST', '/api/runs')[0].body as Record<string, unknown>
  expect(body).toMatchObject({ compactAt: 400_000, reviewerCompactAt: 0 })
  expect(body).not.toHaveProperty('agent')
  expect(body).not.toHaveProperty('reviewer')
})

test('A role picked a point still follows the writer, and the second reviewer keeps its point', async ({
  page,
  app,
}) => {
  // A point is chosen for the role, not for its agent: it must not stop the reviewer following a
  // writer change, or make the panel disagree with the run the server starts.
  app.answer('GET', '/api/runs/defaults', () => ({
    json: runDefaults({
      reviewer: {
        agent: 'opencode',
        model: 'opencode/big-pickle',
        effort: '',
        from: 'Automatic',
      },
    }),
  }))

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const agent = page.getByRole('group', { name: /^Agent/ })
  const reviewer = page.getByRole('group', { name: /^Reviewer/ })
  const writerCompact = page.getByLabel('Agent compaction point', { exact: true })
  const reviewerCompact = page.getByLabel('Reviewer compaction point', { exact: true })
  const secondCompact = page.getByLabel('Second reviewer compaction point', { exact: true })

  await expect(reviewer.getByRole('radio', { name: 'opencode' })).toBeChecked()
  await writerCompact.selectOption('200000')
  await reviewerCompact.selectOption('400000')
  await secondCompact.selectOption('600000')

  await agent.getByRole('radio', { name: 'opencode' }).check()

  await expect(reviewer.getByRole('radio', { name: 'claude' })).toBeChecked()
  await expect(writerCompact).toHaveValue('200000')
  await expect(reviewerCompact).toHaveValue('400000')
  await expect(secondCompact).toHaveValue('600000')

  // The request names the writer but neither reviewer, so the server's automatic picks are the ones
  // the panel now shows: a point never froze a role.
  await page.getByRole('button', { name: 'Start', exact: true }).click()
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  const body = app.sent('POST', '/api/runs')[0].body as Record<string, unknown>
  expect(body).toMatchObject({
    agent: 'opencode',
    compactAt: 200_000,
    reviewerCompactAt: 400_000,
    secondReviewerCompactAt: 600_000,
  })
  expect(body).not.toHaveProperty('reviewer')
  expect(body).not.toHaveProperty('secondReviewer')
})

test('The Run panel says where each role and the level came from, and why it fell back', async ({
  page,
  app,
}) => {
  // A team's profile and the tool's own default each say so, and a name that was not found says why.
  app.answer('GET', '/api/runs/defaults', () => ({
    json: runDefaults({
      fallback: "'mine' was not found in acme/shop on GitHub, so 'default' is used.",
    }),
  }))
  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  await expect(page.getByRole('group', { name: /^Agent/ })).toContainText('from team profile')
  await expect(page.getByRole('group', { name: /^Reviewer/ })).toContainText('from team profile')
  await expect(page.getByRole('group', { name: /^Review level/ })).toContainText(
    "from the tool's default profile",
  )
  await expect(page.getByText(/was not found in acme\/shop/)).toBeVisible()
})

test('A profile switched in the header refills the open Run panel from the new profile', async ({
  page,
  app,
}) => {
  let active = 'team'
  const profiles = ['team', 'mine', 'default']

  app.answer('GET', '/api/projects/acme/1', () => ({
    json: projectProfile({ activeProfile: active, profiles }),
  }))
  app.answer('PUT', '/api/projects/acme/1/active-profile', (call) => {
    active = (call.body as { name: string }).name
    return { json: projectProfile({ activeProfile: active, profiles }) }
  })
  app.answer('GET', '/api/runs/defaults', () => ({
    json: runDefaults({
      profile: active,
      writer: {
        agent: 'claude',
        model: active === 'mine' ? 'claude-opus-5-5' : 'claude-sonnet-5-5',
        effort: 'xhigh',
        from: 'Profile',
      },
    }),
  }))

  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const agentModel = page.getByLabel('Agent model', { exact: true })
  await expect(agentModel).toHaveValue('claude-sonnet-5-5')
  expect(app.sent('GET', '/api/runs/defaults')).toHaveLength(1)

  await page.getByLabel('Active profile', { exact: true }).selectOption('mine')

  await expect(agentModel).toHaveValue('claude-opus-5-5')
  expect(app.sent('GET', '/api/runs/defaults')).toHaveLength(2)
})

test('The second reviewer follows a change to the Reviewer until it is picked', async ({ page, app }) => {
  // The second reviewer moves to a model neither of the others runs, until it is picked.
  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const reviewer = page.getByRole('group', { name: /^Reviewer/ })
  const reviewerModel = page.getByLabel('Reviewer model', { exact: true })
  const second = page.getByRole('group', { name: /^Second reviewer/ })
  const secondModel = page.getByLabel('Second reviewer model', { exact: true })
  await expect(secondModel).toHaveValue('claude-opus-5-5')

  await reviewer.getByRole('radio', { name: 'claude' }).check()
  await reviewerModel.selectOption('claude-opus-5-5')
  await expect(second.getByRole('radio', { name: 'opencode' })).toBeChecked()

  // Following would now move it to claude-opus-5-5, the model neither of the others runs.
  await second.getByRole('radio', { name: 'claude' }).check()
  await reviewerModel.selectOption('claude-sonnet-5-5')
  await expect(second.getByRole('radio', { name: 'claude' })).toBeChecked()
  await expect(secondModel).toHaveValue('claude-sonnet-5-5')
})

test('The Run panel shows the second reviewer only where the level runs one, with what it does there', async ({
  page,
  app,
}) => {
  // Balanced is the fixture's default; its second reviewer signs off, and Minimal never runs one.
  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const level = page.getByRole('group', { name: /^Review level/ })
  const second = page.getByRole('group', { name: /^Second reviewer/ })
  const start = page.getByRole('button', { name: 'Start', exact: true })

  await expect(second).toBeVisible()
  await expect(second).toContainText('signs off')
  await expect(second).not.toContainText('joins after')

  await level.getByRole('radio', { name: 'Strict' }).check()
  await expect(second).toContainText('joins after 3 reviews, and signs off')

  await page.getByLabel('Second reviewer model', { exact: true }).selectOption('claude-sonnet-5-5')

  await level.getByRole('radio', { name: 'Balanced' }).check()
  await expect(second).toContainText('signs off')
  await expect(second).not.toContainText('joins after')

  await level.getByRole('radio', { name: 'Minimal' }).check()
  await expect(second).toHaveCount(0)
  await expect(start).toBeEnabled()

  await level.getByRole('radio', { name: 'Strict' }).check()
  await expect(second).toContainText('joins after 3 reviews, and signs off')
  await expect(page.getByLabel('Second reviewer model', { exact: true })).toHaveValue('claude-sonnet-5-5')
})

test('A start at a level with no second reviewer sends none, though the panel keeps the pick', async ({
  page,
  app,
}) => {
  // The server checks every reviewer a start names, so a hidden pick could refuse the start; left
  // out, the server picks its own, which never runs at Minimal.
  await app.open()
  await page.getByRole('button', { name: CARD_TITLE }).click()
  await grown(page).getByRole('button', { name: /run/ }).click()
  await page.getByRole('button', { name: 'Change for this run' }).click()

  const level = page.getByRole('group', { name: /^Review level/ })
  await level.getByRole('radio', { name: 'Strict' }).check()
  await page.getByLabel('Second reviewer model', { exact: true }).selectOption('claude-sonnet-5-5')
  await level.getByRole('radio', { name: 'Minimal' }).check()

  await page.getByRole('button', { name: 'Start', exact: true }).click()
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  expect(app.sent('POST', '/api/runs')).toHaveLength(1)
  const sent = app.sent('POST', '/api/runs')[0].body
  expect(sent).toMatchObject({ level: 'Minimal' })
  expect(sent).not.toHaveProperty('secondReviewer')
  expect(sent).not.toHaveProperty('secondReviewerModel')
  expect(sent).not.toHaveProperty('secondReviewerEffort')
})

test('A board other than the one in Settings offers no run, and says why', async ({ page, app }) => {
  // The tool has no column mapping for a board that is not listed, so its cards cannot offer a run.
  app.board = board({ Ready: [card()], 'In progress': [], Done: [] }, { configured: false })
  await app.open()

  await openPopup(page)
  await expect(dialog(page).getByRole('button', { name: /start$/i })).toHaveCount(0)
  await expect(dialog(page).getByRole('button', { name: 'change…' })).toHaveCount(0)
  await expect(dialog(page).getByText('Runs start from the boards that the projects listed in Settings name.')).toBeVisible()

  await page.keyboard.press('Escape')
  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page).getByRole('button', { name: /run/ })).toHaveCount(0)
  await expect(grown(page).getByText('Runs start from the boards that the projects listed in Settings name.')).toBeVisible()
})

test('A board whose project lost its picked branch says so where a run would start', async ({
  page,
  app,
}) => {
  const sentence = 'gone is not a branch of acme/one on GitHub. Pick another branch.'
  app.board = board(
    { Ready: [card()], 'In progress': [], Done: [] },
    { configured: false, settingsRefusal: sentence },
  )
  await app.open()

  await openPopup(page)
  await expect(dialog(page).getByText(sentence)).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: /start$/i })).toHaveCount(0)
  await page.keyboard.press('Escape')

  await expect(grown(page).getByText(sentence)).toBeVisible()
  await expect(grown(page).getByRole('button', { name: /run/ })).toHaveCount(0)
})

test('Off the board in Settings a card whose run ended offers no run again, and keeps its retry', async ({
  page,
  app,
}) => {
  // Only a new start is withheld there; what a person does with a run that already exists stays.
  app.board = board({ Ready: [card()], 'In progress': [], Done: [] }, { configured: false })
  app.runs = [finishedRun()]
  await app.open()

  await openPopup(page)
  await expect(dialog(page).getByRole('button', { name: /run again/ })).toHaveCount(0)
  await expect(dialog(page).getByText('Runs start from the boards that the projects listed in Settings name.')).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(dialog(page)).toHaveCount(0)

  app.runs = [failedRun()]
  await page.reload()
  await openPopup(page)
  await expect(dialog(page).getByRole('button', { name: /retry/ })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: /run again/ })).toHaveCount(0)
})

test('On the board set in Settings a card still offers Run', async ({ page, app }) => {
  await app.open()

  await openPopup(page)
  await expect(dialog(page).getByRole('button', { name: /start$/i })).toBeVisible()

  await page.keyboard.press('Escape')
  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page).getByRole('button', { name: /run/ })).toBeVisible()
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

test('Esc on an open filter menu closes only the menu, and the grown card stays grown', async ({ page, app }) => {
  // The menu's Esc is the menu's own; without its preventDefault the board's Esc would shrink the card too.
  app.board = board({ Ready: [card({ labels: [{ name: 'bug', color: 'd73a4a' }] })], 'In progress': [], Done: [] })
  await app.open()

  await face(page).click()
  await expect(grown(page)).toBeVisible()

  await page.getByRole('button', { name: 'label ▾' }).click()
  await expect(page.getByRole('menu', { name: 'labels' })).toBeVisible()

  await page.keyboard.press('Escape')

  await expect(page.getByRole('menu', { name: 'labels' })).toHaveCount(0)
  await expect(grown(page)).toBeVisible()
})

test('A grown card with a run and three assignees keeps the avatars side by side and wraps the chip', async ({
  page,
  app,
}) => {
  // The column is too narrow for the number, the chip and three avatars in one row: the chip gives way.
  app.board = board({ Ready: [card({ assignees: ['ann', 'bob', 'cam'] })], 'In progress': [], Done: [] })
  app.runs = [decidingRun()]
  await app.open()

  await face(page).click()
  const [ann, bob] = await Promise.all([0, 1].map((at) => grown(page).locator('[data-assignees] > *').nth(at).boundingBox()))
  const [number, chip] = await Promise.all(['#101', 'needs answer'].map((text) => grown(page).getByText(text, { exact: true }).boundingBox()))
  if (ann === null || bob === null || number === null || chip === null) throw new Error('the top row is not on the page')

  expect(bob.y).toBe(ann.y)
  expect(chip.y).toBeGreaterThanOrEqual(number.y + number.height)
})

test('A run whose round had two reviewers names that round once on the card face and once on the grown rail', async ({
  page,
  app,
}) => {
  app.board = board({ Ready: [], 'In progress': [card()], Done: [] })
  app.runs = [twoReviewerRun()]
  await app.open()

  await expect(
    face(page).getByRole('img', { name: /Review reviewer done, second reviewer running/ }),
  ).toHaveCount(1)

  await face(page).click()

  await expect(
    grown(page).getByRole('img', { name: /Review reviewer done, second reviewer running/ }),
  ).toHaveCount(1)
})

test('A grown card with ten assignees shows three and "+7", keeping minimize inside it, and the popup shows all ten', async ({
  page,
  app,
}) => {
  // Ten, not five: five avatars still fitted before the cap, so only a long list shows minimize pushed out of the card.
  const names = ['ann', 'bob', 'cam', 'dan', 'eve', 'fay', 'gus', 'hal', 'ivy', 'jon']
  app.board = board({ Ready: [card({ assignees: names })], 'In progress': [], Done: [] })
  app.runs = [decidingRun()]
  await app.open()

  await face(page).click()
  // Slots, not img: the test's avatars cannot load and fall back to a drawn mark.
  const row = grown(page).locator('[data-assignees]')
  const more = row.locator('[data-assignees-more]')
  await expect(row.locator('> *')).toHaveCount(4)
  await expect(more).toHaveText('+7')
  await expect(more).toHaveAttribute('title', names.slice(3).join(', '))
  await expect(grown(page).getByRole('group', { name: 'assigned to ' + names.join(', ') })).toBeVisible()

  const [cardBox, firstAvatar, bubble, minimize] = await Promise.all([
    grown(page).boundingBox(),
    row.locator('> *').first().boundingBox(),
    more.boundingBox(),
    grown(page).getByRole('button', { name: /minimize/ }).boundingBox(),
  ])
  if (cardBox === null || firstAvatar === null || bubble === null || minimize === null) throw new Error('the top row is not on the page')
  expect(bubble.y).toBe(firstAvatar.y)
  expect(bubble.x + bubble.width).toBeLessThanOrEqual(minimize.x)
  expect(minimize.x + minimize.width).toBeLessThanOrEqual(cardBox.x + cardBox.width)

  await openButton(page).click()
  const everyone = dialog(page).locator('[data-assignees]')
  await expect(everyone.locator('> *')).toHaveCount(10)
  await expect(everyone.locator('[data-assignees-more]')).toHaveCount(0)
})

test('A grown card whose run has forty steps wraps its dots onto more rows inside the card, in step order', async ({
  page,
  app,
}) => {
  // The picture's own box is always stretched to the card's column, so only a dot can show an overflow.
  const forty = Array.from({ length: 40 }, (_, i) =>
    i % 2 ? step('Fix', 'Edit', 'Implementation', 'Agent') : step('Check', 'Check', 'Implementation', 'Tool'),
  )
  app.board = board({ Ready: [], 'In progress': [card()], Done: [] })
  app.runs = [run('Working', progress(forty, 39))]
  await app.open()

  await face(page).click()
  const picture = grown(page).getByRole('img', { name: /Check/ })
  const dots = picture.locator('svg')
  await expect(dots).toHaveCount(40)
  expect((await picture.getAttribute('aria-label'))?.split(', ')).toHaveLength(40)

  const cardBox = await grown(page).boundingBox()
  if (cardBox === null) throw new Error('the grown card is not on the page')
  const boxes: { x: number; y: number; width: number; height: number }[] = []
  for (let at = 0; at < 40; at += 1) {
    const box = await dots.nth(at).boundingBox()
    if (box === null) throw new Error('a dot is not on the page')
    boxes.push(box)
  }

  for (const dot of boxes) expect(dot.x + dot.width).toBeLessThanOrEqual(cardBox.x + cardBox.width)
  expect(boxes[39].y).toBeGreaterThan(boxes[0].y)
  boxes.slice(1).forEach((dot, at) => {
    const before = boxes[at]
    expect(dot.x > before.x || dot.y > before.y).toBe(true)
    // A line is at least 4px, so a dot on the same row starts at least 16px after the one before;
    // 15.5 leaves half a pixel for rounding.
    if (Math.abs(dot.y - before.y) < 1) expect(dot.x - before.x).toBeGreaterThanOrEqual(15.5)
  })
})

test('A grown card whose run fits on one row keeps its dots on one row, evenly spaced', async ({ page, app }) => {
  app.board = board({ Ready: [], 'In progress': [card()], Done: [] })
  app.runs = [twoReviewerRun()]
  await app.open()

  await face(page).click()
  const dots = grown(page).getByRole('img', { name: /Prepare/ }).locator('svg')
  await expect(dots).toHaveCount(9)
  const boxes: { x: number; y: number; width: number; height: number }[] = []
  for (let at = 0; at < 9; at += 1) {
    const box = await dots.nth(at).boundingBox()
    if (box === null) throw new Error('a dot is not on the page')
    boxes.push(box)
  }

  expect(new Set(boxes.map((box) => Math.round(box.y))).size).toBe(1)
  // Every line grows by the same share; only the reviewer pair is closer: its marks are dots 6
  // and 7, so the gap at index 6 is the 2px between them.
  const gaps = boxes.slice(1).map((box, at) => box.x - boxes[at].x).filter((_, at) => at !== 6)
  expect(Math.max(...gaps) - Math.min(...gaps)).toBeLessThanOrEqual(1)

  // Today's row ends at the card's edge: a dot's svg reaches 4px past its drawn mark, and the
  // card's 1px border and 12px padding keep that edge 9px inside the card's box.
  const cardBox = await grown(page).boundingBox()
  if (cardBox === null) throw new Error('the grown card is not on the page')
  const last = boxes[8]
  expect(Math.abs(last.x + last.width - (cardBox.x + cardBox.width - 9))).toBeLessThanOrEqual(1)
})

test('A click on a grown card’s text shrinks it to its face', async ({ page, app }) => {
  // The whole grown card shrinks it, not only minimize.
  await app.open()

  await face(page).click()
  await grown(page).getByText(CARD_TITLE).click()

  await expect(grown(page)).toHaveCount(0)
  await expect(face(page)).toBeVisible()
})

test('A double-click on a card’s face opens its popup, and closing it leaves the card grown', async ({ page, app }) => {
  // The first click grows the face; the popup's restore has to land on the grown card, not a face.
  await app.open()

  await face(page).dblclick()
  await expect(dialog(page)).toBeVisible()

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page)).toBeFocused()
})

test('A double-click on a grown card opens its popup, and closing it leaves the card grown', async ({ page, app }) => {
  // The first click shrinks the card, so the open has to grow it again.
  await app.open()
  await face(page).click()

  await grown(page).getByText(CARD_TITLE).dblclick()
  await expect(dialog(page)).toBeVisible()

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page)).toBeFocused()
})

test('A triple-click on a card’s face leaves its popup open', async ({ page, app }) => {
  // The third click lands on the scrim the second one drew, and is not a click on it: it neither
  // closes the popup nor takes its focus or selects its text.
  await app.open()
  const at = await face(page).boundingBox()
  if (at === null) throw new Error('the face is not on the page')
  // The popup's left edge clears the face's left edge but not its centre at the default window.
  const x = at.x + 8
  const y = at.y + at.height / 2

  await page.mouse.dblclick(x, y)
  await expect(dialog(page)).toBeFocused()
  const box = await dialog(page).boundingBox()
  if (box === null) throw new Error('the popup is not on the page')
  // Had the third click landed inside the popup, this would pass without the scrim's guard.
  expect(x).toBeLessThan(box.x)
  await page.mouse.down({ clickCount: 3 })
  await page.mouse.up({ clickCount: 3 })

  await expect(dialog(page)).toBeVisible()
  await expect(dialog(page)).toBeFocused()
  expect(await page.evaluate(() => window.getSelection()?.toString() ?? '')).toBe('')
})

test('A double-click on minimize shrinks the card and opens nothing', async ({ page, app }) => {
  // Minimize's click starts no double-click, so the face that moves under the second one must not open.
  await app.open()
  await face(page).click()

  await grown(page).getByRole('button', { name: /minimize/ }).dblclick()

  await expect(face(page)).toBeVisible()
  await app.settle()
  await expect(dialog(page)).toHaveCount(0)
})

test('A double-click on a grown card opens nothing when the card that moves up under it is #12 of another repository', async ({
  page,
  app,
}) => {
  // The first click shrinks the card and the one below moves up under the pointer. Both are #12, so
  // only the repository tells the second click it landed on a different card than the first.
  const other = 'Reply to the stale review comments'
  app.board = board({
    Ready: [
      card({ number: 12, repository: 'acme/shop' }),
      card({ itemId: 'card-b', number: 12, title: other, repository: 'acme/blog' }),
    ],
    'In progress': [],
    Done: [],
  })
  await app.open()
  const below = await page.getByRole('button', { name: other }).boundingBox()
  if (below === null) throw new Error('the second card is not on the page')
  const y = below.y + below.height / 2

  await face(page).click()
  const open = await grown(page).boundingBox()
  if (open === null) throw new Error('the grown card is not on the page')
  // Had the pointer been outside the grown card, this would pass whatever the key is.
  expect(y).toBeLessThan(open.y + open.height)

  // Where the card's foot has buttons the click would press one, not shrink the card: go left to right to the first bare spot.
  const x = await page.evaluate(
    ({ from, to, at }) => {
      for (let x = from; x < to; x += 4) {
        if (!document.elementFromPoint(x, at)?.closest('button, a, [role="button"]')) return x
      }
      return null
    },
    { from: open.x + 4, to: open.x + open.width - 4, at: y },
  )
  if (x === null) throw new Error('no bare spot at the second card’s height')

  await page.mouse.dblclick(x, y)

  await app.settle()
  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page)).toHaveCount(0)
  await expect(face(page)).toBeVisible()
})

test('Tab from a grown card reaches its open pill', async ({ page, app }) => {
  // openPopup focuses the pill directly, so this is where the keyboard's way to it is held.
  await app.open()
  await face(page).focus()
  await page.keyboard.press('Enter')
  await expect(grown(page)).toBeFocused()

  // minimize, GitHub ↗, ▶ run, then open
  for (let at = 0; at < 4; at++) await page.keyboard.press('Tab')

  await expect(openButton(page)).toBeFocused()
})

test('Picking a card from the bell grows it on the board and opens its popup', async ({ page, app }) => {
  // The bell is the way to a card that waits on a person, so a pick has to land on that card.
  app.runs = [decidingRun()]
  await app.open()

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.getByRole('dialog', { name: 'Needs you' }).getByRole('button', { name: new RegExp(CARD_TITLE) }).click()

  await expect(grown(page)).toBeVisible()
  await expect(dialog(page)).toContainText(CARD_TITLE)
})

test('Picking a card from the bell on Settings goes to the board and opens its popup once the board has read', async ({
  page,
  app,
}) => {
  // The board is not drawn on Settings, so the pick has to wait for the board's first read.
  app.runs = [decidingRun()]
  await app.open('/settings')

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.getByRole('dialog', { name: 'Needs you' }).getByRole('button', { name: new RegExp(CARD_TITLE) }).click()

  await expect(page).toHaveURL(/\/$/)
  await expect(grown(page)).toBeVisible()
  await expect(dialog(page)).toContainText(CARD_TITLE)
})

test('Esc in the header closes the card’s popup, after the bell has used its own', async ({ page, app }) => {
  // The bell's list gives focus back to the bell, outside the popup, so the popup's own Esc never hears it.
  app.runs = [decidingRun()]
  await app.open()

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.getByRole('dialog', { name: 'Needs you' }).getByRole('button', { name: new RegExp(CARD_TITLE) }).click()
  await expect(dialog(page)).toContainText(CARD_TITLE)

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog', { name: 'Needs you' })).toHaveCount(0)
  await expect(dialog(page)).toContainText(CARD_TITLE)

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page)).toBeVisible()
})

test('A bell pick for a run with no item id opens the card the run is drawn on', async ({ page, app }) => {
  // The board pairs a run with its card by repository and number, so the bell's pick has to as well.
  app.runs = [decidingRun({ itemId: null })]
  await app.open()

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.getByRole('dialog', { name: 'Needs you' }).getByRole('button', { name: new RegExp(CARD_TITLE) }).click()

  await expect(grown(page)).toBeVisible()
  await expect(dialog(page)).toContainText(CARD_TITLE)
})

test('A bell pick for a card this board does not hold opens nothing, then or when the card turns up', async ({
  page,
  app,
}) => {
  // A pick that waited for its card would open a popup long after, on nobody's click.
  const elsewhere = card({ itemId: 'card-b', number: 102, title: 'A card from elsewhere' })
  app.runs = [decidingRun({ itemId: 'card-b', cardNumber: 102, cardTitle: elsewhere.title })]
  await app.open()

  await page.getByRole('button', { name: '1 card needs you' }).click()
  await page.getByRole('dialog', { name: 'Needs you' }).getByRole('button', { name: /A card from elsewhere/ }).click()
  await expect(dialog(page)).toHaveCount(0)

  app.board = board({ Ready: [card(), elsewhere], 'In progress': [], Done: [] })
  await page.getByRole('button', { name: 'Refresh' }).click()

  await expect(page.getByRole('button', { name: 'A card from elsewhere' })).toBeVisible()
  await app.settle()
  await expect(dialog(page)).toHaveCount(0)
  await expect(grown(page)).toHaveCount(0)
})

test('A grown card whose run waits at a decision has no cancel run pill', async ({ page, app }) => {
  // A person pauses first, so a cancel pill on the card would be a fourth answer at a decision that offers three.
  app.runs = [decidingRun()]
  await app.open()
  await face(page).click()

  // The chip is the proof that the card draws the run, so the missing pill is not a card with no run on it.
  await expect(grown(page)).toContainText('needs answer')
  await expect(grown(page).getByRole('button', { name: /cancel run/ })).toHaveCount(0)
})

test('A grown card whose run is paused offers resume and cancel run, and resume asks the server to resume it', async ({
  page,
  app,
}) => {
  // The card is where a paused run is picked up again, and Resume asks nothing because it only brings the three choices back.
  app.runs = [pausedRun()]
  await app.open()
  await face(page).click()

  const resume = grown(page).getByRole('button', { name: /resume/ })
  await expect(resume).toBeVisible()
  await expect(grown(page).getByRole('button', { name: /cancel run/ })).toBeVisible()

  await resume.click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/resume')).toHaveLength(1)
})

test('Cancel run on a paused run’s card asks first, says its draft pull request is closed, and sends nothing until it is confirmed', async ({
  page,
  app,
}) => {
  // Cancelling closes the draft that Pause run kept open, so the question has to say so before anything is sent.
  app.runs = [pausedRun()]
  await app.open()
  await face(page).click()

  const cancel = grown(page).getByRole('button', { name: /cancel run/ })
  await cancel.click()

  const warning = page.getByRole('alertdialog')
  await expect(warning).toContainText('Cancel this run?')
  await expect(warning).toContainText('close draft PR #12')
  await expect(warning.getByRole('button', { name: 'keep the run' })).toBeFocused()

  await page.keyboard.press('Escape')
  await expect(warning).toHaveCount(0)
  await app.settle()
  expect(app.sent('POST', '/api/runs/run-1/cancel')).toEqual([])

  await cancel.click()
  await warning.getByRole('button', { name: 'cancel run' }).click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/cancel')).toHaveLength(1)
})

test('cancel that is still finishing shows the notice and keeps the button disabled', async ({
  page,
  app,
}) => {
  // A slow cancel answers 202 with a sentence: the page says so plainly, and Cancel stays out of
  // reach until the polled run has ended.
  app.runs = [run('Working', progress(workflow(), 2))]
  app.answer('POST', '/api/runs/run-1/cancel', () => ({
    status: 202,
    json: { detail: 'The run is being cancelled. It stops as soon as the work it is doing now ends.' },
  }))
  await app.open()
  await face(page).click()

  const cancel = grown(page).getByRole('button', { name: /cancel run/ })
  await cancel.click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'cancel run' }).click()

  const notice = page.getByRole('status').filter({ hasText: 'Cancelling the run' })
  await expect(notice).toContainText('The run is being cancelled.')
  await expect(cancel).toBeDisabled()

  // The polled run has ended: the notice and the mark go.
  app.runs = [cancelledRun()]
  await page.clock.runFor(5_000)
  await app.settle()

  await expect(notice).toHaveCount(0)
})

test('A merge pressed again while it is on its way asks nothing and sends nothing, though the card shrank between', async ({
  page,
  app,
}) => {
  // A shrunk card forgets its "merging…", and a second request the server refuses as busy would
  // leave a "Could not merge" notice over a merge that went through.
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  app.runs = [mergeableRun()]
  app.answer('POST', '/api/runs/run-1/merge', async () => {
    await answered
    return { status: 204 }
  })
  await app.open()
  await face(page).click()

  await grown(page).getByRole('button', { name: 'merge PR #12' }).click()
  // Confirmed once: the warning is the only ask, and the merge is now on its way.
  await page.getByRole('alertdialog').getByRole('button', { name: 'merge PR #12' }).click()
  await expect(grown(page).getByRole('button', { name: 'merging…' })).toBeDisabled()

  await grown(page).getByRole('button', { name: /minimize/ }).click()
  await face(page).click()
  await grown(page).getByRole('button', { name: 'merge PR #12' }).click()

  await expect(grown(page).getByRole('button', { name: 'merging…' })).toBeDisabled()
  await app.settle()
  await expect(page.getByRole('alertdialog')).toHaveCount(0)
  expect(app.sent('POST', '/api/runs/run-1/merge')).toHaveLength(1)

  answer()

  await expect(grown(page).getByRole('button', { name: 'merging…' })).toHaveCount(0)
  await app.settle()
  await expect(page.getByRole('alert')).toHaveCount(0)
})

test('A merge whose card could not be moved is merged and says why the card stayed', async ({ page, app }) => {
  const sentence = 'gone is not a branch of acme/shop on GitHub. Pick another branch.'
  app.runs = [mergeableRun()]
  app.answer('POST', '/api/runs/run-1/merge', () => {
    app.runs = []
    return { status: 200, json: { notice: sentence } }
  })
  await app.open()
  await face(page).click()

  await grown(page).getByRole('button', { name: 'merge PR #12' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'merge PR #12' }).click()
  await app.settle()

  await expect(page.getByText('The pull request was merged, but its card was not moved')).toBeVisible()
  await expect(page.getByText(sentence)).toBeVisible()
  await expect(page.getByText('Could not merge the pull request')).toHaveCount(0)
  expect(app.sent('POST', '/api/runs/run-1/merge')).toHaveLength(1)
})

test('A merge kept at its warning sends nothing and gives focus back to the merge pill', async ({ page, app }) => {
  // The pill reads "merging…", disabled, while its warning is open, and focus sent back to a disabled
  // button falls to the page.
  app.runs = [mergeableRun()]
  await app.open()
  await face(page).click()

  await grown(page).getByRole('button', { name: 'merge PR #12' }).press('Enter')
  const warning = page.getByRole('alertdialog')
  await expect(warning).toContainText('Merge pull request #12?')
  await expect(warning.getByRole('button', { name: 'not yet' })).toBeFocused()

  await page.keyboard.press('Escape')

  await expect(warning).toHaveCount(0)
  await expect(grown(page).getByRole('button', { name: 'merge PR #12' })).toBeFocused()
  await app.settle()
  expect(app.sent('POST', '/api/runs/run-1/merge')).toEqual([])
})

/** Pick a card up by the pointer and carry it over a point in a column, still held. */
async function carryCard(page: Page, title: string, into: string, y = 60) {
  const from = await page.getByRole('button', { name: title }).boundingBox()
  const to = await column(page, into).boundingBox()
  if (from === null || to === null) throw new Error('the card or its column is not on the page')

  await page.mouse.move(from.x + from.width / 2, from.y + from.height / 2)
  await page.mouse.down()
  await page.mouse.move(to.x + to.width / 2, to.y + y, { steps: 8 })
}

/** Drag a card by the pointer from its middle to a point in a column, and let go. */
async function dragCard(page: Page, title: string, into: string, y = 60) {
  await carryCard(page, title, into, y)
  await page.mouse.up()
}

/** How far down a column, from its top, a drop lands just below a card already there. */
async function below(page: Page, title: string, into: string) {
  const under = await page.getByRole('button', { name: title }).boundingBox()
  const well = await column(page, into).boundingBox()
  if (under === null || well === null) throw new Error('the card or its column is not on the page')

  return under.y - well.y + under.height + 10
}

const backlogBoard = () => board({ Backlog: [card({ status: 'Backlog' })], 'In progress': [], Done: [] })

const inColumn = (page: Page, name: string) => column(page, name).getByRole('button', { name: CARD_TITLE })

test('Dragging a backlog card into In progress is refused and sends nothing', async ({ page, app }) => {
  // Work starts from ▶ run, never a drag, so the card must come back with no write to GitHub.
  app.board = backlogBoard()
  await app.open()

  await carryCard(page, CARD_TITLE, 'In progress')
  await expect(page.getByText('only a run moves cards here')).toBeVisible()
  await page.mouse.up()
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
  await expect(inColumn(page, 'Backlog')).toBeVisible()
})

test('Dragging a card into Done moves it and closes the issue', async ({ page, app }) => {
  // Done takes a card with no open run; the issue behind it is closed as completed.
  app.board = backlogBoard()
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()

  const moves = app.sent('POST', '/api/board/items/card-a/move')
  expect(moves).toHaveLength(1)
  expect(moves[0].body).toMatchObject({ status: 'Done', after: null })

  await expect.poll(() => app.sent('POST', '/api/board/close').map((call) => call.body)).toEqual([{ itemId: 'card-a' }])
})

test('Dragging a card out of Done moves it back and reopens the issue', async ({ page, app }) => {
  // A card taken out of Done is work again, so the issue it closed opens with it.
  app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Backlog')
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')[0]?.body).toMatchObject({ status: 'Backlog' })
  await expect.poll(() => app.sent('POST', '/api/board/reopen')).toHaveLength(1)
})

test('Dragging a card below another in its column reorders it and leaves its column alone', async ({
  page,
  app,
}) => {
  // A reorder is a place in the column, not a change of column, so only the position is sent.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second], 'In progress': [], Done: [] })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Backlog', await below(page, 'Second card', 'Backlog'))
  await app.settle()

  const moves = app.sent('POST', '/api/board/items/card-a/move')
  expect(moves).toHaveLength(1)
  expect(moves[0].body).toEqual({ status: null, after: 'card-b' })
  expect(app.sent('POST', '/api/board/close')).toEqual([])
})

test('Dragging another card leaves the grown card grown', async ({ page, app }) => {
  // The release lands outside the card that was pressed, so the click after it is the board's air's.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card' })
  app.board = board({ Ready: [card(), second], 'In progress': [], Done: [] })
  await app.open()

  await face(page).click()
  await expect(grown(page)).toBeVisible()

  await dragCard(page, 'Second card', 'Done')
  await app.settle()

  await expect(column(page, 'Done').getByRole('button', { name: 'Second card' })).toBeVisible()
  await expect(grown(page)).toBeVisible()
})

test('Esc during a pointer drag puts the card back, and the release after it drops nothing', async ({
  page,
  app,
}) => {
  // Esc is the way out of a drag begun by mistake; neither the release nor a later click may drop it.
  app.board = backlogBoard()
  await app.open()

  await carryCard(page, CARD_TITLE, 'Done')
  await page.keyboard.press('Escape')
  await page.mouse.up()
  await page.mouse.click(5, 5)
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
  await expect(inColumn(page, 'Backlog')).toBeVisible()
})

test('Space, the arrows and Space again move a card by keyboard, and say where it went', async ({
  page,
  app,
}) => {
  // The keyboard drag answers to the same rule as the pointer, and says the outcome aloud.
  app.board = backlogBoard()
  await app.open()

  await face(page).focus()
  await page.keyboard.press(' ')
  await page.keyboard.press('ArrowRight')
  await expect(page.getByText('only a run moves cards here')).toBeVisible()
  await page.keyboard.press('ArrowRight')
  await page.keyboard.press(' ')
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')[0]?.body).toMatchObject({ status: 'Done' })
  await expect(page.getByText('moved to Done')).toBeAttached()
})

test('A card picked up by keyboard in a sorted column starts at the place it is drawn', async ({ page, app }) => {
  const older = (itemId: string, number: number, createdAt: string) =>
    card({ itemId, number, title: `Card ${number}`, status: 'Backlog', createdAt })
  app.board = board({
    Backlog: [
      older('card-x', 201, '2026-10-01T00:00:00Z'),
      older('card-y', 202, '2026-10-02T00:00:00Z'),
      // Last in GitHub's order but newest, so drawn first: carried right, it is dropped at the top.
      card({ status: 'Backlog', createdAt: '2026-10-04T00:00:00Z' }),
    ],
    Done: ['card-p', 'card-q', 'card-r'].map((itemId, i) => card({ itemId, number: 301 + i, title: `Done ${i}`, status: 'Done' })),
  })
  await page.addInitScript(() => localStorage.setItem('kn-code.column-sort.project-1', '{"Backlog":"created"}'))
  await app.open()

  await face(page).focus()
  await page.keyboard.press(' ')
  await page.keyboard.press('ArrowRight')
  await page.keyboard.press(' ')
  await app.settle()

  const moved = app.sent('POST', '/api/board/items/card-a/move')[0]?.body as { status?: string; after?: string | null }
  expect(moved).toMatchObject({ status: 'Done' })
  expect(moved.after ?? null).toBeNull()
})

test('A card held by keyboard at the end of a long column stays inside the window', async ({ page, app }) => {
  // Below the last card there is no room left to draw it, so it goes above its gap.
  const many = Array.from({ length: 16 }, (_, i) => card({ itemId: `card-${i}`, number: 200 + i, title: `Card ${i}` }))
  app.board = board({ Ready: [card(), ...many], 'In progress': [], Done: [] })
  await app.open()

  await face(page).focus()
  await page.keyboard.press(' ')
  await page.keyboard.press('End')

  const held = await page.locator('[data-held]').boundingBox()
  const window = page.viewportSize()
  if (held === null || window === null) throw new Error('no card in hand')
  expect(held.y).toBeGreaterThanOrEqual(0)
  expect(held.y + held.height).toBeLessThanOrEqual(window.height)
})

test('A long column runs to the bottom of the window, and a short one ends above it', async ({ page, app }) => {
  // A column cut at the window's edge says it scrolls; a rounded foot above the edge read as its end.
  const many = Array.from({ length: 16 }, (_, i) => card({ itemId: `card-${i}`, number: 200 + i, title: `Card ${i}` }))
  app.board = board({ Ready: [card(), ...many], 'In progress': [], Done: [] })
  await app.open()

  await expect(column(page, 'Ready')).toHaveAttribute('data-column-full', '')
  await expect(column(page, 'Done')).not.toHaveAttribute('data-column-full')
  const long = await column(page, 'Ready').boundingBox()
  const window = page.viewportSize()
  if (long === null || window === null) throw new Error('no Ready column')
  expect(Math.abs(long.y + long.height - window.height)).toBeLessThanOrEqual(1)
})

test('A move GitHub refuses puts the card back and says so where it can be read, in plain words', async ({
  page,
  app,
}) => {
  // The notice has to be on screen, and the card where GitHub still has it. The reason is the
  // plain cause: GitHub's command output is never a reason.
  app.board = backlogBoard()
  app.answer('POST', '/api/board/items/card-a/move', {
    status: 502,
    json: { error: 'The GitHub CLI exited with code 1: gh: HTTP 502' },
  })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()

  await expect(page.getByText(/Couldn.t move #101 to Done\./)).toBeInViewport({ ratio: 1 })
  await expect(page.getByText(/GitHub didn.t take the change\./)).toBeInViewport({ ratio: 1 })
  await expect(page.getByText(/exited with code/)).toHaveCount(0)
  await expect(inColumn(page, 'Backlog')).toBeVisible()
  expect(app.sent('POST', '/api/board/close')).toEqual([])
})

test('With GitHub unreachable the band shows, a drag sends nothing, and ▶ run is gone', async ({
  page,
  app,
}) => {
  // Two failed reads in a row while a board is on screen mean GitHub is away; changes wait.
  app.board = backlogBoard()
  await app.open()
  // Let the first good read land: the band is for a board that is already on screen going away.
  await expect(face(page)).toBeVisible()

  app.answer('GET', '/api/board', () => ({ status: 502, json: { error: 'GitHub did not answer.' } }))

  const refresh = page.getByRole('button', { name: 'Refresh' })
  await refresh.click()
  await expect(refresh).toBeEnabled()
  // One miss is a blip, so nothing is said yet.
  await expect(page.getByText('Could not read the board')).toHaveCount(0)
  await refresh.click()
  await expect(refresh).toBeEnabled()

  await expect(page.getByText(/GitHub can.t be reached/).first()).toBeVisible()
  await expect(page.getByText('Could not read the board')).toHaveCount(0)

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()
  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])

  await face(page).click()
  await expect(grown(page)).toBeVisible()
  await expect(grown(page).getByRole('button', { name: /run/ })).toHaveCount(0)
})

test('A card dropped after one still saving stays after it once the first save lands', async ({ page, app }) => {
  // A save that lands keeps its move's turn; drawn out of turn, the second card jumps to the top.
  // The drop is into Ready, a column drawn in GitHub's order: Done is drawn by close date, which no turn can show.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  const third = card({ itemId: 'card-x', number: 103, title: 'Third card', status: 'Ready' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second], Ready: [third], 'In progress': [], Done: [] })
  let land = () => {}
  let landLater = () => {}
  const landed = new Promise<void>((resolve) => (land = resolve))
  const landedLater = new Promise<void>((resolve) => (landLater = resolve))
  app.answer('POST', '/api/board/items/card-a/move', () => landed.then(() => ({ status: 204 })))
  app.answer('POST', '/api/board/items/card-b/move', () => landedLater.then(() => ({ status: 204 })))
  await app.open()

  await dragCard(page, CARD_TITLE, 'Ready', await below(page, 'Third card', 'Ready'))
  await dragCard(page, 'Second card', 'Ready', await below(page, CARD_TITLE, 'Ready'))
  await expect
    .poll(() => app.sent('POST', '/api/board/items/card-b/move')[0]?.body)
    .toEqual({ status: 'Ready', after: 'card-a' })

  land()
  await app.settle()

  await expect(column(page, 'Ready').locator('[data-slot]')).toContainText(['Third card', CARD_TITLE, 'Second card'])
  landLater()
})

test('Trying a failed close again asks the rule again, and a card whose run started is not closed', async ({
  page,
  app,
}) => {
  // A run may start on the card while the notice waits; closing its issue then would end work under way.
  app.board = backlogBoard()
  app.answer('POST', '/api/board/close', { status: 502, json: { error: 'GitHub refused the close.' } })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()
  await expect(page.getByText(/Couldn.t close #101\./)).toBeVisible()

  app.runs = [run('Working', progress(workflow(), 2))]
  await page.clock.runFor(5_000)
  await app.settle()
  await page.getByRole('button', { name: 'try again' }).click()
  await app.settle()

  expect(app.sent('POST', '/api/board/close')).toHaveLength(1)
  await expect(page.getByText('stop its run first')).toBeVisible()
})

test('A move that fails during the undo notice waits behind it, and the start is still held', async ({
  page,
  app,
}) => {
  // The undo notice holds a run until it ends, so a notice that comes in meanwhile must not end it.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second], 'In progress': [], Done: [] })
  let refuse = () => {}
  const refused = new Promise<void>((resolve) => (refuse = resolve))
  app.answer('POST', '/api/board/items/card-b/move', () =>
    refused.then(() => ({ status: 502, json: { error: 'GitHub refused the move.' } })),
  )
  await app.open()

  await dragCard(page, 'Second card', 'Done')
  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()

  refuse()
  await app.settle()

  expect(app.sent('POST', '/api/runs')).toEqual([])
  await expect(startNotice(page)).toBeVisible()
  await expect(page.getByText(/Couldn.t move #102/)).toHaveCount(0)

  await page.getByRole('button', { name: 'undo' }).click()
  await expect(page.getByText(/Couldn.t move #102 to Done\./)).toBeVisible()
  expect(app.sent('POST', '/api/runs')).toEqual([])
})

test('Trying again a move that reached GitHub after all does not close a card whose run started', async ({
  page,
  app,
}) => {
  // The move's answer was lost but GitHub took it; the close it still owes asks the rule like a drop.
  app.board = backlogBoard()
  app.answer('POST', '/api/board/items/card-a/move', () => {
    app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done' })] })
    app.runs = [run('Working', progress(workflow(), 2))]
    return { status: 502, json: { error: 'GitHub did not answer.' } }
  })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()
  await page.clock.runFor(5_000)
  await app.settle()
  await expect(inColumn(page, 'Done')).toBeVisible()

  await page.getByRole('button', { name: 'try again' }).click()
  await app.settle()

  expect(app.sent('POST', '/api/board/close')).toEqual([])
  await expect(page.getByText('stop its run first')).toBeVisible()
})

test('A move that fails during the undo notice still shows once a second ▶ run takes the notice', async ({
  page,
  app,
}) => {
  // The second ▶ run replaces the undo notice, not the notice waiting behind it: the card snapped back.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  const third = card({ itemId: 'card-c', number: 103, title: 'Third card', status: 'Backlog' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second, third], 'In progress': [], Done: [] })
  let refuse = () => {}
  const refused = new Promise<void>((resolve) => (refuse = resolve))
  app.answer('POST', '/api/board/items/card-c/move', () =>
    refused.then(() => ({ status: 502, json: { error: 'GitHub refused the move.' } })),
  )
  await app.open()

  await dragCard(page, 'Third card', 'Done')
  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()
  refuse()
  await app.settle()

  await startFromBoard(page, 'Second card')
  await expect(page.getByRole('status').filter({ hasText: 'Started #102' })).toBeVisible()
  await expect(page.getByText(/Couldn.t move #103/)).toHaveCount(0)

  const secondNotice = page.getByRole('status').filter({ hasText: 'Started #102' })
  for (let past = 0; (await secondNotice.count()) > 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }
  await expect(page.getByText(/Couldn.t move #103 to Done\./)).toBeVisible()
})

test('Trying a close again a second time still asks the rule, after a move that reached GitHub', async ({
  page,
  app,
}) => {
  // The card arrived in Done from Backlog, so each try at its close is still a drop into Done.
  app.board = backlogBoard()
  let moves = 0
  app.answer('POST', '/api/board/items/card-a/move', () => {
    app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done' })] })
    moves += 1
    return moves === 1 ? { status: 502, json: { error: 'GitHub did not answer.' } } : { status: 204 }
  })
  app.answer('POST', '/api/board/close', { status: 502, json: { error: 'GitHub refused the close.' } })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()
  await page.clock.runFor(5_000)
  await app.settle()
  await page.getByRole('button', { name: 'try again' }).click()
  await app.settle()
  await expect(page.getByText(/Couldn.t close #101\./)).toBeVisible()
  expect(app.sent('POST', '/api/board/close')).toHaveLength(1)

  app.runs = [run('Working', progress(workflow(), 2))]
  await page.clock.runFor(5_000)
  await app.settle()
  await page.getByRole('button', { name: 'try again' }).click()
  await app.settle()

  expect(app.sent('POST', '/api/board/close')).toHaveLength(1)
  await expect(page.getByText('stop its run first')).toBeVisible()
})

/** Two failed reads in a row while the board is on screen: GitHub is away. */
async function goOffline(page: Page, app: App) {
  await expect(face(page)).toBeVisible()
  app.answer('GET', '/api/board', () => ({ status: 502, json: { error: 'GitHub did not answer.' } }))

  const refresh = page.getByRole('button', { name: 'Refresh' })
  await refresh.click()
  await expect(refresh).toBeEnabled()
  await refresh.click()
  await expect(refresh).toBeEnabled()
  await expect(page.getByText(/GitHub can.t be reached/).first()).toBeVisible()
}

test('A card whose ▶ run is held for undo is refused a move out, because its run is about to start', async ({
  page,
  app,
}) => {
  // There is no run to stop yet, and the way out is undo, so the pill says the run is coming.
  app.board = backlogBoard()
  await app.open()

  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()
  // Only a card's face is picked up, so the card grown for ▶ run shrinks first.
  await page.keyboard.press('Escape')
  await expect(grown(page)).toHaveCount(0)

  await carryCard(page, CARD_TITLE, 'Done')
  await expect(page.getByText('its run is about to start')).toBeVisible()
  await expect(page.getByText('stop its run first')).toHaveCount(0)
  await page.mouse.up()
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
})

test('A closed card leaves Done though its run still reads ready, since its run is spent', async ({ page, app }) => {
  // A merged pull request leaves its run Finished; the card's issue is closed, so the run is over.
  app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [mergeableRun()]
  await app.open()

  await dragCard(page, CARD_TITLE, 'Backlog')
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')[0]?.body).toMatchObject({ status: 'Backlog' })
  await expect.poll(() => app.sent('POST', '/api/board/reopen')).toHaveLength(1)
})

test('A card with a run moves between two columns of one role, and nothing closes', async ({ page, app }) => {
  // Columns are compared by role on purpose: Backlog and Ready are both backlog.
  app.board = board({ Backlog: [card({ status: 'Backlog' })], Ready: [], 'In progress': [], Done: [] })
  app.runs = [failedRun()]
  await app.open()

  await dragCard(page, CARD_TITLE, 'Ready')
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')[0]?.body).toMatchObject({ status: 'Ready' })
  expect(app.sent('POST', '/api/board/close')).toEqual([])
})

test('A card whose run was cancelled stays in its column until its run is dealt with', async ({ page, app }) => {
  // A cancelled run stays on its card until it is discarded, or retried into its stage again.
  app.board = backlogBoard()
  app.runs = [cancelledRun()]
  await app.open()

  await carryCard(page, CARD_TITLE, 'Done')
  await expect(page.getByText('merge or discard its run first')).toBeVisible()
  await page.mouse.up()
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
  await expect(inColumn(page, 'Backlog')).toBeVisible()
})

for (const [who, made, reason] of [
  ['going', () => run('Working', progress(workflow(), 2)), 'stop its run first'],
  ['waiting on a person in its plan stage', askingRun, 'its run is waiting on you'],
  ['paused in its review stage', pausedRun, 'its run is waiting on you'],
] as const) {
  test(`A card whose run is ${who} can't be picked up, not even to reorder`, async ({ page, app }) => {
    // The run has the card: only the run moves it on, and the keyboard is told why.
    const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
    app.board = board({ Backlog: [card({ status: 'Backlog' }), second], 'In progress': [], Done: [] })
    app.runs = [made()]
    await app.open()

    await face(page).focus()
    await page.keyboard.press(' ')
    await expect(page.getByText(`refused: ${reason}`)).toBeAttached()

    await dragCard(page, CARD_TITLE, 'Backlog', await below(page, 'Second card', 'Backlog'))
    await app.settle()

    expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
    await expect(column(page, 'Backlog').locator('[data-slot]')).toContainText([CARD_TITLE, 'Second card'])
  })
}

test('Space held down picks a card up once, and its repeats neither drop it nor pick it up again', async ({
  page,
  app,
}) => {
  // A held key repeats; only a fresh press drops the card.
  app.board = backlogBoard()
  await app.open()

  await face(page).focus()
  await page.keyboard.down(' ')
  await page.keyboard.down(' ')
  await page.keyboard.up(' ')
  await page.keyboard.press('ArrowRight')

  await expect(page.getByText('only a run moves cards here')).toBeVisible()
  await expect(page.getByText(/put back in/)).toHaveCount(0)
  await page.keyboard.press('Escape')
})

test('The popup’s reopen waits for the card’s move, then moves it back and reopens the issue', async ({
  page,
  app,
}) => {
  // A reopen while the drop into Done still saves would race its move and close on GitHub.
  app.board = backlogBoard()
  let land = () => {}
  const landed = new Promise<void>((resolve) => (land = resolve))
  app.answer('POST', '/api/board/items/card-a/move', () => landed.then(() => ({ status: 204 })))
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  // The guard against the drag's own click lifts on the next turn of the clock.
  await page.clock.runFor(1)
  await openPopup(page)

  const reopen = dialog(page).getByRole('button', { name: 'reopen' })
  await expect(reopen).toBeDisabled()
  await expect(reopen).toHaveAttribute('title', 'Its move is still saving.')
  await expect(dialog(page).getByRole('button', { name: 'archive' })).toBeDisabled()

  land()
  await expect.poll(() => app.sent('POST', '/api/board/close')).toHaveLength(1)
  await expect(reopen).toBeEnabled()
  await reopen.click()
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move').at(-1)?.body).toMatchObject({ status: 'Backlog' })
  await expect.poll(() => app.sent('POST', '/api/board/reopen')).toHaveLength(1)
})

test('With GitHub unreachable the popup’s reopen is refused with the drag rule’s reason', async ({ page, app }) => {
  // The reopen is a drag out of Done, so it asks the same rule and says its reason.
  app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  await app.open()
  await goOffline(page, app)

  await openPopup(page)
  const reopen = dialog(page).getByRole('button', { name: 'reopen' })
  await expect(reopen).toBeDisabled()
  await expect(reopen).toHaveAttribute('title', 'GitHub can’t be reached')
})

test('The popup’s reopen is refused while a ▶ run start is held for undo, with the drag rule’s reason', async ({
  page,
  app,
}) => {
  // Not offline only: the reopen asks the drag rule, so any of its reasons holds it back.
  app.board = backlogBoard()
  await app.open()

  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(grown(page)).toHaveCount(0)

  // Closed on GitHub meanwhile, and read back in Done.
  app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  await page.getByRole('button', { name: 'Refresh' }).click()
  await expect(inColumn(page, 'Done')).toBeVisible()

  await openPopup(page)
  const reopen = dialog(page).getByRole('button', { name: 'reopen' })
  await expect(reopen).toBeDisabled()
  await expect(reopen).toHaveAttribute('title', 'its run is about to start')
})

test('A start the server refuses says why in its own words, and try again waits while GitHub is away', async ({
  page,
  app,
}) => {
  // The refusal replaces the undo notice that said the run began; a status code is never a reason.
  app.board = backlogBoard()
  app.answer('POST', '/api/runs', { status: 400, json: { error: 'This card already has a run going.' } })
  await app.open()

  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  const refusal = page.getByRole('alert').filter({ hasText: 'Could not start #101' })
  await expect(refusal).toBeVisible()
  await expect(refusal).toContainText('This card already has a run going.')
  await expect(refusal).not.toContainText(/\b400\b/)
  await expect(refusal.getByRole('button', { name: 'try again' })).toBeVisible()

  await page.keyboard.press('Escape')
  await goOffline(page, app)
  await expect(refusal).toBeVisible()
  await expect(refusal.getByRole('button', { name: 'try again' })).toHaveCount(0)
})

test('A start refused because the project’s picked branch is missing says the branch sentence', async ({
  page,
  app,
}) => {
  const sentence = 'gone is not a branch of acme/shop on GitHub. Pick another branch.'
  app.board = backlogBoard()
  app.answer('POST', '/api/runs', { status: 409, json: { error: sentence } })
  await app.open()

  await startFromBoard(page)
  for (let past = 0; app.sent('POST', '/api/runs').length === 0 && past < UNDO_MS + 500; past += 100) {
    await page.clock.runFor(100)
    await app.settle()
  }

  const refusal = page.getByRole('alert').filter({ hasText: 'Could not start #101' })
  await expect(refusal).toContainText(sentence)
  await expect(refusal).not.toContainText(/\b409\b/)
})

test('A failed move waiting behind the undo notice is still shown after another card is dropped', async ({
  page,
  app,
}) => {
  // The waiting notice has not been seen, and its card has already snapped back.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  const third = card({ itemId: 'card-c', number: 103, title: 'Third card', status: 'Backlog' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second, third], 'In progress': [], Done: [] })
  let refuse = () => {}
  const refused = new Promise<void>((resolve) => (refuse = resolve))
  app.answer('POST', '/api/board/items/card-b/move', () =>
    refused.then(() => ({ status: 502, json: { error: 'GitHub refused the move.' } })),
  )
  await app.open()

  await dragCard(page, 'Second card', 'Done')
  await startFromBoard(page)
  await expect(startNotice(page)).toBeVisible()
  refuse()
  await app.settle()

  await dragCard(page, 'Third card', 'Done')
  await app.settle()
  expect(app.sent('POST', '/api/board/items/card-c/move')).toHaveLength(1)

  await page.getByRole('button', { name: 'undo' }).click()
  await expect(page.getByText(/Couldn.t move #102 to Done\./)).toBeVisible()
})

test('A card archived while its move settles is not brought back by that move', async ({ page, app }) => {
  // GitHub no longer has the card, so the move drawn ahead of the reads has nothing to draw.
  app.board = backlogBoard()
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  // The close is followed at once by a read, which still has the card where GitHub's lagging read
  // left it. The board empties only once that read has reached the stub, which fixes its reply on
  // arrival: emptied sooner, the read takes the card away before it can be archived.
  const readsAfterClose = () => {
    const close = app.calls.findIndex((call) => call.method === 'POST' && call.path === '/api/board/close')
    return close < 0 ? [] : app.calls.slice(close + 1).filter((call) => call.method === 'GET' && call.path === '/api/board')
  }
  await expect.poll(() => readsAfterClose().length).toBeGreaterThan(0)

  app.board = board({ Backlog: [], 'In progress': [], Done: [] })
  await face(page).click()
  await grown(page).getByRole('button', { name: 'archive' }).click()
  await app.settle()

  expect(app.sent('POST', '/api/board/archive')).toHaveLength(1)
  await expect(face(page)).toHaveCount(0)
})

test('A pointer drag ends when the window loses focus, and the release after it drops nothing', async ({
  page,
  app,
}) => {
  // The release can be lost to another window, so the card goes back rather than following the pointer.
  app.board = backlogBoard()
  await app.open()

  await carryCard(page, CARD_TITLE, 'Done')
  await page.evaluate(() => window.dispatchEvent(new Event('blur')))
  await page.mouse.up()
  await app.settle()

  expect(app.sent('POST', '/api/board/items/card-a/move')).toEqual([])
  await expect(inColumn(page, 'Backlog')).toBeVisible()
})

for (const [who, made] of [
  ['a paused run', pausedRun],
  ['a run waiting at a gate', () => ({ ...askingRun(), pullRequestNumber: 12 })],
] as const) {
  test(`With GitHub unreachable the cancel of ${who} waits, in the popup`, async ({ page, app }) => {
    // No agent is going, and its cancel would close the draft on GitHub, which cannot be reached.
    app.board = backlogBoard()
    app.runs = [made()]
    await app.open()
    await goOffline(page, app)

    await openPopup(page)
    const cancel = dialog(page).getByRole('button', { name: 'cancel run' })
    await expect(cancel).toBeDisabled()
    await expect(cancel).toHaveAttribute('title', 'GitHub can’t be reached')
  })
}

test('A save-failed notice already shown stays when another card is dropped', async ({ page, app }) => {
  // The notice stays until it is dealt with, and its try again is the failed card's only one.
  const second = card({ itemId: 'card-b', number: 102, title: 'Second card', status: 'Backlog' })
  const third = card({ itemId: 'card-c', number: 103, title: 'Third card', status: 'Backlog' })
  app.board = board({ Backlog: [card({ status: 'Backlog' }), second, third], 'In progress': [], Done: [] })
  app.answer('POST', '/api/board/close', { status: 502, json: { error: 'GitHub refused the close.' } })
  await app.open()

  await dragCard(page, CARD_TITLE, 'Done')
  await app.settle()
  await expect(page.getByText(/Couldn.t close #101\./)).toBeVisible()

  await dragCard(page, 'Third card', 'Backlog', 10)
  await app.settle()
  expect(app.sent('POST', '/api/board/items/card-c/move')).toHaveLength(1)
  await expect(page.getByText(/Couldn.t close #101\./)).toBeVisible()
})

test('A reopen GitHub refuses says the plain cause in the popup, never the command’s output', async ({
  page,
  app,
}) => {
  // The popup's reopen is the drag out of Done's two writes, and words a failure the same way.
  app.board = board({ Backlog: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.answer('POST', '/api/board/reopen', {
    status: 502,
    json: { error: 'The GitHub CLI exited with code 1: gh: HTTP 502' },
  })
  await app.open()

  await openPopup(page)
  await dialog(page).getByRole('button', { name: 'reopen' }).click()

  await expect(dialog(page).getByText(/GitHub didn.t take the change\./)).toBeVisible()
  await expect(dialog(page).getByText(/exited with code/)).toHaveCount(0)
})

test('With GitHub unreachable the popup holds back retry and discard', async ({ page, app }) => {
  // Both write to GitHub; the board's word that it is away stands in the popup too.
  app.board = backlogBoard()
  app.runs = [failedRun()]
  await app.open()
  await goOffline(page, app)

  await openPopup(page)
  await expect(dialog(page).getByRole('button', { name: 'retry edit' })).toBeDisabled()
  await expect(dialog(page).getByRole('button', { name: 'discard' })).toBeDisabled()
})

test('With GitHub unreachable the popup holds back continue anyway at a waiting decision', async ({ page, app }) => {
  // Its answer sets the run pushing, and GitHub cannot be reached to take the push.
  const deciding = decidingRun()
  app.board = backlogBoard()
  app.runs = [
    {
      ...deciding,
      pauses: deciding.pauses.map((pause) => ({
        ...pause,
        ifContinuedWithoutResolution: 'The review ends here, and the pull request is left as it is.',
      })),
    },
  ]
  await app.open()
  await goOffline(page, app)

  await openPopup(page)
  const ending = dialog(page).getByRole('button', { name: 'continue anyway', exact: true })
  await expect(ending).toBeDisabled()
  await expect(ending).toHaveAttribute('title', 'GitHub can’t be reached')
})

test('GitHub coming back while the popup shows gives retry and discard back', async ({ page, app }) => {
  // The board keeps reading behind the popup, so its word on GitHub does not go stale.
  app.board = backlogBoard()
  app.runs = [failedRun()]
  await app.open()
  await goOffline(page, app)

  await openPopup(page)
  const retry = dialog(page).getByRole('button', { name: 'retry edit' })
  const discard = dialog(page).getByRole('button', { name: 'discard' })
  await expect(retry).toBeDisabled()
  await expect(discard).toBeDisabled()

  app.answer('GET', '/api/board', () => ({ json: app.board }))
  await page.clock.runFor(REFRESH_MS)
  await app.settle()
  await expect(retry).toBeEnabled()
  await expect(discard).toBeEnabled()
})

test('A card with no local run draws another computer’s run and offers no cancel', async ({ page, app }) => {
  // The run is under way elsewhere: the card says so with its chip, its steps and the login, and has
  // no button because a run has one writer, the computer that ran it.
  app.answer('GET', '/api/board/remote-runs', () => ({ json: [remoteRun()] }))
  await app.open()

  await expect(face(page)).toContainText('running')
  await expect(face(page).getByRole('img', { name: /plan done, edit running/ })).toBeVisible()
  await expect(face(page)).toContainText('Running on another computer, started by cookc.')

  await face(page).click()

  await expect(grown(page)).toContainText('Running on another computer, started by cookc.')
  await expect(grown(page).getByRole('button', { name: /cancel run/ })).toHaveCount(0)
})

test('A card with a local run draws it, not another computer’s newer one', async ({ page, app }) => {
  app.runs = [run('Working', progress(workflow(), 2))]
  app.answer('GET', '/api/board/remote-runs', () => ({ json: [remoteRun()] }))
  await app.open()

  await expect(face(page)).toContainText('claude: implementing')
  await expect(face(page)).not.toContainText('another computer')
})

test('A failed read of another computer’s runs keeps the last answer drawn', async ({ page, app }) => {
  // The board keeps polling, but its remote-runs read may fail: the last good runs stay on screen
  // until a later read replaces them.
  let boardReads = 0
  let failures = 0
  let failing = false
  app.answer('GET', '/api/board', () => {
    boardReads += 1
    return { json: { ...app.board, fetchedAt: new Date(NOW + boardReads * 1000).toISOString() } }
  })
  app.answer('GET', '/api/board/remote-runs', () => {
    if (!failing) return { json: [remoteRun()] }

    failures += 1
    return { status: 502, json: { error: 'no' } }
  })
  await app.open()
  await expect(face(page)).toContainText('Running on another computer, started by cookc.')

  failing = true
  await page.clock.runFor(REFRESH_MS)
  await app.settle()

  await expect.poll(() => failures).toBeGreaterThan(0)
  await expect(face(page)).toContainText('Running on another computer, started by cookc.')
})

test('The open board asks the tool to let go of ended runs when it opens and on every thirty-second read', async ({ page, app }) => {
  // The server's five-minute limit decides whether a pass runs; the browser still asks on every poll.
  await app.open()
  await app.settle()
  await expect.poll(() => app.sent('POST', '/api/runs/let-go').length).toBe(1)

  await page.clock.runFor(REFRESH_MS)
  await app.settle()
  await expect.poll(() => app.sent('POST', '/api/runs/let-go').length).toBe(2)
})
