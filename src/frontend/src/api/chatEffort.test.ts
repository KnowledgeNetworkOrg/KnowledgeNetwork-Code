import { describe, expect, it } from 'vitest'
import { chatTakesEffort } from './chatEffort'

describe('chatTakesEffort', () => {
  it('chatTakesEffort_ClaudeInAnyCase_IsTrue', () => {
    expect(chatTakesEffort('claude')).toBe(true)
    expect(chatTakesEffort('Claude')).toBe(true)
    expect(chatTakesEffort(' CLAUDE ')).toBe(true)
  })

  it('chatTakesEffort_AnotherAgentOrNone_IsFalse', () => {
    expect(chatTakesEffort('opencode')).toBe(false)
    expect(chatTakesEffort('gone')).toBe(false)
    expect(chatTakesEffort('')).toBe(false)
    expect(chatTakesEffort(null)).toBe(false)
    expect(chatTakesEffort(undefined)).toBe(false)
  })
})
