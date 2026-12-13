import { describe, expect, it } from 'vitest'
import type { ChatCommandUse, ChatListingView, ChatReplyState, ChatUsage } from '../../api/chats'
import {
  commandsLine,
  earlierLine,
  NEVER_FINISHED,
  NO_AGENT_SENTENCE,
  replyNote,
  spendingLine,
  usesLine,
} from './chatWords'

const usage = (over: Partial<ChatUsage> = {}): ChatUsage => ({
  inputTokens: null,
  outputTokens: null,
  cacheReadTokens: null,
  cacheWriteTokens: null,
  reasoningTokens: null,
  modelTime: null,
  ...over,
})

const listing = (over: Partial<ChatListingView> = {}): ChatListingView => ({
  chatId: 'chat-old',
  place: { kind: 'card', key: 'acme/shop/1' },
  agent: 'claude',
  model: 'model',
  startedAt: new Date().toISOString(),
  lastUsedAt: new Date().toISOString(),
  isCurrent: false,
  messageCount: 1,
  firstQuestion: 'What does this card say?',
  ...over,
})

const use = (command: string, result: ChatCommandUse['result'] = 'Answered'): ChatCommandUse => ({
  command,
  result,
})

describe('commandsLine', () => {
  it('AnsweredCommands_NamesThemInWords', () => {
    expect(commandsLine([use('why_is_this_run_waiting'), use('what_does_this_card_say')])).toBe(
      'Looked at: why is this run waiting, what does this card say',
    )
  })

  it('RepeatedAndRefusedCommands_CountsAndMarksThem', () => {
    expect(
      commandsLine([
        use('how_is_this_run_going'),
        use('how_is_this_run_going'),
        use('what_does_this_card_say', 'Refused'),
        use('why_is_this_run_waiting', 'Refused'),
        use('why_is_this_run_waiting', 'Refused'),
      ]),
    ).toBe(
      'Looked at: how is this run going (2 times), what does this card say (refused), why is this run waiting (refused, 2 times)',
    )
  })

  it('NoCommands_IsNull', () => {
    expect(commandsLine([])).toBeNull()
  })
})

describe('spendingLine', () => {
  it('ReportedNumbers_ReadsTokensAndDollars', () => {
    expect(
      spendingLine({
        usage: usage({ inputTokens: 12_400, outputTokens: 3_100 }),
        sizeInDollars: 0.02,
      }),
    ).toBe('12.4k in, 3.1k out, $0.02')

    expect(spendingLine({ usage: null, sizeInDollars: 0.02 })).toBe('$0.02')
    expect(spendingLine({ usage: usage({ inputTokens: 12_400 }), sizeInDollars: null })).toBe(
      '12.4k in',
    )
  })

  it('NothingReported_IsNull', () => {
    expect(spendingLine({ usage: null, sizeInDollars: null })).toBeNull()
    expect(spendingLine({ usage: usage(), sizeInDollars: null })).toBeNull()
  })
})

describe('replyNote', () => {
  it.each<[ChatReplyState | null, string | null]>([
    ['Failed', 'did not finish'],
    ['Stopped', 'stopped'],
    ['NeverAnswered', 'never finished'],
    ['Answered', null],
    ['Writing', null],
    [null, null],
  ])('EachState_GivesItsWordOrNothing', (state, note) => {
    expect(replyNote(state)).toBe(note)
  })

  it('FixedSentences_AreExactlyTheCards', () => {
    expect(NEVER_FINISHED).toBe(
      'This reply was never finished, because the tool was closed while it was being written.',
    )
    expect(NO_AGENT_SENTENCE).toBe('No agent is chosen for chat yet. Choose one in settings.')
  })
})

describe('earlierLine', () => {
  it('ListingWithAndWithoutAQuestion_GivesTitleAndDetail', () => {
    expect(earlierLine(listing())).toEqual({
      title: 'What does this card say?',
      detail: 'just now, 1 message',
    })
    expect(earlierLine(listing({ firstQuestion: null, messageCount: 3 }))).toEqual({
      title: 'No question was asked',
      detail: 'just now, 3 messages',
    })
  })
})

describe('usesLine', () => {
  it('usesLine_EffortOnClaudeCode_NamesItAfterTheModel', () => {
    expect(usesLine({ agent: 'claude', model: 'm', effort: 'high' })).toBe('claude, m, high effort')
    expect(usesLine({ agent: 'Claude', model: 'm', effort: ' high ' })).toBe('Claude, m, high effort')
  })

  it('usesLine_EffortOnAnotherAgentOrNotSet_LeavesItOut', () => {
    expect(usesLine({ agent: 'opencode', model: 'm', effort: 'high' })).toBe('opencode, m')
    expect(usesLine({ agent: 'claude', model: 'm', effort: null })).toBe('claude, m')
    expect(usesLine({ agent: 'claude', model: 'm' })).toBe('claude, m')
    expect(usesLine({ agent: 'claude', model: 'm', effort: '  ' })).toBe('claude, m')
  })

  it('usesLine_NoUses_IsEmpty', () => {
    expect(usesLine(null)).toBe('')
  })
})
