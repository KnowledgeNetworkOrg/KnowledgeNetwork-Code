import { describe, expect, it } from 'vitest'
import type { JudgeSession } from '../api/runs'
import { orderJudgeSessions } from './judgeSessionOrder'

const session = (number: number, startedAt: string): JudgeSession => ({
  runId: 'run-1',
  number,
  moment: 'AfterRound',
  loop: 'ReviewLoop',
  round: number,
  stepId: 2,
  stepAttempt: 1,
  startedAt,
  finishedAt: null,
  agent: 'claude',
  model: 'haiku',
  effort: null,
  outcome: 'Done',
  situations: [],
  filesLeft: [],
  filesPutBack: [],
  turns: null,
  durationMs: null,
  sizeInDollars: null,
  usage: null,
})

// The API's own order: oldest first, by number.
const oldestFirst = [
  session(1, '2026-10-20T11:00:00Z'),
  session(2, '2026-10-20T11:10:00Z'),
  session(3, '2026-10-20T11:20:00Z'),
]

describe('orderJudgeSessions', () => {
  it('orderJudgeSessions_GivenOldestFirst_ReadsNewestFirst', () => {
    expect(orderJudgeSessions(oldestFirst, 'newest').map((one) => one.number)).toEqual([3, 2, 1])
  })

  it('orderJudgeSessions_Oldest_KeepsThemAsTheyCame', () => {
    expect(orderJudgeSessions(oldestFirst, 'oldest').map((one) => one.number)).toEqual([1, 2, 3])
  })

  it('orderJudgeSessions_TwoAtTheSameTime_KeepsTheirOrder', () => {
    const same = [
      session(1, '2026-10-20T11:00:00Z'),
      session(2, '2026-10-20T11:00:00Z'),
      session(3, '2026-10-20T11:10:00Z'),
    ]

    expect(orderJudgeSessions(same, 'newest').map((one) => one.number)).toEqual([3, 1, 2])
  })
})
