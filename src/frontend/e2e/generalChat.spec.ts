import type { Page } from '@playwright/test'
import { pickProject } from './support/board'
import { board, card, NOW } from './support/data'
import { chatListing, chatView, noChat, personMessage, replyMessage } from './support/chat'
import { expect, test } from './support/test'

const pane = (page: Page) => page.getByRole('complementary', { name: 'General chat' })
const chatButton = (page: Page) => page.getByRole('button', { name: 'chat', exact: true })
const earlierThreads = (page: Page) =>
  pane(page).getByRole('button', { name: 'earlier threads', exact: true })
const message = (page: Page) => pane(page).getByRole('textbox', { name: 'Message' })
const send = (page: Page) => pane(page).getByRole('button', { name: 'send', exact: true })
const threadRows = (page: Page) => pane(page).getByRole('listitem')

const emptyThread = 'This thread has no message yet, so there is nothing to start over from.'
const unreadable = 'The earlier threads could not be read.'
const stillWriting = 'This chat is still writing its last reply. Wait for it to finish, or stop it.'
const noAgent = 'No agent is chosen for chat yet. Choose one in settings.'

test('The general chat is closed on a new visit and the page asks for no chat of its own', async ({
  page,
  app,
}) => {
  await app.open()
  await expect(chatButton(page)).toBeVisible()
  await expect(chatButton(page)).toBeEnabled()
  await app.settle()

  await expect(pane(page)).toHaveCount(0)
  await expect(chatButton(page)).toHaveAttribute('aria-pressed', 'false')

  const chatCalls = app.calls
    .filter((call) => call.path.startsWith('/api/chats'))
    .map((call) => `${call.method} ${call.path}`)
  expect(chatCalls).toEqual(['GET /api/chats/places'])
})

test('The chat button opens the pane for this board without the start fresh and earlier chats of the box, and it is still open after a reload', async ({
  page,
  app,
}) => {
  await app.open()
  await chatButton(page).click()

  await expect(pane(page)).toBeVisible()
  await expect(pane(page).getByRole('heading', { name: 'General chat' })).toBeVisible()
  await expect(pane(page).getByRole('button', { name: 'new thread', exact: true })).toBeVisible()
  await expect(earlierThreads(page)).toBeVisible()
  await expect(pane(page).getByRole('button', { name: 'close', exact: true })).toBeVisible()
  await expect(message(page)).toBeVisible()
  await expect(pane(page).getByRole('button', { name: 'start fresh', exact: true })).toHaveCount(0)
  await expect(pane(page).getByText('Earlier chats', { exact: true })).toHaveCount(0)

  await app.settle()
  const current = app.sent('GET', '/api/chats/current')
  expect(current).toHaveLength(1)
  const query = new URLSearchParams(current[0].query)
  expect(query.get('kind')).toBe('board')
  expect(query.get('key')).toBe('acme/1')
  expect(app.sent('GET', '/api/chats')).toEqual([])
  expect(app.calls.filter((call) => call.method === 'POST' && call.path.startsWith('/api/chats'))).toEqual([])

  await page.reload()

  await expect(pane(page)).toBeVisible()
  await expect(chatButton(page)).toHaveAttribute('aria-pressed', 'true')
})

test('Closing the pane keeps it closed after a reload', async ({ page, app }) => {
  await app.open()
  await chatButton(page).click()
  await expect(pane(page)).toBeVisible()

  await pane(page).getByRole('button', { name: 'close', exact: true }).click()
  await expect(pane(page)).toHaveCount(0)
  await expect(chatButton(page)).toHaveAttribute('aria-pressed', 'false')

  await page.reload()

  await expect(chatButton(page)).toBeEnabled()
  await expect(pane(page)).toHaveCount(0)
  await expect(chatButton(page)).toHaveAttribute('aria-pressed', 'false')
})

