import { describe, expect, it } from 'vitest'
import type { ChatLiveEvent, ChatMessageView, ChatView } from '../../api/chats'
import { afterFeedEnd, applyLiveEvent, beginLive, MAX_REOPENS } from './chatLive'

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

const person = (number: number): ChatMessageView => ({
  number,
  speaker: 'Person',
  text: 'hello',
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

const event = (over: Partial<ChatLiveEvent> = {}): ChatLiveEvent => ({
  sequence: 1,
  at,
  reply: 2,
  kind: 'Began',
  text: null,
  command: null,
  result: null,
  outcome: null,
  ...over,
})

describe('applyLiveEvent', () => {
  it('SaidEventOfThisReply_AddsABlock', () => {
    const live = beginLive('chat-1', 2)
    const added = applyLiveEvent(live, event({ kind: 'Said', text: 'first' }))

    expect(added.blocks).toEqual(['first'])
    expect(applyLiveEvent(added, event({ sequence: 2, kind: 'Said', text: '   ' })).blocks).toEqual([
      'first',
    ])

    const begun = applyLiveEvent(added, event({ sequence: 3, kind: 'Began' }))
    expect(begun.blocks).toEqual(['first'])
    expect(begun.lastSequence).toBe(3)

    const unknown = applyLiveEvent(begun, event({ sequence: 4, kind: 'Whistled' as ChatLiveEvent['kind'] }))
    expect(unknown.blocks).toEqual(['first'])
    expect(unknown.lastSequence).toBe(4)
  })

  it('EventAlreadyApplied_ReturnsTheSameLive', () => {
    const live = applyLiveEvent(beginLive('chat-1', 2), event({ sequence: 5, kind: 'Said', text: 'x' }))

    expect(applyLiveEvent(live, event({ sequence: 5, kind: 'Said', text: 'x' }))).toBe(live)
    expect(applyLiveEvent(live, event({ sequence: 4, kind: 'Said', text: 'y' }))).toBe(live)
  })

  it('EventOfAnotherReply_ReturnsTheSameLive', () => {
    const live = beginLive('chat-1', 2)

    expect(applyLiveEvent(live, event({ reply: 3, kind: 'Said', text: 'x' }))).toBe(live)
  })

  it('CommandCalledEvent_AddsItWithItsResult', () => {
    let live = beginLive('chat-1', 2)
    live = applyLiveEvent(live, event({ sequence: 1, kind: 'CommandCalled', command: 'why_is_this_run_waiting', result: 'Answered' }))
    live = applyLiveEvent(live, event({ sequence: 2, kind: 'CommandCalled', command: 'what_does_this_card_say', result: 'Refused' }))

    expect(live.commands).toEqual([
      { command: 'why_is_this_run_waiting', result: 'Answered' },
      { command: 'what_does_this_card_say', result: 'Refused' },
    ])
  })

  it('EndedEvent_RecordsTheOutcome', () => {
    const live = applyLiveEvent(beginLive('chat-1', 2), event({ kind: 'Ended', outcome: 'Stopped' }))

    expect(live.outcome).toBe('Stopped')
  })

  it('KindInAnotherCase_IsReadTheSame', () => {
    const live = applyLiveEvent(beginLive('chat-1', 2), event({ kind: 'said' as ChatLiveEvent['kind'], text: 'x' }))

    expect(live.blocks).toEqual(['x'])
  })
})

describe('afterFeedEnd', () => {
  it('ReplyStillWritingAndTriesLeft_FollowsAgain', () => {
    const chat = chatWith([person(1), reply(2)])

    expect(afterFeedEnd(chat, 0)).toBe('follow-again')
    expect(afterFeedEnd(chat, 1)).toBe('follow-again')
    expect(afterFeedEnd(chat, 2)).toBe('follow-again')
  })

  it('ReplyStillWritingAndNoTriesLeft_GivesUp', () => {
    expect(afterFeedEnd(chatWith([person(1), reply(2)]), MAX_REOPENS)).toBe('give-up')
  })

  it('ReplyNotWriting_Stops', () => {
    expect(afterFeedEnd(chatWith([person(1), reply(2, { replyState: 'Answered' })]), 0)).toBe('stop')
    expect(afterFeedEnd(chatWith([person(2)]), 0)).toBe('stop')
    expect(afterFeedEnd(null, 0)).toBe('stop')
  })
})
