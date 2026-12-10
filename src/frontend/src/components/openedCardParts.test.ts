import { describe, expect, it } from 'vitest'
import type { AttemptSpend, Run, RunPauseConcern, RunStep } from '../api/runs'
import { cardAnswerOf, cardChangedSince, factsOf, workingCopyReleased } from './openedCardParts'

const review = (over: Partial<RunStep> = {}) =>
  ({
    kind: 'Review',
    performer: 'Agent',
    agent: 'claude',
    model: 'opus',
    compactAt: null,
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

  it('shows the point a run chose, and leaves out the one the harness setting decides', () => {
    expect(factsOf(run, review({ compactAt: 200_000 }))).toContainEqual({
      label: 'compact at',
      value: '200k',
    })
    expect(factsOf(run, review({ compactAt: 0 }))).toContainEqual({
      label: 'compact at',
      value: 'Auto',
    })
    expect(factsOf(run, review({ compactAt: null }))).not.toContainEqual(
      expect.objectContaining({ label: 'compact at' }),
    )
  })

  it('factsOf_AgentStepWithSpending_PutsCostTurnsAndTokensAfterTime', () => {
    const attempt: AttemptSpend = {
      stepId: 1,
      attempt: 1,
      outcome: 'Succeeded',
      finishedAt: '2026-10-20T11:01:00Z',
      model: 'opus',
      durationMs: 90_000,
      turns: 8,
      sizeInDollars: 0.31,
      usage: {
        inputTokens: 12_400,
        outputTokens: 3_100,
        cacheReadTokens: null,
        cacheWriteTokens: null,
        reasoningTokens: null,
        modelTime: null,
      },
    }

    expect(factsOf(run, review({ durationSeconds: 90 }), attempt)).toEqual([
      { label: 'agent', value: 'claude' },
      { label: 'model', value: 'opus' },
      { label: 'time', value: '1:30' },
      { label: 'cost', value: '$0.31' },
      { label: 'turns', value: '8' },
      { label: 'tokens', value: '12.4k in, 3.1k out' },
    ])
  })

  it('factsOf_StepWithNoAttempt_AddsNoCostFact', () => {
    expect(factsOf(run, review({ durationSeconds: 90 }))).toEqual([
      { label: 'agent', value: 'claude' },
      { label: 'model', value: 'opus' },
      { label: 'time', value: '1:30' },
    ])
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
  ifContinuedWithoutResolution: null,
  concerns: [concern(over)],
})

describe('workingCopyReleased', () => {
  const ended = (over: Partial<Run>) =>
    ({
      state: 'Failed',
      branch: 'run/31-the-agent-steps-aaaaaaaa',
      directory: 'C:/runs/31-aaaaaaaa',
      ...over,
    }) as Run

  it('is true only for an unfinished run with a branch and no working copy', () => {
    expect(workingCopyReleased(ended({ directory: null }))).toBe(true)
    expect(workingCopyReleased(ended({}))).toBe(false)
    expect(workingCopyReleased(ended({ branch: null, directory: null }))).toBe(false)
    expect(workingCopyReleased(ended({ state: 'Finished', directory: null }))).toBe(false)
  })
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
