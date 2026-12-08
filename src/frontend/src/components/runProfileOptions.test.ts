import { describe, expect, it } from 'vitest'
import type { RunProfiles } from '../api/runProfiles'
import type { AgentChoice, RunChoice } from '../hooks/useHeldStart'
import { optionsOf, summaryOf } from './runProfileOptions'

const role = (agent: string, model = '', effort = ''): AgentChoice => ({
  agent,
  model,
  effort,
  compactAt: null,
})

const profile = (name: string, isDefault = false) => ({
  name,
  isDefault,
  values: {
    writer: null,
    reviewer: null,
    secondReviewer: null,
    judge: null,
    level: null,
    reviewRounds: null,
    checkFixes: null,
    conflictRounds: null,
  },
})

const profiles = (over: Partial<RunProfiles> = {}): RunProfiles => ({
  profiles: [],
  defaultProfile: null,
  problem: null,
  team: null,
  teamProblem: null,
  ...over,
})

describe('optionsOf', () => {
  it('optionsOf_TheOwnDefault_WordsItYoursAndDefault', () => {
    expect(optionsOf(profiles({ profiles: [profile('Everyday', true)] }), 'Everyday')).toEqual([
      { name: 'Everyday', label: 'Everyday (yours, default)' },
    ])
  })

  it('optionsOf_TeamNameAlsoOwn_ListsOnlyTheOwn', () => {
    expect(
      optionsOf(
        profiles({ profiles: [profile('Everyday', true)], team: ['Everyday', 'team'] }),
        'Everyday',
      ),
    ).toEqual([
      { name: 'Everyday', label: 'Everyday (yours, default)' },
      { name: 'team', label: 'team (team)' },
    ])
  })

  it('optionsOf_NoBoard_ListsOnlyTheOwn', () => {
    expect(optionsOf(profiles({ profiles: [profile('Everyday')] }), 'Everyday')).toEqual([
      { name: 'Everyday', label: 'Everyday (yours)' },
    ])
  })

  it('optionsOf_SelectedOwnNotInTheList_WordsItYours', () => {
    expect(optionsOf(profiles(), 'Everyday', true)).toEqual([
      { name: 'Everyday', label: 'Everyday (yours)' },
    ])
  })

  it('optionsOf_ShippedDefaultNotInTheList_NamesNoTeam', () => {
    expect(optionsOf(profiles(), 'default')).toEqual([{ name: 'default', label: 'default' }])
  })
})

describe('summaryOf', () => {
  it('summaryOf_ChangedWriter_NamesTheChangedWriter', () => {
    const choice: RunChoice = {
      writing: role('claude', 'opus', 'high'),
      reviewing: role('opencode', 'kimi-k2'),
      secondReviewing: role('claude', 'sonnet', 'high'),
      level: 'Strict',
      changed: undefined,
    }

    expect(summaryOf(choice)).toBe('claude · opus · high, reviewed by opencode · kimi-k2 · Strict')
  })
})