test('Earlier threads lists the threads of this board as the tool gave them, leaves out an empty earlier one and marks the current one', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/chats', {
    json: [
      chatListing({
        chatId: 'chat-now',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messageCount: 2,
        firstQuestion: 'What is on this board?',
        lastUsedAt: new Date(NOW - 5 * 60_000).toISOString(),
      }),
      chatListing({
        chatId: 'chat-old',
        place: { kind: 'board', key: 'acme/1' },
        messageCount: 1,
        firstQuestion: 'What does card\n101 say?',
      }),
      chatListing({
        chatId: 'chat-empty',
        place: { kind: 'board', key: 'acme/1' },
        messageCount: 0,
        firstQuestion: null,
      }),
    ],
  })

  await app.open()
  await chatButton(page).click()
  await earlierThreads(page).click()

  await expect(threadRows(page)).toHaveCount(2)
  await expect(threadRows(page).nth(0)).toContainText('What is on this board?')
  await expect(threadRows(page).nth(0)).toContainText('2 messages')
  await expect(threadRows(page).nth(0)).toContainText('5 min ago')
  await expect(threadRows(page).nth(0)).toContainText('current')
  await expect(threadRows(page).nth(1)).toContainText('What does card 101 say?')
  await expect(threadRows(page).nth(1)).toContainText('1 message')
  await expect(threadRows(page).nth(1)).not.toContainText('current')
  await expect(pane(page)).not.toContainText('No message yet')

  await expect
    .poll(() => app.sent('GET', '/api/chats').length)
    .toBe(1)
  const query = new URLSearchParams(app.sent('GET', '/api/chats')[0].query)
  expect(query.get('kind')).toBe('board')
  expect(query.get('key')).toBe('acme/1')

  await earlierThreads(page).click()
  await expect(threadRows(page)).toHaveCount(0)
  await earlierThreads(page).click()

  await expect(threadRows(page)).toHaveCount(2)
  await expect
    .poll(() => app.sent('GET', '/api/chats').length)
    .toBe(2)
})

test('Picking an earlier thread makes it the current one and the box shows it', async ({
  page,
  app,
}) => {
  const earlier = chatListing({
    chatId: 'chat-old',
    place: { kind: 'board', key: 'acme/1' },
    messageCount: 1,
    firstQuestion: 'What did we discuss?',
  })
  const current = chatListing({
    chatId: 'chat-1',
    place: { kind: 'board', key: 'acme/1' },
    isCurrent: true,
    messageCount: 2,
    firstQuestion: 'What is on this board?',
  })

  app.answer('GET', '/api/chats', { json: [current, earlier] })
  app.answer('POST', '/api/chats/chat-old/make-current', { status: 204 })

  await app.open()
  await chatButton(page).click()
  await earlierThreads(page).click()
  await expect(threadRows(page)).toHaveCount(2)

  const before = app.sent('GET', '/api/chats/current').length
  app.answer('GET', '/api/chats/current', {
    json: noChat({
      chat: chatView({
        id: 'chat-old',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messages: [
          personMessage(1, 'What did we discuss?'),
          replyMessage(2, { text: 'An earlier answer.' }),
        ],
      }),
    }),
  })

  await pane(page).getByRole('button', { name: /What did we discuss\?/ }).click()

  await expect
    .poll(() => app.sent('POST', '/api/chats/chat-old/make-current').length)
    .toBe(1)
  await expect(threadRows(page)).toHaveCount(0)
  await expect
    .poll(() => app.sent('GET', '/api/chats/current').length)
    .toBe(before + 1)
  await expect(pane(page).getByRole('log', { name: 'Chat' })).toContainText('An earlier answer.')

  await earlierThreads(page).click()
  await expect(threadRows(page)).toHaveCount(2)
  await pane(page).getByRole('button', { name: /What is on this board\?/ }).click()

  await expect(threadRows(page)).toHaveCount(0)
  expect(app.sent('POST', '/api/chats/chat-old/make-current')).toHaveLength(1)
})

