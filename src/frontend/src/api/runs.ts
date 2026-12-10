/**
 * Runs, as the API serves them.
 *
 * A run is one attempt at one card on this machine. It is execution history and emphatically not
 * task state.
 *
 * These types mirror the C# records in KnowledgeNetworkCode.Orchestration.Runs.
 */
import { request, postJson, ApiError } from './http'

/**
 * The run board's five fixed columns, in order — and the order a run moves through them.
 *
 * A stage says only where a run is drawn; it never decides what runs next, which the engine still
 * decides by a step's kind alone.
 */
export const STAGES = ['Plan', 'PlanReview', 'Implementation', 'Review', 'Delivery'] as const

export type RunStage = (typeof STAGES)[number]

export type RunColumn = RunStage

/** A step's name: a label a person sees, which two steps in one run may share. */
export type RunStepName = string

/**
 * The fixed kind of a step — what it is, as opposed to the label a person sees.
 *
 * Added by ADR-004. This is the word the engine dispatches on.
 */
export type RunStepKind = 'Prepare' | 'Plan' | 'Edit' | 'Check' | 'Review' | 'Approve' | 'Land'

/**
 * Where a step came from.
 *
 * Added by ADR-009 §6. `Workflow` is a step copied from the workflow when the run started — the
 * default; the others are steps a loop inserted. `LandLoop` is a Resolve, the Check after it, a Fix
 * answering that Check, a Review of the Land loop's change, or the Decide pause of the Land loop.
 * `LockedFiles` is the decision the tool
 * inserts when locked files a step changed are still unanswered; each file is answered Allow or Drop
 * beside the pause's own choice (ADR-010, addendum of 2026-10-13). Never null.
 */
export type RunStepOrigin =
  | 'Workflow'
  | 'ReviewLoop'
  | 'LandLoop'
  | 'LockedFiles'
  | 'ConflictJudge'
  | 'OutsideCard'

/**
 * Who does a step. The tool's steps are deterministic git and GitHub calls; the agent's edit
 * files; a person's is the gate the run waits at, which only an answer moves.
 */
export type RunPerformer = 'Tool' | 'Agent' | 'Person'

/**
 * How far one step has got (docs/STEP_MOVES_SPEC.md §1). `FixRequested` is a Check that said FAIL
 * or BLOCKED and the run moved past: a Fix and another Check follow, or, once its loop has no
 * rounds left or it was BLOCKED, a Decide pause. The run has moved past it and it never fails the
 * run, but it found a broken change or a machine block, so it is not drawn as succeeded.
 * `Interrupted` is a step cut off from outside: the tool stopping, the agent silent too long, or
 * the account's allowance running out. `Cancelled` is one a person ended on purpose: neither says
 * anything is wrong with the work, so neither is drawn as a failure. A `Waiting` step of an ended
 * run is drawn as skipped; nothing stores that.
 */
export type RunStepState =
  | 'Waiting'
  | 'Running'
  | 'Succeeded'
  | 'FixRequested'
  | 'Failed'
  | 'Interrupted'
  | 'Cancelled'
  | 'Paused'

/**
 * What a whole run amounts to. `Queued` is a run that is stored and whose Prepare has not begun:
 * it waits for a place (#200), and the board draws it under "Waiting to start", not in a column.
 * `Paused` is a run resting at a decision: still live and not ended, with a Resume and a Cancel.
 */
export type RunState =
  | 'Working'
  | 'Idle'
  | 'Failed'
  | 'Finished'
  | 'Cancelled'
  | 'Interrupted'
  | 'Paused'
  | 'Queued'

/**
 * A step's state as the page draws it: its own, except that a `Waiting` step of a run that has
 * ended — failed, interrupted or cancelled — is drawn as `Skipped`. Nothing stores that word
 * (ADR-009 §7); it is worked out here from the run's state.
 */
export type DrawnStepState = RunStepState | 'Skipped'

/** Whether a run has ended without finishing: failed, interrupted or cancelled. */
export const endedUnfinished = (state: RunState) =>
  state === 'Failed' || state === 'Interrupted' || state === 'Cancelled'

/** Whether a run has come to rest, finished or not (`RunState.IsEnded` on the server). */
export const ended = (state: RunState) => endedUnfinished(state) || state === 'Finished'

