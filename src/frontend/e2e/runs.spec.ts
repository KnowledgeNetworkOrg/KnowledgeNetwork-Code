import type { Page } from '@playwright/test'
import { RUNS_POLL_MS } from './support/board'
import {
  cancelledRun,
  decidingRun,
  failedRun,
  finishedRun,
  gatedRun,
  interruptedRun,
  pausedRun,
  words,
} from './support/data'
import { expect, test } from './support/test'

/** The run's card on the Runs page; every test below shows one run. */
const runCard = (page: Page) => page.locator('article')

test('At a run’s second gate, the answer window shows that gate’s words and none left from the first', async ({
  page,
  app,
}) => {
  // The window once kept the first gate's words up while the second's were being read, and a person answered over the wrong material.
  const plan = words(1, 'Plan', 'Plan: carry the query string through the redirect.')
  const first = words(3, 'Review', 'First review: the redirect still drops the hash fragment.')
  const second = words(5, 'Review', 'Second review: the hash fragment now survives the redirect.')

  let reads = 0
  let release!: () => void
  const secondRead = new Promise<void>((resolve) => {
    release = resolve
  })
  app.answer('GET', '/api/runs/run-1/words', async () => {
    reads += 1
    if (reads === 1) return { json: [plan, first] }

    await secondRead
    return { json: [plan, first, second] }
  })

  app.runs = [gatedRun(1)]
  await app.open('/runs')

  const gate = page.locator('article')
  await expect(gate).toContainText('The last review')
  await expect(gate).toContainText(first.words)

  app.runs = [gatedRun(2)]
  await page.clock.runFor(RUNS_POLL_MS)

  await expect(gate).toContainText('Reading what the run has said…')
  await expect(gate).not.toContainText(first.words)

  release()

  await expect(gate).toContainText(second.words)
  await expect(gate).not.toContainText(first.words)
})

test('A run waiting at a decision offers Continue with feedback, Continue without resolution and Pause run, and no Cancel', async ({
  page,
  app,
}) => {
  // A person who wants to cancel pauses first, so a decision that also offered Cancel would give four answers where the card promises three.
  const waiting = decidingRun()
  app.runs = [waiting]
  await app.open('/runs')

  // Every button on the run's card, so a Cancel, Retry or Discard beside the three answers fails this.
  await expect(runCard(page).getByRole('button')).toHaveText([
    'Continue with feedback',
    'Continue without resolution',
    'Pause run',
    `All ${waiting.steps.length} steps`,
  ])
})

test('Continue with feedback waits for words, then sends them with the ContinueWithFeedback answer', async ({
  page,
  app,
}) => {
  // The words are the whole point of this answer; an empty one would send the loop round again with nothing to go on.
  app.runs = [decidingRun()]
  await app.open('/runs')

  const send = runCard(page).getByRole('button', { name: 'Continue with feedback' })
  await expect(send).toBeDisabled()

  await runCard(page).getByRole('textbox', { name: 'Your answer' }).fill('Keep the next parameter and drop the rest.')
  await send.click()

  await expect
    .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
    .toEqual([{ words: 'Keep the next parameter and drop the rest.', answer: 'ContinueWithFeedback' }])
})

for (const { button, answer } of [
  { button: 'Continue without resolution', answer: 'ContinueWithoutResolution' },
  { button: 'Pause run', answer: 'Pause' },
]) {
  test(`${button} sends the ${answer} answer with no words, even from a box with words in it`, async ({
    page,
    app,
  }) => {
    // The box is for Continue with feedback alone: its words sent with another answer would reach the agent as feedback nobody meant to give.
    app.runs = [decidingRun()]
    await app.open('/runs')

    await runCard(page).getByRole('textbox', { name: 'Your answer' }).fill('Words for a different answer.')
    await runCard(page).getByRole('button', { name: button, exact: true }).click()

    await expect
      .poll(() => app.sent('POST', '/api/runs/run-1/answer').map(({ body }) => body))
      .toEqual([{ words: '', answer }])
  })
}

test('A paused run shows Resume and Cancel but not Discard, and Resume asks the server to resume it', async ({
  page,
  app,
}) => {
  // Pause run rests the run with its draft open, so the card has to offer the way back or the way out and never Discard, which the server refuses.
  app.runs = [pausedRun()]
  await app.open('/runs')

  const resume = runCard(page).getByRole('button', { name: 'Resume', exact: true })
  await expect(resume).toBeVisible()
  await expect(runCard(page).getByRole('button', { name: 'Cancel', exact: true })).toBeVisible()
  await expect(runCard(page).getByRole('button', { name: 'Discard', exact: true })).toHaveCount(0)

  await resume.click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/resume')).toHaveLength(1)
})

