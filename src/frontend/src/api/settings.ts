/**
 * Settings, as the API serves them.
 *
 * These types mirror the C# in KnowledgeNetworkCode.Orchestration.Settings.
 */
import { request, putJson } from './http'
import type { ValueSource } from './runs'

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

export type StatusMapping = Record<Moment, string | null>

/**
 * How a project is shown: its owner and board title with the number, or its owner and number when
 * the title cannot be read. The title is only shown, never stored.
 */
export const projectName = (owner: string, number: number, title: string | null | undefined) =>
  title?.trim() ? `${owner} / ${title.trim()} (#${number})` : `${owner} #${number}`

export interface ComputerSettings {
  /** The computer's name, which is the host name when it sets none. */
  name: string
  /** The local checkouts this computer serves, each holding one project. */
  homeRepositories: string[]
  /** The branches this computer reads each checkout's shared file from. */
  pickedBranches: { path: string; branch: string }[]
}

export interface RunSettings {
  /** How many runs may be under way at once; the server refuses anything below 1. */
  runsAtOnce: number
  /** Silent minutes before a step says so; 0 turns the note off. */
  silenceNoteMinutes: number
  /** Silent minutes before a step is stopped; 0 turns the stop off. */
  silenceStopMinutes: number
  /** Days an ended run keeps its working copy; 0 never releases it. */
  releaseEndedRunsAfterDays: number
}

export interface JudgeSettings {
  /** Minutes a session may run before it is stopped and recorded as not run; 1 or more. */
  timeLimitMinutes: number
}

export interface HarnessSettings {
  /** Each agent's compaction point in tokens; 0 is the agent's own. */
  compactAt: Record<string, number>
}

export interface ChatSettings {
  /** The agent every new chat uses, or null when none is chosen. */
  agent: string | null
  /** The model every new chat uses, or null when none is chosen. */
  model: string | null
  /** The effort level a Claude Code chat sends, or null for the agent's own default. */
  effort: string | null
}

/** The points the Settings page and the Run choices offer, in tokens. 0, Auto, is separate. */
export const COMPACTION_POINTS = [100_000, 200_000, 400_000, 600_000, 1_000_000] as const

/** A point as a person reads it: 0 is Auto, 100000 is "100k", 1000000 is "1M". */
export const compactionName = (point: number) =>
  point === 0 ? 'Auto' : point % 1_000_000 === 0 ? `${point / 1_000_000}M` : `${point / 1_000}k`

/** The key a harness's saved point is stored under, matched to an agent name ignoring case. */
export const harnessKeyFor = (points: Record<string, number>, agent: string) =>
  Object.keys(points).find((name) => name.toLowerCase() === agent.toLowerCase())

/** A harness's saved point, matched to an agent name ignoring case; 0 when it has none. */
export const harnessPointFor = (points: Record<string, number>, agent: string) => {
  const key = harnessKeyFor(points, agent)

  return key === undefined ? 0 : points[key]
}

export interface ToolSettings {
  computer: ComputerSettings
  runs: RunSettings
  judge: JudgeSettings
  harnesses: HarnessSettings
  /** The agent, model and effort level a chat uses. */
  chat: ChatSettings
}

/** Blank and whitespace become unset; the rest is trimmed, as the server stores it. */
const tidy = (value: string | null | undefined) =>
  value === null || value === undefined || value.trim() === '' ? null : value.trim()

/**
 * The settings as the page holds them: a server from before the Harnesses section still gives the
 * page an empty map. The saved view and the draft both go through this, so the unsaved-changes
 * check never lights for a change nobody made.
 */
