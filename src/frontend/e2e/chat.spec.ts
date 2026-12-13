import type { Page } from '@playwright/test'
import { dialog, grown, openButton, openPopup } from './support/board'
import { askingRun, board, card, CARD_TITLE, ISSUE_TEXT } from './support/data'
import {
  chatListing,
  chatStream,
  chatView,
  liveEvent,
  noChat,
  personMessage,
  replyMessage,
} from './support/chat'
import { expect, test } from './support/test'
import type { ChatUsage } from '../src/api/chats'

const box = (page: Page) => dialog(page).getByRole('region', { name: 'Ask about this card' })
const pane = (page: Page) => dialog(page).locator('[data-card-pane]')
const toggle = (page: Page) => dialog(page).getByRole('button', { name: 'chat', exact: true })
const message = (page: Page) => box(page).getByRole('textbox', { name: 'Message' })
const send = (page: Page) => box(page).getByRole('button', { name: 'send', exact: true })
const log = (page: Page) => box(page).getByRole('log', { name: 'Chat' })

const usage: ChatUsage = {
  inputTokens: 12_400,
  outputTokens: 3_100,
  cacheReadTokens: null,
  cacheWriteTokens: null,
  reasoningTokens: null,
  modelTime: null,
}

// The paragraphs come before the headings, in the introduction that is always open, not in a section that starts folded.
const longBody = [
  ...Array.from({ length: 60 }, (_, index) => `Paragraph ${index + 1}: another short line of the card's text.`),
  ISSUE_TEXT,
].join('\n\n')

const gateOf = () => {
  let release!: () => void

  const promise = new Promise<void>((resolve) => {
    release = resolve
  })

  return { promise, release }
}

