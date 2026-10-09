import { NavLink, Link } from 'react-router-dom'
import { LayoutGrid, Settings } from 'lucide-react'
import clsx from 'clsx'
import { NEEDS_YOU_METRICS, NeedsYou, NeedsYouItems, type NeedsYouItem } from '../ds/components'
import type { Run } from '../api/runs'

/**
 * The header: the project board, the bell, and Settings.
 *
 * Settings is set apart from the board on purpose — it is not a second board, so it does not get a
 * tab beside the board's.
 *
 * The bar sits above the card popup's backdrop (`OpenedCard`, z 40) so the bell's list stays
 * clickable while a popup is open.
 */
export function Navigation({ runs, onPick }: { runs: Run[]; onPick: (item: NeedsYouItem) => void }) {
  return (
    <nav data-app-header="" className="relative z-[41] flex flex-none items-center gap-6 border-b border-rule bg-paper px-6 py-3">
      <Link to="/" className="flex items-center gap-2.5">
        <LayoutGrid size={18} className="text-primary" />
        <span className="font-semibold text-ink-1">Knowledge Network Code</span>
      </Link>

      <div className="flex items-center gap-1">
        <Tab to="/" label="Project board" hint="what needs doing, from GitHub" />
      </div>

      <div className="ml-auto flex items-center gap-[2px]">
        <NeedsYou items={NeedsYouItems(runs)} onPick={onPick} />

        <NavLink
          to="/settings"
          title="Which board this reads, and what its steps mean on it"
          aria-label="Settings"
          style={{ width: NEEDS_YOU_METRICS.button, height: NEEDS_YOU_METRICS.button }}
          className={({ isActive }) =>
            clsx(
              'flex items-center justify-center rounded-[10px] transition-colors',
              isActive ? 'bg-press text-ink-1' : 'text-ink-3 hover:bg-hover hover:text-ink-1',
            )
          }
        >
          <Settings size={18} />
        </NavLink>
      </div>
    </nav>
  )
}

function Tab({ to, label, hint }: { to: string; label: string; hint: string }) {
  return (
    <NavLink
      to={to}
      title={hint}
      className={({ isActive }) =>
        clsx(
          'flex items-center gap-2 rounded-lg px-3 py-1.5 text-sm font-medium transition-colors',
          isActive ? 'bg-press text-ink-1' : 'text-ink-3 hover:bg-hover hover:text-ink-1',
        )
      }
    >
      {label}
    </NavLink>
  )
}
