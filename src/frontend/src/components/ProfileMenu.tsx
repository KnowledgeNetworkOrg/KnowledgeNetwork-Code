import type { ProjectProfile } from '../api/settings'

/**
 * The active profile's menu: the profiles found on GitHub, and the team's default.
 *
 * The first option is the absence of a choice, which is what lets the shared file's default apply.
 */
export function ProfileMenu({
  profile,
  label = 'Active profile',
  disabled = false,
  onChoose,
}: {
  profile: ProjectProfile
  label?: string
  disabled?: boolean
  onChoose: (name: string | null) => void
}) {
  const active = profile.activeProfile ?? ''
  const names =
    active !== '' && !profile.profiles.includes(active)
      ? [active, ...profile.profiles]
      : profile.profiles

  return (
    <select
      aria-label={label}
      value={active}
      disabled={disabled || !profile.canSwitch}
      onChange={(event) => onChoose(event.target.value === '' ? null : event.target.value)}
      className="rounded-lg border border-rule bg-raised px-2 py-1 text-sm text-ink-1 focus:border-primary focus:outline-none disabled:cursor-not-allowed disabled:text-ink-3"
    >
      <option value="">Use the team&apos;s default</option>
      {names.map((name) => (
        <option key={name} value={name}>
          {name}
        </option>
      ))}
    </select>
  )
}
