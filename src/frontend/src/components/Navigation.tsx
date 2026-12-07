import { NavLink } from 'react-router-dom'
import { LayoutGrid, Settings } from 'lucide-react'
import clsx from 'clsx'
import { NEEDS_YOU_METRICS, NeedsYou, NeedsYouItems, ProjectMenu, type BoardProject, type NeedsYouItem, type ProjectMenuManage } from '../ds/components'
import type { Run } from '../api/runs'
import type { ProjectProfile } from '../api/settings'
import { ProfileMenu } from './ProfileMenu'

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
  manage,
  profile,
  profileBusy = false,
  profileError = null,
  onProfile,
  onSettings,
}: {
  runs: Run[]
  onPick: (item: NeedsYouItem) => void
  projects: BoardProject[]
  project?: string
  onProject: (key: string) => void
  /** This computer's projects and how to save them; the menu manages them once they are read. */
  manage?: ProjectMenuManage
  /** The shown board's project profile, or null when that board is no project's key. */
  profile?: ProjectProfile | null
  profileBusy?: boolean
  profileError?: string | null
  onProfile: (name: string | null) => void
  /** Settings is open: the gear is pressed, and pressing it goes back to the board. */
  onSettings: boolean
}) {
  return (
    <nav data-app-header="" className="relative z-[41] flex flex-none items-center gap-6 border-b border-rule bg-paper px-6 py-3">
      <ProjectMenu projects={projects} project={project} onProject={onProject} manage={manage} mark={<LayoutGrid size={18} className="text-primary" />} />

      {profile && (
        <div className="flex items-center gap-2">
          <span className="text-xs text-ink-3">Profile</span>
          <ProfileMenu profile={profile} disabled={profileBusy} onChoose={onProfile} />
        </div>
      )}

      {profileError !== null && (
        <span className="text-xs text-ink-3" title={profileError}>
          Profile unavailable
        </span>
      )}

      <div className="ml-auto flex items-center gap-[2px]">
        <NeedsYou items={NeedsYouItems(runs)} onPick={onPick} />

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
