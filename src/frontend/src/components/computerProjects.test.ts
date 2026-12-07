import { describe, expect, it } from 'vitest'
import type { ProjectSummary } from '../api/board'
import type { Run, RunState } from '../api/runs'
import type { ProjectView, SettingsView } from '../api/settings'
import { listedProjects, removalRefusal, withAdded, withMoved, withRemoved } from './computerProjects'

const viewOf = (homeRepositories: string[], projects: Partial<ProjectView>[]) =>
  ({
    settings: { computer: { name: 'pc', homeRepositories, pickedBranches: [] } },
    projects,
  }) as unknown as SettingsView

const board = (over: Partial<ProjectSummary>): ProjectSummary => ({
  id: 'PVT_1',
  title: 'Shop board',
  owner: 'acme',
  number: 1,
  layout: 'board',
  repository: 'acme/shop',
  open: 0,
  ...over,
})

const runOn = (repository: string, state: RunState) => ({ repository, state }) as Run

describe('listedProjects', () => {
  it('keeps the stored order and joins each project to its board by owner and number, ignoring case', () => {
    const view = viewOf(
      ['C:/kn/two', 'C:/kn/one'],
      [
        { path: 'C:\\KN\\one', owner: 'Acme', number: 1, title: 'One' },
        { path: 'C:/kn/two', owner: 'acme', number: 2, title: 'Two' },
      ],
    )
    const catalogue = [board({ id: 'PVT_1', number: 1 }), board({ id: 'PVT_2', number: 2, title: 'Two board' })]

    expect(listedProjects(view, catalogue).map((one) => [one.path, one.key, one.name])).toEqual([
      ['C:/kn/two', 'PVT_2', 'Two board'],
      ['C:/kn/one', 'PVT_1', 'Shop board'],
    ])
  })

  it('lists no project when the computer stores none, though the tool clone stands in', () => {
    expect(listedProjects(viewOf([], [{ path: 'C:/tool', owner: 'acme', number: 1 }]), [board({})])).toEqual([])
  })

  it('gives a project with no board on the menu no key, and says why', () => {
    const view = viewOf(['C:/kn/one'], [{ path: 'C:/kn/one', owner: null, number: null, title: null, boardError: 'No board is named.' }])

    expect(listedProjects(view, [board({})])).toEqual([
      { path: 'C:/kn/one', key: null, name: 'one', detail: undefined, open: undefined, layout: undefined, problem: 'No board is named.' },
    ])
  })

  it("gives each project its board's address as the end of its GitHub link, and the board's open count", () => {
    const view = viewOf(['C:/kn/one'], [{ path: 'C:/kn/one', owner: 'Acme', number: 5, title: 'One' }])

    expect(listedProjects(view, [board({ number: 5, open: 12 })])).toMatchObject([{ detail: 'Acme/projects/5', open: 12 }])
  })

  it('names the address of a board the menu does not hold, with no count', () => {
    const view = viewOf(['C:/kn/one'], [{ path: 'C:/kn/one', owner: 'acme', number: 9, title: 'One' }])

    expect(listedProjects(view, [board({ number: 5 })])).toMatchObject([{ key: null, detail: 'acme/projects/9', open: undefined }])
  })
})

describe('removalRefusal', () => {
  it.each<RunState>(['Working', 'Idle', 'Paused', 'Queued'])('refuses while a run on the repository is %s', (state) => {
    expect(removalRefusal([runOn('Acme/Shop', state)], 'acme/shop')).toBe(
      'A run on acme/shop is still under way. Remove the project once it has ended.',
    )
  })

  it.each<RunState>(['Finished', 'Failed', 'Cancelled', 'Interrupted'])('allows it once the run has %s', (state) => {
    expect(removalRefusal([runOn('acme/shop', state)], 'acme/shop')).toBeNull()
  })

  it('allows it when the run is on another repository, or the project has none', () => {
    expect(removalRefusal([runOn('acme/other', 'Working')], 'acme/shop')).toBeNull()
    expect(removalRefusal([runOn('acme/shop', 'Working')], null)).toBeNull()
  })
})

describe('withAdded', () => {
  it('adds the folder, trimmed, at the end', () => {
    expect(withAdded(['C:/kn/one'], '  C:/kn/two ')).toEqual(['C:/kn/one', 'C:/kn/two'])
  })

  it('refuses a folder already listed, whatever its slashes and case', () => {
    expect(withAdded(['C:/kn/one'], 'c:\\KN\\one\\')).toBe("That folder is already one of this computer's projects.")
  })
})

describe('withRemoved', () => {
  it('takes out the project, matched whatever its slashes and case, and keeps the rest in order', () => {
    expect(withRemoved(['C:/kn/one', 'C:/kn/two', 'C:/kn/three'], 'c:\\kn\\two')).toEqual(['C:/kn/one', 'C:/kn/three'])
  })
})

describe('withMoved', () => {
  it('moves the project to the place asked, in the list as read', () => {
    expect(withMoved(['C:/kn/new', 'C:/kn/one', 'C:/kn/two'], 'C:/kn/two', 0)).toEqual(['C:/kn/two', 'C:/kn/new', 'C:/kn/one'])
  })

  it('puts a place past the end at the end', () => {
    expect(withMoved(['C:/kn/one', 'C:/kn/two'], 'C:/kn/one', 5)).toEqual(['C:/kn/two', 'C:/kn/one'])
  })

  it('leaves the list as it was when the project is no longer listed', () => {
    const paths = ['C:/kn/one']
    expect(withMoved(paths, 'C:/kn/gone', 0)).toBe(paths)
  })
})