export const drawnState = (runState: RunState, step: RunStep): DrawnStepState =>
  step.state === 'Waiting' && endedUnfinished(runState) ? 'Skipped' : step.state

/** The heading word for each column. */
export const STAGE_LABEL: Record<RunStage, string> = {
  Plan: 'plan',
  PlanReview: 'plan-review',
  Implementation: 'implementation',
  Review: 'review',
  Delivery: 'delivery',
}

/** What each stage is for, in the fewest words that are still true. */
export const STAGE_PURPOSE: Record<RunStage, string> = {
  Plan: 'a working copy, and a plan',
  PlanReview: 'the plan judged before any code is written',
  Implementation: 'the edits the card asked for, built and tested',
  Review: 'the result judged, and fixed where it fell short',
  Delivery: 'the work published: a pull request, and the card moved',
}

export interface RunStep {
  /** This step's lasting identity in the run, which a judge session names as `stepId`. */
  id: number
  name: RunStepName
  kind: RunStepKind
  performer: RunPerformer
  stage: RunStage
  /**
   * The registry name of the agent that performed this step — `claude` or `opencode` — when the
   * step named its own. Null means the run's default, `Run.agent`; the board resolves it before
   * showing. Added by ADR-006, alongside `model`.
   */
  agent: string | null
  /** The model this step asked for, when it named its own. Null means the configured one. */
  model: string | null
  /**
   * The point this step compacts at, chosen for its role when the run started: 0 is Auto, a
   * positive number is a token count, and null leaves the harness's setting to decide.
   */
  compactAt: number | null
  /**
   * On a Review, the most Fix steps its loop may insert (ADR-008). Null means the step starts no
   * loop, which is every other step and every run stored before the loop existed.
   */
  maxFixes: number | null
  /** Where the step came from: the workflow's list, or one of the loops (ADR-009 §6). Never null. */
  origin: RunStepOrigin
  round: number | null
  /** What a Check step said: Pass, Fail or Blocked. Null for every other step and a Check that said none. */
  checkVerdict: 'Pass' | 'Fail' | 'Blocked' | null
  /**
   * What a Review step's reviewer pressed (ADR-010 §7). Null for every other step, a review that
   * gave none, and every step stored before #251.
   */
  reviewVerdict: 'Pass' | 'Minor' | 'Revise' | null
  /** Which reviewer this Review step is. Null means the journey reviewer (ADR-013 §4). */
  reviewerRole: 'Journey' | 'Second' | null
  /** Which part of its block this step belongs to (ADR-013 §4). A reviewer exists only beside a block. */
  blockPart: 'Tests' | 'Reviews' | null
  /**
   * What the agent actually ran with, once it has performed this step. Null for a tool step, a
   * step not yet run, and every step stored before this was recorded.
   */
  ranWith: StepRanWith | null
  state: RunStepState
  /** How many times the step has been started: 1 until a retry (#74). */
  attempt: number
  /**
   * The commit the working copy stood at when the current attempt started: where a retry goes
   * back to. Null for Prepare, a person's step, and a step that never started. Not shown yet.
   */
  startCommit: string | null
  startedAt: string | null
  finishedAt: string | null
  /** One sentence: what this step did, or why it could not. Never raw output. */
  detail: string | null
  /** What a person's step was asking when it was cancelled, which a retry puts back as `detail`. Not shown. */
  askedWhenCancelled: string | null
  /** The commit this step ended on, once it has written one. */
  commit: string | null
  /**
   * The answer a person gave at this decision, or null on every other step and on a decision not
   * yet answered. `Decision` on the server.
   */
  decision: DecideAnswer | null
  /** The agent's own id for this conversation, when an agent performed this step. */
  sessionId: string | null
  /** When a person released the queue this step's allowance interruption held. Not shown yet. */
  queueReleasedAt: string | null
  /** Everything this decision asks the person about; null on a decision with only its own reason. */
  concerns: RunPauseConcern[] | null
  durationSeconds: number | null
}

export type PauseConcernKind = 'LoopReason' | 'ReviewerQuestion' | 'JudgeQuestion' | 'LockedFiles' | 'OutsideCard'

