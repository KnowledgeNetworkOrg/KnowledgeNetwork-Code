import { describe, expect, it } from 'vitest'
import type { PullRequestRun, Run, RunBlockStepState, RunStep, RunStepKind } from '../api/runs'
import { CARD_STOP } from '../ds/components'
import { currentStop, positionOf, remoteCurrentStop, stopKey, stopsOf } from './openedCardParts'
import {
  composedState,
  defaultReviewPart,
  reviewPairAt,
  reviewPairs,
  stopCountOf,
  type ReviewPair,
} from './reviewStops'

const stepOf = (name: string, over: Partial<RunStep> = {}): RunStep => ({
  id: 0,
  name,
  kind: 'Review',
  performer: 'Agent',
  stage: 'Review',
  agent: null,
  model: null,
  compactAt: null,
  maxFixes: null,
  origin: 'Workflow',
  round: null,
  checkVerdict: null,
  reviewVerdict: null,
  reviewerRole: null,
  blockPart: null,
  ranWith: null,
  state: 'Succeeded',
  attempt: 1,
  startCommit: null,
  startedAt: '2026-10-20T11:00:00Z',
  finishedAt: '2026-10-20T11:01:00Z',
  detail: null,
  askedWhenCancelled: null,
  commit: null,
  decision: null,
  sessionId: null,
  queueReleasedAt: null,
  concerns: null,
  durationSeconds: 60,
  ...over,
})

const review = (over: Partial<RunStep> = {}) =>
  stepOf('Review', { kind: 'Review', blockPart: 'Reviews', ...over })

const second = (over: Partial<RunStep> = {}) =>
  review({ reviewerRole: 'Second', agent: 'opencode', round: 1, ...over })

const fix = () => stepOf('Fix', { kind: 'Edit', origin: 'ReviewLoop', round: 1 })

const check = () =>
  stepOf('Check', { kind: 'Check', performer: 'Tool', stage: 'Implementation' })

const runOf = (steps: RunStep[], over: Partial<Run> = {}): Run => ({
  id: 'run-1',
  repository: 'acme/shop',
  agent: 'claude',
  level: 'Balanced',
  judge: { agent: 'opencode', model: 'opencode-go/deepseek-v4.1-flash' },
  cardNumber: 1,
  cardTitle: 'Card',
  cardUrl: null,
  itemId: null,
  startedFromStatus: null,
  startedAt: '2026-10-20T11:00:00Z',
  steps: steps.map((step, position) => ({ ...step, id: position + 1 })),
  branch: null,
  directory: null,
  baseBranch: null,
  baseCommit: null,
  pullRequestNumber: null,
  pullRequestUrl: null,
  currentStep: null,
  currentPosition: null,
  pauses: [],
  state: 'Finished',
  finishedAt: '2026-10-20T12:00:00Z',
  ...over,
})

describe('reviewPairs', () => {
  it.each([
    ['RoundOfTwo', [review(), second()], [[0, 1]]],
    // A sign-off after the workflow's first Review: journey round none, second round 0.
    ['SignOffAfterTheFirstReview', [review(), second({ round: 0 })], [[0, 1]]],
    ['LoneJourneyReview', [review()], []],
    ['LoneSecondReview', [second()], []],
    ['FixBetweenTheTwo', [review(), fix(), second()], []],
    ['CheckBetweenTheTwo', [review(), check(), second()], []],
    ['JourneyReviewWithNoRole', [review({ reviewerRole: null }), second()], [[0, 1]]],
    [
      'TwoRoundsOfTwo',
      [review(), second(), review({ round: 1 }), second()],
      [
        [0, 1],
        [2, 3],
      ],
    ],
  ] as const)('reviewPairs_%s_GivesThePairs', (_, steps, expected) => {
    const pairs = reviewPairs(runOf([...steps]))

    expect(pairs.map((pair) => pair.parts.map((part) => part.position))).toEqual(expected)
  })

  it('reviewPairs_AnEmptyRun_GivesNothing', () => {
    expect(reviewPairs(runOf([]))).toEqual([])
  })

  it('reviewPairAt_TheSecondReviewer_GivesTheJourneyPair', () => {
    const run = runOf([review(), second()])

    expect(reviewPairAt(run, 1)?.position).toBe(0)
    expect(reviewPairAt(run, 0)?.position).toBe(0)
    expect(reviewPairAt(runOf([review()]), 0)).toBeUndefined()
  })
})