test('A run paused a second time can be resumed again', async ({ page, app }) => {
  // Resume leaves a step's attempts as they were, so a run paused again stands where it stood when Resume was first pressed, and the card once took that for a press still in flight.
  app.runs = [pausedRun()]
  await app.open('/runs')

  const resume = runCard(page).getByRole('button', { name: 'Resume', exact: true })
  await resume.click()
  await expect.poll(() => app.sent('POST', '/api/runs/run-1/resume')).toHaveLength(1)

  app.runs = [decidingRun()]
  await page.clock.runFor(RUNS_POLL_MS)
  await runCard(page).getByRole('button', { name: 'Pause run', exact: true }).click()
  await expect.poll(() => app.sent('POST', '/api/runs/run-1/answer')).toHaveLength(1)

  app.runs = [pausedRun()]
  await page.clock.runFor(RUNS_POLL_MS)
  await expect(resume).toBeEnabled()

  await resume.click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/resume')).toHaveLength(2)
})

test('A failed run shows Retry and Discard and never a button called Resume, and Retry asks the server to retry it', async ({
  page,
  app,
}) => {
  // Resume once named bringing back an ended run; it now means leaving Paused alone, so a failed run must not wear the word.
  app.runs = [failedRun()]
  await app.open('/runs')

  const retry = runCard(page).getByRole('button', { name: 'Retry', exact: true })
  await expect(retry).toBeVisible()
  await expect(runCard(page).getByRole('button', { name: 'Discard', exact: true })).toBeVisible()
  await expect(runCard(page).getByRole('button', { name: /resume/i })).toHaveCount(0)

  await retry.click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/retry')).toHaveLength(1)
  expect(app.sent('POST', '/api/runs/run-1/resume')).toEqual([])
})

for (const [who, ended] of [
  ['A cancelled run', cancelledRun],
  ['An interrupted run', interruptedRun],
] as const) {
  test(`${who} shows Retry and never Resume, and Retry asks the server to retry it`, async ({
    page,
    app,
  }) => {
    // Retry is the way back from every ended run, not only a failed one, and Resume is not its name.
    app.runs = [ended()]
    await app.open('/runs')

    await expect(runCard(page).getByRole('button', { name: /resume/i })).toHaveCount(0)

    await runCard(page).getByRole('button', { name: 'Retry', exact: true }).click()

    await expect.poll(() => app.sent('POST', '/api/runs/run-1/retry')).toHaveLength(1)
    expect(app.sent('POST', '/api/runs/run-1/resume')).toEqual([])
  })
}

test('Cancel on a paused run asks first, in the card, and says its draft pull request is closed', async ({
  page,
  app,
}) => {
  // Cancelling closes the draft that Pause run kept open, so the card has to say so before anything is sent.
  app.runs = [pausedRun()]
  await app.open('/runs')

  await runCard(page).getByRole('button', { name: 'Cancel', exact: true }).click()

  await expect(runCard(page)).toContainText('Its draft pull request is closed.')
  await app.settle()
  expect(app.sent('POST', '/api/runs/run-1/cancel')).toEqual([])

  await runCard(page).getByRole('button', { name: 'Cancel run', exact: true }).click()

  await expect.poll(() => app.sent('POST', '/api/runs/run-1/cancel')).toHaveLength(1)
})

test('The Runs tab counts a paused run among the runs still under way', async ({ page, app }) => {
  // A paused run is still somebody's to resume or cancel, and a badge that dropped it would say there was nothing left to do.
  app.runs = [pausedRun()]
  await app.open()

  await expect(page.getByRole('link', { name: /^Runs/ })).toHaveText(/^Runs\s*1$/)
})

test('The Runs tab counts no run that has ended, whether it failed, was cancelled, was interrupted or finished', async ({
  page,
  app,
}) => {
  // The badge is what is still somebody's to act on; an ended run has its own Retry or Discard on the page, and counting it would keep the number up after everything was dealt with.
  app.runs = [
    failedRun(),
    { ...cancelledRun(), id: 'run-2' },
    { ...interruptedRun(), id: 'run-3' },
    { ...finishedRun(), id: 'run-4' },
  ]
  await app.open()

  await expect(page.getByRole('link', { name: /^Runs/ })).toBeVisible()
  await expect(page.getByRole('link', { name: /^Runs/ })).toHaveText(/^Runs$/)
})
