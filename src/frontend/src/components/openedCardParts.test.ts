import { describe, expect, it } from 'vitest'
import type { Run, RunPauseConcern, RunStep } from '../api/runs'
import { cardAnswerOf, cardChangedSince, factsOf } from './openedCardParts'

const review = (over: Partial<RunStep> = {}) =>
  ({
    kind: 'Review',
    performer: 'Agent',
    agent: 'claude',
    model: 'opus',
    ranWith: null,
    reviewerRole: null,
    durationSeconds: null,
    ...over,
  }) as RunStep

const run = { agent: 'claude' } as Run

describe('factsOf', () => {
  it('labels a second reviewer’s Review beside its agent and model', () => {
    const second = review({ reviewerRole: 'Second', agent: 'opencode', model: 'opencode/big-pickle' })
    const facts = factsOf(run, second)

    expect(facts).toEqual([
      { label: 'role', value: 'second reviewer' },
      { label: 'agent', value: 'opencode' },
      { label: 'model', value: 'opencode/big-pickle' },
    ])
  })

  it('reads a journey Review as it did before roles', () => {
    const expected = [
      { label: 'agent', value: 'claude' },
      { label: 'model', value: 'opus' },
    ]

    expect(factsOf(run, review({ reviewerRole: 'Journey' }))).toEqual(expected)
    expect(factsOf(run, review({ reviewerRole: null }))).toEqual(expected)
  })
})

const concern = (over: Partial<RunPauseConcern> = {}): RunPauseConcern => ({
  id: '2.1',
  kind: 'OutsideCard',
  sentence: '',
  seen: null,
  reason: null,
  session: null,
  place: null,
  file: null,
  cardVersion: 'abc',
  cardText: 'The title\nThe body.',
  earlierAllowNoLongerApplies: false,
  answer: null,
  missing: null,
  ...over,
})

const pause = (over: Partial<RunPauseConcern> = {}) => ({
  position: 1,
  loop: 'OutsideCard' as const,
  round: null,
  reason: '',
  choices: [],
  waiting: true,
  answer: null,
  concerns: [concern(over)],
})

describe('cardAnswerOf', () => {
  it('returns the choice for an unanswered outside-card concern', () => {
    expect(cardAnswerOf(pause(), { '2.1': 'Allow' })).toBe('Allow')
    expect(cardAnswerOf(pause(), { '2.1': 'Drop' })).toBe('Drop')
  })

  it('returns undefined when no choice was made', () => {
    expect(cardAnswerOf(pause(), {})).toBeUndefined()
  })

  it('returns undefined for an already answered concern', () => {
    expect(cardAnswerOf(pause({ answer: 'Allow' }), { '2.1': 'Drop' })).toBeUndefined()
  })

  it('returns undefined for a choice made at another pause', () => {
    expect(cardAnswerOf(pause(), { '3.1': 'Allow' })).toBeUndefined()
  })
})

describe('cardChangedSince', () => {
  it('is false for the same title and body', () => {
    expect(cardChangedSince(concern(), 'The title', 'The body.')).toBe(false)
  })

  it('is true when the title differs', () => {
    expect(cardChangedSince(concern(), 'Another title', 'The body.')).toBe(true)
  })

  it('is true when one character of the body differs', () => {
    expect(cardChangedSince(concern(), 'The title', 'The body!')).toBe(true)
  })

  it('is true when only trailing whitespace differs', () => {
    expect(cardChangedSince(concern(), 'The title', 'The body. ')).toBe(true)
  })

  it('is false for a concern with no stored text', () => {
    expect(cardChangedSince(concern({ cardText: null }), 'Another title', 'Another body')).toBe(false)
  })
})
