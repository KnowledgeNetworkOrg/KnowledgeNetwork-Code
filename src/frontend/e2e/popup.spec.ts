import type { Page } from '@playwright/test'
import { REFRESH_MS, POLL_MS, column, dialog, face, grown, holdsFocus, openButton, openPopup } from './support/board'
import {
  askingRun,
  board,
  cancelledRun,
  card,
  decidingRun,
  failedRun,
  finishedRun,
  heldFilesRun,
  interruptedRun,
  judgeAskedAgainRun,
  judgeAskingRun,
  manyJudgeSessions,
  mergeableRun,
  outsideCardRun,
  OUTSIDE_CARD_TEXT,
  ownRunProfile,
  pausedRun,
  progress,
  remoteRun,
  reviewedRun,
  run,
  runDefaults,
  runProfileValues,
  runProfiles,
  twoReviewerRun,
  workflow,
} from './support/data'
import { expect, test } from './support/test'
import type { JudgeSession, PullRequestRun, Run, RunSpend } from '../src/api/runs'

const ENDING_SENTENCE =
  'The tests end here, and the check that did not pass is left and recorded on the pull request. The reviews come next.'

/** The same run with a pause that says what its ending choice would do. */
const withEnding = (run: Run, sentence = ENDING_SENTENCE): Run => ({
  ...run,
  pauses: run.pauses.map((pause) => ({ ...pause, ifContinuedWithoutResolution: sentence })),
})

// The start sheet has no role of its own; it is the outermost box in the popup that holds a cancel button.
const startSheet = (page: Page) =>
  dialog(page)
    .locator('div')
    .filter({ has: page.getByRole('button', { name: 'cancel', exact: true }) })
    .first()

test('The open pill opens the popup with focus inside it, and Esc closes it with focus back on the pill', async ({
  page,
  app,
}) => {
  // A popup that takes focus and never gives it back strands a keyboard user at the top of the page.
  await app.open()
  await openPopup(page)

  await expect(holdsFocus(page, dialog(page))).toHaveCount(1)

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
  await expect(openButton(page)).toBeFocused()
})

test('A card that changed column while its popup was open still takes focus when the popup closes', async ({
  page,
  app,
}) => {
  // The open pill that opened the popup is gone once the card is drawn in its new column, so focus would fall to the page.
  await app.open()
  await openPopup(page)

  app.board = board({ Ready: [], 'In progress': [card({ status: 'In progress' })], Done: [] })
  await page.clock.fastForward(REFRESH_MS)
  await expect(column(page, 'In progress').locator('[data-open]')).toBeVisible()
  await expect(dialog(page)).toBeVisible()

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
  await expect(grown(page)).toBeFocused()
})

test('Run again opens the start sheet with focus inside it; Esc closes the sheet and a second Esc closes the popup', async ({
  page,
  app,
}) => {
  // One Esc used to close the popup with the sheet still open on it, and a sheet closed by a button took Esc away with it.
  app.runs = [finishedRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: /run again/ }).click()
  await expect(startSheet(page)).toBeVisible()
  await expect(dialog(page).getByLabel('Profile for this run')).toBeVisible()
  await expect(holdsFocus(page, startSheet(page))).toHaveCount(1)

  await page.keyboard.press('Escape')

  await expect(startSheet(page)).toBeHidden()
  await expect(dialog(page)).toBeVisible()
  await expect(holdsFocus(page, dialog(page))).toHaveCount(1)

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
})

test('With the start sheet open, Esc on an open section of the card text closes the sheet and leaves the popup', async ({
  page,
  app,
}) => {
  // A section shown open is not a list with an Esc of its own, so the key is the sheet's; it once closed the popup instead.
  app.runs = [finishedRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('tab', { name: /the card/ }).click()
  await dialog(page).getByRole('button', { name: /run again/ }).click()
  await expect(startSheet(page)).toBeVisible()

  await dialog(page).getByRole('button', { name: 'Context', expanded: true }).focus()
  await page.keyboard.press('Escape')

  await expect(startSheet(page)).toBeHidden()
  await expect(dialog(page)).toBeVisible()
})

test('In a short popup the start sheet scrolls inside the popup, with its top edge still in view', async ({
  page,
  app,
}) => {
  // The popup clips what leaves its box, so a sheet taller than the popup lost its top edge where no scroll reached it.
  await page.setViewportSize({ width: 1000, height: 420 })
  app.runs = [finishedRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: /run again/ }).click()
  await expect(dialog(page).getByText('Asking the agents which models they offer…')).toHaveCount(0)

  // `startSheet` is the outermost box with a cancel button, so the sheet's own box is found by its scroll.
  const sheet = await dialog(page)
    .getByRole('button', { name: 'cancel', exact: true })
    .evaluate((button) => {
      let box = button.parentElement
      while (box !== null && getComputedStyle(box).overflowY !== 'auto') box = box.parentElement
      if (box === null) return null

      return { top: box.getBoundingClientRect().top, scrollHeight: box.scrollHeight, clientHeight: box.clientHeight }
    })
  const popup = await dialog(page).boundingBox()
  if (popup === null) throw new Error('the popup is not on the page')
  if (sheet === null) throw new Error('the start sheet does not scroll')

  expect(sheet.top).toBeGreaterThanOrEqual(popup.y)
  expect(sheet.scrollHeight).toBeGreaterThan(sheet.clientHeight)
})

test('Esc in an answer box with words in it keeps the words and the popup; in the empty box it closes the popup', async ({
  page,
  app,
}) => {
  // Words typed for a run are lost for good if an Esc pressed from habit closes the popup over them.
  app.runs = [askingRun()]
  await app.open()
  await openPopup(page)

  const answer = dialog(page).getByRole('textbox', { name: 'Your answer' })
  await answer.fill('Keep the next parameter and drop the rest.')
  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeVisible()
  await expect(answer).toHaveValue('Keep the next parameter and drop the rest.')

  await answer.fill('')
  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
})

test('A text selection dragged out over the dim margin leaves the popup open, and a click on the margin closes it', async ({
  page,
  app,
}) => {
  // Letting go of a selection over the margin looks like a click on it, and only a press that began there may close the popup.
  await app.open()
  await openPopup(page)

  const text = await dialog(page).getByText('Opening /login?next=/cart drops the query string').boundingBox()
  if (text === null) throw new Error('The text of the card is not on the page.')

  await page.mouse.move(text.x + 4, text.y + 4)
  await page.mouse.down()
  await page.mouse.move(20, text.y + 4, { steps: 8 })
  await page.mouse.up()

  await expect(dialog(page)).toBeVisible()

  await page.mouse.click(20, text.y + 4)

  await expect(dialog(page)).toBeHidden()
})