describe('stopCountOf', () => {
  it('stopCountOf_AReviewAndItsRoundOfTwo_CountsThePairOnce', () => {
    const run = runOf([review(), fix(), review({ round: 1 }), second()])

    expect(stopCountOf(run, 0)).toBeUndefined()
    expect(stopCountOf(run, 2)).toBe(2)
    expect(stopCountOf(run, 3)).toBe(2)
  })

  it('stopCountOf_ATestRoundBetweenTwoReviews_DoesNotMoveTheCount', () => {
    const run = runOf([review(), check(), fix(), check(), review({ round: 1 }), second()])

    expect(stopCountOf(run, 4)).toBe(2)
  })

  it('stopCountOf_OneReviewerEveryRound_GivesTheNamesOccurrences', () => {
    const run = runOf([review(), fix(), review({ round: 1 }), fix(), review({ round: 2 })])

    expect(stopCountOf(run, 0)).toBeUndefined()
    expect(stopCountOf(run, 2)).toBe(2)
    expect(stopCountOf(run, 4)).toBe(3)
  })
})

describe('composedState', () => {
  it.each([
    { context: 'BothDone', states: ['done', 'done'], expected: 'done' },
    { context: 'BothNext', states: ['next', 'next'], expected: 'next' },
    { context: 'OneDoneOneNext', states: ['done', 'next'], expected: 'running' },
    { context: 'OneRunningOneDone', states: ['running', 'done'], expected: 'running' },
    { context: 'OneFailedOneDone', states: ['failed', 'done'], expected: 'failed' },
    { context: 'OneDoneOneFailed', states: ['done', 'failed'], expected: 'failed' },
    { context: 'OnePausedOneDone', states: ['paused', 'done'], expected: 'paused' },
    { context: 'OneCancelledOneDone', states: ['cancelled', 'done'], expected: 'cancelled' },
    { context: 'OneSkippedOneDone', states: ['skipped', 'done'], expected: 'skipped' },
    { context: 'OneAsksOneFix', states: ['asks', 'fix'], expected: 'asks' },
    { context: 'OneFixOneRunning', states: ['fix', 'running'], expected: 'fix' },
  ] as const)('composedState_$context_Gives$expected', ({ states, expected }) => {
    expect(composedState([...states])).toBe(expected)
  })
})

describe('defaultReviewPart', () => {
  const pairOf = (states: [RunStep['state'], RunStep['state']]): [ReviewPair, Run] => {
    const run = runOf([review({ state: states[0] }), second({ state: states[1] })])

    return [reviewPairs(run)[0], run]
  }

  it.each([
    { context: 'BothRunning', states: ['Running', 'Running'], expected: 0 },
    { context: 'JourneyRunningSecondDone', states: ['Running', 'Succeeded'], expected: 0 },
    { context: 'JourneyDoneSecondRunning', states: ['Succeeded', 'Running'], expected: 1 },
    { context: 'JourneyFailedSecondRunning', states: ['Failed', 'Running'], expected: 0 },
    { context: 'JourneyRunningSecondFailed', states: ['Running', 'Failed'], expected: 1 },
    { context: 'BothFailed', states: ['Failed', 'Failed'], expected: 0 },
    { context: 'BothDone', states: ['Succeeded', 'Succeeded'], expected: 0 },
  ] as const)('defaultReviewPart_$context_IsPosition$expected', ({ states, expected }) => {
    const [pair, run] = pairOf([...states])

    expect(defaultReviewPart(run, pair)).toBe(expected)
  })
})

describe('stopKey', () => {
  it('stopKey_TheSecondReviewer_GivesTheJourneyStopsKey', () => {
    const run = runOf([review(), second()])

    expect(stopKey(run, 1)).toBe(stopKey(run, 0))
    expect(positionOf(run, stopKey(run, 1))).toBe(0)
    expect(positionOf(run, stopKey(run, 0))).toBe(0)
  })

  it('currentStop_TheSecondReviewer_GivesTheJourneyStopsKey', () => {
    const run = runOf([review(), second()], { currentPosition: 1 })

    expect(currentStop(run)).toBe(stopKey(run, 0))
  })
})