export const settled = (settings: ToolSettings): ToolSettings => ({
  ...settings,
  harnesses: {
    compactAt: settings.harnesses?.compactAt ?? {},
  },
  chat: {
    agent: tidy(settings.chat?.agent),
    model: tidy(settings.chat?.model),
    effort: tidy(settings.chat?.effort),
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

/** One value a run will take, and where it came from. */
export interface ProfileValue {
  /** Writer, Reviewer, SecondReviewer, Judge, Level, ReviewRounds, CheckFixes or ConflictRounds. */
  key: string
  /** The value runs here will take, or null for a role the tool chooses automatically. */
  value: string | null
  source: ValueSource
}

/** A key a profile holds that this version does not read. */
export interface UnreadProfileKey {
  key: string
  file: string
}

/** One project's active profile and how a run there goes. */
export interface ProjectProfile {
  path: string
  key: string | null
  owner: string | null
  number: number | null
  repository: string | null
  repositoryProblem: string | null
  activeProfile: string | null
  /** "your choice", "your default", "the team's default" or "the tool's default". */
  activeProfileFrom: string
  fallback: string | null
  profiles: string[]
  values: ProfileValue[]
  /** Why this project could not be read, in place of its rows. */
  problem: string | null
  /** The no-GitHub-repository sentence, when there is one. */
  notice: string | null
  unread: UnreadProfileKey[]
  profileName: string | null
  profileRepository: string | null
  profileCommit: string | null
  /** Whether the profile the rows show is one of the person's own run profiles. */
  profileIsOwn: boolean
  personalFile: string | null
  /** Whether the page offers a switch, which needs a key and a GitHub repository. */
  canSwitch: boolean
}

/** One project: its checkout, its shared file, and what reading them gave. */
export interface ProjectView {
  path: string
  /** The shared file this project's board comes from, named as the page shows it. */
  sharedFile: string
  /** "owner #number", or null when this project has no key: no board, or left out for a clash. */
  key: string | null
  /** The board owner, or null when the shared file names no board. */
  owner: string | null
  /** The project number, or null when the shared file names no board. */
  number: number | null
  /** The board's title, or null when it could not be read or is blank. */
  title: string | null
  /** owner/name from the checkout's origin remote, or null when it has none. */
  repository: string | null
  /** Why there is no repository, in words meant for a person. */
  repositoryProblem: string | null
  /** Why there is no board, or why it could not be read. Null when it was read. */
  boardError: string | null
  /** The column names this board offers. Empty when the board could not be read. */
  availableStatuses: string[]
  /** Mappings pointing at a column this board no longer has. */
  missingStatuses: MissingStatus[]
  /** The board's mapping, as committed. */
  statusMapping: StatusMapping | null
  /** The same-board sentence when this project is left out, otherwise null. */
  clash: string | null
  /** The picked branch, else the copy's default branch, else null. */
  branch: string | null
  /** The repository's default branch, or null before GitHub has answered. */
  defaultBranch: string | null
  /** The commit the shared file was read at, or null. */
  commit: string | null
  /** "GitHub" or "Checkout". */
  readFrom: string | null
  /** When the copy was read, or null when the board came from the checkout. */
  readAt: string | null
  /** Why the last read failed, or why the checkout is being read instead. */
  readProblem: string | null
  /** This project's active profile and how a run there goes, or null when it has no key. */
  profile: ProjectProfile | null
}

/** The branches of one project's repository, the default branch first when it matches. */
export interface BranchList {
  defaultBranch: string | null
  branches: string[]
  more: boolean
}

/** A value in a file that has no effect, with the file it sits in. */
export interface IgnoredValue {
  key: string
  file: string
  why: string
}

/** One board from the old settings file, ready to commit into a project's shared file. */
export interface OldBoardEntry {
  /** "Owner #Number", for the heading. */
  board: string
  /** The text of a .kncode/settings.json holding this board and its mapping. */
  settingsText: string
  /** The listed project that should hold it, or null when none can. */
  projectPath: string | null
  /** What to do when there is no project to hold it. */
  advice: string | null
}

export interface SettingsView {
  settings: ToolSettings
  /** Where this person's settings are stored, so the file is findable without documentation. */
  userFilePath: string
  /** Where this computer's settings are stored, for the same reason. */
  computerFilePath: string
  /** What was read of each project, in the order the computer lists them. */
  projects: ProjectView[]
  /** Values in a file that have no effect, with the file each sits in. */
  ignored: IgnoredValue[]
  /** The old file's boards, each waiting to be committed into a project. */
  oldBoards: OldBoardEntry[]
  /** The review levels, in the order of the table. */
  levels: ReviewLevel[]
}

export const fetchSettings = (signal?: AbortSignal) =>
  request<SettingsView>('/api/settings', { signal })

export const saveSettings = (settings: ToolSettings, signal?: AbortSignal) =>
  putJson<SettingsView>('/api/settings', settings, signal)

/** The branches of a listed checkout's repository, narrowed by a search text. */
export const fetchBranches = (path: string, query: string, signal?: AbortSignal) => {
  const search = new URLSearchParams({ path, query })
  return request<BranchList>(`/api/settings/branches?${search.toString()}`, { signal })
}

const profilePath = (owner: string, number: number) =>
  `/api/projects/${encodeURIComponent(owner)}/${number}`

/** One project's active profile and how a run there goes, without reading the board again. */
export const fetchProjectProfile = (owner: string, number: number, signal?: AbortSignal) =>
  request<ProjectProfile>(profilePath(owner, number), { signal })

/** Switches one project's active profile at once. */
export const setActiveProfile = (
  owner: string,
  number: number,
  name: string,
  signal?: AbortSignal,
) =>
  putJson<ProjectProfile>(`${profilePath(owner, number)}/active-profile`, { name }, signal)

/** Removes the person's choice, so the team's default applies again. */
export const clearActiveProfile = (owner: string, number: number, signal?: AbortSignal) =>
  request<ProjectProfile>(`${profilePath(owner, number)}/active-profile`, {
    method: 'DELETE',
    signal,
  })

