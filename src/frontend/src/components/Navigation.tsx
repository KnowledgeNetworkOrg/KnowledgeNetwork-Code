import { NavLink, Link } from 'react-router-dom'
import { LayoutGrid, Settings } from 'lucide-react'
import clsx from 'clsx'

/**
 * The header: the project board, and Settings.
 *
 * Settings is set apart from the board on purpose — it is not a second board, so it does not get a
 * tab beside the board's.
 */
export function Navigation() {
  return (
    <nav data-app-header="" className="flex items-center gap-6 border-b border-rule bg-paper px-6 py-3">
      <Link to="/" className="flex items-center gap-2.5">
        <LayoutGrid size={18} className="text-primary" />
        <span className="font-semibold text-ink-1">Knowledge Network Code</span>
      </Link>

      <div className="flex items-center gap-1">
        <Tab to="/" label="Project board" hint="what needs doing, from GitHub" />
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