test('A refused merge shows its notice, and dismissing it keeps focus inside the popup', async ({ page, app }) => {
  // The button that was pressed is replaced, and focus that falls to the page leaves Esc and Tab with nothing to act on.
  app.runs = [mergeableRun()]
  app.answer('POST', '/api/runs/run-1/merge', {
    status: 409,
    json: { error: 'Pull request #12 has a merge conflict.' },
  })
  await app.open()
  await openPopup(page)

  // Pressed from the keyboard, not clicked: a clicked button gets no focus in Safari, and focus on it is what is lost.
  await dialog(page).getByRole('button', { name: /merge PR #12/ }).press('Enter')
  await page.getByRole('alertdialog').getByRole('button', { name: /merge PR #12/ }).press('Enter')

  const notice = dialog(page).getByRole('alert')
  await expect(notice).toContainText('Could not merge the pull request')
  await expect(notice).toContainText('Pull request #12 has a merge conflict.')

  await notice.getByRole('button', { name: 'dismiss' }).press('Enter')

  await expect(notice).toBeHidden()
  await expect(holdsFocus(page, dialog(page))).toHaveCount(1)
})

test('A refused retry shows the server’s sentence and offers run again beside retry', async ({ page, app }) => {
  // A working copy gone from disk cannot be retried, and only the server can say so, so the way out appears with its refusal.
  app.runs = [failedRun()]
  app.answer('POST', '/api/runs/run-1/retry', {
    status: 409,
    json: { error: 'The working copy is no longer on disk.' },
  })
  await app.open()
  await openPopup(page)

  const retry = dialog(page).getByRole('button', { name: /retry/ })
  const again = dialog(page).getByRole('button', { name: /run again/ })
  await expect(retry).toBeVisible()
  await expect(again).toHaveCount(0)

  await retry.click()

  await expect(dialog(page).getByRole('alert')).toContainText('The working copy is no longer on disk.')
  await expect(again).toBeVisible()
  await expect(retry).toBeVisible()
})

test('A step that has not started cannot be picked, and a stop the reader picked stays picked as the run moves on', async ({
  page,
  app,
}) => {
  app.runs = [reviewedRun(false)]
  await app.open()
  await openPopup(page)

  const land = dialog(page).getByRole('tab', { name: 'land', exact: true })
  await expect(land).toHaveAttribute('aria-disabled', 'true')
  await land.click({ force: true })
  await expect(land).not.toHaveAttribute('aria-selected', 'true')

  const review = dialog(page).getByRole('tab', { name: 'review', exact: true }).first()
  await review.click()
  await expect(review).toHaveAttribute('aria-selected', 'true')

  app.runs = [reviewedRun(true)]
  await page.clock.runFor(POLL_MS)

  await expect(dialog(page).getByRole('tab', { name: 'fix', exact: true })).toBeVisible()
  await expect(review).toHaveAttribute('aria-selected', 'true')
  await expect(dialog(page).locator('[data-part="step-head"]')).toContainText('review')
})

test('A round of two reviewers is one tab with two marks, and the switch keeps each reviewer’s own detail', async ({
  page,
  app,
}) => {
  app.runs = [twoReviewerRun()]
  await app.open()
  await openPopup(page)

  const review = dialog(page).getByRole('tab', { name: /review ×2/ })
  await expect(review).toHaveCount(1)
  await expect(review).toHaveAccessibleName(/reviewer done, second reviewer running/)
  // The first review keeps its own stop: only the round of two is composed.
  await expect(dialog(page).getByRole('tab', { name: 'review', exact: true })).toHaveCount(1)

  await review.click()

  const second = dialog(page).getByRole('button', { name: 'second reviewer', exact: true })
  const journey = dialog(page).getByRole('button', { name: 'reviewer', exact: true })
  await expect(second).toHaveAttribute('aria-pressed', 'true')
  await expect(dialog(page).locator('[data-part="step-head"]')).toContainText('review ×2')
  await expect(dialog(page).locator('b').filter({ hasText: 'second reviewer' })).toHaveCount(1)

  await journey.click()

  await expect(journey).toHaveAttribute('aria-pressed', 'true')
  await expect(dialog(page).locator('b').filter({ hasText: 'second reviewer' })).toHaveCount(0)
  await expect(dialog(page).locator('b').filter({ hasText: '0:10' })).toHaveCount(1)
  await expect(dialog(page).getByRole('button', { name: /back to the current step/ })).toHaveCount(0)

  // Picking another stop drops the reviewer pick, so the stop opens on its default again.
  await second.click()
  await expect(second).toHaveAttribute('aria-pressed', 'true')
  await dialog(page).getByRole('tab', { name: 'fix', exact: true }).click()
  await review.click()
  await expect(second).toHaveAttribute('aria-pressed', 'true')

  // The pick outlives a poll that moves the run on, even where the default changes under it.
  await journey.click()
  await expect(journey).toHaveAttribute('aria-pressed', 'true')

  app.runs = [twoReviewerRun('failed')]
  await page.clock.runFor(POLL_MS)

  await expect(review).toHaveAttribute('aria-selected', 'true')
  await expect(review).toHaveAccessibleName(/reviewer done, second reviewer failed/)
  await expect(journey).toHaveAttribute('aria-pressed', 'true')
  await expect(second).toHaveAttribute('aria-pressed', 'false')
  await expect(dialog(page).locator('b').filter({ hasText: '0:10' })).toHaveCount(1)
  await expect(dialog(page).locator('b').filter({ hasText: '0:20' })).toHaveCount(0)
})

test('An opened run shows a finished agent step’s cost, turns and tokens, and the run’s total in its header, with what was not reported left out', async ({
  page,
  app,
}) => {
  const spend: RunSpend = {
    attempts: [
      {
        stepId: 2,
        attempt: 1,
        outcome: 'Succeeded',
        finishedAt: '2026-10-05T11:55:00Z',
        model: 'sonnet',
        durationMs: 4_321,
        turns: 8,
        sizeInDollars: 0.31,
        usage: {
          inputTokens: 12_400,
          outputTokens: 3_100,
          cacheReadTokens: null,
          cacheWriteTokens: null,
          reasoningTokens: null,
          modelTime: null,
        },
      },
      ...Array.from({ length: 5 }, (_, at) => ({
        stepId: 10 + at,
        attempt: 1,
        outcome: 'Succeeded',
        finishedAt: '2026-10-05T11:55:00Z',
        model: null,
        durationMs: null,
        turns: null,
        sizeInDollars: 0.01,
        usage: null,
      })),
      ...Array.from({ length: 3 }, (_, at) => ({
        stepId: 20 + at,
        attempt: 1,
        outcome: 'Succeeded',
        finishedAt: '2026-10-05T11:55:00Z',
        model: null,
        durationMs: null,
        turns: null,
        sizeInDollars: null,
        usage: null,
      })),
    ],
    sizeInDollars: 0.28,
    attemptsWithoutAFigure: 3,
    durationMs: 4_321,
    turns: 8,
    usage: {
      inputTokens: 1_200_000,
      outputTokens: 85_000,
      cacheReadTokens: null,
      cacheWriteTokens: null,
      reasoningTokens: null,
      modelTime: null,
    },
  }

  app.runs = [run('Working', progress(workflow(), 3, 'Running'))]
  app.answer('GET', '/api/runs/run-1/spend', { json: spend })
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('tab', { name: 'plan', exact: true }).click()

  const facts = dialog(page).locator('[data-part="step-head"]').locator('..')

  await expect(facts.locator('b').filter({ hasText: '$0.31' })).toHaveCount(1)
  await expect(facts.locator('span').filter({ hasText: /^turns8$/ })).toHaveCount(1)
  await expect(facts.locator('b').filter({ hasText: '12.4k in, 3.1k out' })).toHaveCount(1)

  await expect(dialog(page).locator('span').filter({ hasText: /^\$0\.28step cost so far$/ })).toHaveCount(1)
  await expect(dialog(page).locator('span').filter({ hasText: /^1\.2Mtokens in, 85k out$/ })).toHaveCount(1)
  await expect(dialog(page).locator('b').filter({ hasText: '3 of 9' })).toHaveCount(1)
  await expect(dialog(page)).toContainText(
    "Each cost is the agent's own estimate at pay-as-you-go prices, not a bill. On a subscription it measures use, not spend.",
  )

  await dialog(page).getByRole('tab', { name: 'edit', exact: true }).click()

  await expect(facts.locator('span').filter({ hasText: /^cost/ })).toHaveCount(0)

  app.runs = [finishedRun()]
  await page.clock.runFor(POLL_MS)

  await expect(dialog(page).locator('span').filter({ hasText: /^\$0\.28step cost$/ })).toHaveCount(1)
  await expect(dialog(page)).not.toContainText('step cost so far')
})

test('A card that has never run shows the steps start would run, none of them can be picked, and change… redraws who does them', async ({
  page,
  app,
}) => {
  // A reviewer the profile sets stays put when the writer changes; this test is about the one that follows.
  app.answer('GET', '/api/runs/defaults', {
    json: runDefaults({
      reviewer: { agent: 'opencode', model: 'opencode/big-pickle', effort: '', from: 'Automatic' },
    }),
  })
  await app.open()
  await openPopup(page)

  const stops = dialog(page).getByRole('tab')
  await expect(stops).toHaveText([
    /^the card/,
    /^prepare$/,
    /^plan\s*claude$/,
    /^edit\s*claude$/,
    /^check\s*claude$/,
    /^review\s*opencode reviews$/,
    /^land$/,
  ])
  await expect(stops.first()).toHaveAttribute('aria-selected', 'true')

  await stops.nth(2).click({ force: true })
  await expect(stops.first()).toHaveAttribute('aria-selected', 'true')
  await expect(stops.nth(2)).toHaveAttribute('aria-selected', 'false')

  await dialog(page).getByRole('button', { name: 'change…', exact: true }).click()
  await dialog(page).getByRole('group', { name: /^Agent/ }).getByRole('radio', { name: 'opencode' }).check()
  await dialog(page).getByRole('button', { name: 'done', exact: true }).click()

  await expect(stops).toHaveText([
    /^the card/,
    /^prepare$/,
    /^plan\s*opencode$/,
    /^edit\s*opencode$/,
    /^check\s*opencode$/,
    /^review\s*claude reviews$/,
    /^land$/,
  ])
})

test('The opened card names the profile in its footer, and its change sheet offers the menu and refills from it', async ({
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
  await openPopup(page)

  await expect(
    dialog(page).getByText('Everyday: run with claude, reviewed by opencode'),
  ).toBeVisible()

  await dialog(page).getByRole('button', { name: 'change…', exact: true }).click()

  const menu = dialog(page).getByLabel('Profile for this run')
  await expect(menu).toHaveValue('Everyday')
  await expect(
    dialog(page).getByText('claude · claude-sonnet-5-5 · xhigh, reviewed by opencode · opencode/big-pickle · Balanced'),
  ).toBeVisible()

  await menu.selectOption('Cheap')

  await expect(dialog(page).getByLabel('Agent model', { exact: true })).toHaveValue('claude-opus-5-5')
  await expect(
    dialog(page).getByText('claude · claude-opus-5-5 · high, reviewed by opencode · opencode/big-pickle · Minimal'),
  ).toBeVisible()
})

test('A card with a run under way on another computer opens it read-only, with no run button and start still offered', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/board/remote-runs', () => ({
    json: [
      remoteRun({
        block: {
          v: 1,
          card: 101,
          state: 'under-way',
          startedBy: 'cookc',
          profile: 'team',
          steps: [
            {
              key: 'step-plan-1',
              name: 'plan',
              kind: 'Plan',
              state: 'done',
              who: 'claude',
              model: 'sonnet',
              sentence: 'Planned the change.',
            },
            { key: 'step-edit-1', name: 'edit', kind: 'Edit', state: 'running', who: 'claude' },
          ],
        },
      }),
    ],
  }))
  await app.open()
  // The popup opens over a board that already draws the run, so no start preview is asked for first.
  await expect(face(page)).toContainText('Running on another computer, started by cookc.')
  await openPopup(page)

  const popup = dialog(page)
  const stops = popup.getByRole('tab')

  await expect(popup).toContainText('Running on another computer, started by cookc. Profile: team.')
  await expect(popup.getByRole('link', { name: /pull request #12/ })).toHaveAttribute(
    'href',
    'https://github.com/acme/shop/pull/12',
  )

  // The other computer's steps stand where a start's planned steps would, the one the run is at picked.
  await expect(stops).toHaveText([/^the card/, /^plan/, /^edit/])
  await expect(stops.nth(2)).toHaveAttribute('aria-selected', 'true')
  await app.settle()
  expect(app.sent('GET', '/api/workflow')).toHaveLength(0)

  await stops.nth(1).click()
  await expect(stops.nth(1)).toHaveAttribute('aria-selected', 'true')
  await expect(popup).toContainText('Planned the change.')
  await expect(popup).toContainText('sonnet')

  // With the done step picked, only the chip at the top still reads running.
  await expect(popup.getByText('running', { exact: true })).toHaveCount(1)

  for (const name of [/cancel/, /resume/, /retry/, /pause/, /answer/, /merge/, /discard/]) {
    await expect(popup.getByRole('button', { name })).toHaveCount(0)
  }

  await expect(popup.getByRole('button', { name: 'change…', exact: true })).toBeVisible()
  await expect(popup.getByRole('button', { name: /start$/ })).toBeEnabled()
})

test('A card whose run on another computer lists the whole workflow opens on the step the run is at, and back to the current step goes there', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/board/remote-runs', () => ({
    json: [
      remoteRun({
        block: {
          v: 1,
          card: 101,
          state: 'under-way',
          startedBy: 'cookc',
          steps: [
            {
              key: 'step-plan-1',
              name: 'plan',
              kind: 'Plan',
              state: 'done',
              who: 'claude',
              model: 'sonnet',
              sentence: 'Planned the change.',
            },
            { key: 'step-edit-1', name: 'edit', kind: 'Edit', state: 'running', who: 'claude', model: 'haiku-edit' },
            { key: 'step-check-1', name: 'check', kind: 'Check', state: 'next', who: 'claude' },
            { key: 'step-review-1', name: 'review', kind: 'Review', state: 'next', who: 'claude' },
            { key: 'step-land-1', name: 'land', kind: 'Land', state: 'next', who: 'the tool' },
          ],
        },
      }),
    ],
  }))
  await app.open()
  await expect(face(page)).toContainText('Running on another computer, started by cookc.')
  await openPopup(page)

  const popup = dialog(page)
  const stops = popup.getByRole('tab')
  const back = popup.getByRole('button', { name: /back to the current step/ })

  await expect(stops).toHaveText([/^the card/, /^plan/, /^edit/, /^check/, /^review/, /^land/])
  await expect(stops.nth(2)).toHaveAttribute('aria-selected', 'true')
  await expect(stops.nth(5)).toHaveAttribute('aria-selected', 'false')
  await expect(popup).toContainText('haiku-edit')
  await expect(back).toHaveCount(0)

  await stops.nth(1).click()
  await expect(stops.nth(1)).toHaveAttribute('aria-selected', 'true')
  await expect(back).toBeVisible()

  await back.click()
  await expect(stops.nth(2)).toHaveAttribute('aria-selected', 'true')
  await expect(back).toHaveCount(0)
})