/** One thing a pause asks the person about, with its own lasting id. */
export interface RunPauseConcern {
  id: string
  kind: PauseConcernKind
  sentence: string
  /** What the judge saw, on a judge's question; null on every other kind. */
  seen: string | null
  reason: string | null
  session: number | null
  place: number | null
  /** The locked file this concern holds, on a locked-file concern; null on every other kind. */
  file: string | null
  /** The card's version an outside-card concern asks about; null on every other kind. */
  cardVersion: string | null
  /** The card's text an outside-card concern asks about; null on every other kind. */
  cardText: string | null
  /** Whether an earlier Allow no longer applies to this file. */
  earlierAllowNoLongerApplies: boolean
  /** This file's Allow or Drop once answered; null while it waits. */
  answer: DecideAnswer | null
  /** What the judge found the last answer left unanswered, on a question asked again; null otherwise. */
  missing: string | null
}

/** What an agent step actually ran with, recorded when the step ends. */
export interface StepRanWith {
  /** The agent program and its version, as `claude-code 2.1.269`. */
  program: string
  /** The model the agent said it was running, when it started far enough to say. */
  model: string | null
  /** How hard the model was told to work — Claude Code's effort, opencode's variant — when set. */
  effort: string | null
}

/** One decision a loop stopped a run at. Mirrors the backend's `PauseFacts`. */
export interface RunPause {
  position: number
  loop: RunStepOrigin
  round: number | null
  reason: string
  choices: DecideAnswer[]
  waiting: boolean
  answer: DecideAnswer | null
  /** What continue anyway would end here and what comes next; null when it would not be taken. */
  ifContinuedWithoutResolution: string | null
  /** Every concern this pause asks about, each with its own id. */
  concerns: RunPauseConcern[]
}

export interface Run {
  id: string
  repository: string
  /**
   * The run's default agent, `claude` or `opencode`. A step that names its own overrides it; see
   * ADR-006. It is what a step with no agent of its own was performed by.
   */
  agent: string
  /** The review level the run keeps for its life (ADR-013 §3). */
  level: string
  /** Who judges this run, or null when it has no judge (ADR-014 §1). */
  judge: { agent: string; model: string | null } | null
  cardNumber: number | null
  cardTitle: string
  cardUrl: string | null
  itemId: string | null
  /**
   * The board column Discard puts the card back in (`Run.StartedFromStatus` on the server says
   * which). Null for a run stored before the column was recorded, and then Discard moves no card.
   */
  startedFromStatus: string | null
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
  /** The name of the first step that has not succeeded. */
  currentStep: RunStepName | null
  /**
   * Where this run sits, as a zero-based index into `steps`: the first step that has not
   * succeeded. Null once every step has — the board then places the run by its last step's stage.
   */
  currentPosition: number | null
  /** Every decision a loop stopped this run at, in order. */
  pauses: RunPause[]
  state: RunState
  finishedAt: string | null
}

export interface StartRunRequest {
  repository: string
  cardNumber: number | null
  cardTitle: string
  cardUrl: string | null
  itemId: string | null
  /** The board the card was started from, which finds its project's profile. */
  boardOwner?: string | null
  boardNumber?: number | null
  /** The board column the card sat in when the run started, for Discard to put it back. */
  startedFromStatus?: string | null
  /** A profile, the person's own or the team's, for this run only. Omitted means the person's default profile. */
  profile?: string
  /** The agent for every agent step but a Review. Omitted means the profile's, else the default. */
  agent?: string
  /** The model `agent` runs with. Omitted means that agent's default. */
  model?: string
  /** The effort `agent` runs with. Omitted means that agent's configured effort. */
  effort?: string
  /** `agent`'s compaction point: omitted is the harness's setting, 0 is Auto, else 100k–1M tokens. */
  compactAt?: number
  /** The review level for this run. Omitted means the default in Settings. */
  level?: string
  /**
   * The agent for every Review step. Omitted means the other agent when it is available, and
   * `agent` when it is not; the server applies the same rule the board preselects with.
   */
  reviewer?: string
  /** The model `reviewer` runs with. Omitted means that agent's default. */
  reviewerModel?: string
  /** The effort `reviewer` runs with. Omitted means that agent's configured effort. */
  reviewerEffort?: string
  /** `reviewer`'s compaction point: omitted is the harness's setting, 0 is Auto, else 100k–1M tokens. */
  reviewerCompactAt?: number
  /**
   * The agent for the second reviewer. Omitted means one is preselected on a model other than the
   * writer's and the reviewer's, when one can run (ADR-013 §4).
   */
  secondReviewer?: string
  /** The model `secondReviewer` runs with. Omitted means that agent's default. */
  secondReviewerModel?: string
  /** The effort `secondReviewer` runs with. Omitted means that agent's configured effort. */
  secondReviewerEffort?: string
  /** `secondReviewer`'s compaction point: omitted is the harness's setting, 0 is Auto, else 100k–1M tokens. */
  secondReviewerCompactAt?: number
}