test('The chat box shows on an opened card with the question already in it, and nothing is sent', async ({
  page,
  app,
}) => {
  await app.open()
  await openPopup(page)

  await expect(message(page)).toHaveValue('What does this card say?')

  await app.settle()

  expect(app.sent('POST', '/api/chats/send')).toEqual([])
  const current = app.sent('GET', '/api/chats/current')
  expect(current).toHaveLength(1)
  const query = new URLSearchParams(current[0].query)
  expect(query.get('kind')).toBe('card')
  expect(query.get('key')).toBe('acme/shop/101')
  expect(app.calls.filter((call) => call.path.startsWith('/api/chats/') && call.path.endsWith('/events'))).toEqual([])

  // The popup's own issue read is the only GitHub-bound call: the chat adds none.
  const gitHubBound = app.calls.filter((call) => /^\/api\/board\/(issues|cards)\//.test(call.path))
  expect(gitHubBound).toHaveLength(1)
  expect(gitHubBound[0].path).toContain('/issues/acme/shop/101')
})

test('A card whose run waits on the person starts with the question about why it waits', async ({
  page,
  app,
}) => {
  app.runs = [askingRun()]
  await app.open()
  await openPopup(page)

  await expect(message(page)).toHaveValue('Why is this run waiting?')
  await expect(box(page).getByRole('button', { name: 'How is this run going?' })).toBeVisible()
  await expect(box(page).getByRole('button', { name: 'What does this card say?' })).toBeVisible()

  await box(page).getByRole('button', { name: 'How is this run going?' }).click()

  await expect(message(page)).toHaveValue('How is this run going?')
  await app.settle()
  expect(app.sent('POST', '/api/chats/send')).toEqual([])
})

test('Pressing send posts the words and the card\'s title, shows the reply as its blocks arrive, then keeps it with its spending and what the AI looked at', async ({
  page,
  app,
}) => {
  const words = 'Why is this run waiting?'
  const feed = gateOf()
  const finish = gateOf()
  const writing = chatView({
    messages: [personMessage(1, words), replyMessage(2, { replyState: 'Writing', text: '' })],
  })
  const finished = chatView({
    messages: [
      personMessage(1, words),
      replyMessage(2, {
        text: 'First block.\n\nSecond block.',
        commands: [{ command: 'why_is_this_run_waiting', result: 'Answered' }],
        usage,
        sizeInDollars: 0.02,
      }),
    ],
  })
  let reads = 0

  app.answer('POST', '/api/chats/send', {
    status: 202,
    json: { chatId: 'chat-1', personMessage: 1, reply: 2 },
  })
  app.answer('GET', '/api/chats/chat-1', async () => {
    // The read right after send shows the empty reply being written; the read that ends it is
    // held, so the blocks and commands below can only come from the live feed.
    if (reads++ === 0) return { json: writing }
    await finish.promise
    return { json: finished }
  })
  app.answer('GET', '/api/chats/chat-1/events', async () => {
    await feed.promise
    return {
      body: chatStream([
        liveEvent({ sequence: 1, reply: 2, kind: 'Began' }),
        liveEvent({ sequence: 2, reply: 2, kind: 'Said', text: 'First block.' }),
        liveEvent({ sequence: 3, reply: 2, kind: 'Said', text: 'Second block.' }),
        liveEvent({
          sequence: 4,
          reply: 2,
          kind: 'CommandCalled',
          command: 'why_is_this_run_waiting',
          result: 'Answered',
        }),
        liveEvent({ sequence: 5, reply: 2, kind: 'Ended', outcome: 'Answered' }),
      ]),
      contentType: 'text/event-stream',
    }
  })

  await app.open()
  await openPopup(page)
  await message(page).fill(words)
  await send(page).click()

  // The stored reply is still being written while the feed is held: only the read after the end
  // can supply its spending and what the AI looked at.
  await expect(log(page)).toContainText(words)
  await expect(log(page)).toContainText('writing…')
  await expect(message(page)).toHaveValue('')

  feed.release()

  await expect(log(page)).toContainText('First block.')
  await expect(log(page)).toContainText('Second block.')
  await expect(log(page)).toContainText('Looked at: why is this run waiting')

  finish.release()

  await expect(log(page)).toContainText('$0.02')
  await expect(box(page)).toContainText('The reply is finished.')
  await expect(message(page)).toHaveValue('')

  expect(app.sent('GET', '/api/chats/chat-1').length).toBeGreaterThanOrEqual(2)
  expect(app.sent('GET', '/api/chats/chat-1/events')).toHaveLength(1)

  const sent = app.sent('POST', '/api/chats/send')[0]
  expect(sent.body).toEqual({
    kind: 'card',
    key: 'acme/shop/101',
    message: words,
    title: CARD_TITLE,
  })

  const shown = await dialog(page).innerText()
  expect(shown).not.toContain('chat-1')
  expect(shown).not.toContain('acme/shop/101')
})

test('Enter sends and Shift+Enter makes a new line', async ({ page, app }) => {
  const gate = gateOf()

  app.answer('POST', '/api/chats/send', async () => {
    await gate.promise
    return { status: 202, json: { chatId: 'chat-1', personMessage: 1, reply: 2 } }
  })
  app.answer('GET', '/api/chats/chat-1', {
    json: chatView({
      messages: [
        personMessage(1, 'one\n'),
        replyMessage(2, { replyState: 'Answered', text: 'answered' }),
      ],
    }),
  })

  await app.open()
  await openPopup(page)

  await message(page).fill('one')
  await message(page).press('Shift+Enter')

  await expect(message(page)).toHaveValue('one\n')
  await app.settle()
  expect(app.sent('POST', '/api/chats/send')).toEqual([])

  await message(page).press('Enter')

  await expect.poll(() => app.sent('POST', '/api/chats/send').length).toBe(1)

  // Held in flight, the box must still hold exactly the typed words: Enter adds no new line.
  await expect(message(page)).toHaveValue('one\n')

  gate.release()
  await expect(message(page)).toHaveValue('')
  const sent = app.sent('POST', '/api/chats/send')[0]
  expect((sent.body as { message: string }).message).toBe('one\n')
})

test('Stop ends the reply and keeps what was said', async ({ page, app }) => {
  const gate = gateOf()

  app.answer('GET', '/api/chats/current', {
    json: {
      chat: chatView({
        messages: [personMessage(1, 'Why?'), replyMessage(2, { replyState: 'Writing' })],
      }),
      uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
      cannotSendBecause: null,
    },
  })
  app.answer('GET', '/api/chats/chat-1/events', async () => {
    await gate.promise
    return {
      body: chatStream([
        liveEvent({ sequence: 1, reply: 2, kind: 'Began' }),
        liveEvent({ sequence: 2, reply: 2, kind: 'Said', text: 'What I had said.' }),
        liveEvent({ sequence: 3, reply: 2, kind: 'Ended', outcome: 'Stopped' }),
      ]),
      contentType: 'text/event-stream',
    }
  })
  app.answer('GET', '/api/chats/chat-1', {
    json: chatView({
      messages: [
        personMessage(1, 'Why?'),
        replyMessage(2, { replyState: 'Stopped', text: 'What I had said.' }),
      ],
    }),
  })
  app.answer('POST', '/api/chats/chat-1/stop', { status: 204 })

  await app.open()
  await openPopup(page)

  await expect(log(page)).toContainText('writing…')
  await box(page).getByRole('button', { name: 'stop', exact: true }).click()

  await expect.poll(() => app.sent('POST', '/api/chats/chat-1/stop').length).toBe(1)

  gate.release()

  await expect(log(page)).toContainText('stopped')
  await expect(log(page)).toContainText('What I had said.')
})

test('Closing the card while a reply is being written and opening it again follows the same reply', async ({
  page,
  app,
}) => {
  const gate = gateOf()

  app.answer('GET', '/api/chats/current', {
    json: {
      chat: chatView({
        messages: [personMessage(1, 'Why?'), replyMessage(2, { replyState: 'Writing' })],
      }),
      uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
      cannotSendBecause: null,
    },
  })
  app.answer('GET', '/api/chats/chat-1/events', async () => {
    await gate.promise
    return {
      body: chatStream([
        liveEvent({ sequence: 1, reply: 2, kind: 'Began' }),
        liveEvent({ sequence: 2, reply: 2, kind: 'Said', text: 'The reply that arrives.' }),
        liveEvent({ sequence: 3, reply: 2, kind: 'Ended', outcome: 'Answered' }),
      ]),
      contentType: 'text/event-stream',
    }
  })
  app.answer('GET', '/api/chats/chat-1', {
    json: chatView({
      messages: [
        personMessage(1, 'Why?'),
        replyMessage(2, { replyState: 'Answered', text: 'The reply that arrives.' }),
      ],
    }),
  })

  await app.open()
  await openPopup(page)

  await expect(log(page)).toContainText('writing…')
  await expect
    .poll(() => app.sent('GET', '/api/chats/chat-1/events').length)
    .toBe(1)

  // Close the card while the reply is still writing; reopening follows the same reply.
  await page.keyboard.press('Escape')
  await expect(dialog(page)).toBeHidden()
  await app.settle()
  expect(app.sent('POST', '/api/chats/chat-1/stop')).toEqual([])

  await openButton(page).click()
  await expect(dialog(page)).toBeVisible()
  await expect(log(page)).toContainText('writing…')
  await expect
    .poll(() => app.sent('GET', '/api/chats/chat-1/events').length)
    .toBe(2)

  gate.release()

  await expect(log(page)).toContainText('The reply that arrives.')
  expect(app.sent('POST', '/api/chats/chat-1/stop')).toEqual([])
})

test('Start fresh gives an empty box with the question again and keeps the earlier chat to read', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/chats/current', {
    json: {
      chat: chatView({ messages: [personMessage(1, 'An earlier question.')] }),
      uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
      cannotSendBecause: null,
    },
  })
  app.answer('POST', '/api/chats/start-fresh', {
    json: chatView({ id: 'chat-2', messages: [], agent: 'opencode', model: 'new-model' }),
  })
  app.answer('GET', '/api/chats', { json: [chatListing()] })
  app.answer('GET', '/api/chats/chat-old', {
    json: chatView({ id: 'chat-old', isCurrent: false, messages: [personMessage(1, 'An older question.')] }),
  })

  await app.open()
  await openPopup(page)

  await box(page).getByRole('button', { name: 'start fresh', exact: true }).click()

  await expect(log(page)).toContainText('Nothing has been asked yet.')
  await expect(message(page)).toHaveValue('What does this card say?')
  await expect(box(page)).toContainText('opencode, new-model')

  await box(page).locator('summary').filter({ hasText: 'Earlier chats' }).click()
  await expect
    .poll(() => app.sent('GET', '/api/chats').length)
    .toBe(1)

  await box(page).getByRole('button', { name: /What does this card say\?/ }).click()

  await expect(box(page)).toContainText('You are reading an earlier chat. It takes no new messages.')
  await expect(box(page)).toContainText('An older question.')
  await expect(message(page)).toHaveCount(0)

  await box(page).getByRole('button', { name: 'back to the current chat' }).click()
  await expect(message(page)).toBeVisible()
})

