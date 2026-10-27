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

describe('startRequestOf', () => {
  it('names the second reviewer with its model and effort', () => {
    const request = startRequestOf(
      held({
        writing: { agent: 'claude', model: 'sonnet', effort: 'xhigh' },
        reviewing: { agent: 'opencode', model: 'opencode/big-pickle', effort: '' },
        secondReviewing: { agent: 'claude', model: 'opus', effort: 'high' },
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
        writing: { agent: 'claude', model: '', effort: '' },
        reviewing: { agent: 'claude', model: '', effort: '' },
        secondReviewing: { agent: 'opencode', model: '', effort: '' },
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
        writing: { agent: 'claude', model: 'sonnet', effort: '' },
        reviewing: { agent: 'opencode', model: '', effort: '' },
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
        writing: { agent: 'claude', model: 'sonnet', effort: 'xhigh' },
        reviewing: { agent: 'opencode', model: '', effort: '' },
        secondReviewing: { agent: 'claude', model: 'opus', effort: 'high' },
        level: 'Balanced',
        changed: { writing: false, reviewing: false, secondReviewing: false, level: false },
      }),
    )

    expect(request).not.toHaveProperty('agent')
    expect(request).not.toHaveProperty('reviewer')
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('level')
  })

  it('startRequestOf_ChangedWriter_SendsOnlyTheWriter', () => {
    const request = startRequestOf(
      held({
        writing: { agent: 'claude', model: 'opus', effort: '' },
        reviewing: { agent: 'opencode', model: '', effort: '' },
        secondReviewing: { agent: 'claude', model: 'sonnet', effort: '' },
        level: 'Balanced',
        changed: { writing: true, reviewing: false, secondReviewing: false, level: false },
      }),
    )

    expect(request).toMatchObject({ agent: 'claude', model: 'opus' })
    expect(request).not.toHaveProperty('reviewer')
    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('level')
  })
})
