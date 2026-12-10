import { describe, expect, it } from 'vitest'
import type { AgentUsage, AttemptSpend, RunSpend } from '../api/runs'
import {
  attemptFactsOf,
  attemptLine,
  dollarsWords,
  earlierAttemptsOf,
  shownAttemptOf,
  tokensWords,
  totalOf,
} from './spending'

const usage = (over: Partial<AgentUsage> = {}): AgentUsage => ({
  inputTokens: null,
  outputTokens: null,
  cacheReadTokens: null,
  cacheWriteTokens: null,
  reasoningTokens: null,
  modelTime: null,
  ...over,
})

const attempt = (over: Partial<AttemptSpend> = {}): AttemptSpend => ({
  stepId: 3,
  attempt: 1,
  outcome: 'Succeeded',
  finishedAt: '2026-10-20T11:01:00Z',
  model: 'sonnet',
  durationMs: 4_321,
  turns: 7,
  sizeInDollars: 0.42,
  usage: usage({ inputTokens: 1_000, outputTokens: 200 }),
  ...over,
})

const spend = (over: Partial<RunSpend> = {}): RunSpend => ({
  attempts: [attempt()],
  sizeInDollars: 0.42,
  attemptsWithoutAFigure: 0,
  durationMs: 4_321,
  turns: 7,
  usage: usage({ inputTokens: 1_000, outputTokens: 200 }),
  ...over,
})

describe('dollarsWords', () => {
  it('dollarsWords_ReportedFigure_WritesTwoPlaces', () => {
    expect(dollarsWords(0.42)).toBe('$0.42')
  })

  it('dollarsWords_UnderHalfACent_SaysLessThanACent', () => {
    expect(dollarsWords(0.004)).toBe('<$0.01')
  })

  it('dollarsWords_ReportedZero_WritesZero', () => {
    expect(dollarsWords(0)).toBe('$0.00')
  })

  it('dollarsWords_NotReported_IsNull', () => {
    expect(dollarsWords(null)).toBeNull()
  })
})

describe('tokensWords', () => {
  it('tokensWords_Thousands_WritesOneDecimalK', () => {
    expect(tokensWords(usage({ inputTokens: 12_400, outputTokens: 3_100 }))).toBe(
      '12.4k in, 3.1k out',
    )
    expect(tokensWords(usage({ inputTokens: 12_000, outputTokens: 3_100 }))).toBe('12k in, 3.1k out')
    expect(tokensWords(usage({ inputTokens: 1_200_000, outputTokens: 85_000 }))).toBe(
      '1.2M in, 85k out',
    )
    expect(tokensWords(usage({ inputTokens: 999_999 }))).toBe('1M in')
  })

  it('tokensWords_CachedReads_CountAsTokensIn', () => {
    expect(
      tokensWords(
        usage({
          inputTokens: 4,
          cacheReadTokens: 35_127,
          cacheWriteTokens: 1_000,
          outputTokens: 3_100,
        }),
      ),
    ).toBe('36.1k in, 3.1k out')
  })
})

describe('attemptFactsOf', () => {
  it('attemptFactsOf_EveryFigureReported_GivesCostTurnsAndTokens', () => {
    expect(
      attemptFactsOf(
        attempt({
          sizeInDollars: 0.31,
          turns: 8,
          usage: usage({ inputTokens: 12_400, outputTokens: 3_100 }),
        }),
      ),
    ).toEqual([
      { label: 'cost', value: '$0.31' },
      { label: 'turns', value: '8' },
      { label: 'tokens', value: '12.4k in, 3.1k out' },
    ])
  })

  it('attemptFactsOf_FigureNotReported_LeavesThatFactOut', () => {
    expect(
      attemptFactsOf(
        attempt({ sizeInDollars: null, turns: 0, usage: usage({ inputTokens: 500 }) }),
      ),
    ).toEqual([{ label: 'tokens', value: '500 in' }])
  })
})