test("A refused message or a refused start fresh shows the server's sentence and keeps what was typed", async ({
  page,
  app,
}) => {
  const stillWriting = 'This chat is still writing its last reply. Wait for it to finish, or stop it.'

  app.answer('GET', '/api/chats/current', {
    json: {
      chat: chatView({ messages: [personMessage(1, 'An earlier question.')] }),
      uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
      cannotSendBecause: null,
    },
  })
  app.answer('POST', '/api/chats/start-fresh', {
    status: 409,
    json: { error: stillWriting },
  })

  await app.open()
  await openPopup(page)

  await box(page).getByRole('button', { name: 'start fresh', exact: true }).click()
  await expect(box(page)).toContainText(stillWriting)

  // Clear the sentence the start fresh put there, so the send's own refusal has to show it again.
  await box(page).getByRole('button', { name: 'dismiss' }).click()
  await expect(box(page)).not.toContainText(stillWriting)

  app.answer('POST', '/api/chats/send', { status: 409, json: { error: stillWriting } })
  await message(page).fill('Words I typed')
  await send(page).click()

  await expect(box(page)).toContainText(stillWriting)
  await expect(message(page)).toHaveValue('Words I typed')

  const cannotSave = 'The chat could not be saved on this computer.'
  app.answer('POST', '/api/chats/send', { status: 500, json: { error: cannotSave } })
  await send(page).click()

  await expect(box(page)).toContainText(cannotSave)
  await expect(box(page)).not.toContainText('500')
})

