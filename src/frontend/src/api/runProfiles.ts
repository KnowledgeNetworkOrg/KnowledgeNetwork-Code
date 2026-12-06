/**
 * The person's own run profiles, as the API serves them.
 *
 * These types mirror the C# in `RunProfilesController`. A profile is how a run goes: each role's
 * agent, model and effort, the review level and the three loop limits. A value that is null is not
 * set, and a run takes the shipped profile's value in its place.
 */
import { postJson, putJson, request } from './http'

/** One role's agent, model and effort. */
export interface RunProfileRole {
  agent: string | null
  model: string | null
  effort: string | null
}

/** A profile's values, in a request and in an answer. */
export interface RunProfileValues {
  writer: RunProfileRole | null
  reviewer: RunProfileRole | null
  secondReviewer: RunProfileRole | null
  judge: RunProfileRole | null
  level: string | null
  reviewRounds: number | null
  checkFixes: number | null
  conflictRounds: number | null
}

/** One of the person's own profiles. */
export interface RunProfile {
  name: string
  /** Whether a run that names no profile uses it. */
  isDefault: boolean
  values: RunProfileValues
}

/** The person's own profiles, and the team's profile names when a board was asked. */
export interface RunProfiles {
  profiles: RunProfile[]
  /** The name of the default, or null when none is marked. */
  defaultProfile: string | null
  /** Why the person's file could not be read, in place of the profiles. */
  problem: string | null
  /** The team's profile names; null when no board was asked, empty when GitHub could not be read. */
  team: string[] | null
  teamProblem: string | null
}

const path = (name: string) => `/api/run-profiles/${encodeURIComponent(name)}`

/** The person's own profiles; with a board, that project's team profile names too. */
export const fetchRunProfiles = (
  board?: { owner: string; number: number },
  signal?: AbortSignal,
) => {
  const search = board
    ? `?${new URLSearchParams({ boardOwner: board.owner, boardNumber: String(board.number) }).toString()}`
    : ''

  return request<RunProfiles>(`/api/run-profiles${search}`, { signal })
}

/** One team profile's values, for copying into a profile of the person's own. */
export const fetchTeamProfile = (
  name: string,
  board: { owner: string; number: number },
  signal?: AbortSignal,
) => {
  const search = new URLSearchParams({ boardOwner: board.owner, boardNumber: String(board.number) })

  return request<RunProfileValues>(`/api/run-profiles/team/${encodeURIComponent(name)}?${search.toString()}`, {
    signal,
  })
}

/** Makes a profile, or replaces the values of the one with that name. */
export const saveRunProfile = (name: string, values: RunProfileValues, signal?: AbortSignal) =>
  putJson<RunProfiles>(path(name), values, signal)

/** Gives a profile another name; the default and each project's pick of it follow. */
export const renameRunProfile = (name: string, newName: string, signal?: AbortSignal) =>
  postJson<RunProfiles>(`${path(name)}/rename`, { newName }, signal)

/** Deletes a profile. */
export const deleteRunProfile = (name: string, signal?: AbortSignal) =>
  request<RunProfiles>(path(name), { method: 'DELETE', signal })

/** Marks the default; a null name clears it. */
export const setDefaultRunProfile = (name: string | null, signal?: AbortSignal) =>
  putJson<RunProfiles>('/api/run-profiles/default', { name }, signal)