test('A card with a local run and a run on another computer opens the local run', async ({ page, app }) => {
  app.runs = [reviewedRun(false)]
  app.answer('GET', '/api/board/remote-runs', () => ({ json: [remoteRun()] }))
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'cancel run' })).toBeVisible()
  await expect(dialog(page)).not.toContainText('another computer')
  await expect(dialog(page).getByRole('link', { name: /pull request #12/ })).toHaveCount(0)
})

test('A run on another computer with no block draws its line and chip, no steps, and the card’s text', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/board/remote-runs', () => ({ json: [remoteRun({ block: undefined })] }))
  await app.open()
  await expect(face(page)).toContainText('Running on another computer.')
  await openPopup(page)

  const popup = dialog(page)
  const stops = popup.getByRole('tab')

  await expect(popup).toContainText('running')
  await expect(popup).toContainText('Running on another computer.')
  await expect(popup.getByRole('link', { name: /pull request #12/ })).toBeVisible()
  await expect(stops).toHaveCount(1)
  await expect(stops.first()).toHaveAttribute('aria-selected', 'true')
  await expect(popup).toContainText('drops the query string')
  await app.settle()
  expect(app.sent('GET', '/api/workflow')).toHaveLength(0)
})

test('At a waiting decision the popup shows what continue anyway would end, under the answer box', async ({
  page,
  app,
}) => {
  app.runs = [withEnding(decidingRun())]
  await app.open()
  await openPopup(page)

  const answer = dialog(page).getByRole('textbox', { name: 'Your answer' })
  const ending = dialog(page).getByRole('button', { name: 'continue anyway', exact: true })

  await expect(answer).toBeVisible()
  await expect(ending).toBeVisible()
  await expect(dialog(page)).toContainText(ENDING_SENTENCE)

  const [box, button] = await Promise.all([answer.boundingBox(), ending.boundingBox()])
  if (box === null || button === null) throw new Error('the answer box or the ending choice is not on the page')
  expect(button.y).toBeGreaterThan(box.y)
})

test('At a waiting decision the footer offers pause run and not the ending choice', async ({ page, app }) => {
  app.runs = [withEnding(decidingRun())]
  await app.open()
  await openPopup(page)

  const pause = dialog(page).getByRole('button', { name: 'pause run', exact: true })
  await expect(dialog(page).getByRole('button', { name: 'Continue with feedback' })).toBeVisible()
  await expect(pause).toBeVisible()
  await expect(pause.locator('..').getByRole('button', { name: 'continue anyway', exact: true })).toHaveCount(0)
  await expect(dialog(page).getByRole('button', { name: 'continue without resolution', exact: true })).toHaveCount(0)
  await expect(dialog(page).getByRole('button', { name: /cancel/ })).toHaveCount(0)
})

test('Pressing continue anyway asks first and sends nothing until it is confirmed', async ({ page, app }) => {
  app.runs = [withEnding(decidingRun())]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: 'continue anyway', exact: true }).click()

  const asking = dialog(page).getByRole('group', { name: 'confirm continue anyway' })
  await expect(asking).toContainText(ENDING_SENTENCE)
  // The trigger is unmounted into the confirmation, so a keyboard user needs focus placed inside it.
  await expect(asking.getByRole('button', { name: 'continue anyway', exact: true })).toBeFocused()
  await expect(asking.getByRole('button', { name: 'keep answering', exact: true })).toBeVisible()
  expect(app.sent('POST', '/api/runs/run-1/answer')).toHaveLength(0)

  await asking.getByRole('button', { name: 'keep answering', exact: true }).click()
  await expect(asking).toHaveCount(0)
  await expect(
    dialog(page).getByRole('button', { name: 'continue anyway', exact: true }),
  ).toBeFocused()
  expect(app.sent('POST', '/api/runs/run-1/answer')).toHaveLength(0)

  await dialog(page).getByRole('button', { name: 'continue anyway', exact: true }).click()
  await dialog(page)
    .getByRole('group', { name: 'confirm continue anyway' })
    .getByRole('button', { name: 'continue anyway', exact: true })
    .click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([{ words: '', answer: 'ContinueWithoutResolution' }])
})

test('At a decision with no such sentence the popup shows the usual line and no ending button', async ({
  page,
  app,
}) => {
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await expect(dialog(page)).toContainText(
    'Continue with feedback carries on with your words. You can also continue anyway, or pause the run.',
  )
  await expect(dialog(page).getByRole('button', { name: 'continue anyway', exact: true })).toHaveCount(0)
})

test('At the conflict judge\'s pause the popup lists each concern with its id and an asked session says so', async ({
  page,
  app,
}) => {
  app.runs = [judgeAskingRun()]
  app.answer('GET', '/api/runs/run-1/judge-sessions', {
    json: [
      {
        runId: 'run-1',
        number: 1,
        moment: 'AfterRound',
        loop: 'ReviewLoop',
        round: 1,
        stepId: 3,
        stepAttempt: 1,
        startedAt: '2026-10-21T10:00:00Z',
        finishedAt: '2026-10-21T10:01:00Z',
        agent: 'claude',
        model: 'haiku',
        effort: null,
        outcome: 'Done',
        situations: [
          {
            criterion: 'rule-gap',
            proposedName: null,
            seen: 'The change ignores the card.',
            evidence: 'card.md:1',
            writtenBy: 'judge',
            asked: true,
            question: 'Is this allowed?',
            stillOpen: null,
          },
        ],
        filesLeft: [],
        filesPutBack: [],
        turns: 1,
        durationMs: 1000,
        sizeInDollars: null,
        usage: {
          inputTokens: null,
          outputTokens: null,
          cacheReadTokens: null,
          cacheWriteTokens: null,
          reasoningTokens: null,
          modelTime: '00:00:01',
        },
      } satisfies JudgeSession,
    ],
  })
  await app.open()
  await openPopup(page)

  const concerns = dialog(page).getByRole('listitem').filter({ hasText: /^5\.\d/ })

  await expect(concerns).toHaveCount(2)
  await expect(concerns.nth(0)).toContainText('5.1')
  await expect(concerns.nth(0)).toContainText('Is this allowed?')
  await expect(concerns.nth(1)).toContainText('5.2')
  await expect(concerns.nth(1)).toContainText('Should the reader stay unbuffered?')
  await expect(dialog(page)).toContainText('asked the person')
})

test('At a pause asked again the popup shows what is missing beneath the question', async ({ page, app }) => {
  app.runs = [judgeAskedAgainRun()]
  await app.open()
  await openPopup(page)

  const asked = dialog(page).getByRole('listitem').filter({ hasText: 'Should the reader stay unbuffered?' })

  await expect(asked).toHaveCount(1)
  await expect(asked).toContainText('2.2')
  await expect(asked).toContainText('It saw: The plan and the card disagree on buffering.')
  await expect(asked).toContainText('What is missing: Say whether the reader stays unbuffered.')
})

test('A judge session that read an answer shows each question it found open as still open, not as a situation', async ({
  page,
  app,
}) => {
  app.runs = [judgeAskedAgainRun()]
  app.answer('GET', '/api/runs/run-1/judge-sessions', {
    json: [
      {
        runId: 'run-1',
        number: 2,
        moment: 'AfterAnswer',
        loop: null,
        round: null,
        stepId: 5,
        stepAttempt: 1,
        startedAt: '2026-10-21T10:00:00Z',
        finishedAt: '2026-10-21T10:01:00Z',
        agent: 'claude',
        model: 'haiku',
        effort: null,
        outcome: 'Done',
        situations: [
          {
            criterion: 'still_open',
            proposedName: null,
            seen: 'Nothing on buffering.',
            evidence: '',
            writtenBy: 'judge',
            asked: false,
            question: null,
            stillOpen: '2.2',
          },
        ],
        filesLeft: [],
        filesPutBack: [],
        turns: 1,
        durationMs: 1000,
        sizeInDollars: null,
        usage: {
          inputTokens: null,
          outputTokens: null,
          cacheReadTokens: null,
          cacheWriteTokens: null,
          reasoningTokens: null,
          modelTime: '00:00:01',
        },
      } satisfies JudgeSession,
    ],
  })
  await app.open()
  await openPopup(page)

  await expect(dialog(page)).toContainText('after reading the answer to pause 5')
  await expect(dialog(page)).toContainText('found 1 question still open')
  await expect(dialog(page)).toContainText('still open: 2.2, Nothing on buffering.')
  await expect(dialog(page)).not.toContainText('still_open')
})

test('An opened card reads the conflict judge sessions newest first, and its sort mark flips them', async ({
  page,
  app,
}) => {
  app.runs = [finishedRun({ judge: { agent: 'claude', model: 'opus' } })]
  app.answer('GET', '/api/runs/run-1/judge-sessions', { json: manyJudgeSessions() })
  await app.open()
  await openPopup(page)

  const sessions = dialog(page)
    .locator('section')
    .filter({ has: page.getByRole('heading', { name: 'Conflict judge' }) })
  const lines = sessions.locator('summary')

  await expect(lines).toHaveCount(8)
  await expect(lines.first()).toContainText('6 min ago')

  await dialog(page)
    .getByRole('button', { name: 'Newest first. Press to read them oldest first.' })
    .click()
  await expect(lines.first()).toContainText('10 min ago')

  await dialog(page)
    .getByRole('button', { name: 'Oldest first. Press to read them newest first.' })
    .click()
  await expect(lines.first()).toContainText('6 min ago')
})

for (const { width, layout } of [
  { width: 900, layout: 'wide' },
  { width: 650, layout: 'narrow' },
]) {
  test(`A short ${layout} popup with many judge sessions keeps the pause and its answer box in view`, async ({
    page,
    app,
  }) => {
    // The list must scroll with the body, not grow a band above it, in either layout.
    await page.setViewportSize({ width, height: 650 })
    app.runs = [judgeAskingRun()]
    app.answer('GET', '/api/runs/run-1/judge-sessions', { json: manyJudgeSessions() })
    await app.open()
    await openPopup(page)

    const body = dialog(page).locator('[data-pane-body="scroller"]').first()
    const question = dialog(page).getByText('The conflict judge has something to ask the person.', { exact: true })
    const answer = dialog(page).getByRole('textbox', { name: 'Your answer' })

    await expect(question).toBeInViewport({ ratio: 1 })
    await expect(answer).toBeInViewport({ ratio: 1 })

    const box = await body.boundingBox()
    if (box === null) throw new Error('The popup body is not on the page')

    const sessions = dialog(page)
      .locator('section')
      .filter({ has: page.getByRole('heading', { name: 'Conflict judge' }) })
    await sessions.locator('summary').last().click()
    await expect(sessions.locator('details').last()).toHaveJSProperty('open', true)

    await expect.poll(async () => (await body.boundingBox())?.height).toBe(box.height)

    await body.evaluate((element) => {
      ;(element as HTMLElement).scrollTop = 0
    })
    await expect(answer).toBeInViewport({ ratio: 1 })
  })
}

test('At a pause carrying a locked file, the popup lists it with Allow and Drop and sends the answer with the choice', async ({
  page,
  app,
}) => {
  app.runs = [
    withEnding(
      heldFilesRun(),
      ENDING_SENTENCE + ' Continue anyway is refused until each held file has its Allow or Drop.',
    ),
  ]
  await app.open()
  await openPopup(page)

  await expect(dialog(page)).toContainText('5.1')
  await expect(dialog(page)).toContainText('CLAUDE.md')
  await expect(dialog(page)).toContainText('no longer applies')
  await expect(dialog(page)).toContainText(
    'Continue anyway is refused while CLAUDE.md has neither Allow nor Drop.',
  )

  await dialog(page).getByRole('button', { name: 'allow', exact: true }).click()

  // The rule wrote that sentence at the pause; the file answered here must not leave it saying the choice is refused.
  await expect(dialog(page)).toContainText(ENDING_SENTENCE)
  await expect(dialog(page)).not.toContainText('refused')

  await dialog(page).getByRole('button', { name: 'continue anyway', exact: true }).click()
  await dialog(page)
    .getByRole('group', { name: 'confirm continue anyway' })
    .getByRole('button', { name: 'continue anyway', exact: true })
    .click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([
      {
        words: '',
        answer: 'ContinueWithoutResolution',
        heldFiles: [{ file: 'CLAUDE.md', answer: 'Allow' }],
      },
    ])
})

test('At a decision whose ending choice is refused the button says why it cannot be pressed', async ({
  page,
  app,
}) => {
  app.runs = [withEnding(heldFilesRun())]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'continue anyway', exact: true })).toBeDisabled()
  await expect(dialog(page)).toContainText(
    'Continue anyway is refused while CLAUDE.md has neither Allow nor Drop.',
  )
  expect(app.sent('POST', '/api/runs/run-1/answer')).toHaveLength(0)
})