test('With no agent chosen the box says so, points at Settings and cannot send', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/chats/current', {
    json: noChat({
      uses: null,
      cannotSendBecause: 'No agent is chosen for chat yet. Choose one in settings.',
    }),
  })

  await app.open()
  await openPopup(page)

  await expect(box(page)).toContainText('No agent is chosen for chat yet. Choose one in settings.')
  const settings = box(page).getByRole('link', { name: 'Open settings' })
  await expect(settings).toHaveAttribute('href', '/settings?tab=agents')
  await expect(send(page)).toBeDisabled()

  await app.settle()
  expect(app.sent('POST', '/api/chats/send')).toEqual([])
})

for (const [agent, model] of [
  ['claude', 'claude-sonnet-5-5'],
  ['opencode', 'opencode/big-pickle'],
] as const) {
  test(`The chat box ${
    agent === 'claude' ? 'names' : 'leaves out'
  } the effort level beside the agent and model, for ${agent}`, async ({
    page,
    app,
  }) => {
    app.answer('GET', '/api/chats/current', {
      json: noChat({ uses: { agent, model, effort: 'high' } }),
    })

    await app.open()
    await openPopup(page)

    if (agent === 'claude') {
      await expect(box(page)).toContainText(`${agent}, ${model}, high effort`)
    } else {
      await expect(box(page)).toContainText(`${agent}, ${model}`)
      await expect(box(page)).not.toContainText('high effort')
    }
  })
}

