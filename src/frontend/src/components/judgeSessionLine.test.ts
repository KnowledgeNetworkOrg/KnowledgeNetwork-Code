import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { JudgeSession, JudgeSituation, Run, RunStep } from '../api/runs'
import { judgeSessionLine } from './judgeSessionLine'

const NOW = Date.parse('2026-10-20T12:00:00Z')

const step = (id: number, name: string): RunStep => ({
  id,
  name,
  kind: 'Check',
  performer: 'Tool',
  stage: 'Implementation',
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
})

const runOf = (steps: RunStep[]): Run => ({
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
  steps,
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
})

const run = runOf([step(1, 'Prepare'), step(2, 'Review'), step(3, 'Check'), step(4, 'Land')])

const situation = (over: Partial<JudgeSituation> = {}): JudgeSituation => ({
  criterion: 'failure-returns',
  proposedName: null,
  seen: 'The check failed again.',
  evidence: 'The same test failed twice.',
  writtenBy: 'judge',
  asked: false,
  question: null,
  stillOpen: null,
  ...over,
})

const session = (over: Partial<JudgeSession> = {}): JudgeSession => ({
  runId: 'run-1',
  number: 1,
  moment: 'AfterRound',
  loop: 'ReviewLoop',
  round: 2,
  stepId: 2,
  stepAttempt: 1,
  startedAt: '2026-10-20T11:55:00Z',
  finishedAt: '2026-10-20T11:56:00Z',
  agent: 'opencode',
  model: 'opencode-go/deepseek-v4.1-flash',
  effort: null,
  outcome: 'Done',
  situations: [],
  filesLeft: [],
  filesPutBack: [],
  turns: null,
  durationMs: null,
  sizeInDollars: null,
  usage: null,
  ...over,
})

beforeEach(() => {
  vi.useFakeTimers()
  vi.setSystemTime(NOW)
})

afterEach(() => {
  vi.useRealTimers()
})

