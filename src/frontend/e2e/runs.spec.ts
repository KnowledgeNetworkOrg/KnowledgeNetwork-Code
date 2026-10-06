import { RUNS_POLL_MS } from './support/board'
import { gatedRun, words } from './support/data'
import { expect, test } from './support/test'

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
