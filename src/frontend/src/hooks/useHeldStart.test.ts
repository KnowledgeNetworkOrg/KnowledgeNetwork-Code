import { describe, expect, it } from 'vitest'
import type { BoardCard } from '../api/board'
import { startRequestOf, type HeldStart, type RunChoice } from './useHeldStart'

const card: BoardCard = {
  itemId: 'item-1',
  number: 101,
  title: 'Fix the redirect',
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

const held = (choice: RunChoice | null): HeldStart => ({ id: 1, card, choice })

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

  it('names no pick when the agents could not be asked', () => {
    const request = startRequestOf(held(null))

    expect(request).not.toHaveProperty('secondReviewer')
    expect(request).not.toHaveProperty('agent')
  })
})