describe('judgeSessionLine', () => {
  it('judgeSessionLine_AfterAReviewRound_GivesEveryPart', () => {
    expect(judgeSessionLine(session(), run)).toEqual({
      when: '5 min ago',
      moment: 'after review round 2',
      step: 'review',
      outcome: 'named nothing',
      cost: null,
    })
  })

  it('judgeSessionLine_AfterALandRound_SaysTheMergeConflictRound', () => {
    expect(judgeSessionLine(session({ loop: 'LandLoop', round: 1 }), run).moment).toBe(
      'after merge-conflict round 1',
    )
  })

  it('judgeSessionLine_AfterARoundOfAnotherLoop_SaysARound', () => {
    expect(judgeSessionLine(session({ loop: 'LockedFiles', round: 1 }), run).moment).toBe(
      'after a round',
    )
    expect(judgeSessionLine(session({ loop: 'Workflow', round: 1 }), run).moment).toBe('after a round')
    expect(judgeSessionLine(session({ loop: null, round: null }), run).moment).toBe('after a round')
  })

  it('judgeSessionLine_AfterARoundWithNoNumber_DropsTheNumber', () => {
    expect(judgeSessionLine(session({ round: null }), run).moment).toBe('after a review round')
  })

  it('judgeSessionLine_BeforePublishing_SaysSo', () => {
    expect(judgeSessionLine(session({ moment: 'BeforeLand' }), run).moment).toBe('before publishing')
  })

  it('judgeSessionLine_AfterTheRunFinished_SaysSo', () => {
    expect(judgeSessionLine(session({ moment: 'AfterSuccess' }), run).moment).toBe(
      'after the run finished',
    )
  })

  it('judgeSessionLine_AfterTheRunFailed_SaysSo', () => {
    expect(judgeSessionLine(session({ moment: 'AfterFailure' }), run).moment).toBe(
      'after the run failed',
    )
  })

  it('judgeSessionLine_AfterReadingAnAnswer_NamesThePause', () => {
    expect(judgeSessionLine(session({ moment: 'AfterAnswer', stepId: 3 }), run).moment).toBe(
      'after reading the answer to pause 3',
    )
  })

  it('judgeSessionLine_AfterReadingAnAnswerOfAStepNoLongerThere_SaysSo', () => {
    expect(judgeSessionLine(session({ moment: 'AfterAnswer', stepId: 99 }), run).moment).toBe(
      'after reading an answer',
    )
  })

  it('judgeSessionLine_StepsInsertedBeforeTheStep_StillNamesItById', () => {
    // A loop inserted a Fix and a Review ahead of the Check the session followed.
    const grown = runOf([
      step(1, 'Prepare'),
      step(2, 'Review'),
      step(5, 'Fix'),
      step(6, 'Review'),
      step(3, 'Check'),
      step(4, 'Land'),
    ])

    expect(judgeSessionLine(session({ stepId: 3 }), grown).step).toBe('check')
  })

  it('judgeSessionLine_TheSecondReview_SaysTimesTwo', () => {
    const grown = runOf([step(1, 'Prepare'), step(2, 'Review'), step(5, 'Fix'), step(6, 'Review')])

    expect(judgeSessionLine(session({ stepId: 6 }), grown).step).toBe('review ×2')
  })

  it('judgeSessionLine_AStepTheRunNoLongerHas_SaysSo', () => {
    expect(judgeSessionLine(session({ stepId: 99 }), run).step).toBe('a step no longer on the run')
  })

  it('judgeSessionLine_DoneWithSituations_CountsThem', () => {
    const named = session({ situations: [situation(), situation({ criterion: 'out-of-scope' })] })

    expect(judgeSessionLine(named, run).outcome).toBe('named 2 situations')
  })

  it('judgeSessionLine_DoneWithARemovedCriterion_CountsItLikeAnyOther', () => {
    const named = session({ situations: [situation({ criterion: 'no-cost-figure' })] })

    expect(judgeSessionLine(named, run).outcome).toBe('named 1 situation')
  })

  it('judgeSessionLine_DoneWithTheToolsOwnSituation_CountsOnlyTheJudges', () => {
    const named = session({
      situations: [situation(), situation({ criterion: 'reader-edited', writtenBy: 'tool' })],
    })

    expect(judgeSessionLine(named, run).outcome).toBe('named 1 situation')
  })

  it('judgeSessionLine_DoneWithAPress_DoesNotCountItAsASituation', () => {
    const press = situation({ criterion: 'still_open', stillOpen: '3.1', seen: 'No reason given.' })
    const pressed = session({ situations: [situation(), press] })

    expect(judgeSessionLine(pressed, run).outcome).toBe('named 1 situation')
  })

  it('judgeSessionLine_ReadingAnAnswerWithPresses_CountsTheQuestionsStillOpen', () => {
    const pressed = session({
      moment: 'AfterAnswer',
      situations: [
        situation({ criterion: 'still_open', stillOpen: '3.1', seen: 'No reason given.' }),
        situation({ criterion: 'still_open', stillOpen: '3.2', seen: 'Nothing on buffering.' }),
      ],
    })

    expect(judgeSessionLine(pressed, run).outcome).toBe('found 2 questions still open')
  })

  it('judgeSessionLine_ReadingAnAnswerWithNoPress_SaysNothingOpen', () => {
    expect(judgeSessionLine(session({ moment: 'AfterAnswer' }), run).outcome).toBe('found nothing open')
  })

  it('judgeSessionLine_DoneWithNothing_SaysNothing', () => {
    expect(judgeSessionLine(session(), run).outcome).toBe('named nothing')
  })

  it('judgeSessionLine_DidNotRun_SaysSo', () => {
    expect(judgeSessionLine(session({ outcome: 'DidNotRun' }), run).outcome).toBe('did not run')
  })

  it('judgeSessionLine_Dropped_SaysStopped', () => {
    expect(judgeSessionLine(session({ outcome: 'Dropped' }), run).outcome).toBe('stopped')
  })

  it('judgeSessionLine_StillRunning_SaysItIsReading', () => {
    expect(judgeSessionLine(session({ outcome: null }), run).outcome).toBe('reading the run…')
  })

  it('judgeSessionLine_WithACost_ShowsIt', () => {
    expect(judgeSessionLine(session({ sizeInDollars: 0.04 }), run).cost).toBe('$0.04')
  })

  it('judgeSessionLine_CostUnderHalfACent_SaysLessThanACent', () => {
    expect(judgeSessionLine(session({ sizeInDollars: 0.004 }), run).cost).toBe('<$0.01')
  })

  it('judgeSessionLine_WithoutACost_ShowsNone', () => {
    expect(judgeSessionLine(session(), run).cost).toBeNull()
  })
})
