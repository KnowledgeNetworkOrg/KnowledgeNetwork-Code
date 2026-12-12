import { describe, expect, it } from 'vitest'
import { isNearBottom, keyAction, nextDraft } from './chatDraft'

describe('nextDraft', () => {
  it('UntouchedStarter_TakesTheNewOne', () => {
    expect(nextDraft('Why is this run waiting?', 'Why is this run waiting?', 'How is this run going?')).toBe(
      'How is this run going?',
    )
    expect(nextDraft('', null, 'How is this run going?')).toBe('How is this run going?')
    expect(nextDraft('Why is this run waiting?', 'Why is this run waiting?', null)).toBe('')
  })

  it('TypedOver_KeepsWhatWasTyped', () => {
    expect(nextDraft('my own words', 'Why is this run waiting?', 'How is this run going?')).toBe(
      'my own words',
    )
  })
})

describe('keyAction', () => {
  it.each([
    ['Enter', false, false, 'send'],
    ['Enter', true, false, 'none'],
    ['Enter', false, true, 'none'],
    ['a', false, false, 'none'],
    ['Escape', false, false, 'none'],
  ] as const)('EnterAlone_Sends', (key, shiftKey, isComposing, expected) => {
    expect(keyAction({ key, shiftKey, isComposing })).toBe(expected)
  })
})

describe('isNearBottom', () => {
  it('ScrolledToTheEndOrWithinSlack_IsTrue', () => {
    expect(isNearBottom({ scrollTop: 100, clientHeight: 300, scrollHeight: 400 })).toBe(true)
    expect(isNearBottom({ scrollTop: 80, clientHeight: 300, scrollHeight: 400 })).toBe(true)
    expect(isNearBottom({ scrollTop: 75, clientHeight: 300, scrollHeight: 400 })).toBe(false)
  })
})
