import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import type { ReviewLevel } from '../api/settings'
import { canStartWith, defaultFor, secondReviewerFor, sentChoiceOf, withSecondReviewer } from './useAgentChoice'
import type { AgentChoice, RunChoice } from './useHeldStart'

const claude: AgentEntry = {
  name: 'claude',
  available: true,
  unavailableReason: null,
  models: ['fable', 'opus', 'sonnet', 'haiku'],
  defaultModel: 'sonnet',
  efforts: ['low', 'medium', 'high', 'xhigh', 'max'],
  defaultEffort: 'xhigh',
}

const opencode: AgentEntry = {
  name: 'opencode',
  available: true,
  unavailableReason: null,
  models: ['opencode/big-pickle'],
  defaultModel: 'opencode/big-pickle',
  efforts: [],
  defaultEffort: '',
}

describe('defaultFor', () => {
  it('preselects the agent default effort beside its default model', () => {
    expect(defaultFor([claude, opencode], 'claude')).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
    })
  })

  it('leaves the effort empty for an agent that offers none', () => {
    expect(defaultFor([claude, opencode], 'opencode')).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: '',
    })
  })

  it('leaves both empty for an agent that is not listed', () => {
    expect(defaultFor([claude], 'mystery')).toEqual({
      agent: 'mystery',
      model: '',
      effort: '',
    })
  })
})

const pick = (agent: string, model: string, effort = ''): AgentChoice => ({ agent, model, effort })

describe('secondReviewerFor', () => {
  const twoModels: AgentEntry = { ...claude, models: ['sonnet', 'opus'] }

  it('prefers a model that is neither the writer’s nor the reviewer’s', () => {
    const second = secondReviewerFor(
      [twoModels, opencode],
      pick('claude', 'sonnet'),
      pick('opencode', 'opencode/big-pickle'),
    )

    expect(second).toEqual({ agent: 'claude', model: 'opus', effort: 'xhigh' })
  })

  it('takes an agent’s default model when it fits, and its first fitting model when it does not', () => {
    const writing = pick('opencode', 'opencode/big-pickle')
    const reviewing = pick('claude', 'sonnet')

    expect(secondReviewerFor([claude, opencode], writing, pick('claude', 'opus'))).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
    })
    expect(secondReviewerFor([claude, opencode], writing, reviewing)).toEqual({
      agent: 'claude',
      model: 'fable',
      effort: 'xhigh',
    })
  })

  it('takes the available agents in the listing’s order, and skips one that cannot run', () => {
    const away: AgentEntry = { ...claude, available: false, unavailableReason: 'not installed' }

    expect(
      secondReviewerFor([away, opencode, claude], pick('claude', 'sonnet'), pick('claude', 'opus')),
    ).toEqual({ agent: 'opencode', model: 'opencode/big-pickle', effort: '' })
  })

  it('falls back to any model but the reviewer’s when none is also the writer’s to avoid', () => {
    const only: AgentEntry = { ...claude, models: ['sonnet', 'opus'] }

    expect(secondReviewerFor([only], pick('claude', 'sonnet'), pick('claude', 'opus'))).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
    })
  })

  it('is the reviewer’s own agent and model when there is no other', () => {
    const only: AgentEntry = { ...claude, models: ['sonnet'] }

    expect(
      secondReviewerFor([only], pick('claude', 'sonnet', 'xhigh'), pick('claude', 'sonnet', 'high')),
    ).toEqual(pick('claude', 'sonnet', 'high'))
  })

  it('compares a model together with its agent, ignoring case', () => {
    const alike: AgentEntry = { ...opencode, models: ['Sonnet'], defaultModel: 'Sonnet' }
    const only: AgentEntry = { ...claude, models: ['sonnet'] }

    const second = secondReviewerFor([only, alike], pick('claude', 'SONNET'), pick('opencode', 'sonnet'))

    expect(second).toEqual({ agent: 'claude', model: 'sonnet', effort: 'xhigh' })
  })
})

describe('withSecondReviewer', () => {
  const agents: AgentEntry[] = [{ ...claude, models: ['sonnet', 'opus'] }, opencode]
  const choice: RunChoice = {
    writing: pick('claude', 'sonnet', 'xhigh'),
    reviewing: pick('opencode', 'opencode/big-pickle'),
    secondReviewing: pick('claude', 'opus', 'xhigh'),
    level: 'standard',
  }

  it('preselects the second reviewer again when the writer or the reviewer changes', () => {
    const writerOnOpus = { ...choice, writing: pick('claude', 'opus', 'xhigh') }
    const reviewerOnClaude = { ...choice, reviewing: pick('claude', 'opus', 'xhigh') }

    expect(withSecondReviewer(agents, writerOnOpus, false).secondReviewing.model).toBe('sonnet')
    expect(withSecondReviewer(agents, reviewerOnClaude, false).secondReviewing).toEqual(
      pick('opencode', 'opencode/big-pickle'),
    )
  })

  it('leaves the second reviewer as the person picked it', () => {
    const picked = {
      ...choice,
      writing: pick('claude', 'opus', 'xhigh'),
      secondReviewing: pick('claude', 'opus', 'low'),
    }

    expect(withSecondReviewer(agents, picked, true)).toBe(picked)
  })
})

const levels: ReviewLevel[] = [
  { name: 'Strict', description: '', secondReviewer: 'joins after 3 reviews, and signs off', offered: true },
  { name: 'Minimal', description: '', secondReviewer: null, offered: true },
]
const strict: RunChoice = {
  writing: pick('claude', 'sonnet'),
  reviewing: pick('claude', 'opus'),
  secondReviewing: pick('opencode', 'opencode/big-pickle'),
  level: 'Strict',
}

describe('canStartWith', () => {
  const away: AgentEntry = { ...opencode, available: false, unavailableReason: 'not installed' }
  const choice = strict

  it('canStartWith_LevelWithSecondReviewer_NeedsAllThreeAvailable', () => {
    expect(canStartWith([claude, opencode], choice, levels)).toBe(true)
    expect(canStartWith([claude, away], choice, levels)).toBe(false)
  })

  it('canStartWith_LevelWithoutSecondReviewer_IgnoresSecondReviewer', () => {
    const minimal: RunChoice = { ...choice, level: 'Minimal' }

    expect(canStartWith([claude, away], minimal, levels)).toBe(true)
  })

  it('canStartWith_NoLevelsServed_NeedsSecondReviewer', () => {
    expect(canStartWith([claude, away], choice, [])).toBe(false)
  })
})

describe('sentChoiceOf', () => {
  it('sentChoiceOf_LevelWithSecondReviewer_SendsThePick', () => {
    expect(sentChoiceOf(strict, levels)).toEqual(strict)
  })

  it('sentChoiceOf_LevelWithoutSecondReviewer_SendsNone', () => {
    const minimal: RunChoice = { ...strict, level: 'Minimal' }

    expect(sentChoiceOf(minimal, levels)).toEqual({ ...minimal, secondReviewing: null })
  })

  it('sentChoiceOf_NoLevelsServed_SendsThePick', () => {
    expect(sentChoiceOf(strict, [])).toEqual(strict)
  })
})