test('The chat sits in a pane down the right side of the popup, in view without scrolling, and stays in view while the card text scrolls', async ({
  page,
  app,
}) => {
  await page.setViewportSize({ width: 1600, height: 900 })
  app.answer('GET', '/api/board/issues/acme/shop/101', {
    json: {
      body: longBody,
      author: 'cookc',
      createdAt: '2026-10-05T09:00:00Z',
      commentCount: 0,
      comments: [],
    },
  })
  await app.open()
  await openPopup(page)

  const popup = await dialog(page).boundingBox()
  if (popup === null) throw new Error('the popup is not on the page')
  expect(popup.width).toBeGreaterThan(1_200)

  await expect(pane(page)).toHaveAttribute('data-card-pane', 'beside')

  const paneBox = await pane(page).boundingBox()
  const github = await dialog(page).getByText('on GitHub', { exact: true }).boundingBox()
  const body = dialog(page).locator('[data-pane-body="scroller"]').first()
  const bodyBox = await body.boundingBox()
  if (paneBox === null || github === null || bodyBox === null) {
    throw new Error('the pane, the facts column or the card text is not on the page')
  }

  expect(paneBox.x).toBeGreaterThan(github.x)
  expect(paneBox.x + paneBox.width).toBeLessThanOrEqual(popup.x + popup.width + 1)
  expect(paneBox.y).toBeLessThanOrEqual(bodyBox.y)
  expect(paneBox.y + paneBox.height).toBeGreaterThanOrEqual(bodyBox.y + bodyBox.height - 1)

  const text = await body.evaluate((element) => ({
    scrollHeight: element.scrollHeight,
    clientHeight: element.clientHeight,
    clientWidth: element.clientWidth,
  }))
  expect(text.scrollHeight).toBeGreaterThan(text.clientHeight)
  expect(text.clientWidth).toBeGreaterThanOrEqual(560)

  await expect(message(page)).toBeInViewport({ ratio: 1 })
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'true')

  const before = await message(page).boundingBox()
  await body.evaluate((element) => {
    element.scrollTop = element.scrollHeight
  })
  const after = await message(page).boundingBox()
  if (before === null || after === null) throw new Error('the message box is not on the page')
  expect(after.y).toBe(before.y)
  expect(after.height).toBe(before.height)

  await app.settle()
  expect(app.sent('GET', '/api/chats/current')).toHaveLength(1)
})

test('The chat button shows and hides the pane, and hide chat in the pane does the same and returns focus to the button', async ({
  page,
  app,
}) => {
  await app.open()
  await openPopup(page)

  await expect(pane(page)).toBeVisible()
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'true')

  await toggle(page).click()
  await expect(pane(page)).toHaveCount(0)
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'false')
  expect(await page.evaluate(() => localStorage.getItem('kn-code.chat-box-hidden'))).toBe('1')

  await toggle(page).click()
  await expect(pane(page)).toBeVisible()
  await expect(message(page)).toBeVisible()
  expect(await page.evaluate(() => localStorage.getItem('kn-code.chat-box-hidden'))).toBeNull()

  await box(page).getByRole('button', { name: 'hide chat', exact: true }).click()
  await expect(pane(page)).toHaveCount(0)
  await expect(toggle(page)).toBeFocused()

  await page.keyboard.press('Escape')
  await expect(dialog(page)).toBeHidden()
})

test('Hiding the chat is remembered, and a hidden pane asks for nothing', async ({ page, app }) => {
  const secondTitle = 'Keep the editor open after a save'
  app.board = board({
    Ready: [card(), card({ itemId: 'card-b', number: 102, title: secondTitle })],
    'In progress': [],
    Done: [],
  })

  await app.open()
  await openPopup(page)
  await expect(message(page)).toBeVisible()

  await toggle(page).click()
  await expect(pane(page)).toHaveCount(0)
  expect(await page.evaluate(() => localStorage.getItem('kn-code.chat-box-hidden'))).toBe('1')

  const before = app.sent('GET', '/api/chats/current').length

  await page.reload()

  // A second card, opened after the reload, is hidden too.
  await page.getByRole('button', { name: secondTitle }).focus()
  await page.keyboard.press('Enter')
  await expect(grown(page)).toBeFocused()
  await openButton(page).focus()
  await page.keyboard.press('Enter')
  await expect(dialog(page)).toBeVisible()

  await expect(pane(page)).toHaveCount(0)
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'false')
  await expect(message(page)).toHaveCount(0)
  await app.settle()
  expect(app.sent('GET', '/api/chats/current')).toHaveLength(before)

  await toggle(page).click()
  await expect(pane(page)).toBeVisible()
  await expect(message(page)).toBeVisible()
})

