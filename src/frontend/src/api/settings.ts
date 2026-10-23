/**
 * Settings, as the API serves them.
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

/** One listed board and the column names a run writes on it. */
export interface BoardEntry {
  board: BoardSettings
  statusMapping: StatusMapping
}

/** A listed board with nothing filled in yet. The keys are in the order the server writes them. */
export const newBoardEntry = (): BoardEntry => ({
  board: { owner: '', projectNumber: 0 },
  statusMapping: {
    runStarted: null,
    pullRequestOpened: null,
    pullRequestMerged: null,
    runFailed: null,
  },
})

/** Whether two boards are the same project, compared as the server compares them. */
export const sameBoard = (a: BoardSettings, b: BoardSettings) =>
  a.projectNumber === b.projectNumber &&
  a.owner.trim().toLowerCase() === b.owner.trim().toLowerCase()

export interface RunSettings {
  /** How many runs may be under way at once; the server refuses anything below 1. */
  runsAtOnce: number
  /** Silent minutes before a step says so; 0 turns the note off. */
  silenceNoteMinutes: number
  /** Silent minutes before a step is stopped; 0 turns the stop off. */
  silenceStopMinutes: number
  /** Rounds of review before a run asks the person; 1 or more. A run keeps the value it started with. */
  reviewRounds: number
  /** The review level a new run starts at unless the person picks another. */
  level: string
  /** Fixes a failing Check gets before a run asks the person; 1 or more. */
  checkFixes: number
  /** Tries at a merge conflict before Land asks the person; 1 or more. */
  conflictRounds: number
}

export interface JudgeSettings {
  /** The agent that reads each run at fixed moments (ADR-014); empty is off. */
  agent: string
  /** The model that agent runs with; empty or null is the agent's configured model. */
  model: string | null
  /** The effort that agent runs with; empty or null is the agent's configured effort. */
  effort: string | null
  /** Minutes a session may run before it is stopped and recorded as not run; 1 or more. */
  timeLimitMinutes: number
}

export interface ToolSettings {
  /** The boards runs start from, in the order listed; the first is the one read when none is picked. */
  boards: BoardEntry[]
  runs: RunSettings
  judge: JudgeSettings
}

/**
 * The settings as the page holds them: a judge agent or model the server sends as null is empty,
 * which means the same. The saved view and the draft both go through this, so the unsaved-changes
 * check never lights for a change nobody made, and the page always sends empty, never null.
 */
export const settled = (settings: ToolSettings): ToolSettings => ({
  ...settings,
  judge: {
    ...settings.judge,
    agent: settings.judge.agent ?? '',
    model: settings.judge.model ?? '',
    effort: settings.judge.effort ?? '',
  },
})

/** A mapping pointing at a column the board no longer has. */
export interface MissingStatus {
  moment: string
  status: string
}

/** One review level as the server describes it (ADR-013 §3). The server owns the wording. */
export interface ReviewLevel {
  name: string
  /** One line, shown beside the name. */
  description: string
  /** What the second reviewer does here, or null when it never runs. */
  secondReviewer: string | null
  /** Whether the pick offers it now. */
  offered: boolean
}

/** What reading one listed board gave. */
export interface BoardRead {
  /** The column names this board offers. Empty when the board could not be read. */
  availableStatuses: string[]
  /** Why the board could not be read, in words meant for a person. Null when it could. */
  boardError: string | null
  missingStatuses: MissingStatus[]
}

export interface SettingsView {
  settings: ToolSettings
  /** Where the settings are stored, so the file is findable without documentation. */
  filePath: string
  /** What was read of each saved board, in the order of `settings.boards`. */
  boards: BoardRead[]
  /** The review levels, in the order of the table. */
  levels: ReviewLevel[]
}

export const fetchSettings = (signal?: AbortSignal) =>
  request<SettingsView>('/api/settings', { signal })

export const saveSettings = (settings: ToolSettings, signal?: AbortSignal) =>
  putJson<SettingsView>('/api/settings', settings, signal)
