import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import type { RunDefaults } from '../api/runs'
import type { ReviewLevel } from '../api/settings'
import {
  afterServedDefaults,
  canStartWith,
  defaultChoice,
  defaultFor,
  keptBySetting,
  pickedFlagsAfterProfile,
  reviewerAfterWriter,
  secondReviewerFor,
  sentChoiceOf,
  withSecondReviewer,
} from './useAgentChoice'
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
      compactAt: null,
    })
  })

  it('leaves the effort empty for an agent that offers none', () => {
    expect(defaultFor([claude, opencode], 'opencode')).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: '',
      compactAt: null,
    })
  })

  it('leaves both empty for an agent that is not listed', () => {
    expect(defaultFor([claude], 'mystery')).toEqual({
      agent: 'mystery',
      model: '',
      effort: '',
      compactAt: null,
    })
  })

  it('leaves the point to the harness setting', () => {
    expect(defaultFor([claude], 'claude').compactAt).toBeNull()
  })
})

const pick = (agent: string, model: string, effort = ''): AgentChoice => ({
  agent,
  model,
  effort,
  compactAt: null,
})

describe('secondReviewerFor', () => {
  const twoModels: AgentEntry = { ...claude, models: ['sonnet', 'opus'] }

  it('prefers a model that is neither the writer’s nor the reviewer’s', () => {
    const second = secondReviewerFor(
      [twoModels, opencode],
      pick('claude', 'sonnet'),
      pick('opencode', 'opencode/big-pickle'),
    )

    expect(second).toEqual({ agent: 'claude', model: 'opus', effort: 'xhigh', compactAt: null })
  })

  it('takes an agent’s default model when it fits, and its first fitting model when it does not', () => {
    const writing = pick('opencode', 'opencode/big-pickle')
    const reviewing = pick('claude', 'sonnet')

    expect(secondReviewerFor([claude, opencode], writing, pick('claude', 'opus'))).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
      compactAt: null,
    })
    expect(secondReviewerFor([claude, opencode], writing, reviewing)).toEqual({
      agent: 'claude',
      model: 'fable',
      effort: 'xhigh',
      compactAt: null,
    })
  })

  it('takes the available agents in the listing’s order, and skips one that cannot run', () => {
    const away: AgentEntry = { ...claude, available: false, unavailableReason: 'not installed' }

    expect(
      secondReviewerFor([away, opencode, claude], pick('claude', 'sonnet'), pick('claude', 'opus')),
    ).toEqual({ agent: 'opencode', model: 'opencode/big-pickle', effort: '', compactAt: null })
  })

  it('falls back to any model but the reviewer’s when none is also the writer’s to avoid', () => {
    const only: AgentEntry = { ...claude, models: ['sonnet', 'opus'] }

    expect(secondReviewerFor([only], pick('claude', 'sonnet'), pick('claude', 'opus'))).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
      compactAt: null,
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

    expect(second).toEqual({ agent: 'claude', model: 'sonnet', effort: 'xhigh', compactAt: null })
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

  it('keeps the second reviewer’s point while its agent and model follow', () => {
    const chosen: RunChoice = {
      ...choice,
      writing: pick('claude', 'opus', 'xhigh'),
      secondReviewing: { ...choice.secondReviewing, compactAt: 600_000 },
    }

    const next = withSecondReviewer(agents, chosen, false).secondReviewing

    expect(next.model).toBe('sonnet')
    expect(next.compactAt).toBe(600_000)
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

  it('sentChoiceOf_AProfilePicked_CarriesItsName', () => {
    expect(sentChoiceOf(strict, levels, 'Cheap')).toEqual({ ...strict, profile: 'Cheap' })
  })
})

const defaults = (over: Partial<RunDefaults> = {}): RunDefaults => ({
  refusal: null,
  profile: 'team',
  profileRepository: 'acme/shop',
  profileCommit: 'abc1234',
  profileIsOwn: false,
  fallback: null,
  notice: null,
  warning: null,
  writer: { agent: 'opencode', model: 'opencode/big-pickle', effort: '', from: 'Profile' },
  reviewer: { agent: 'opencode', model: 'opencode/big-pickle', effort: '', from: 'Profile' },
  secondReviewer: { agent: 'claude', model: 'sonnet', effort: 'xhigh', from: 'Automatic' },
  level: 'Minimal',
  levelFrom: 'Override',
  ...over,
})

describe('defaultChoice', () => {
  it('defaultChoice_TheServedDefaults_PreselectsTheirRolesAndLevel', () => {
    const choice = defaultChoice([claude, opencode], levels, defaults())

    expect(choice.writing).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: '',
      compactAt: null,
    })
    expect(choice.reviewing).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: '',
      compactAt: null,
    })
    expect(choice.secondReviewing).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
      compactAt: null,
    })
    expect(choice.level).toBe('Minimal')
    expect(choice.changed).toEqual({
      writing: false,
      reviewing: false,
      secondReviewing: false,
      writingCompactAt: false,
      reviewingCompactAt: false,
      secondReviewingCompactAt: false,
      level: false,
    })
  })

  it('defaultChoice_NoServedDefaults_FallsBackToTheAgentsAndFirstLevel', () => {
    const choice = defaultChoice([claude, opencode], levels, null)

    expect(choice.writing.agent).toBe('claude')
    expect(choice.reviewing.agent).toBe('opencode')
    expect(choice.level).toBe('')
  })

  it('defaultChoice_ServedForAnotherProfile_MarksNothingChanged', () => {
    const choice = defaultChoice(
      [claude, opencode],
      levels,
      defaults({
        profile: 'Cheap',
        writer: { agent: 'claude', model: 'opus', effort: 'high', from: 'OwnProfile' },
        reviewer: { agent: 'claude', model: 'sonnet', effort: 'high', from: 'OwnProfile' },
        level: 'Strict',
        levelFrom: 'OwnProfile',
      }),
    )

    expect(choice.writing).toEqual({
      agent: 'claude',
      model: 'opus',
      effort: 'high',
      compactAt: null,
    })
    expect(choice.reviewing.agent).toBe('claude')
    expect(choice.level).toBe('Strict')
    expect(Object.values(choice.changed ?? {}).some(Boolean)).toBe(false)
  })
})