test('In a window too narrow for the pane beside the card, the chat starts closed, opens over the card when asked, and is not remembered', async ({
  page,
  app,
}) => {
  await page.setViewportSize({ width: 1000, height: 700 })
  await app.open()
  await openPopup(page)

  await expect(pane(page)).toHaveCount(0)
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'false')
  await app.settle()
  expect(app.sent('GET', '/api/chats/current')).toEqual([])

  await toggle(page).click()
  await expect(pane(page)).toHaveAttribute('data-card-pane', 'over')
  await expect(message(page)).toBeVisible()
  expect(await page.evaluate(() => localStorage.getItem('kn-code.chat-box-hidden'))).toBeNull()

  await toggle(page).focus()
  await page.keyboard.press('Escape')
  await expect(dialog(page)).toBeHidden()

  await openButton(page).focus()
  await page.keyboard.press('Enter')
  await expect(dialog(page)).toBeVisible()
  await expect(pane(page)).toHaveCount(0)
  await expect(toggle(page)).toHaveAttribute('aria-pressed', 'false')

  await page.addInitScript(() => {
    localStorage.setItem('kn-code.chat-box-hidden', '1')
  })
  await page.reload()
  await openPopup(page)

  await toggle(page).click()
  await expect(pane(page)).toHaveAttribute('data-card-pane', 'over')
})

test('A card with a chat carries a mark on the board, and a card without one does not', async ({
  page,
  app,
}) => {
  const mark = page.getByRole('img', { name: 'This card has a chat' })

  app.answer('GET', '/api/chats/places', {
    json: { kind: 'card', keys: ['acme/shop/101'] },
  })

  await app.open()
  await expect(mark).toBeVisible()

  app.answer('GET', '/api/chats/places', { json: { kind: 'card', keys: [] } })
  const readBefore = app.sent('GET', '/api/chats/places').length
  await page.reload()
  await expect
    .poll(() => app.sent('GET', '/api/chats/places').length)
    .toBeGreaterThan(readBefore)
  await expect(mark).toHaveCount(0)

  app.answer('POST', '/api/chats/send', {
    status: 202,
    json: { chatId: 'chat-1', personMessage: 1, reply: 2 },
  })
  app.answer('GET', '/api/chats/chat-1', {
    json: chatView({
      messages: [
        personMessage(1, 'A question'),
        replyMessage(2, { replyState: 'Answered', text: 'An answer.' }),
      ],
    }),
  })

  await openPopup(page)
  await message(page).fill('A question')
  await send(page).click()
  await expect(message(page)).toHaveValue('')

  await page.keyboard.press('Escape')
  await expect(dialog(page)).toBeHidden()

  await grown(page).getByRole('button', { name: /minimize/ }).click()
  await expect(mark).toBeVisible()
})

test('A reply that was never finished says so, and a failed reply shows its sentence', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/chats/current', {
    json: {
      chat: chatView({
        messages: [
          personMessage(1, 'First question'),
          replyMessage(2, { replyState: 'NeverAnswered', text: 'stored text' }),
          personMessage(3, 'Second question'),
          replyMessage(4, {
            replyState: 'Failed',
            text: 'The tool went wrong while answering.',
          }),
        ],
      }),
      uses: { agent: 'claude', model: 'claude-sonnet-5-5' },
      cannotSendBecause: null,
    },
  })

  await app.open()
  await openPopup(page)

  await expect(message(page)).toHaveValue('')
  await expect(log(page)).toContainText(
    'This reply was never finished, because the tool was closed while it was being written.',
  )
  await expect(log(page)).toContainText('never finished')
  await expect(log(page)).toContainText('did not finish')
  await expect(log(page)).toContainText('The tool went wrong while answering.')
})

test('Esc in a box holding words does not close the popup, and Esc in an empty box does', async ({
  page,
  app,
}) => {
  await app.open()
  await openPopup(page)

  await message(page).fill('A question I do not want to lose')
  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeVisible()
  await expect(message(page)).toHaveValue('A question I do not want to lose')

  await message(page).fill('')
  await page.keyboard.press('Escape')

  await expect(dialog(page)).toBeHidden()
})