test('At an outside-card pause, the popup names the writer and sends Allow beside the choice', async ({
  page,
  app,
}) => {
  app.runs = [
    withEnding(
      outsideCardRun(),
      ENDING_SENTENCE
        + ' Continue anyway is refused until the card written by someone outside the repository has its Allow or Drop.',
    ),
  ]
  await app.open()
  await openPopup(page)

  await expect(dialog(page)).toContainText('This card was opened by stranger')
  await expect(dialog(page)).toContainText(OUTSIDE_CARD_TEXT)

  // The stored text is shown as it was, never rendered: markup stays visible.
  await expect(dialog(page).locator('script')).toHaveCount(0)
  await expect(dialog(page)).toContainText("<script>alert('not run')</script>")
  await expect(dialog(page)).toContainText('[the docs](https://example.test)')
  await expect(dialog(page)).toContainText('**bold**')

  // The live card's body differs, and it is the stored text that is shown in its place.
  await expect(dialog(page)).not.toContainText('Opening /login?next=/cart drops the query string')

  // The live card's body differs from the stored text, so the popup says so.
  await expect(dialog(page)).toContainText('The card has changed on GitHub since the run asked.')

  await dialog(page).getByRole('button', { name: 'allow', exact: true }).click()

  // The rule wrote that sentence at the pause; the card answered here must not leave it saying the choice is refused.
  await expect(dialog(page)).toContainText(ENDING_SENTENCE)
  await expect(dialog(page)).not.toContainText('refused')

  await dialog(page).getByRole('button', { name: 'continue anyway', exact: true }).click()
  await dialog(page)
    .getByRole('group', { name: 'confirm continue anyway' })
    .getByRole('button', { name: 'continue anyway', exact: true })
    .click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([
      {
        words: '',
        answer: 'ContinueWithoutResolution',
        cardAnswer: 'Allow',
      },
    ])
})

