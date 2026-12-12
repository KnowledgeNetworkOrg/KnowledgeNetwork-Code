import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { ChatListingView } from '../api/chats'
import {
  boardChatKey,
  newThreadRefusal,
  NO_THREAD_YET,
  THREAD_IS_EMPTY,
  threadRows,
  threadWords,
} from './chatThreads'

const NOW = Date.parse('2026-10-20T12:00:00Z')

const thread = (over: Partial<ChatListingView> = {}): ChatListingView => ({
  chatId: 'chat-1',
  place: { kind: 'board', key: 'acme/1' },
  agent: 'claude',
  model: 'claude-sonnet-5-5',
  startedAt: '2026-10-20T11:00:00Z',
  lastUsedAt: '2026-10-20T11:00:00Z',
  isCurrent: false,
  messageCount: 1,
  firstQuestion: 'What does this board say?',
  ...over,
})

beforeEach(() => {
  vi.useFakeTimers()
  vi.setSystemTime(NOW)
})

afterEach(() => {
  vi.useRealTimers()
})

describe('boardChatKey', () => {
  it('boardChatKey_OwnerAndNumber_IsALowerCaseOwnerSlashNumber', () => {
    expect(boardChatKey(' Acme ', 5)).toBe('acme/5')
    expect(boardChatKey('ACME', 1)).toBe('acme/1')
  })

  it('boardChatKey_OwnerOrNumberNotKnownOrNotUsable_IsNull', () => {
    expect(boardChatKey(null, 1)).toBeNull()
    expect(boardChatKey('', 1)).toBeNull()
    expect(boardChatKey('   ', 1)).toBeNull()
    expect(boardChatKey('a/b', 1)).toBeNull()
    expect(boardChatKey('a b', 1)).toBeNull()
    expect(boardChatKey('acme', null)).toBeNull()
    expect(boardChatKey('acme', 0)).toBeNull()
    expect(boardChatKey('acme', -1)).toBeNull()
    expect(boardChatKey('acme', 1.5)).toBeNull()
  })
})

describe('threadRows', () => {
  it('threadRows_Always_KeepsTheOrderItWasGiven', () => {
    const given = [
      thread({ chatId: 'mid', lastUsedAt: '2026-10-20T11:00:00Z', messageCount: 2 }),
      thread({
        chatId: 'oldest',
        isCurrent: true,
        lastUsedAt: '2026-10-20T10:00:00Z',
        messageCount: 1,
      }),
      thread({ chatId: 'newest', lastUsedAt: '2026-10-20T11:30:00Z', messageCount: 3 }),
    ]

    expect(threadRows(given).map((thread) => thread.chatId)).toEqual(['mid', 'oldest', 'newest'])
  })

  it('threadRows_EarlierThreadWithNoMessage_IsLeftOut', () => {
    const given = [thread({ chatId: 'empty', messageCount: 0 }), thread({ chatId: 'kept' })]

    expect(threadRows(given).map((thread) => thread.chatId)).toEqual(['kept'])
  })

  it('threadRows_CurrentThread_IsKeptWithOrWithoutAMessage', () => {
    const given = [
      thread({ chatId: 'empty-current', isCurrent: true, messageCount: 0 }),
      thread({ chatId: 'full-current', isCurrent: true, messageCount: 3 }),
    ]

    expect(threadRows(given).map((thread) => thread.chatId)).toEqual([
      'empty-current',
      'full-current',
    ])
  })
})

describe('threadWords', () => {
  it('threadWords_ThreadWithAQuestion_SaysItOnOneLineHowLongAgoAndHowManyMessages', () => {
    const one = thread({
      firstQuestion: ' What does\nthis card   say? ',
      lastUsedAt: '2026-10-20T11:55:00Z',
      messageCount: 1,
    })
    expect(threadWords(one)).toEqual({
      title: 'What does this card say?',
      detail: '5 min ago · 1 message',
    })

    const three = thread({
      firstQuestion: 'What is on this board?',
      lastUsedAt: '2026-10-20T10:00:00Z',
      messageCount: 3,
    })
    expect(threadWords(three)).toEqual({
      title: 'What is on this board?',
      detail: '2 h ago · 3 messages',
    })
  })

  it('threadWords_ThreadWithNoQuestion_SaysNoMessageYet', () => {
    expect(threadWords(thread({ firstQuestion: null, messageCount: 0 }))).toEqual({
      title: 'No message yet',
      detail: '1 h ago · 0 messages',
    })
  })
})

describe('newThreadRefusal', () => {
  it('newThreadRefusal_NoCurrentOrEmptyCurrent_GivesItsSentence', () => {
    expect(newThreadRefusal([thread({ messageCount: 2 })])).toBe(NO_THREAD_YET)
    expect(newThreadRefusal([thread({ isCurrent: true, messageCount: 0 })])).toBe(THREAD_IS_EMPTY)
    expect(
      newThreadRefusal([
        thread({ chatId: 'old', messageCount: 0 }),
        thread({ chatId: 'now', isCurrent: true, messageCount: 2 }),
      ]),
    ).toBeNull()
  })
})