test('New thread starts a fresh thread when the thread has messages and the box reads the chat again', async ({
  page,
  app,
}) => {
  const current = chatListing({
    chatId: 'chat-1',
    place: { kind: 'board', key: 'acme/1' },
    isCurrent: true,
    messageCount: 2,
    firstQuestion: 'What is on this board?',
  })
  const fresh = chatView({
    id: 'chat-new',
    place: { kind: 'board', key: 'acme/1' },
    messages: [],
  })

  app.answer('GET', '/api/chats', { json: [current] })
  app.answer('POST', '/api/chats/start-fresh', { json: fresh })
  app.answer('GET', '/api/chats/current', {
    json: noChat({
      chat: chatView({
        id: 'chat-1',
        place: { kind: 'board', key: 'acme/1' },
        messages: [
          personMessage(1, 'What is on this board?'),
          replyMessage(2, { text: 'A board answer.' }),
        ],
      }),
    }),
  })

  await app.open()
  await chatButton(page).click()
  await expect(message(page)).toBeVisible()
  await expect
    .poll(() => app.sent('GET', '/api/chats/current').length)
    .toBe(1)
  await expect(pane(page).getByRole('log', { name: 'Chat' })).toContainText(
    'A board answer.',
  )
  const before = app.sent('GET', '/api/chats/current').length

  app.answer('GET', '/api/chats/current', { json: noChat({ chat: fresh }) })

  await pane(page).getByRole('button', { name: 'new thread', exact: true }).click()

  await expect
    .poll(() => app.sent('POST', '/api/chats/start-fresh').length)
    .toBe(1)
  const sent = app.sent('POST', '/api/chats/start-fresh')[0]
  expect(sent.body).toEqual({ kind: 'board', key: 'acme/1' })
  const listAt = app.calls.findIndex((call) => call.method === 'GET' && call.path === '/api/chats')
  const postAt = app.calls.findIndex(
    (call) => call.method === 'POST' && call.path === '/api/chats/start-fresh',
  )
  expect(listAt).toBeGreaterThanOrEqual(0)
  expect(listAt).toBeLessThan(postAt)

  await expect
    .poll(() => app.sent('GET', '/api/chats/current').length)
    .toBe(before + 1)
  await expect(pane(page).getByRole('log', { name: 'Chat' })).toContainText(
    'Nothing has been asked yet.',
  )
})

test('New thread does nothing when the thread has no message, and says why', async ({
  page,
  app,
}) => {
  app.answer('GET', '/api/chats', {
    json: [
      chatListing({
        chatId: 'chat-empty',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messageCount: 0,
        firstQuestion: null,
      }),
    ],
  })

  await app.open()
  await chatButton(page).click()
  await pane(page).getByRole('button', { name: 'new thread', exact: true }).click()

  await expect(pane(page)).toContainText(emptyThread)
  await app.settle()
  expect(app.sent('POST', '/api/chats/start-fresh')).toEqual([])
})

test('A refusal shows the sentence the tool wrote and changes nothing', async ({ page, app }) => {
  app.answer('GET', '/api/chats', {
    json: [
      chatListing({
        chatId: 'chat-1',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messageCount: 2,
        firstQuestion: 'What is on this board?',
      }),
      chatListing({
        chatId: 'chat-old',
        place: { kind: 'board', key: 'acme/1' },
        messageCount: 1,
        firstQuestion: 'What did we discuss?',
      }),
    ],
  })
  app.answer('POST', '/api/chats/chat-old/make-current', {
    status: 409,
    json: { error: stillWriting },
  })
  app.answer('POST', '/api/chats/start-fresh', { status: 409, json: { error: noAgent } })

  await app.open()
  await chatButton(page).click()
  await earlierThreads(page).click()
  await expect(threadRows(page)).toHaveCount(2)
  const before = app.sent('GET', '/api/chats/current').length

  await pane(page).getByRole('button', { name: /What did we discuss\?/ }).click()
  await expect(pane(page)).toContainText(stillWriting)
  await expect(threadRows(page)).toHaveCount(2)

  await pane(page).getByRole('button', { name: 'new thread', exact: true }).click()
  await expect
    .poll(() => app.sent('POST', '/api/chats/start-fresh').length)
    .toBe(1)
  await expect(pane(page)).toContainText(noAgent)
  await expect(pane(page)).not.toContainText(stillWriting)
  await expect(threadRows(page)).toHaveCount(2)
  await app.settle()
  expect(app.sent('GET', '/api/chats/current')).toHaveLength(before)
})