test('At an outside-card pause, Drop then Send sends the card answer with the choice', async ({
  page,
  app,
}) => {
  app.runs = [outsideCardRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: 'drop', exact: true }).click()
  await dialog(page).getByRole('textbox', { name: 'Your answer' }).fill('Please run it.')
  await dialog(page).getByRole('button', { name: 'continue with feedback', exact: true }).click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([
      {
        words: 'Please run it.',
        answer: 'ContinueWithFeedback',
        cardAnswer: 'Drop',
      },
    ])
})

test("At an outside-card pause whose answer is missing the ending choice says why it cannot be pressed", async ({
  page,
  app,
}) => {
  app.runs = [withEnding(outsideCardRun())]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'continue anyway', exact: true })).toBeDisabled()
  await expect(dialog(page)).toContainText(
    'Continue anyway is refused until the card written by someone outside the repository has its Allow or Drop.',
  )
  expect(app.sent('POST', '/api/runs/run-1/answer')).toHaveLength(0)
})

test('An outside-card pause says nothing about a change when the live card is the stored text', async ({
  page,
  app,
}) => {
  app.runs = [outsideCardRun()]
  app.answer('GET', '/api/board/issues/acme/shop/101', {
    json: {
      body: OUTSIDE_CARD_TEXT.slice(OUTSIDE_CARD_TEXT.indexOf('\n') + 1),
      author: 'stranger',
      createdAt: '2026-10-05T09:00:00Z',
      commentCount: 0,
      comments: [],
    },
  })
  await app.open()
  await openPopup(page)

  await expect(dialog(page)).toContainText(OUTSIDE_CARD_TEXT)
  await expect(dialog(page)).not.toContainText('The card has changed on GitHub since the run asked.')
})

