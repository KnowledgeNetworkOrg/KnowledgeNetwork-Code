import { describe, expect, it } from 'vitest'
import type { RunProfileValues } from '../api/runProfiles'
import {
  copyNameOf,
  inBothGroups,
  menuGroupsOf,
  newNameOf,
  summaryOf,
  teamCopyNameOf,
} from './runProfileWords'

const values = (over: Partial<RunProfileValues> = {}): RunProfileValues => ({
  writer: null,
  reviewer: null,
  secondReviewer: null,
  judge: null,
  level: null,
  reviewRounds: null,
  checkFixes: null,
  conflictRounds: null,
  ...over,
})

describe('summaryOf', () => {
  it('summaryOf_EveryRoleSet_NamesWriterReviewerAndLevel', () => {
    expect(
      summaryOf(
        values({
          writer: { agent: 'claude', model: 'opus', effort: 'high' },
          reviewer: { agent: 'opencode', model: 'kimi-k2', effort: null },
          level: 'Strict',
        }),
      ),
    ).toBe('claude · opus · high, reviewed by opencode · kimi-k2 · Strict')
  })

  it('summaryOf_RolesNotSet_LeavesThemOut', () => {
    expect(
      summaryOf(
        values({
          writer: { agent: 'claude', model: null, effort: null },
          level: 'Strict',
        }),
      ),
    ).toBe('claude · Strict')
  })

  it('summaryOf_NothingSet_SaysTheToolsDefaults', () => {
    expect(summaryOf(values())).toBe("the tool's defaults")
  })
})

describe('copyNameOf', () => {
  it('copyNameOf_NameFree_AddsCopy', () => {
    expect(copyNameOf('Everyday', ['Cheap'])).toBe('Everyday copy')
  })

  it('copyNameOf_CopyTaken_AddsANumber', () => {
    expect(copyNameOf('Everyday', ['Everyday copy'])).toBe('Everyday copy 2')
  })
})

describe('newNameOf', () => {
  it('newNameOf_NewProfileTaken_AddsANumber', () => {
    expect(newNameOf(['New profile'])).toBe('New profile 2')
  })
})

describe('teamCopyNameOf', () => {
  it('teamCopyNameOf_ProjectKeyGiven_NamesTheTeamAndTheProject', () => {
    expect(teamCopyNameOf('team', 'acme #1', [])).toBe('team (acme #1)')
  })
})

describe('menuGroupsOf', () => {
  it('menuGroupsOf_NameInBothGroups_ListsItInBoth', () => {
    expect(menuGroupsOf(['Everyday'], ['Everyday', 'team'], 'Everyday')).toEqual([
      { label: 'Yours', names: ['Everyday'] },
      { label: 'Team', names: ['Everyday', 'team'] },
    ])
  })

  it('menuGroupsOf_NoOwnProfiles_HasNoYoursGroup', () => {
    expect(menuGroupsOf([], ['team'])).toEqual([{ label: 'Team', names: ['team'] }])
  })
})

describe('inBothGroups', () => {
  it('inBothGroups_SameNameInEach_IsTrue', () => {
    expect(inBothGroups(['Everyday'], ['Everyday', 'team'], 'Everyday')).toBe(true)
  })
})
