import type { RunProfiles } from '../api/runProfiles'
import type { AgentChoice, RunChoice } from '../hooks/useHeldStart'

/** One profile a run may use, as the menu words it. */
export interface ProfileOption {
  name: string
  label: string
}

const sameName = (one: string, other: string) =>
  one.trim().toLowerCase() === other.trim().toLowerCase()

const roleSummary = (role: AgentChoice) => [role.agent, role.model, role.effort].filter(Boolean).join(' · ')

/**
 * The profiles a run may use: the person's own, then the team's, leaving out a team name an own
 * profile also has because a start naming it gets the own one.
 *
 * `selectedIsOwn` says whether the lookup found the selected name among the person's own profiles,
 * which the lists cannot tell while they are loading or when they failed.
 */
export function optionsOf(
  profiles: RunProfiles | null,
  selected: string | null,
  selectedIsOwn = false,
): ProfileOption[] {
  const own = profiles?.profiles ?? []
  const team = profiles?.team ?? []
  const options = own.map((profile) => ({
    name: profile.name,
    label: `${profile.name} (yours${profile.isDefault ? ', default' : ''})`,
  }))

  for (const name of team) {
    if (own.some((profile) => sameName(profile.name, name))) continue
    options.push({ name, label: `${name} (team)` })
  }

  // The lookup may name a profile neither list holds, such as the shipped default: keep it visible
  // so the menu and the run agree.
  if (selected !== null && selected !== '' && !options.some((one) => sameName(one.name, selected))) {
    const isDefault =
      profiles !== null &&
      profiles.defaultProfile !== null &&
      sameName(profiles.defaultProfile, selected)
    options.push({
      name: selected,
      label: selectedIsOwn ? `${selected} (yours${isDefault ? ', default' : ''})` : selected,
    })
  }

  return options
}

/** One line naming who writes, who reviews and the level the choice now has. */
export function summaryOf(choice: RunChoice): string {
  const writer = roleSummary(choice.writing)
  const reviewer = roleSummary(choice.reviewing)
  let words = writer

  if (reviewer !== '') {
    words = words === '' ? `reviewed by ${reviewer}` : `${words}, reviewed by ${reviewer}`
  }

  if (choice.level) {
    words = words === '' ? choice.level : `${words} · ${choice.level}`
  }

  return words === '' ? "the tool's defaults" : words
}