test("A loop's own decision with no concerns joined shows as before, with no concern list", async ({
  page,
  app,
}) => {
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: /continue with feedback/i })).toBeVisible()
  await expect(dialog(page)).not.toContainText('what the run is asking about')
})

test('In the popup, Continue with feedback sends the typed words with the ContinueWithFeedback answer', async ({
  page,
  app,
}) => {
  // The popup's answer box sends through its own code, apart from the run page's, so the answer word has to be pinned here too.
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('textbox', { name: 'Your answer' }).fill('Keep the next parameter and drop the rest.')
  await dialog(page).getByRole('button', { name: 'Continue with feedback' }).click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([{ words: 'Keep the next parameter and drop the rest.', answer: 'ContinueWithFeedback' }])
})

for (const { pill, answer, confirms } of [
  { pill: 'continue anyway', answer: 'ContinueWithoutResolution', confirms: true },
  { pill: 'pause run', answer: 'Pause', confirms: false },
]) {
  test(`In the popup, ${pill} sends the ${answer} answer with no words, even from a box with words in it`, async ({
    page,
    app,
  }) => {
    // The box is for Continue with feedback alone: its words sent with another answer would reach the agent as feedback nobody meant to give.
    app.runs = [withEnding(decidingRun())]
    await app.open()
    await openPopup(page)

    await dialog(page).getByRole('textbox', { name: 'Your answer' }).fill('Words for a different answer.')
    await dialog(page).getByRole('button', { name: pill, exact: true }).click()

    if (confirms) {
      await dialog(page)
        .getByRole('group', { name: 'confirm continue anyway' })
        .getByRole('button', { name: pill, exact: true })
        .click()
    }

    await expect
      .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
      .toEqual([{ words: '', answer }])
  })
}

test('For a paused run the popup’s footer has cancel and resume, no discard and no answer box, and resume asks the server to resume it', async ({
  page,
  app,
}) => {
  // The run rests at its decision, so the popup must not offer the three answers again, nor Discard, which the server refuses.
  app.runs = [pausedRun()]
  await app.open()
  await openPopup(page)

  const resume = dialog(page).getByRole('button', { name: /resume/ })
  await expect(resume).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'cancel run', exact: true })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toHaveCount(0)
  await expect(dialog(page).getByRole('textbox', { name: 'Your answer' })).toHaveCount(0)

  await resume.click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/resume')).toHaveLength(1)
})