/**
 * One step's words, as the run page reads them: which step, and what its file says.
 *
 * Read from the commit that sealed the file (ADR-007), never from the working copy. A step with
 * no words is left out of the list rather than returned empty.
 */
export interface StepWords {
  /** Zero-based position in `Run.steps`; two steps can share a name. */
  position: number
  name: RunStepName
  words: string
}

/** Newest first, so "the most recent run" is simply the first element. */
export const mostRecentFirst = (runs: Run[]) =>
  [...runs].sort((a, b) => new Date(b.startedAt).getTime() - new Date(a.startedAt).getTime())

/** The run a card stands on: the newest, cancelled runs included, since they stay on the card. */
export const shownRun = (runs: Run[]) => mostRecentFirst(runs).at(0)

/**
 * The position of the gate the run waits at, as the engine itself decides it
 * (`RunCoordinator.WaitingAt`): the step the run has actually reached, a person's, and still
 * waiting. Every step starts waiting, so the moment it began is what keeps a gate the run has not
 * walked to yet from opening its box early.
 */
export const gateOf = (run: Run): number | null => {
  const at = run.currentPosition
  const step = at === null ? undefined : run.steps[at]

  return at !== null &&
    step?.performer === 'Person' &&
    step.state === 'Waiting' &&
    step.startedAt !== null
    ? at
    : null
}

/**
 * The server's own rule (`RunCancelling.Uncancellable`): any run not ended whose last step has not
 * started. That includes a paused run and one stuck between steps (C4), which Discard refuses.
 */
export const cancellable = (run: Run) => !ended(run.state) && run.steps.at(-1)?.state === 'Waiting'

/**
 * Whether the page offers Cancel. A run waiting at a decision is left out: a decision offers exactly
 * its three choices, and a person who wants to cancel pauses first (D4, D8). A closed card cannot
 * answer, so it offers `cancellable` instead.
 */
export const canCancel = (run: Run) => {
  if (!cancellable(run)) return false

  const gate = gateOf(run)
  return gate === null || !run.pauses.some((pause) => pause.position === gate)
}

/**
 * Whether a cancel waits while GitHub can't be reached: a paused run, or one waiting at a gate, has
 * no agent going, and its cancel closes its draft on GitHub. A going run stays cancellable.
 */
export const cancelWaitsOffline = (run: Run) => run.state === 'Paused' || run.state === 'Idle'

/**
 * The server's rule (`RunCoordinator.RetryAsync`), as far as the run's record can say it: ended
 * unfinished, at a step past Prepare, with a working copy, and a step that began recorded where it
 * began (#190). Whether the copy is still on disk only the server knows, so its refusal is the last
 * word; the page never works out the starting point.
 */
export const canRetry = (run: Run) => {
  const step = run.currentPosition === null ? undefined : run.steps[run.currentPosition]
  const began = step !== undefined && step.performer !== 'Person' && step.startedAt !== null

  return (
    endedUnfinished(run.state) &&
    Boolean(run.directory) &&
    step !== undefined &&
    step.kind !== 'Prepare' &&
    !(began && !step.startCommit)
  )
}

/** The server's rule (`RunCoordinator.ResumeAsync`): only a paused run is resumed. */
export const canResume = (run: Run) => run.state === 'Paused'

/** The server refuses to discard a run that has not come to rest; Cancel comes first. */
export const canDiscard = (run: Run) => ended(run.state)

/** The server's rule: only another run of the card still under way keeps the card put. */
export const cardHeldByOtherRun = (run: Run, runs: Run[]) =>
  run.itemId !== null &&
  runs.some((other) => other.id !== run.id && other.itemId === run.itemId && !ended(other.state))

export { ApiError as RunError }

export const fetchRuns = (signal?: AbortSignal) => request<Run[]>('/api/runs', { signal })

export const startRun = (body: StartRunRequest, signal?: AbortSignal) =>
  postJson<Run>('/api/runs', body, signal)

