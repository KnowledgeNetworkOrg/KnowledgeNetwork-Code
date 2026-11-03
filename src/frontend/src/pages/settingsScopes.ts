import {
  projectName,
  type IgnoredValue,
  type OldBoardEntry,
  type ProfileValue,
  type ProjectView,
} from '../api/settings'
import type { ValueSource } from '../api/runs'

/** Which tier of the page a value belongs to. A project tab is named by its checkout. */
export type SettingsTab =
  | { kind: 'computer' }
  | { kind: 'agents' }
  | { kind: 'you' }
  | { kind: 'project'; path: string }

export const tabKey = (tab: SettingsTab) =>
  tab.kind === 'project' ? `project:${tab.path}` : tab.kind

/** A tab id has no whitespace, so it stays one id when a checkout path contains a space. */
export const tabDomId = (key: string) => `settings-tab-${encodeURIComponent(key)}`

const normalisePath = (path: string) =>
  path.trim().replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase()

/** A checkout path matches ignoring case and a separator, as picks do on the server. */
export const samePath = (one: string, other: string) =>
  normalisePath(one) === normalisePath(other)

const underPath = (file: string, checkout: string) =>
  normalisePath(file).startsWith(`${normalisePath(checkout)}/`)

/** The tab a query string names. An unknown tab, or a project no longer listed, is This computer. */
export function tabOfSearch(search: string, projectPaths: string[]): SettingsTab {
  const params = new URLSearchParams(search)
  const tab = params.get('tab')

  if (tab === 'agents') return { kind: 'agents' }
  if (tab === 'you') return { kind: 'you' }

  if (tab === 'project') {
    const path = params.get('path')
    const found =
      path === null ? undefined : projectPaths.find((one) => samePath(one, path))

    if (found !== undefined) return { kind: 'project', path: found }
  }

  return { kind: 'computer' }
}

/** The query string a tab lives at, without its `?`. */
export const queryOfTab = (tab: SettingsTab) =>
  new URLSearchParams(
    tab.kind === 'project' ? { tab: 'project', path: tab.path } : { tab: tab.kind },
  ).toString()

/** The project's name as its tab and heading show it, or its checkout when it has no key. */
export const projectLabel = (
  project: Pick<ProjectView, 'path' | 'key' | 'owner' | 'number' | 'title'>,
) =>
  project.key !== null && project.owner !== null && project.number !== null
    ? projectName(project.owner, project.number, project.title)
    : project.path

/** Where each ignored value and old board may land: the two files the page writes, and the checkouts. */
export interface ScopePlacement {
  userFilePath: string
  computerFilePath: string
  projectPaths: string[]
}

/** The layer a person's own value hides, or null when the team's value or the tool's is the one shown. */
export function nextLayerDown(row: ProfileValue): { value: string; source: ValueSource } | null {
  if (row.source !== 'Override' || row.profileValue === null) return null

  return { value: row.profileValue, source: row.profileValueSource ?? 'Profile' }
}

export function ignoredValueScope(value: IgnoredValue, placement: ScopePlacement): SettingsTab {
  if (samePath(value.file, placement.userFilePath)) return { kind: 'you' }
  if (samePath(value.file, placement.computerFilePath)) return { kind: 'computer' }

  // A nested checkout is more specific, so it wins over the checkout that holds it.
  const project = placement.projectPaths
    .filter((path) => underPath(value.file, path))
    .sort((one, other) => normalisePath(other).length - normalisePath(one).length)[0]

  return project === undefined
    ? { kind: 'computer' }
    : { kind: 'project', path: project }
}

export function oldBoardScope(entry: OldBoardEntry, placement: ScopePlacement): SettingsTab {
  const path = entry.projectPath
  const project =
    path === null ? undefined : placement.projectPaths.find((one) => samePath(one, path))

  return project === undefined
    ? { kind: 'computer' }
    : { kind: 'project', path: project }
}
