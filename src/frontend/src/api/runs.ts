/**
 * Runs, as the API serves them.
 *
 * A run is one attempt at one card on this machine. It is execution history and emphatically not
 * task state: GitHub owns what needs doing and whether it is done, and nothing here is allowed to
 * become a second copy of that. The two boards are separate for exactly this reason.
 *
 * These types mirror the C# records in KnowledgeNetwork.Orchestration.Runs.
 */
import { request, postJson, ApiError } from './http'

/**
 * The kinds of step in the default list, in order — which are the run board's columns.
 *
 * A run is placed by the kind of the step it is at, never by that step's name, because a name is
 * only a label. The board learns about kinds outside the default list later.
 */
export const RUN_STEPS = ['Prepare', 'Plan', 'Edit', 'Check', 'Land'] as const

export type RunColumn = (typeof RUN_STEPS)[number]

/** A step's name: a label a person sees, which two steps in one run may share. */
export type RunStepName = string

/**
 * The fixed kind of a step — what it is, as opposed to the label a person sees.
 *
 * Added by ADR-004. This is the word the engine dispatches on.
 */
export type RunStepKind = 'Prepare' | 'Plan' | 'Edit' | 'Check' | 'Review' | 'Approve' | 'Land'

/** Who does a step. The tool's steps are deterministic git and GitHub calls; the agent's edit files. */
export type RunPerformer = 'Tool' | 'Agent'

export type RunStepState = 'Waiting' | 'Running' | 'Succeeded' | 'Failed' | 'Skipped'

export type RunState = 'Working' | 'Idle' | 'Failed' | 'Finished'

/**
 * Which steps belong to the tool and which to the agent.
 *
 * A property of the step rather than of the run, which is why the run board can say it once on a
 * column heading instead of repeating it on every card.
 */
export const STEP_PERFORMER: Record<RunColumn, RunPerformer> = {
  Prepare: 'Tool',
  Plan: 'Agent',
  Edit: 'Agent',
  Check: 'Agent',
  Land: 'Tool',
}

/** What each step is for, in the fewest words that are still true. */
export const STEP_PURPOSE: Record<RunColumn, string> = {
  Prepare: 'a working copy and a branch',
  Plan: 'a plan, and nothing else',
  Edit: 'the edits the card asked for',
  Check: 'a build and tests that pass',
  Land: 'a pull request, and the card moved',
}

export interface RunStep {
  name: RunStepName
  kind: RunStepKind
  performer: RunPerformer
  state: RunStepState
  startedAt: string | null
  finishedAt: string | null
  /** One sentence: what this step did, or why it could not. Never raw output. */
  detail: string | null
  /** The commit this step ended on, once it has written one. */
  commit: string | null
  /** The agent's own id for this conversation, when an agent performed this step. */
  sessionId: string | null
  durationSeconds: number | null
}

export interface Run {
  id: string
  repository: string
  cardNumber: number | null
  cardTitle: string
  cardUrl: string | null
  itemId: string | null
  startedAt: string
  steps: RunStep[]
  /** The branch this run works on. Known once prepare has succeeded. */
  branch: string | null
  /** Where the working copy is on disk. */
  directory: string | null
  /** The branch the run was cut from, which is what its pull request asks to merge into. */
  baseBranch: string | null
  baseCommit: string | null
  /**
   * The pull request landing opened. Null is an ordinary answer rather than a missing one: a run
   * that correctly produced no changes finishes without one, and says so in its landing step.
   */
  pullRequestNumber: number | null
  pullRequestUrl: string | null
  /** The name of the first step that has not succeeded. The board places a run by that step's kind. */
  currentStep: RunStepName | null
  state: RunState
  finishedAt: string | null
}

export interface StartRunRequest {
  repository: string
  cardNumber: number | null
  cardTitle: string
  cardUrl: string | null
  itemId: string | null
}

export { ApiError as RunError }

export const fetchRuns = (signal?: AbortSignal) => request<Run[]>('/api/runs', { signal })

export const startRun = (body: StartRunRequest, signal?: AbortSignal) =>
  postJson<Run>('/api/runs', body, signal)

export const discardRun = (id: string, signal?: AbortSignal) =>
  request<void>(`/api/runs/${id}`, { method: 'DELETE', signal })