describe('attempts of a step', () => {
  const again = spend({
    attempts: [
      attempt({ stepId: 3, attempt: 1, sizeInDollars: 0.2 }),
      attempt({ stepId: 3, attempt: 2, sizeInDollars: 0.3 }),
      attempt({ stepId: 3, attempt: 3, sizeInDollars: 0.4 }),
      attempt({ stepId: 4, attempt: 1, sizeInDollars: 0.5 }),
    ],
  })

  it('shownAttemptOf_StepThatRanAgain_FindsItsOwnAttempt', () => {
    expect(shownAttemptOf(again, { id: 3, attempt: 3 })?.sizeInDollars).toBe(0.4)
    expect(shownAttemptOf(again, { id: 3, attempt: 4 })).toBeUndefined()
  })

  it('earlierAttemptsOf_StepThatRanAgain_GivesEarlierAttemptsOldestFirst', () => {
    expect(earlierAttemptsOf(again, { id: 3, attempt: 3 }).map((one) => one.attempt)).toEqual([1, 2])
    expect(earlierAttemptsOf(again, { id: 3, attempt: 1 })).toEqual([])
  })

  it('attemptLine_EveryFigureReported_WritesTheLine', () => {
    expect(
      attemptLine(
        attempt({
          attempt: 1,
          sizeInDollars: 0.31,
          turns: 8,
          usage: usage({ inputTokens: 12_400, outputTokens: 3_100 }),
        }),
      ),
    ).toBe('attempt 1: $0.31, 8 turns, 12.4k in, 3.1k out')
  })

  it('attemptLine_NoFigureReported_IsNull', () => {
    expect(
      attemptLine(attempt({ sizeInDollars: null, turns: null, usage: null })),
    ).toBeNull()
  })
})

describe('totalOf', () => {
  it('totalOf_RunNotEnded_SaysCostSoFar', () => {
    expect(totalOf(spend({ usage: null }), false)).toContainEqual({
      label: 'step cost so far',
      value: '$0.42',
    })
  })

  it('totalOf_RunEnded_SaysCost', () => {
    expect(totalOf(spend({ usage: null }), true)).toContainEqual({
      label: 'step cost',
      value: '$0.42',
    })
  })

  it('totalOf_SomeAttemptsGaveNoFigure_NamesHowManyOfHowMany', () => {
    const facts = totalOf(
      spend({
        attempts: Array.from({ length: 9 }, (_, at) => attempt({ stepId: at + 1 })),
        attemptsWithoutAFigure: 3,
        usage: null,
      }),
      true,
    )

    expect(facts).toContainEqual({ label: 'attempts reported no cost', value: '3 of 9' })
  })

  it('totalOf_NoAttemptGaveAFigure_DrawsOnlyTheCount', () => {
    expect(
      totalOf(
        spend({
          attempts: Array.from({ length: 9 }, (_, at) => attempt({ stepId: at + 1 })),
          sizeInDollars: null,
          attemptsWithoutAFigure: 9,
          usage: null,
        }),
        false,
      ),
    ).toEqual([{ label: 'attempts reported no cost', value: '9 of 9' }])
  })

  it('totalOf_TokensWithoutDollars_PutsThemBesideTheCount', () => {
    const facts = totalOf(
      spend({
        attempts: Array.from({ length: 9 }, (_, at) => attempt({ stepId: at + 1 })),
        sizeInDollars: null,
        attemptsWithoutAFigure: 9,
        usage: usage({ inputTokens: 1_200_000, outputTokens: 85_000 }),
      }),
      false,
    )

    expect(facts).toEqual([
      { label: 'tokens in, 85k out', value: '1.2M' },
      { label: 'attempts reported no cost', value: '9 of 9' },
    ])
  })

  it('totalOf_TokensReported_PutsThemBesideTheDollars', () => {
    const facts = totalOf(
      spend({ usage: usage({ inputTokens: 1_200_000, outputTokens: 85_000 }) }),
      false,
    )

    expect(facts).toContainEqual({ label: 'step cost so far', value: '$0.42' })
    expect(facts).toContainEqual({ label: 'tokens in, 85k out', value: '1.2M' })
  })

  it('totalOf_NoAttemptFinished_DrawsNothing', () => {
    expect(totalOf(spend({ attempts: [], usage: null, sizeInDollars: null }), false)).toEqual([])
    expect(totalOf(null, false)).toEqual([])
  })
})