/**
 * `localOnly` forgets the run on this computer and leaves its pull request, branch and card on
 * GitHub as they are, which is what a done card's leftover run wants.
 */
export const discardRun = (id: string, { localOnly = false, signal }: { localOnly?: boolean; signal?: AbortSignal } = {}) =>
  request<void>(`/api/runs/${id}${localOnly ? '?localOnly=true' : ''}`, { method: 'DELETE', signal })

/**
 * Cancels a run that is working, or waiting at a person's step.
 *
 * Answers once the agent has been ended and the cancel recorded, with the run as it now stands. When
 * the run was in the middle of slow work, the server answers 202 with `{ detail }` instead: the
 * cancel is being finished in the background, and the page shows the sentence and keeps the run's
 * Cancel disabled until the polled run has ended. A run that has ended, or has started publishing,
 * comes back as an ordinary {@link ApiError} carrying the server's sentence.
 */
export const cancelRun = (id: string, signal?: AbortSignal) =>
  request<Run | { detail: string }>(`/api/runs/${id}/cancel`, { method: 'POST', signal })

/**
 * Retries an ended run from the step that ended it. A refusal is an {@link ApiError} carrying the
 * server's sentence.
 */
export const retryRun = (id: string, signal?: AbortSignal) =>
  request<Run>(`/api/runs/${id}/retry`, { method: 'POST', signal })

/**
 * Resumes a paused run: the decision goes back to waiting, with its three choices. A refusal is an
 * {@link ApiError} carrying the server's sentence.
 */
export const resumeRun = (id: string, signal?: AbortSignal) =>
  request<Run>(`/api/runs/${id}/resume`, { method: 'POST', signal })

/**
 * Merges the run's pull request.
 *
 * The one action a person takes to end a run rather than watch it. On success the run is gone, so
 * there is nothing to return: the server answers with no content because there is no run left to
 * draw. A refusal comes back as an ordinary {@link ApiError} carrying the server's sentence.
 */
export const mergeRun = (id: string, signal?: AbortSignal) =>
  request<{ notice?: string } | undefined>(`/api/runs/${id}/merge`, { method: 'POST', signal })
    .then((answer) => answer ?? {})

/**
 * The run's steps that have words — the plan, the reviews — each read from the commit that sealed
 * its file.
 *
 * The material the page shows beside a waiting step, and the only caller that asks for it.
 */
export const fetchRunWords = (id: string, signal?: AbortSignal) =>
  request<StepWords[]>(`/api/runs/${id}/words`, { signal })

/** When a conflict judge session runs (ADR-014 §2). */
export type JudgeMoment = 'AfterRound' | 'BeforeLand' | 'AfterSuccess' | 'AfterFailure' | 'AfterAnswer'

/** How a conflict judge session ended. Null while it is still running. */
export type JudgeSessionOutcome = 'Done' | 'DidNotRun' | 'Dropped'

/** One situation a session named, or one the tool wrote into its file. */
export interface JudgeSituation {
  criterion: string
  proposedName: string | null
  seen: string
  evidence: string
  writtenBy: 'judge' | 'tool'
  asked: boolean
  question: string | null
  /** The concern a `still_open` press names, with `seen` holding what is missing; null otherwise. */
  stillOpen: string | null
}

/** What an agent reported spending, as a judge session records it. */
export interface AgentUsage {
  inputTokens: number | null
  outputTokens: number | null
  cacheReadTokens: number | null
  cacheWriteTokens: number | null
  reasoningTokens: number | null
  /** A .NET `TimeSpan`, served as text such as `"00:00:01.5000000"`. */
  modelTime: string | null
}

/** One conflict judge session, as the run page reads it. */
export interface JudgeSession {
  runId: string
  number: number
  moment: JudgeMoment
  loop: RunStepOrigin | null
  round: number | null
  /** The `id` of the step the session followed. */
  stepId: number
  stepAttempt: number
  startedAt: string
  finishedAt: string | null
  agent: string
  model: string | null
  effort: string | null
  outcome: JudgeSessionOutcome | null
  situations: JudgeSituation[]
  filesLeft: string[]
  filesPutBack: string[]
  turns: number | null
  durationMs: number | null
  sizeInDollars: number | null
  usage: AgentUsage | null
}

