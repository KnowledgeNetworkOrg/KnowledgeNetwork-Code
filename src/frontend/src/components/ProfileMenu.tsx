import type { ProjectProfile } from '../api/settings'
import { useRunProfiles } from '../hooks/useRunProfiles'
import { inBothGroups, menuGroupsOf } from '../pages/runProfileWords'

/**
 * The active profile's menu: the person's own profiles, the team's, and the default.
 *
 * The first option is the absence of a choice, which is what lets the person's default, or the
 * team's, apply. The same name can sit in both groups, and either writes that name.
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
  const { profiles } = useRunProfiles(
    profile.owner !== null && profile.number !== null
      ? { owner: profile.owner, number: profile.number }
      : null,
  )

  const own = profiles?.profiles.map((one) => one.name) ?? []
  const picked = profile.activeProfileFrom === 'your choice' ? (profile.activeProfile ?? '') : ''
  const selected = picked === '' ? null : picked
  const groups = menuGroupsOf(own, profile.profiles, selected)
  const first =
    profiles?.defaultProfile === null || profiles?.defaultProfile === undefined
      ? "Use the team's default"
      : `Use my default (${profiles.defaultProfile})`

  return (
    <div>
      <select
        aria-label={label}
        value={picked}
        disabled={disabled || !profile.canSwitch}
        onChange={(event) => onChoose(event.target.value === '' ? null : event.target.value)}
        className="rounded-lg border border-rule bg-raised px-2 py-1 text-sm text-ink-1 focus:border-primary focus:outline-none disabled:cursor-not-allowed disabled:text-ink-3"
      >
        <option value="">{first}</option>
        {groups.map((group) => (
          <optgroup key={group.label} label={group.label}>
            {group.names.map((name) => (
              <option key={name} value={name}>
                {name}
              </option>
            ))}
          </optgroup>
        ))}
      </select>

      {inBothGroups(own, profile.profiles, selected) && (
        <p className="mt-1 text-xs leading-relaxed text-ink-3">
          Your own profile &apos;{picked}&apos; is used, because it has the same name as a team
          profile.
        </p>
      )}
    </div>
  )
}
