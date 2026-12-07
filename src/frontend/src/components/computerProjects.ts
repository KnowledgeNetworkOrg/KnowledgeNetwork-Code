import type { ProjectSummary } from '../api/board'
import { ended, type Run } from '../api/runs'
import type { SettingsView } from '../api/settings'
import { MoveListed, type ListedProject } from '../ds/components'
import { samePath } from '../pages/settingsScopes'

const folderName = (path: string) => path.replace(/[\\/]+$/, '').split(/[\\/]/).pop() || path

/**
 * This computer's projects in the order it lists them, each joined to the menu's board by owner
 * and number, and given that board's address as the end of its GitHub link and its open count. The list is the stored checkouts, not the projects read: with none stored, the tool's
 * own clone stands in as a project, and that is not a project a person can move or remove.
 */
export function listedProjects(view: SettingsView | null, catalogue: ProjectSummary[]): ListedProject[] {
  if (view === null) return []

  return view.settings.computer.homeRepositories.map((path) => {
    const read = view.projects.find((one) => samePath(one.path, path))
    const board =
      read?.owner != null && read.number != null
        ? catalogue.find(
            (one) =>
              one.number === read.number && one.owner?.toLowerCase() === read.owner?.toLowerCase(),
          )
        : undefined

    return {
      path,
      key: board?.id ?? null,
      name: board?.title ?? read?.title ?? folderName(path),
      detail: read?.owner != null && read.number != null ? `${read.owner}/projects/${read.number}` : undefined,
      open: board?.open,
      layout: board?.layout ?? undefined,
      problem: read?.clash ?? read?.boardError ?? (read === undefined ? 'Not read yet.' : undefined),
    }
  })
}

/** Why a project cannot be removed now: a run on its repository has not ended. Null when it can. */
export function removalRefusal(runs: Run[], repository: string | null): string | null {
  if (repository === null) return null

  const running = runs.find(
    (one) => !ended(one.state) && one.repository.toLowerCase() === repository.toLowerCase(),
  )

  return running
    ? `A run on ${repository} is still under way. Remove the project once it has ended.`
    : null
}

/**
 * The edits the side menu makes, each applied to the list as just read rather than to the menu's
 * copy, so a list changed elsewhere since the menu read it is kept. A sentence is a refusal.
 */
export function withAdded(paths: string[], path: string): string[] | string {
  const wanted = path.trim()

  return paths.some((one) => samePath(one, wanted))
    ? "That folder is already one of this computer's projects."
    : [...paths, wanted]
}

export const withRemoved = (paths: string[], path: string) =>
  paths.filter((one) => !samePath(one, path))

/** The list with the project moved to `to`, or as it was when the project is no longer listed. */
export function withMoved(paths: string[], path: string, to: number): string[] {
  const from = paths.findIndex((one) => samePath(one, path))

  return from < 0 ? paths : MoveListed(paths, from, Math.min(Math.max(to, 0), paths.length - 1))
}
