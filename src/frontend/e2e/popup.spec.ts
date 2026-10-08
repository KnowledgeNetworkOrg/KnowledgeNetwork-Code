import type { Page } from '@playwright/test'
import { REFRESH_MS, POLL_MS, column, dialog, grown, holdsFocus, maximize, openPopup } from './support/board'
import {
  askingRun,
  board,
  cancelledRun,
  card,
  decidingRun,
  failedRun,
  finishedRun,
  interruptedRun,
  mergeableRun,
  pausedRun,
  reviewedRun,
} from './support/data'
import { expect, test } from './support/test'

// The start sheet has no role of its own; it is the outermost box in the popup that holds a cancel button.
const startSheet = (page: Page) =>
  dialog(page)
    .locator('div')
    .filter({ has: page.getByRole('button', { name: 'cancel', exact: true }) })
    .first()

test('The maximize square opens the popup with focus inside it, and Esc closes it with focus back on the square', async ({
  page,
  app,
}) => {
  // A popup that takes focus and never gives it back strands a keyboard user at the top of the page.
  await app.open()
  await openPopup(page)

  await expect(holdsFocus(page, dialog(page))).toHaveCount(1)

  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
  await expect(maximize(page)).toBeFocused()
})

test('A card that changed column while its popup was open still takes focus when the popup closes', async ({
  page,
  app,
}) => {
  // The square that opened the popup is gone once the card is drawn in its new column, so focus would fall to the page.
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
  page.on('dialog', (confirm) => void confirm.accept())
  await app.open()
  await openPopup(page)

  // Pressed from the keyboard, not clicked: a clicked button gets no focus in Safari, and focus on it is what is lost.
  await dialog(page).getByRole('button', { name: /merge PR #12/ }).press('Enter')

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

test('A card that has never run shows the steps start would run, none of them can be picked, and change… redraws who does them', async ({
  page,
  app,
}) => {
  await app.open()
  await openPopup(page)

  const stops = dialog(page).getByRole('tab')
  await expect(stops).toHaveText([
    /^the card/,
    /^prepare$/,
    /^plan\s*claude$/,
    /^edit\s*claude$/,
    /^review\s*opencode reviews$/,
    /^check\s*claude$/,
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
    /^review\s*claude reviews$/,
    /^check\s*opencode$/,
    /^land$/,
  ])
})

test('At a decision the popup’s send button reads Continue with feedback, its footer has pause run and continue without resolution, and it has no cancel run', async ({
  page,
  app,
}) => {
  // The popup is the second place a decision is answered, and it has to offer the same three answers as the run page and no fourth.
  app.runs = [decidingRun()]
  await app.open()
  await openPopup(page)

  await expect(dialog(page).getByRole('button', { name: 'Continue with feedback' })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'pause run', exact: true })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: 'continue without resolution', exact: true })).toBeVisible()
  await expect(dialog(page).getByRole('button', { name: /cancel/ })).toHaveCount(0)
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

for (const { pill, answer } of [
  { pill: 'continue without resolution', answer: 'ContinueWithoutResolution' },
  { pill: 'pause run', answer: 'Pause' },
]) {
  test(`In the popup, ${pill} sends the ${answer} answer with no words, even from a box with words in it`, async ({
    page,
    app,
  }) => {
    // The box is for Continue with feedback alone: its words sent with another answer would reach the agent as feedback nobody meant to give.
    app.runs = [decidingRun()]
    await app.open()
    await openPopup(page)

    await dialog(page).getByRole('textbox', { name: 'Your answer' }).fill('Words for a different answer.')
    await dialog(page).getByRole('button', { name: pill, exact: true }).click()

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
