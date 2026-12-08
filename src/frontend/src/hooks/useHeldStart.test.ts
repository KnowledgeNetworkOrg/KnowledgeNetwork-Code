import { describe, expect, it } from 'vitest'
import type { BoardCard } from '../api/board'
import { startRequestOf, type HeldStart, type SentChoice } from './useHeldStart'

const card: BoardCard = {
  itemId: 'item-1',
  number: 101,
  title: 'Fix the redirect',
  boardOwner: 'acme',
  boardNumber: 7,
  state: 'OPEN',
  closedAt: null,
  isPullRequest: false,
  repository: 'acme/shop',
  url: 'https://github.com/acme/shop/issues/101',
  createdAt: null,
  updatedAt: null,
  status: 'Ready',
  priority: null,
  size: null,
  labels: [],
  assignees: [],
}

const held = (choice: SentChoice | null): HeldStart => ({ id: 1, card, choice })

const agent = (name: string, model: string, effort = '', compactAt: number | null = null) => ({
  agent: name,
  model,
  effort,
  compactAt,
})

const untouched = {
  writing: false,
  reviewing: false,
  secondReviewing: false,
  writingCompactAt: false,
  reviewingCompactAt: false,
  secondReviewingCompactAt: false,
  level: false,
}

describe('startRequestOf', () => {
  it('names the second reviewer with its model and effort', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet', 'xhigh'),
        reviewing: agent('opencode', 'opencode/big-pickle'),
        secondReviewing: agent('claude', 'opus', 'high'),
        level: 'standard',
      }),
    )

    expect(request).toMatchObject({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
      reviewer: 'opencode',
      reviewerModel: 'opencode/big-pickle',
      secondReviewer: 'claude',
      secondReviewerModel: 'opus',
      secondReviewerEffort: 'high',
      level: 'standard',
    })
    expect(request.reviewerEffort).toBeUndefined()
  })

  it('leaves an empty model or effort to the server', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', ''),
        reviewing: agent('claude', ''),
        secondReviewing: agent('opencode', ''),
        level: '',
      }),
    )

    expect(request.secondReviewer).toBe('opencode')
    expect(request.secondReviewerModel).toBeUndefined()
    expect(request.secondReviewerEffort).toBeUndefined()
  })

  it('startRequestOf_NoSecondReviewerSent_NamesNone', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet'),
        reviewing: agent('opencode', ''),
        secondReviewing: null,
        level: 'Minimal',
      }),
    )

    expect(request).toMatchObject({ agent: 'claude', reviewer: 'opencode', level: 'Minimal' })
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('secondReviewerModel')
    expect(request).not.toHaveProperty('secondReviewerEffort')
  })

  it('names no pick when the agents could not be asked', () => {
    const request = startRequestOf(held(null))

    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('agent')
    expect(request).toMatchObject({ boardOwner: 'acme', boardNumber: 7 })
  })

  it('startRequestOf_UntouchedPanel_SendsNoRolesAndNoLevel', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet', 'xhigh'),
        reviewing: agent('opencode', ''),
        secondReviewing: agent('claude', 'opus', 'high'),
        level: 'Balanced',
        changed: { ...untouched },
      }),
    )

    expect(request).not.toHaveProperty('agent')
    expect(request).not.toHaveProperty('reviewer')
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('level')
    expect(request).not.toHaveProperty('compactAt')
  })

  it('startRequestOf_ChangedWriter_SendsOnlyTheWriter', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'opus'),
        reviewing: agent('opencode', ''),
        secondReviewing: agent('claude', 'sonnet'),
        level: 'Balanced',
        changed: { ...untouched, writing: true },
      }),
    )

    expect(request).toMatchObject({ agent: 'claude', model: 'opus' })
    expect(request).not.toHaveProperty('reviewer')
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('level')
  })

  it('startRequestOf_OnlyThePointChanged_SendsOnlyThePoint', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet', 'xhigh', 200_000),
        reviewing: agent('opencode', '', '', 400_000),
        secondReviewing: agent('claude', 'opus', 'high', 1_000_000),
        level: 'Balanced',
        changed: {
          ...untouched,
          writingCompactAt: true,
          reviewingCompactAt: true,
          secondReviewingCompactAt: true,
        },
      }),
    )

    expect(request.compactAt).toBe(200_000)
    expect(request.reviewerCompactAt).toBe(400_000)
    expect(request.secondReviewerCompactAt).toBe(1_000_000)
    expect(request).not.toHaveProperty('agent')
    expect(request).not.toHaveProperty('reviewer')
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('level')
  })

  it('startRequestOf_AutoChosen_SendsZeroRatherThanLeavingItOut', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet', 'xhigh', 0),
        reviewing: agent('opencode', ''),
        secondReviewing: agent('claude', 'opus'),
        level: 'Balanced',
        changed: { ...untouched, writingCompactAt: true },
      }),
    )

    expect(request.compactAt).toBe(0)
  })

  it('startRequestOf_HarnessDefaultChosen_SendsNoPoint', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet', 'xhigh'),
        reviewing: agent('opencode', ''),
        secondReviewing: agent('claude', 'opus'),
        level: 'Balanced',
        changed: { ...untouched, writingCompactAt: true },
      }),
    )

    expect(request).not.toHaveProperty('compactAt')
  })

  it('startRequestOf_SecondReviewerNotSent_SendsNoSecondReviewerPoint', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet'),
        reviewing: agent('opencode', ''),
        secondReviewing: null,
        level: 'Minimal',
        changed: { ...untouched, secondReviewingCompactAt: true },
      }),
    )

    expect(request).not.toHaveProperty('secondReviewerCompactAt')
  })

  it('startRequestOf_AnotherProfilePicked_SendsItsName', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet'),
        reviewing: agent('opencode', ''),
        secondReviewing: null,
        level: 'Balanced',
        changed: { ...untouched },
        profile: 'Cheap',
      }),
    )

    expect(request).toMatchObject({ profile: 'Cheap' })
    expect(request).not.toHaveProperty('agent')
  })

  it('startRequestOf_TheChosenProfile_SendsNoName', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'sonnet'),
        reviewing: agent('opencode', ''),
        secondReviewing: null,
        level: 'Balanced',
        changed: { ...untouched },
      }),
    )

    expect(request).not.toHaveProperty('profile')
  })

  it('startRequestOf_ProfileAndOneChange_SendsBoth', () => {
    const request = startRequestOf(
      held({
        writing: agent('claude', 'opus'),
        reviewing: agent('opencode', ''),
        secondReviewing: null,
        level: 'Balanced',
        changed: { ...untouched, writing: true },
        profile: 'Cheap',
      }),
    )

    expect(request).toMatchObject({ profile: 'Cheap', agent: 'claude', model: 'opus' })
    expect(request).not.toHaveProperty('reviewer')
  })
})
