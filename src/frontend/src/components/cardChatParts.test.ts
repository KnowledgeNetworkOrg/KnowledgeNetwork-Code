import { describe, expect, it } from 'vitest'
import type { Run, RunState, RunStep } from '../api/runs'
import { cardPlaceOf, chatPaneShown, hasChatMark, startersOf } from './cardChatParts'

const aRun = (over: Partial<Run> = {}): Run =>
  ({
    state: 'Working',
    currentPosition: null,
    steps: [],
    ...over,
  }) as Run

const withSteps = (
  state: RunState,
  steps: Array<{ kind?: string; reviewVerdict?: string | null; performer?: string; state?: string }>,
  currentPosition: number | null = null,
): Run =>
  aRun({
    state,
    currentPosition,
    steps: steps as unknown as RunStep[],
  })

describe('cardPlaceOf', () => {
  it('RepositoryAndNumber_IsALowerCaseCardKey', () => {
    expect(cardPlaceOf('Acme/Shop', 12)).toEqual({ kind: 'card', key: 'acme/shop/12' })
  })
})

describe('startersOf', () => {
  it('NoRun_IsWhatDoesThisCardSay', () => {
    expect(startersOf(null)).toEqual(['What does this card say?'])
  })

  it.each([
    ['asks', withSteps('Idle', [{ performer: 'Person', state: 'Running' }], 0)],
    ['paused', withSteps('Paused', [])],
    ['queued', withSteps('Queued', [])],
  ])('RunWaitingOnThePerson_StartsWithWhyItIsWaiting', (_name, run) => {
    expect(startersOf(run)[0]).toBe('Why is this run waiting?')
  })

  it('RunWithAFinishedReview_StartsWithWhatDidTheReviewersFind', () => {
    const run = withSteps('Working', [{ kind: 'Review', reviewVerdict: 'Pass' }])

    expect(startersOf(run)[0]).toBe('What did the reviewers find?')
  })

  it('AnyOtherRun_StartsWithHowItIsGoing', () => {
    expect(startersOf(withSteps('Working', []))[0]).toBe('How is this run going?')
    expect(startersOf(withSteps('Failed', []))[0]).toBe('How is this run going?')
  })

  it('RunWaitingAndReviewed_WaitingWins', () => {
    const run = withSteps('Paused', [{ kind: 'Review', reviewVerdict: 'Revise' }])

    expect(startersOf(run)[0]).toBe('Why is this run waiting?')
  })
})

describe('hasChatMark', () => {
  it('CardInTheSet_IsTrueWhateverTheCase', () => {
    expect(hasChatMark(new Set(['acme/shop/12']), 'Acme/Shop', 12)).toBe(true)
    expect(hasChatMark(new Set(['acme/shop/12']), 'other/shop', 12)).toBe(false)
  })

  it('NoRepositoryOrNumber_IsFalse', () => {
    expect(hasChatMark(new Set(['acme/shop/12']), null, 12)).toBe(false)
    expect(hasChatMark(new Set(['acme/shop/12']), 'Acme/Shop', null)).toBe(false)
  })
})

describe('chatPaneShown', () => {
  it('WideAndNotHidden_IsShown', () => {
    expect(chatPaneShown(true, false, false)).toBe(true)
    expect(chatPaneShown(true, false, true)).toBe(true)
  })

  it('WideAndHidden_IsNotShown', () => {
    expect(chatPaneShown(true, true, false)).toBe(false)
    expect(chatPaneShown(true, true, true)).toBe(false)
  })

  it('NarrowAndNotAsked_IsNotShown', () => {
    expect(chatPaneShown(false, false, false)).toBe(false)
    expect(chatPaneShown(false, true, false)).toBe(false)
  })

  it('NarrowAndAsked_IsShown', () => {
    expect(chatPaneShown(false, false, true)).toBe(true)
    expect(chatPaneShown(false, true, true)).toBe(true)
  })
})
