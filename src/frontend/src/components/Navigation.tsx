import { NavLink } from 'react-router-dom'
import { LayoutGrid, Settings } from 'lucide-react'
import clsx from 'clsx'
import { NEEDS_YOU_METRICS, NeedsYou, NeedsYouItems, ProjectMenu, type BoardProject, type NeedsYouItem } from '../ds/components'
import type { Run } from '../api/runs'

/**
 * The header: the project menu, the bell, and Settings.
 *
 * Settings is set apart from the board on purpose — it is not a second board, so it does not get a
 * tab beside the board's.
 *
 * The bar sits above the card popup's backdrop (`OpenedCard`, z 40) so the bell's list stays
 * clickable while a popup is open.
 */
export function Navigation({
  runs,
  onPick,
  projects,
  project,
  onProject,
  onSettings,
}: {
  runs: Run[]
  onPick: (item: NeedsYouItem) => void
  projects: BoardProject[]
  project?: string
  onProject: (key: string) => void
  /** Settings is open: the gear is pressed, and pressing it goes back to the board. */
  onSettings: boolean
}) {
  return (
    <nav data-app-header="" className="relative z-[41] flex flex-none items-center gap-6 border-b border-rule bg-paper px-6 py-3">
      <ProjectMenu projects={projects} project={project} onProject={onProject} mark={<LayoutGrid size={18} className="text-primary" />} />

      <div className="ml-auto flex items-center gap-[2px]">
        <NeedsYou items={NeedsYouItems(runs)} onPick={onPick} />

        {/* A toggle: pressed again it goes back to the board, now the brand and the board's tab are
            gone and the menu ignores a pick of the board already shown. */}
        <NavLink
          to={onSettings ? '/' : '/settings'}
          title={onSettings ? 'Back to the board' : 'Which boards runs start from, and what the steps of a run mean on each'}
          aria-label="Settings"
          aria-current={onSettings ? 'page' : undefined}
          style={{ width: NEEDS_YOU_METRICS.button, height: NEEDS_YOU_METRICS.button }}
          className={clsx(
            'flex items-center justify-center rounded-[10px] transition-colors',
            onSettings ? 'bg-press text-ink-1' : 'text-ink-3 hover:bg-hover hover:text-ink-1',
          )}
        >
          <Settings size={18} />
        </NavLink>
      </div>
    </nav>
  )
}