describe('pickedFlagsAfterProfile', () => {
  it('pickedFlagsAfterProfile_ReviewerFromAProfile_IsKeptBySettingNotPicked', () => {
    const flags = pickedFlagsAfterProfile(
      defaults({ reviewer: { agent: 'opencode', model: '', effort: '', from: 'Profile' } }),
    )

    expect(flags).toEqual({
      reviewerPicked: false,
      secondReviewerPicked: false,
      reviewerBySetting: true,
      secondReviewerBySetting: false,
    })
  })

  it('pickedFlagsAfterProfile_ReviewerAutomatic_FollowsTheWriter', () => {
    const flags = pickedFlagsAfterProfile(
      defaults({ reviewer: { agent: 'opencode', model: '', effort: '', from: 'Automatic' } }),
    )

    expect(flags.reviewerPicked).toBe(false)
    expect(flags.reviewerBySetting).toBe(false)
  })
})

const team = defaults({
  writer: { agent: 'claude', model: 'sonnet', effort: 'xhigh', from: 'Profile' },
})

describe('afterServedDefaults', () => {
  it('afterServedDefaults_AValueThePersonLeftAlone_FollowsTheServedProfile', () => {
    const first = defaultChoice([claude, opencode], levels, team)

    const next = afterServedDefaults(first, levels, defaults())

    expect(first.writing.agent).toBe('claude')
    expect(next.writing.agent).toBe('opencode')
    expect(next.changed?.writing).toBe(false)
  })

  it('afterServedDefaults_AValueThePersonChanged_StaysAsTheyPickedIt', () => {
    const first = defaultChoice([claude, opencode], levels, team)
    const picked: RunChoice = {
      ...first,
      writing: pick('claude', 'sonnet'),
      changed: { ...first.changed!, writing: true },
    }

    const next = afterServedDefaults(picked, levels, defaults())

    expect(next.writing).toEqual(pick('claude', 'sonnet'))
  })

  it.each([
    { context: 'AValueTheProfileServes', role: 'writing', served: defaults(), agent: 'opencode' },
    {
      context: 'AReviewerTheProfileServes',
      role: 'reviewing',
      served: defaults({ reviewer: { agent: 'claude', model: 'opus', effort: 'high', from: 'Profile' } }),
      agent: 'claude',
    },
    {
      context: 'ASecondReviewerTheProfileServes',
      role: 'secondReviewing',
      served: defaults({
        secondReviewer: { agent: 'opencode', model: 'opencode/big-pickle', effort: '', from: 'Profile' },
      }),
      agent: 'opencode',
    },
  ] as const)('afterServedDefaults_$context_KeepsThePointThePersonChose', ({ role, served, agent }) => {
    const first = defaultChoice([claude, opencode], levels, team)
    const held: RunChoice = { ...first, [role]: { ...first[role], compactAt: 200_000 } }

    const next = afterServedDefaults(held, levels, served)

    expect(first[role].agent).not.toBe(agent)
    expect(next[role].agent).toBe(agent)
    expect(next[role].compactAt).toBe(200_000)
  })

  it('afterServedDefaults_TheLevelThePersonLeftAlone_FollowsTheServedProfile', () => {
    const first = defaultChoice([claude, opencode], levels, { ...team, level: 'Minimal' })

    const next = afterServedDefaults(first, levels, { ...defaults(), level: 'Strict' })

    expect(first.level).toBe('Minimal')
    expect(next.level).toBe('Strict')
    expect(next.changed?.level).toBe(false)
  })

  it('afterServedDefaults_TheLevelThePersonChanged_StaysAsTheyPickedIt', () => {
    const first = defaultChoice([claude, opencode], levels, team)
    const picked: RunChoice = {
      ...first,
      level: 'Minimal',
      changed: { ...first.changed!, level: true },
    }

    const next = afterServedDefaults(picked, levels, { ...defaults(), level: 'Strict' })

    expect(next.level).toBe('Minimal')
  })

  it('afterServedDefaults_TheLevelThePersonChangedIsNoLongerOffered_TakesTheServedOne', () => {
    const first = defaultChoice([claude, opencode], levels, team)
    const picked: RunChoice = {
      ...first,
      level: 'Exhaustive',
      changed: { ...first.changed!, level: true },
    }

    const next = afterServedDefaults(picked, levels, { ...defaults(), level: 'Strict' })

    expect(next.level).toBe('Strict')
  })
})