test('A closed card whose run waits at a decision still offers cancel run in its popup', async ({ page, app }) => {
  // A closed card cannot answer, so without cancel the run would wait there for good with no way out but the file system.
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'cancel run' })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'pause run' })).toHaveCount(0)
})

test('A done card’s leftover run offers discard, which asks in words that leave GitHub alone and sends local only', async ({
  page,
  app,
}) => {
  // The run is only a leftover on this computer, so discarding it must not close the card's pull request or move the card out of Done.
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [{ ...failedRun(), pullRequestNumber: 12, branch: 'run/101-the-agent-steps' }]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: 'discard', exact: true }).click()

  const warning = page.getByRole('alertdialog')
  await expect(warning).toContainText('remove the run from the app and delete its working copy')
  await expect(warning).not.toContainText('PR #12')
  await expect(warning).not.toContainText('move the card back')
  await expect(warning).not.toContainText('note on the card')

  await warning.getByRole('button', { name: 'discard' }).click()

  await expect.poll(() => app.sent('DELETE', '/api/runs/run-1')).toHaveLength(1)
  expect(app.sent('DELETE', '/api/runs/run-1')[0].query).toBe('?localOnly=true')
})

test('A done card’s popup offers no discard while an older run is on screen', async ({ page, app }) => {
  // An older run is read-only, so the discard that acts on the newest run must not sit beside it.
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [{ ...failedRun(), id: 'run-0' }, mergeableRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', {
    json: { ...pullRequestRun('done'), pullRequest: 31 },
  })
  await app.open()
  await openPopup(page)

  // The pull request's run is shown first and the footer, with this computer's newest run to discard, is drawn.
  await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toBeVisible()

  await dialog(page).getByRole('button', { name: /run 3 of 3/ }).click()
  await dialog(page).getByRole('option', { name: /failed/ }).click()

  await expect(dialog(page).getByRole('button', { name: 'back to the latest run' })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toHaveCount(0)
})

test('A card merged from its popup offers no discard for the run the server has already let go', async ({
  page,
  app,
}) => {
  // The server discards a run at its merge, so a discard sent for it would only be refused as unknown.
  app.runs = [mergeableRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', {
    json: { ...pullRequestRun('done'), pullRequest: 12 },
  })
  await app.open()
  await openPopup(page)
  app.runs = []

  await dialog(page).getByRole('button', { name: /merge PR #12/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: /merge PR #12/ }).click()

  await expect(dialog(page).getByRole('tab', { name: /^land/ })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toHaveCount(0)
})

test('A merge from the popup whose card could not be moved is merged and says why the card stayed', async ({
  page,
  app,
}) => {
  // The popup draws this notice through its own line, apart from the board card's merge.
  const sentence = 'gone is not a branch of acme/shop on GitHub. Pick another branch.'
  app.runs = [mergeableRun()]
  app.answer('POST', '/api/runs/run-1/merge', () => {
    app.runs = []
    return { status: 200, json: { notice: sentence } }
  })
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: /merge PR #12/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: /merge PR #12/ }).click()

  await expect(page.getByText('The pull request was merged, but its card was not moved')).toBeVisible()
  await expect(page.getByText(sentence)).toBeVisible()
  await expect(page.getByText('Could not merge the pull request')).toHaveCount(0)
  expect(app.sent('POST', '/api/runs/run-1/merge')).toHaveLength(1)
})

test('A done card’s run still working offers cancel run and no discard', async ({ page, app }) => {
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'cancel run' })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toHaveCount(0)
})

test('An open card’s discard still sends the whole undo', async ({ page, app }) => {
  app.runs = [failedRun()]
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: 'discard', exact: true }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'discard' }).click()

  await expect.poll(() => app.sent('DELETE', '/api/runs/run-1')).toHaveLength(1)
  expect(app.sent('DELETE', '/api/runs/run-1')[0].query).toBe('')
})

test('A discard from the popup reads the card’s issue again, so what the discard changed shows', async ({
  page,
  app,
}) => {
  // The server writes the line a discard leaves before it answers, so the thread is read once more.
  let reads = 0
  app.runs = [failedRun()]
  app.answer('GET', '/api/board/issues/acme/shop/101', () => {
    reads += 1

    return {
      json: {
        body: 'The card’s text.',
        author: reads === 1 ? 'first-reader' : 'second-reader',
        createdAt: '2026-10-05T09:00:00Z',
        commentCount: 0,
        comments: [],
      },
    }
  })
  await app.open()
  await openPopup(page)
  await expect.poll(() => app.sent('GET', '/api/board/issues/acme/shop/101')).toHaveLength(1)
  await expect(dialog(page)).toContainText('first-reader')

  await dialog(page).getByRole('button', { name: 'discard', exact: true }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'discard' }).click()

  await expect.poll(() => app.sent('GET', '/api/board/issues/acme/shop/101')).toHaveLength(2)
  await expect(dialog(page)).toContainText('second-reader')
})

for (const { word, ended } of [
  { word: 'cancelled', ended: cancelledRun },
  { word: 'interrupted', ended: interruptedRun },
]) {
  test(`A run that was ${word} stays on its card, and the popup offers discard and retry edit`, async ({ page, app }) => {
    // A run that ended unfinished used to leave its card, so a person could neither bring it back nor clear it away.
    app.runs = [ended()]
    await app.open()
    await openPopup(page)

    await expect(grown(page)).toContainText(word)
    await expect(dialog(page).getByRole('button', { name: /retry edit/ })).toBeVisible()
    await expect(dialog(page).getByRole('button', { name: 'discard', exact: true })).toBeVisible()
    await expect(dialog(page).getByRole('button', { name: /resume/ })).toHaveCount(0)
  })
}

/** The run block a done card's pull request carries: plan, then land, with the land step's sentence. */
const pullRequestRun = (landState: string): PullRequestRun =>
  ({
    v: 1,
    card: 101,
    steps: [
      { key: 'step-plan-1', name: 'plan', kind: 'Plan', state: 'done', round: 1, who: 'claude', sentence: 'Planned.' },
      { key: 'step-land-1', name: 'land', kind: 'Land', state: landState, round: 1, who: 'the tool', sentence: 'Opened #12.' },
    ],
  }) as PullRequestRun

test('A done card whose only run here never landed shows its pull request’s run, at its last step, and still lists the run here', async ({
  page,
  app,
}) => {
  // An older run on this computer used to hide the run that merged, and the block opened on the card stop.
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [failedRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', { json: pullRequestRun('done') })
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('tab', { name: /^land/ })).toHaveAttribute('aria-selected', 'true')
  await expect(dialog(page)).toContainText('Opened #12.')

  await dialog(page).getByRole('button', { name: /run 2 of 2/ }).click()
  await expect(dialog(page).getByRole('option', { name: /the pull request.s run/ })).toBeVisible()
  await dialog(page).getByRole('option', { name: /failed/ }).click()
  await expect(dialog(page).getByRole('tab', { name: /^edit/ })).toBeVisible()
})

