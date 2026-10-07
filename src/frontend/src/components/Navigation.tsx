import { NavLink, Link } from 'react-router-dom'
import { LayoutGrid, Play, Settings } from 'lucide-react'
import clsx from 'clsx'
import type { Run } from '../api/runs'

/**
 * Switches between the two boards.
 *
 * They are tabs rather than a menu because there are exactly two and there is meant to be exactly
 * two: one for what needs doing, one for what is being done.
 *
 * Settings is set apart from those two on purpose — it is not a third board, so it does not get a
 * third tab beside them.
 */
export function Navigation({ runs }: { runs: Run[] }) {
  // Anything not finished and not failed is still somebody's problem, so it is worth a number.
  const live = runs.filter(
    (run) =>
      run.state === 'Working' ||
      run.state === 'Idle' ||
      run.state === 'Paused' ||
      run.state === 'Queued',
  ).length

  return (
    <nav data-app-header="" className="flex items-center gap-6 border-b border-rule bg-paper px-6 py-3">
      <Link to="/" className="flex items-center gap-2.5">
        <LayoutGrid size={18} className="text-primary" />
        <span className="font-semibold text-ink-1">Knowledge Network Code</span>
      </Link>

      <div className="flex items-center gap-1">
        <Tab to="/" label="Project board" hint="what needs doing, from GitHub" />
        <Tab to="/runs" label="Runs" hint="what this machine is doing" badge={live} />
      </div>

      <NavLink
        to="/settings"
        title="Which board this reads, and what its steps mean on it"
        aria-label="Settings"
        className={({ isActive }) =>
          clsx(
            'ml-auto rounded-lg p-2 transition-colors',
            isActive ? 'bg-press text-ink-1' : 'text-ink-3 hover:bg-hover hover:text-ink-1',
          )
        }
      >
        <Settings size={17} />
      </NavLink>
    </nav>
  )
}

function Tab({
  to,
  label,
  hint,
  badge,
}: {
  to: string
  label: string
  hint: string
  badge?: number
}) {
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
      {badge !== undefined && badge > 0 && (
        <span className="flex items-center gap-1 rounded-full bg-selected-wash px-1.5 py-0.5 text-xs text-ink-1">
          <Play size={9} className="fill-current" />
          {badge}
        </span>
      )}
    </NavLink>
  )
}
