/**
 * Settings, as the API serves them.
 *
 * Two things are configurable, and the second is the reason this exists. Which board to read —
 * currently shipped inside the repository, which means anybody but its author is pointed at
 * somebody else's project. And what a run's moments mean on that board, because "In review" is a
 * column name that is true here and nowhere in particular else.
 *
 * These types mirror the C# in KnowledgeNetwork.Orchestration.Settings.
 */
import { request, putJson } from './http'

export { ApiError as SettingsError } from './http'

/** The moments in a run that can move a card. Fixed in code; which column each means is not. */
export const MOMENTS = ['runStarted', 'pullRequestOpened', 'pullRequestMerged', 'runFailed'] as const

export type Moment = (typeof MOMENTS)[number]

/**
 * What each moment is, in the words shown on the page.
 *
 * Held here rather than on the server for the same reason the run board holds its step
 * descriptions: the set is the server's, the wording is presentation.
 */
export const MOMENT_TEXT: Record<Moment, { label: string; detail: string }> = {
  runStarted: {
    label: 'A run starts',
    detail: 'Somebody pressed Run on this card, so it is being worked on now.',
  },
  pullRequestOpened: {
    label: 'A pull request opens',
    detail: 'The run finished and produced something for a person to look at.',
  },
  pullRequestMerged: {
    label: 'The pull request is merged',
    detail:
      'You pressed Merge on a run and its work is now on the base branch. Usually best left unset: merging closes the linked issue, and the project’s own automation moves the card to Done. Set it only for a board with no such automation.',
  },
  runFailed: {
    label: 'A run fails',
    detail:
      'Usually best left unset. Moving somebody’s card backwards because a machine had a bad minute is worse than leaving it where it was.',
  },
}

export interface BoardSettings {
  owner: string
  projectNumber: number
}

export type StatusMapping = Record<Moment, string | null>

export interface ToolSettings {
  board: BoardSettings
  statusMapping: StatusMapping
}

/** A mapping pointing at a column the board no longer has. */
export interface MissingStatus {
  moment: string
  status: string
}

export interface SettingsView {
  settings: ToolSettings
  /** Where the settings are stored, so the file is findable without documentation. */
  filePath: string
  /** The column names this board offers. Empty when the board could not be read. */
  availableStatuses: string[]
  /** Why the board could not be read, in words meant for a person. Null when it could. */
  boardError: string | null
  missingStatuses: MissingStatus[]
}

export const fetchSettings = (signal?: AbortSignal) =>
  request<SettingsView>('/api/settings', { signal })

export const saveSettings = (settings: ToolSettings, signal?: AbortSignal) =>
  putJson<SettingsView>('/api/settings', settings, signal)
