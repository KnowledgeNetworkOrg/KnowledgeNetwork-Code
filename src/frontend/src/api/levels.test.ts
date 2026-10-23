import { describe, expect, it } from 'vitest'
import {
  DEFAULT_LEVEL,
  levelKept,
  offeredLevels,
  preselectedLevel,
  secondReviewerPart,
  settingsLevelChoices,
} from './levels'
import type { ReviewLevel } from './settings'

// The list as the server serves it: Exhaustive is not offered yet.
const SERVED: ReviewLevel[] = [
  {
    name: 'Exhaustive',
    description: 'Fix every finding.',
    secondReviewer: 'joins after 2 reviews, and signs off',
    offered: false,
  },
  {
    name: 'Strict',
    description: 'Fix Must fix and Optional.',
    secondReviewer: 'joins after 3 reviews, and signs off',
    offered: true,
  },
  {
    name: 'Balanced',
    description: 'Fix Must fix and Optional.',
    secondReviewer: 'signs off',
    offered: true,
  },
  {
    name: 'Lenient',
    description: 'Fix Must fix only.',
    secondReviewer: 'signs off',
    offered: true,
  },
  {
    name: 'Minimal',
    description: 'Fix Must fix only.',
    secondReviewer: null,
    offered: true,
  },
]

describe('offeredLevels', () => {
  it('offeredLevels_ServedList_LeavesOutWhatIsNotOfferedYet', () => {
    expect(offeredLevels(SERVED).map((level) => level.name)).toEqual([
      'Strict',
      'Balanced',
      'Lenient',
      'Minimal',
    ])
  })
})

describe('secondReviewerPart', () => {
  it('secondReviewerPart_LevelServed_IsItsServedLine', () => {
    expect(secondReviewerPart('Strict', SERVED)).toBe('joins after 3 reviews, and signs off')
    expect(secondReviewerPart('Balanced', SERVED)).toBe('signs off')
  })

  it('secondReviewerPart_LevelServesNothing_IsNull', () => {
    expect(secondReviewerPart('Minimal', SERVED)).toBeNull()
  })

  it('secondReviewerPart_NothingServed_IsSignsOff', () => {
    expect(secondReviewerPart('Strict', [])).toBe('signs off')
  })

  it('secondReviewerPart_UnknownName_IsSignsOff', () => {
    expect(secondReviewerPart('Sometimes', SERVED)).toBe('signs off')
  })
})

describe('preselectedLevel', () => {
  it('preselectedLevel_ConfiguredBalanced_IsBalanced', () => {
    expect(preselectedLevel('Balanced', SERVED)).toBe('Balanced')
  })

  it('preselectedLevel_NoConfiguredDefault_IsBalanced', () => {
    expect(preselectedLevel(null, SERVED)).toBe(DEFAULT_LEVEL)
    expect(preselectedLevel(undefined, SERVED)).toBe(DEFAULT_LEVEL)
  })

  it('preselectedLevel_ConfiguredExhaustive_FallsBackToBalanced', () => {
    expect(preselectedLevel('Exhaustive', SERVED)).toBe(DEFAULT_LEVEL)
  })

  it('preselectedLevel_ConfiguredUnknown_FallsBackToBalanced', () => {
    expect(preselectedLevel('Sometimes', SERVED)).toBe(DEFAULT_LEVEL)
  })

  it('preselectedLevel_ConfiguredWithOtherCase_IsTheOfferedLevel', () => {
    expect(preselectedLevel(' strict ', SERVED)).toBe('Strict')
  })

  it('preselectedLevel_NothingServed_IsEmptySoTheServerChooses', () => {
    expect(preselectedLevel('Strict', [])).toBe('')
  })
})

describe('levelKept', () => {
  it('levelKept_HeldLevelStillOffered_KeepsIt', () => {
    expect(levelKept('Lenient', 'Strict', SERVED)).toBe('Lenient')
  })

  it('levelKept_HeldLevelEmptyAndSettingsNowServed_TakesThePreselectedOne', () => {
    expect(levelKept('', 'Strict', SERVED)).toBe('Strict')
  })

  it('levelKept_HeldLevelNoLongerOffered_TakesThePreselectedOne', () => {
    expect(levelKept('Exhaustive', 'Minimal', SERVED)).toBe('Minimal')
  })

  it('levelKept_NothingServed_IsEmptySoTheServerChooses', () => {
    expect(levelKept('Strict', 'Strict', [])).toBe('')
  })
})

describe('settingsLevelChoices', () => {
  it('settingsLevelChoices_StoredOfferedLevel_ListsTheFourAndSelectsIt', () => {
    const choices = settingsLevelChoices('Lenient', SERVED)
    expect(choices.value).toBe('Lenient')
    expect(choices.options.map((option) => option.value)).toEqual(['Strict', 'Balanced', 'Lenient', 'Minimal'])
  })

  it('settingsLevelChoices_StoredExhaustive_ListsItAsNotOfferedYetAndSelectsIt', () => {
    const choices = settingsLevelChoices('Exhaustive', SERVED)
    expect(choices.value).toBe('Exhaustive')
    expect(choices.options.at(-1)).toEqual({ value: 'Exhaustive', label: 'Exhaustive (not offered yet)' })
  })

  it('settingsLevelChoices_StoredNoLevelAtAll_SelectsBalanced', () => {
    expect(settingsLevelChoices('Sometimes', SERVED).value).toBe(DEFAULT_LEVEL)
    expect(settingsLevelChoices('Sometimes', SERVED).options).toHaveLength(4)
  })

  it('settingsLevelChoices_StoredNothing_SelectsBalanced', () => {
    expect(settingsLevelChoices(null, SERVED).value).toBe(DEFAULT_LEVEL)
    expect(settingsLevelChoices('', SERVED).value).toBe(DEFAULT_LEVEL)
  })
})