/** The run's conflict judge sessions, oldest first. */
export const fetchJudgeSessions = (id: string, signal?: AbortSignal) =>
  request<JudgeSession[]>(`/api/runs/${id}/judge-sessions`, { signal })

/** What one agent step attempt spent, as the run's spend address serves it. */
export interface AttemptSpend {
  /** The `id` of the step this attempt belongs to. */
  stepId: number
  attempt: number
  outcome: string
  finishedAt: string
  model: string | null
  /** Null when the row holds none, never zero. */
  durationMs: number | null
  /** Null when the row holds none, never zero. */
  turns: number | null
  sizeInDollars: number | null
  usage: AgentUsage | null
}

/** What a run's attempts spent, and their totals. */
export interface RunSpend {
  attempts: AttemptSpend[]
  /** Null when no attempt has a figure, rather than zero. */
  sizeInDollars: number | null
  /** Rows with no dollar figure, so the page can say "3 of 9". */
  attemptsWithoutAFigure: number
  durationMs: number | null
  turns: number | null
  usage: AgentUsage | null
}

/** The run's stored spend, one row per attempt, and its totals. */
export const fetchRunSpend = (id: string, signal?: AbortSignal) =>
  request<RunSpend>(`/api/runs/${id}/spend`, { signal })

/**
 * Answers a run waiting at a person's step, and lets it carry on.
 *
 * Accepted rather than returned: the run carries on into agent steps that take minutes, so the
 * page refreshes the run instead of waiting for the answer. A run that is not waiting comes back
 * as an ordinary {@link ApiError} carrying the server's sentence.
 *
 * At a decision (an approve step the tool inserted, recognised by its origin rather than its name)
 * the answer carries which choice it was — continue with feedback, continue without resolution or
 * pause — rather than leaving the server to read the words back. A decision carrying held files takes
 * each file's Allow or Drop beside the choice. An ordinary approve step is answered with words alone.
 */
export const answerRun = (
  id: string,
  words: string,
  answer?: DecideAnswer,
  heldFiles?: HeldFileAnswer[],
  cardAnswer?: 'Allow' | 'Drop',
  signal?: AbortSignal,
) =>
  postJson<Run>(
    `/api/runs/${id}/answer`,
    {
      words,
      answer,
      ...(heldFiles !== undefined && heldFiles.length > 0 ? { heldFiles } : {}),
      ...(cardAnswer !== undefined ? { cardAnswer } : {}),
    },
    signal,
  )

/** One held file's Allow or Drop, sent beside the pause's own choice. */
export interface HeldFileAnswer {
  file: string
  answer: 'Allow' | 'Drop'
}

/** The answers a person may give at a decision. Mirrors the backend's `DecideAnswer`. */
export type DecideAnswer = 'ContinueWithFeedback' | 'ContinueWithoutResolution' | 'Pause' | 'Allow' | 'Drop'

/** The runs waiting to start, and why they wait. Mirrors the backend's `RunQueue`. */
export interface RunQueue {
  /** How many runs may hold a place at once. */
  runsAtOnce: number
  /** How many runs hold a place now: started and not ended, waiting and paused included. */
  working: number
  /**
   * A run ran out of allowance and no person has released the queue since: no waiting run starts,
   * whatever room there is.
   */
  held: boolean
  /** The waiting runs' ids, in the order they will start. */
  waiting: string[]
}

export const fetchRunQueue = (signal?: AbortSignal) =>
  request<RunQueue>('/api/runs/queue', { signal })

/**
 * Releases a held queue, so the waiting runs start. A queue that is not held comes back as an
 * ordinary {@link ApiError} carrying the server's sentence.
 */
export const releaseRunQueue = (signal?: AbortSignal) =>
  request<void>('/api/runs/queue/release', { method: 'POST', signal })

/** Asks the tool to let go of ended runs whose pull request merged or closed on GitHub. */
export const letGoOfRuns = () => request<void>('/api/runs/let-go', { method: 'POST' })

/** The backend's `WorkflowStep`, as far as the preview reads it. */
export interface WorkflowStepApi {
  name: RunStepName
  kind: RunStepKind
  performer: RunPerformer
  /** Null for the run's own agent. */
  agent: string | null
}

export const fetchWorkflow = (signal?: AbortSignal) =>
  request<WorkflowStepApi[]>('/api/workflow', { signal })