for (const [word, drawn] of [
  ['merged', 'skipped'],
  [' Done ', 'done'],
]) {
  test(`A pull request’s run whose step says “${word}” draws that step ${drawn} and keeps the popup`, async ({
    page,
    app,
  }) => {
    // The description is the person's to edit; a word with no paint took the popup down, then drew
    // a step that had run as not started.
    app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
    app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', { json: pullRequestRun(word) })
    await app.open()
    await openPopup(page)

    await expect(dialog(page).getByRole('tab', { name: /^land/ })).toHaveAttribute('aria-selected', 'true')
    // The step's own name, its state's chip, then its sentence.
    await expect(dialog(page)).toContainText(`land${drawn}Opened #12.`)
    await expect(dialog(page)).not.toContainText('not started')
  })
}

test('A done card whose run here opened a different pull request shows the pull request’s run that merged', async ({
  page,
  app,
}) => {
  // This computer's run opened #10, closed unmerged; the other computer's run merged #12. The run
  // here was drawn first, and the answer jumped the reader off it.
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [
    { ...failedRun(), id: 'run-0' },
    finishedRun({ pullRequestNumber: 10, pullRequestUrl: 'https://github.com/acme/shop/pull/10' }),
  ]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', async () => {
    await answered
    return { json: { ...pullRequestRun('done'), pullRequest: 12 } }
  })
  await app.open()
  await openPopup(page)

  // The runs here are in, and none of them is drawn.
  await expect(dialog(page).getByRole('button', { name: /of 2/ })).toBeVisible()
  await expect(dialog(page).getByRole('tab', { name: /^(edit|land)/ })).toHaveCount(0)

  answer()

  await expect(dialog(page)).toContainText('Opened #12.')
  await expect(dialog(page).getByRole('button', { name: /run 3 of 3/ })).toBeVisible()
})

test('A run picked while a done card’s pull request is asked is drawn, and stays when the answer comes', async ({
  page,
  app,
}) => {
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [{ ...failedRun(), id: 'run-0' }, mergeableRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', async () => {
    await answered
    return { json: { ...pullRequestRun('done'), pullRequest: 31 } }
  })
  await app.open()
  await openPopup(page)

  await dialog(page).getByRole('button', { name: /of 2/ }).click()
  await dialog(page).getByRole('option', { name: /failed/ }).click()
  await expect(dialog(page).getByRole('tab', { name: /^edit/ })).toBeVisible()

  answer()

  await expect(dialog(page).getByRole('button', { name: /run 1 of 3/ })).toBeVisible()
  await expect(dialog(page)).not.toContainText('Opened #12.')
})

test('A card merged from its popup keeps its run drawn while its pull request is asked', async ({ page, app }) => {
  // Merging draws the card done, and its run, which the server discards, went blank until GitHub answered.
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  app.runs = [mergeableRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', async () => {
    await answered
    return { json: { ...pullRequestRun('done'), pullRequest: 12 } }
  })
  await app.open()
  await openPopup(page)
  app.runs = []

  await dialog(page).getByRole('button', { name: /merge PR #12/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: /merge PR #12/ }).click()

  await expect.poll(() => app.sent('GET', '/api/board/cards/acme/shop/101/pull-request-run')).toHaveLength(1)
  await expect(dialog(page).getByRole('tab', { name: /^land/ })).toBeVisible()

  answer()

  await expect(dialog(page).getByRole('tab', { name: /^land/ })).toBeVisible()
  await expect(dialog(page)).not.toContainText('Opened #12.')
})

test('A done card draws no run until its pull request answers, so the answer never moves a picked stop', async ({
  page,
  app,
}) => {
  // The older run here was drawn first, and the late answer jumped the reader off the step they had picked.
  let answer = () => {}
  const answered = new Promise<void>((resolve) => (answer = resolve))
  app.board = board({ Ready: [], 'In progress': [], Done: [card({ status: 'Done', state: 'CLOSED' })] })
  app.runs = [failedRun()]
  app.answer('GET', '/api/board/cards/acme/shop/101/pull-request-run', async () => {
    await answered
    return { json: pullRequestRun('done') }
  })
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('tab', { name: /^edit/ })).toHaveCount(0)

  answer()

  await expect(dialog(page).getByRole('tab', { name: /^land/ })).toHaveAttribute('aria-selected', 'true')
})

test('Cancel run kept at its warning sends nothing and gives focus back to the popup’s cancel run', async ({
  page,
  app,
}) => {
  // The popup's buttons were disabled while its warning was open, and focus sent back to a disabled
  // button falls to the page, where Tab walks into the board behind the popup.
  app.runs = [pausedRun()]
  await app.open()
  await openPopup(page)

  const cancel = dialog(page).getByRole('button', { name: 'cancel run', exact: true })
  await cancel.press('Enter')
  const warning = page.getByRole('alertdialog')
  await expect(warning).toContainText('Cancel this run?')

  await warning.getByRole('button', { name: 'keep the run' }).press('Enter')

  await expect(warning).toHaveCount(0)
  await expect(cancel).toBeFocused()
  await app.settle()
  expect(app.sent('POST', '/api/runs/run-1/cancel')).toEqual([])
})

test('Discard asks over the popup; Esc or a click on the dim margin closes only the warning, and only its discard sends', async ({
  page,
  app,
}) => {
  // The warning sits over the popup, so a key or a press meant for it must not reach the popup and close it.
  app.runs = [failedRun()]
  await app.open()
  await openPopup(page)

  const discard = dialog(page).getByRole('button', { name: 'discard', exact: true })
  const warning = page.getByRole('alertdialog')
  await discard.press('Enter')
  await expect(warning).toContainText('Discard this run?')
  await expect(warning).toContainText('and leave a note on the card saying a run was discarded')
  await expect(warning.getByRole('button', { name: 'keep the run' })).toBeFocused()

  await page.keyboard.press('Escape')
  await expect(warning).toHaveCount(0)
  await expect(dialog(page)).toBeVisible()
  await expect(discard).toBeFocused()

  await discard.press('Enter')
  await expect(warning).toBeVisible()
  await page.mouse.click(4, 4)
  await expect(warning).toHaveCount(0)
  await expect(dialog(page)).toBeVisible()

  await app.settle()
  expect(app.sent('DELETE', '/api/runs/run-1')).toEqual([])

  await discard.press('Enter')
  await warning.getByRole('button', { name: 'discard' }).click()

  await expect.poll(() => app.sent('DELETE', '/api/runs/run-1')).toHaveLength(1)
})
