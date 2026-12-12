import { describe, expect, it } from 'vitest'
import type { ChatMessageView, ChatView } from '../../api/chats'
import { beginLive, type LiveReply } from './chatLive'
import { threadOf, writingReplyOf } from './chatThread'

const at = '2026-10-05T12:00:00Z'

const reply = (number: number, over: Partial<ChatMessageView> = {}): ChatMessageView => ({
  number,
  speaker: 'Ai',
  text: '',
  saidAt: at,
  replyState: 'Writing',
  endedAt: null,
  usage: null,
  sizeInDollars: null,
  commands: [],
  ...over,
})

const person = (number: number, text = 'hello'): ChatMessageView => ({
  number,
  speaker: 'Person',
  text,
  saidAt: at,
  replyState: null,
  endedAt: null,
  usage: null,
  sizeInDollars: null,
  commands: [],
})

const chatWith = (messages: ChatMessageView[]): ChatView => ({
  id: 'chat-1',
  place: { kind: 'card', key: 'acme/shop/1' },
  agent: 'claude',
  model: 'model',
  startedAt: at,
  lastUsedAt: at,
  setAsideAt: null,
  isCurrent: true,
  messages,
})

const liveWith = (over: Partial<LiveReply> = {}): LiveReply => ({
  ...beginLive('chat-1', 2),
  blocks: ['first'],
  commands: [{ command: 'why_is_this_run_waiting', result: 'Answered' }],
  lastSequence: 4,
  ...over,
})

describe('threadOf', () => {
  it('ReplyWritingWithLiveBlocks_ShowsThemJoinedByABlankLine', () => {
    const live = liveWith({ blocks: ['first', 'second'] })
    const rows = threadOf(chatWith([person(1), reply(2)]), live)

    expect(rows[1].text).toBe('first\n\nsecond')
    expect(rows[1].commands).toEqual([{ command: 'why_is_this_run_waiting', result: 'Answered' }])
    expect(rows[1].state).toBe('Writing')
  })

  it('ReplyWritingWithNoLiveYet_ShowsAnEmptyWritingReply', () => {
    const rows = threadOf(chatWith([person(1), reply(2)]), null)

    expect(rows[1].text).toBe('')
    expect(rows[1].state).toBe('Writing')
  })

  it('ReplyEnded_ShowsTheStoredTextAndIgnoresLive', () => {
    const rows = threadOf(
      chatWith([person(1), reply(2, { replyState: 'Answered', text: 'stored' })]),
      liveWith({ blocks: ['live'] }),
    )

    expect(rows[1].text).toBe('stored')
    expect(rows[1].state).toBe('Answered')
  })

  it('LiveOutcomeKnownBeforeTheReadLands_NoLongerShowsWriting', () => {
    const rows = threadOf(chatWith([person(1), reply(2)]), liveWith({ outcome: 'Stopped' }))

    expect(rows[1].state).toBe('Stopped')
  })

  it('NoChat_IsEmpty', () => {
    expect(threadOf(null, null)).toEqual([])
  })
})

describe('writingReplyOf', () => {
  it('LastReplyWriting_GivesItsNumberOtherwiseNull', () => {
    expect(writingReplyOf(chatWith([person(1), reply(2)]))).toBe(2)
    expect(writingReplyOf(chatWith([person(1), reply(2, { replyState: 'Answered' })]))).toBeNull()
    expect(writingReplyOf(chatWith([reply(2), person(3)]))).toBeNull()
    expect(writingReplyOf(null)).toBeNull()
  })
})
