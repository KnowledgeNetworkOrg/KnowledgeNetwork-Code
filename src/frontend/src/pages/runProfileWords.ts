import type { RunProfileRole, RunProfileValues } from '../api/runProfiles'

/** The longest name the server takes. */
export const LONGEST_PROFILE_NAME = 40

export const sameName = (one: string, other: string) =>
  one.trim().toLowerCase() === other.trim().toLowerCase()

const taken = (names: string[], candidate: string) =>
  names.some((name) => sameName(name, candidate))

const roleSummary = (role: RunProfileRole | null) =>
  role === null ? '' : [role.agent, role.model, role.effort].filter(Boolean).join(' · ')

/**
 * One line naming who writes, who reviews and the level, as the opened card's footer does.
 * A role the profile does not set is left out, and a profile that sets none says whose values run.
 */
export function summaryOf(values: RunProfileValues): string {
  const writer = roleSummary(values.writer)
  const reviewer = roleSummary(values.reviewer)
  let words = writer

  if (reviewer !== '') {
    words = words === '' ? `reviewed by ${reviewer}` : `${words}, reviewed by ${reviewer}`
  }

  if (values.level) {
    words = words === '' ? values.level : `${words} · ${values.level}`
  }

  return words === '' ? "the tool's defaults" : words
}

/** A copy of a profile's name, made unique by a number when the plain copy is taken. */
export function copyNameOf(name: string, otherNames: string[]): string {
  for (let number = 1; ; number += 1) {
    const suffix = number === 1 ? ' copy' : ` copy ${number}`
    const candidate = `${name.slice(0, LONGEST_PROFILE_NAME - suffix.length).trimEnd()}${suffix}`

    if (!taken(otherNames, candidate)) return candidate
  }
}

/** The name a new profile starts with, made unique by a number when that is taken. */
export function newNameOf(otherNames: string[]): string {
  for (let number = 1; ; number += 1) {
    const candidate = number === 1 ? 'New profile' : `New profile ${number}`

    if (!taken(otherNames, candidate)) return candidate
  }
}

/** A copy of a team profile's name, naming the project it came from and kept to the longest name. */
export function teamCopyNameOf(teamName: string, projectKey: string, otherNames: string[]): string {
  const base = `${teamName} (${projectKey})`
  const first = base.slice(0, LONGEST_PROFILE_NAME).trimEnd()

  if (!taken(otherNames, first)) return first

  for (let number = 2; ; number += 1) {
    const suffix = ` ${number}`
    const candidate = `${base
      .slice(0, LONGEST_PROFILE_NAME - suffix.length)
      .trimEnd()}${suffix}`

    if (!taken(otherNames, candidate)) return candidate
  }
}

export interface MenuGroup {
  label: 'Yours' | 'Team'
  names: string[]
}

/**
 * The menu's groups in the order it draws them, leaving out one with nothing in it. A name the
 * project picked but neither profile list holds stays visible under Team, so the menu still names it.
 */
export function menuGroupsOf(
  own: string[],
  team: string[],
  selected?: string | null,
): MenuGroup[] {
  const shownTeam =
    selected !== null &&
    selected !== undefined &&
    selected !== '' &&
    !own.some((name) => sameName(name, selected)) &&
    !team.some((name) => sameName(name, selected))
      ? [...team, selected]
      : team

  return [
    { label: 'Yours' as const, names: own },
    { label: 'Team' as const, names: shownTeam },
  ].filter((group) => group.names.length > 0)
}

/** Whether the selected name is one of the person's and one of the team's at once. */
export const inBothGroups = (own: string[], team: string[], selected: string | null) =>
  selected !== null &&
  own.some((name) => sameName(name, selected)) &&
  team.some((name) => sameName(name, selected))