describe('keptBySetting', () => {
  it('keptBySetting_ProfileOrOverrideOrOwnProfile_IsKept', () => {
    expect(keptBySetting('Profile')).toBe(true)
    expect(keptBySetting('Override')).toBe(true)
    expect(keptBySetting('OwnProfile')).toBe(true)
  })

  it('keptBySetting_AutomaticOrUnset_FollowsTheWriter', () => {
    expect(keptBySetting('Automatic')).toBe(false)
    expect(keptBySetting('ShippedProfile')).toBe(false)
    expect(keptBySetting(null)).toBe(false)
  })
})

describe('reviewerAfterWriter', () => {
  it('reviewerAfterWriter_AnAutomaticReviewer_FollowsTheWriter', () => {
    const choice = defaultChoice([claude, opencode], levels, defaults())

    const next = reviewerAfterWriter([claude, opencode], choice, 'opencode', false)

    expect(next.agent).toBe('claude')
  })

  it('reviewerAfterWriter_AProfileReviewer_StaysWhenTheWriterChanges', () => {
    const choice = defaultChoice([claude, opencode], levels, defaults())
    const picked = keptBySetting(defaults().reviewer?.from)

    const next = reviewerAfterWriter([claude, opencode], choice, 'opencode', picked)

    expect(next).toEqual(choice.reviewing)
    expect(next.agent).toBe('opencode')
  })

  it('reviewerAfterWriter_AnAutomaticReviewer_KeepsThePointThePersonChose', () => {
    const choice: RunChoice = {
      ...defaultChoice([claude, opencode], levels, defaults()),
      reviewing: { ...pick('opencode', ''), compactAt: 400_000 },
    }

    const next = reviewerAfterWriter([claude, opencode], choice, 'opencode', false)

    expect(next.agent).toBe('claude')
    expect(next.compactAt).toBe(400_000)
  })
})