describe('remoteCurrentStop', () => {
  const KINDS: Record<string, RunStepKind> = {
    plan: 'Plan',
    edit: 'Edit',
    fix: 'Edit',
    check: 'Check',
    review: 'Review',
    approve: 'Approve',
    decide: 'Approve',
    land: 'Land',
  }

  const blockOf = (steps: [string, RunBlockStepState][]): PullRequestRun => {
    const times = new Map<string, number>()

    return {
      v: 1,
      steps: steps.map(([name, state]) => {
        const nth = (times.get(name) ?? 0) + 1
        times.set(name, nth)

        return { key: `step-${name}-${nth}`, name, kind: KINDS[name], state }
      }),
    }
  }

  it.each([
    ['RunUnderWay', 'TheRunningStep', [['plan', 'done'], ['edit', 'running'], ['check', 'next'], ['review', 'next'], ['land', 'next']], 'step-edit-1'],
    ['RunWaitingOnAnAnswer', 'TheAskingStep', [['plan', 'done'], ['approve', 'asks'], ['edit', 'next'], ['land', 'next']], 'step-approve-1'],
    ['RunPaused', 'ThePausedStep', [['plan', 'done'], ['edit', 'done'], ['decide', 'paused'], ['land', 'next']], 'step-decide-1'],
    ['RunFailed', 'TheFailedStep', [['plan', 'done'], ['edit', 'failed'], ['check', 'skipped'], ['review', 'skipped'], ['land', 'skipped']], 'step-edit-1'],
    ['RunCancelled', 'TheCancelledStep', [['plan', 'done'], ['edit', 'cancelled'], ['check', 'skipped'], ['review', 'skipped'], ['land', 'skipped']], 'step-edit-1'],
    ['StepJustFinished', 'TheNextStep', [['plan', 'done'], ['edit', 'done'], ['check', 'next'], ['review', 'next'], ['land', 'next']], 'step-check-1'],
    [
      'FixRequestedEarlier',
      'TheRunningStep',
      [['plan', 'done'], ['edit', 'done'], ['check', 'fix'], ['fix', 'running'], ['check', 'next'], ['review', 'next'], ['land', 'next']],
      'step-fix-1',
    ],
    ['EveryStepDone', 'TheLastStep', [['plan', 'done'], ['edit', 'done'], ['check', 'done'], ['review', 'done'], ['land', 'done']], 'step-land-1'],
    ['RunEndedBetweenSteps', 'TheLastStep', [['plan', 'done'], ['edit', 'done'], ['check', 'skipped'], ['land', 'skipped']], 'step-land-1'],
    ['NoSteps', 'TheCardStop', [], CARD_STOP],
  ] as [string, string, [string, RunBlockStepState][], string][])('remoteCurrentStop_%s_Is%s', (_context, _result, steps, expected) => {
    expect(remoteCurrentStop(blockOf(steps))).toBe(expected)
  })
})

describe('stopsOf', () => {
  it('stopsOf_ARunWithBothReviewers_GivesOneComposedReviewStop', () => {
    const run = runOf([review(), fix(), review({ round: 1 }), second({ round: 1 }), check()])
    const stops = stopsOf(run)

    expect(stops.map((stop) => [stop.name, stop.round])).toEqual([
      ['review', undefined],
      ['fix', undefined],
      ['review', 2],
      ['check', undefined],
    ])
    expect(stops[2].key).toBe(stopKey(run, 2))
    expect(stops[2].detail).toBe('two reviewers')
    expect(stops[2].state).toBe('done')
    expect(stops[2].parts?.map((part) => [part.label, part.state])).toEqual([
      ['reviewer', 'done'],
      ['second reviewer', 'done'],
    ])
  })

  it('stopsOf_OneReviewer_GivesOneStopPerStep', () => {
    const run = runOf([review(), fix(), review({ round: 1 })])
    const stops = stopsOf(run)

    expect(stops.map((stop) => [stop.name, stop.round, stop.parts])).toEqual([
      ['review', undefined, undefined],
      ['fix', undefined, undefined],
      ['review', 2, undefined],
    ])
  })

  it('stopsOf_NoRun_GivesNothing', () => {
    expect(stopsOf(undefined)).toEqual([])
  })
})