test('Another board shows its own chat in the open pane, never the first one', async ({
  page,
  app,
}) => {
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
      {
        id: 'project-1',
        title: 'Shop board',
        owner: 'acme',
        layout: 'board',
        repository: 'acme/shop',
        open: 1,
      },
      {
        id: 'project-7',
        title: 'Beta board',
        owner: 'beta',
        layout: 'board',
        repository: 'beta/web',
        open: 1,
      },
    ],
  })
  app.answer('GET', '/api/board', (call) => ({
    json: new URLSearchParams(call.query).get('project') === 'project-7' ? beta : app.board,
  }))
  app.answer('GET', '/api/chats/current', (call) => {
    const key = new URLSearchParams(call.query).get('key') ?? ''
    const betaBoard = key === 'beta/7'

    return {
      json: noChat({
        chat: chatView({
          id: betaBoard ? 'chat-beta' : 'chat-acme',
          place: { kind: 'board', key },
          messages: [personMessage(1, betaBoard ? 'Ask about Beta' : 'Ask about Acme')],
        }),
      }),
    }
  })

  await app.open()
  await chatButton(page).click()
  await expect(pane(page).getByRole('log', { name: 'Chat' })).toContainText('Ask about Acme')

  await pickProject(page, 'Beta board')

  await expect(pane(page)).toBeVisible()
  await expect(chatButton(page)).toHaveAttribute('aria-pressed', 'true')
  await expect(pane(page).getByRole('log', { name: 'Chat' })).toContainText('Ask about Beta')
  await expect(pane(page).getByRole('log', { name: 'Chat' })).not.toContainText('Ask about Acme')

  const current = app.sent('GET', '/api/chats/current')
  const last = current[current.length - 1]
  expect(new URLSearchParams(last.query).get('key')).toBe('beta/7')
})

test('A list that cannot be read says so, and new thread starts nothing', async ({ page, app }) => {
  app.answer('GET', '/api/chats', {
    status: 500,
    json: { error: 'The chat could not be saved on this computer.' },
  })

  await app.open()
  await chatButton(page).click()
  await earlierThreads(page).click()

  await expect(pane(page)).toContainText(unreadable)
  await expect(pane(page)).not.toContainText('The chat could not be saved on this computer.')
  await expect(threadRows(page)).toHaveCount(0)

  const newThread = pane(page).getByRole('button', { name: 'new thread', exact: true })
  await newThread.click()

  await expect
    .poll(() => app.sent('GET', '/api/chats').length)
    .toBeGreaterThanOrEqual(2)
  await expect(newThread).toBeEnabled()
  await app.settle()
  expect(app.sent('POST', '/api/chats/start-fresh')).toEqual([])
})

test('The list is read again after a send made while it is open', async ({ page, app }) => {
  const words = 'A question sent from the pane'

  app.answer('GET', '/api/chats', {
    json: [
      chatListing({
        chatId: 'chat-1',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messageCount: 1,
        firstQuestion: 'What is on this board?',
      }),
    ],
  })
  app.answer('POST', '/api/chats/send', {
    status: 202,
    json: { chatId: 'chat-1', personMessage: 1, reply: 2 },
  })
  app.answer('GET', '/api/chats/chat-1', {
    json: chatView({
      messages: [
        personMessage(1, words),
        replyMessage(2, { replyState: 'Answered', text: 'Answered' }),
      ],
    }),
  })

  await app.open()
  await chatButton(page).click()
  await earlierThreads(page).click()
  await expect(threadRows(page)).toHaveCount(1)
  const before = app.sent('GET', '/api/chats').length

  app.answer('GET', '/api/chats', {
    json: [
      chatListing({
        chatId: 'chat-1',
        place: { kind: 'board', key: 'acme/1' },
        isCurrent: true,
        messageCount: 2,
        firstQuestion: words,
      }),
    ],
  })

  await message(page).fill(words)
  await send(page).click()

  await expect
    .poll(() => app.sent('GET', '/api/chats').length)
    .toBe(before + 1)
  await expect(threadRows(page)).toHaveCount(1)
  await expect(threadRows(page)).toContainText(words)
  await expect(threadRows(page)).toContainText('2 messages')
})
