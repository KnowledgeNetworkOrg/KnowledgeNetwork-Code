import { describe, expect, it } from 'vitest'
import type { Run, RunStep } from '../api/runs'
import { factsOf } from './openedCardParts'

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
