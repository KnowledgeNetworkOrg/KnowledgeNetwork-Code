import { describe, expect, it } from 'vitest'
import type { IgnoredValue, OldBoardEntry, ProfileValue } from '../api/settings'
import {
  ignoredValueScope,
  nextLayerDown,
  oldBoardScope,
  queryOfTab,
  tabDomId,
  tabOfSearch,
  type ScopePlacement,
} from './settingsScopes'

const row = (over: Partial<ProfileValue> = {}): ProfileValue => ({
  key: 'Writer',
  value: 'claude / opus',
  source: 'Override',
  profileValue: null,
  ...over,
})

const placement = (over: Partial<ScopePlacement> = {}): ScopePlacement => ({
  userFilePath: 'C:/kn/user/settings.json',
  computerFilePath: 'C:/kn/user/computer.json',
  projectPaths: ['C:/kn/one', 'C:/kn/two'],
  ...over,
})

const ignored = (file: string): IgnoredValue => ({
  key: 'Runs',
  file,
  why: 'The runs belong in the computer file.',
})

const oldBoard = (projectPath: string | null): OldBoardEntry => ({
  board: 'acme #1',
  settingsText: '{}',
  projectPath,
  advice: null,
})

describe('nextLayerDown', () => {
  it('nextLayerDown_OwnValueWins_GivesTheProfileValue', () => {
    expect(
      nextLayerDown(row({ profileValue: 'opencode / big-pickle', profileValueSource: 'Profile' })),
    ).toEqual({ value: 'opencode / big-pickle', source: 'Profile' })
  })

  it('nextLayerDown_OwnValueWinsWithNoSource_GivesTheProfile', () => {
    expect(nextLayerDown(row({ profileValue: 'opencode / big-pickle' }))).toEqual({
      value: 'opencode / big-pickle',
      source: 'Profile',
    })
  })

  it('nextLayerDown_ProfileWins_GivesNothing', () => {
    expect(
      nextLayerDown(
        row({ source: 'Profile', value: 'team', profileValue: null, profileValueSource: null }),
      ),
    ).toBeNull()
  })

  it('nextLayerDown_ShippedDefaultWins_GivesNothing', () => {
    expect(
      nextLayerDown(
        row({ source: 'ShippedProfile', value: 'default', profileValue: null }),
      ),
    ).toBeNull()
  })

  it('nextLayerDown_OwnValueHidesNothing_GivesNothing', () => {
    expect(nextLayerDown(row({ profileValue: null }))).toBeNull()
  })

  it('nextLayerDown_OwnValueHidesTheShippedDefault_NamesTheShippedSource', () => {
    expect(
      nextLayerDown(
        row({ profileValue: 'Balanced', profileValueSource: 'ShippedProfile' }),
      ),
    ).toEqual({ value: 'Balanced', source: 'ShippedProfile' })
  })
})

describe('ignoredValueScope', () => {
  it('ignoredValueScope_FileIsThePersons_GivesYou', () => {
    expect(ignoredValueScope(ignored('C:/kn/user/settings.json'), placement())).toEqual({
      kind: 'you',
    })
  })

  it('ignoredValueScope_FileIsTheComputers_GivesThisComputer', () => {
    expect(ignoredValueScope(ignored('C:/kn/user/computer.json'), placement())).toEqual({
      kind: 'computer',
    })
  })

  it('ignoredValueScope_FileUnderACheckout_GivesThatProject', () => {
    expect(
      ignoredValueScope(ignored('C:/kn/one/.kncode/settings.local.json'), placement()),
    ).toEqual({ kind: 'project', path: 'C:/kn/one' })
  })

  it('ignoredValueScope_FileUnderACheckoutInAnotherCase_GivesThatProject', () => {
    expect(
      ignoredValueScope(
        ignored('c:\\kn\\two\\.kncode\\settings.local.json'),
        placement({ projectPaths: ['C:/kn/two/'] }),
      ),
    ).toEqual({ kind: 'project', path: 'C:/kn/two/' })
  })

  it('ignoredValueScope_FileUnderNestedCheckouts_GivesTheMostSpecific', () => {
    expect(
      ignoredValueScope(
        ignored('C:/kn/one/nested/.kncode/settings.local.json'),
        placement({ projectPaths: ['C:/kn/one', 'C:/kn/one/nested'] }),
      ),
    ).toEqual({ kind: 'project', path: 'C:/kn/one/nested' })
  })

  it('ignoredValueScope_FileUnderNoCheckout_GivesThisComputer', () => {
    expect(ignoredValueScope(ignored('C:/kn/elsewhere/settings.json'), placement())).toEqual({
      kind: 'computer',
    })
  })

  it('ignoredValueScope_FileBesideACheckoutWhoseNameStartsTheSame_GivesThisComputer', () => {
    expect(
      ignoredValueScope(ignored('C:/kn/one-more/.kncode/settings.local.json'), placement()),
    ).toEqual({ kind: 'computer' })
  })
})

describe('oldBoardScope', () => {
  it('oldBoardScope_ProjectPathListed_GivesThatProject', () => {
    expect(oldBoardScope(oldBoard('C:/kn/two'), placement())).toEqual({
      kind: 'project',
      path: 'C:/kn/two',
    })
  })

  it('oldBoardScope_ProjectPathListedInAnotherCase_GivesThatProject', () => {
    expect(oldBoardScope(oldBoard('c:/KN/ONE/'), placement())).toEqual({
      kind: 'project',
      path: 'C:/kn/one',
    })
  })

  it('oldBoardScope_ProjectPathGone_GivesThisComputer', () => {
    expect(oldBoardScope(oldBoard('C:/kn/three'), placement())).toEqual({ kind: 'computer' })
  })

  it('oldBoardScope_NoProject_GivesThisComputer', () => {
    expect(oldBoardScope(oldBoard(null), placement())).toEqual({ kind: 'computer' })
  })
})

describe('tabDomId', () => {
  it('tabDomId_ProjectPathWithASpace_IsOneIdWithoutWhitespace', () => {
    expect(tabDomId('project:C:/kn/my repo')).toBe('settings-tab-project%3AC%3A%2Fkn%2Fmy%20repo')
  })
})

describe('tabOfSearch', () => {
  it('tabOfSearch_ProjectPathWithASpace_FindsTheProject', () => {
    const search = queryOfTab({ kind: 'project', path: 'C:/kn/my repo' })

    expect(tabOfSearch(search, ['C:/kn/my repo'])).toEqual({
      kind: 'project',
      path: 'C:/kn/my repo',
    })
  })

  it('tabOfSearch_UnknownTab_IsThisComputer', () => {
    expect(tabOfSearch('tab=elsewhere', [])).toEqual({ kind: 'computer' })
  })

  it('tabOfSearch_ProjectNoLongerListed_IsThisComputer', () => {
    expect(tabOfSearch(queryOfTab({ kind: 'project', path: 'C:/kn/gone' }), ['C:/kn/one'])).toEqual(
      { kind: 'computer' },
    )
  })
})
