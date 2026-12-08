import { useId } from 'react'
import { Link } from 'react-router-dom'
import { useRunProfiles } from '../hooks/useRunProfiles'
import { optionsOf } from './runProfileOptions'

/**
 * The profile a run on this card uses, with the line of what it will run, and the changes made for
 * this run only.
 *
 * The menu offers the person's own profiles and, on a board, its team's names. Picking one applies
 * to this run alone; the project's picked profile and the person's default are left as they are.
 */
export function RunProfilePicker({
  board,
  selected,
  selectedIsOwn,
  summary,
  changed,
  cleared,
  loading,
  onPick,
}: {
  board: { owner: string; number: number } | null
  selected: string | null
  selectedIsOwn: boolean
  summary: string
  changed: boolean
  cleared: boolean
  loading: boolean
  onPick: (name: string) => void
}) {
  const { profiles } = useRunProfiles(board)
  const options = optionsOf(profiles, selected, selectedIsOwn)
  const id = useId()

  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex flex-wrap items-center gap-2">
        <label className="text-xs text-ink-3" htmlFor={id}>
          Runs with
        </label>
        <select
          id={id}
          aria-label="Profile for this run"
          value={selected ?? ''}
          disabled={loading}
          onChange={(event) => onPick(event.target.value)}
          className="rounded-lg border border-rule bg-raised px-2 py-1 text-sm text-ink-1 focus:border-primary focus:outline-none disabled:cursor-not-allowed disabled:text-ink-3"
        >
          {options.map((option) => (
            <option key={option.name} value={option.name}>
              {option.label}
            </option>
          ))}
        </select>
        <Link
          to="/settings?tab=you"
          className="text-xs font-medium text-ink-accent hover:text-primary"
        >
          Change your profiles
        </Link>
      </div>

      {profiles?.teamProblem && (
        <p className="text-xs leading-relaxed text-ink-2">{profiles.teamProblem}</p>
      )}

      <p className="text-xs leading-relaxed text-ink-2">{summary}</p>

      {cleared && (
        <p className="text-xs leading-relaxed text-ink-2">Your changes for this run were cleared.</p>
      )}

      {changed && (
        <p className="text-xs leading-relaxed text-ink-2">
          Changed for this run only; your profile is unchanged.
        </p>
      )}
    </div>
  )
}