/** A step's state as the run block carries it: the pipeline's own word. */
export type RunBlockStepState =
  | 'done'
  | 'running'
  | 'asks'
  | 'paused'
  | 'fix'
  | 'failed'
  | 'next'
  | 'skipped'
  | 'cancelled'

/** One step of a run block. Mirrors the backend's `RunBlockStep`. */
export interface PullRequestRunStep {
  /** The stop's key, the same one the record's stops carry. */
  key: string
  name: RunStepName
  kind: RunStepKind
  state: RunBlockStepState
  /** Which time the name came up in the run, from 1. */
  round?: number
  who?: string
  model?: string
  effort?: string
  sentence?: string
}

export interface PullRequestRunReview {
  verdict?: string
  mustFix?: string[]
}

/** A run's story as its pull request's description carries it (`kn-code-run v1`). */
export interface PullRequestRun {
  v: number
  card?: number
  /** One of the six words the run block uses, when it carries one. */
  state?: string
  /** The GitHub login read when the run started; absent when it could not be read. */
  startedBy?: string
  /** The profile's name; absent when the run has none. */
  profile?: string
  steps: PullRequestRunStep[]
  review?: PullRequestRunReview
  assumptions?: string[]
  /** The pull request it was read from. */
  pullRequest?: number
}

/** The six words a run block uses for a run's state. */
export type RemoteRunState =
  | 'under-way'
  | 'waiting-on-a-person'
  | 'failed'
  | 'cancelled'
  | 'interrupted'
  | 'finished'

/** A run pull request on GitHub, as another computer's board draws it. Mirrors the server's `RemoteRun`. */
export interface RemoteRun {
  /** GitHub's `nameWithOwner` of the repository the pull request is in. */
  repository: string
  /** The card in the branch's name, `run/<n>-...`. */
  card: number
  pullRequest: number
  url: string
  draft: boolean
  closed: boolean
  branch: string
  updatedAt: string
  state: RemoteRunState
  block?: PullRequestRun
}

/** The run block a card's pull request carries, or null when it carries none. */
export const fetchPullRequestRun = (repository: string, number: number, signal?: AbortSignal) =>
  request<PullRequestRun | null>(`/api/board/cards/${repository}/${number}/pull-request-run`, {
    signal,
  }).then((block) => block ?? null)

/**
 * The runs on other computers, read from the run pull requests of these repositories.
 * Read-only: a run has one writer, the computer that ran it.
 */
export const fetchRemoteRuns = (repositories: string[], signal?: AbortSignal) => {
  const search = new URLSearchParams()
  for (const repository of repositories) search.append('repository', repository)

  return request<RemoteRun[]>(`/api/board/remote-runs?${search.toString()}`, { signal })
}

/** Where a run took one of its values from. */
export type ValueSource =
  | 'RunChoices'
  | 'Override'
  | 'OwnProfile'
  | 'Profile'
  | 'ShippedProfile'
  | 'Automatic'

/** One role as the Run choices preselect it. */
export interface PanelRole {
  agent: string
  model: string | null
  effort: string | null
  from: ValueSource
}

/** The values the Run choices preselect, each with its source, or why Start would refuse. */
export interface RunDefaults {
  refusal: string | null
  profile: string | null
  profileRepository: string | null
  profileCommit: string | null
  /** Whether the profile is one of the person's own run profiles. */
  profileIsOwn: boolean
  fallback: string | null
  notice: string | null
  /** A role this computer cannot run, with where it came from; null when all of them can. */
  warning: string | null
  writer: PanelRole | null
  reviewer: PanelRole | null
  secondReviewer: PanelRole | null
  level: string | null
  levelFrom: ValueSource | null
}

/** The values a card's Run choices start from, read from the profile a run there would use. */
export const fetchRunDefaults = (
  repository: string | null | undefined,
  boardOwner: string | null | undefined,
  boardNumber: number | null | undefined,
  profile?: string | null,
  signal?: AbortSignal,
) => {
  const search = new URLSearchParams()
  if (repository) search.set('repository', repository)
  if (boardOwner) search.set('boardOwner', boardOwner)
  if (boardNumber !== null && boardNumber !== undefined) search.set('boardNumber', String(boardNumber))
  if (profile) search.set('profile', profile)
  const query = search.toString()
  return request<RunDefaults>(`/api/runs/defaults${query ? `?${query}` : ''}`, { signal })
}
