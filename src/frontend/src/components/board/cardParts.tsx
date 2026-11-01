import {
  CardNumber,
  CardRunOf,
  CardRunState,
  CardStepState,
  STEP_VERB,
  type IssueCardRun,
  type PipelineStep,
} from '../../ds/components'
import {
  STAGE_LABEL,
  type RemoteRun,
  type RemoteRunState,
  type Run,
  type RunStep,
  type RunStepKind,
} from '../../api/runs'
import type { BoardCard, ProjectBoard } from '../../api/board'
import type { SentChoice } from '../../hooks/useHeldStart'
import { composedState, foldedReviewSteps } from '../reviewStops'
import { paintable, prStopsOf } from '../openedCardParts'

/** What a click on a card can do, so the page owns every change and the cards only ask. */
export interface CardActions {
  grow: (itemId: string) => void
  shrink: (itemId: string) => void
  open: (itemId: string) => void
  choose: () => void
  cancelChoosing: () => void
  hold: (card: BoardCard, choice: SentChoice | null) => void
  cancel: (run: Run) => Promise<void>
  resume: (run: Run) => Promise<void>
  /** Merge the run's pull request; the promise the pill waits on, undefined offline. */
  merge: (card: BoardCard, run: Run) => Promise<void> | undefined
  archiving: () => void
  archived: (itemId: string) => Promise<void>
  fail: (title: string, caught: unknown) => void
  /** Pick a card up with the pointer; the board owns the gesture from there. */
  pick: (card: BoardCard, column: number, index: number, event: React.PointerEvent<HTMLDivElement>) => void
}

export const hasIssue = (card: BoardCard) => card.number !== null

// Whether the work is over is GitHub's answer, not the column's. The last column is called
// "Done" here and something else on somebody else's board, and a card can be closed while still
// sitting in Backlog, so reading the column name would be reading the wrong thing.
export const isClosed = (card: BoardCard) => card.state === 'CLOSED' || card.state === 'MERGED'

// The board carries an issue's closing date but no reason or linked pull request, so only a card
// that is itself a merged pull request can be told apart from a plain closed one.
export const doneOf = (card: BoardCard) =>
  card.state === 'MERGED' && card.number !== null
    ? {
        line: (
          <>
            Merged as PR <CardNumber number={card.number} />.
          </>
        ),
        prUrl: card.url ?? undefined,
      }
    : {}

/** Every run that belongs to a card, by the rule that picks the one it draws. */
export const cardRuns = (card: BoardCard, runs: Run[]) => runs.filter((run) => CardRunOf(card, [run]) !== null)

// The board reads no run events, so a run has no last-activity time here and is never called quiet.
export const cardRun = (run: Run): (IssueCardRun & { steps: PipelineStep[] }) | undefined => {
  const state = CardRunState(run)
  if (state === null) return undefined

  return {
    state,
    ...(run.state === 'Finished' && run.pullRequestNumber !== null && { label: `PR #${run.pullRequestNumber}` }),
    steps: cardSteps(run),
    line: runLine(run),
    ...(run.state !== 'Queued' && { startedAt: new Date(run.startedAt).getTime() }),
  }
}

/** An open issue card: the only card another computer's run is drawn on. */
const openIssueCard = (card: BoardCard): card is BoardCard & { number: number; repository: string } =>
  card.state === 'OPEN' && !card.isPullRequest && card.number !== null && card.repository !== null

/** The repositories of the board's open issue cards, each once. */
export const remoteRunRepositories = (board: ProjectBoard): string[] => {
  const seen = new Set<string>()
  const repositories: string[] = []

  for (const column of board.columns) {
    for (const card of column.cards) {
      if (!openIssueCard(card)) continue
      const key = card.repository.toLowerCase()
      if (seen.has(key)) continue
      seen.add(key)
      repositories.push(card.repository)
    }
  }

  return repositories
}

/** The run on another computer that a card draws, or null when the card is closed, a pull request, or a draft. */
export const remoteRunOf = (card: BoardCard, remoteRuns: RemoteRun[]): RemoteRun | null => {
  if (!openIssueCard(card)) return null

  return (
    remoteRuns.find((run) => run.repository === card.repository && run.card === card.number) ?? null
  )
}

const REMOTE_CHIP: Record<RemoteRunState, IssueCardRun['state']> = {
  'under-way': 'running',
  'waiting-on-a-person': 'asks',
  failed: 'failed',
  cancelled: 'cancelled',
  interrupted: 'interrupted',
  finished: 'ready',
}

/**
 * Another computer's run as the card draws it. No started or last-activity time: the block carries
 * no time, so the card shows no clock and never calls the run quiet.
 */
export const cardRemoteRun = (
  remote: RemoteRun,
): (IssueCardRun & { steps: PipelineStep[] }) | undefined => {
  const state = Object.hasOwn(REMOTE_CHIP, remote.state) ? REMOTE_CHIP[remote.state] : undefined
  if (state === undefined) return undefined

  return {
    state,
    ...(remote.state === 'finished' && { label: `PR #${remote.pullRequest}` }),
    steps: remote.block ? prStopsOf(paintable(remote.block)) : [],
    line: remoteRunLine(remote),
  }
}

const REMOTE_LINE: Record<RemoteRunState, string> = {
  'under-way': 'Running on another computer',
  'waiting-on-a-person': 'Waiting for a person on another computer',
  failed: 'Failed on another computer',
  cancelled: 'Cancelled on another computer',
  interrupted: 'Interrupted on another computer',
  finished: 'Finished on another computer',
}

/** What another computer's run is doing and who started it, never which computer. */
export const remoteRunLine = (remote: RemoteRun): string => {
  const sentence = REMOTE_LINE[remote.state] ?? 'Running on another computer'
  const login = remote.block?.startedBy?.trim()

  return login ? `${sentence}, started by ${login}.` : `${sentence}.`
}

// The two reviewers of one round are one stop here too, as they are on the rail.
const cardSteps = (run: Run): PipelineStep[] =>
  foldedReviewSteps(run).map(({ position, pair }): PipelineStep => {
    const step = run.steps[position]
    if (pair === undefined) return { name: step.name, state: CardStepState(run.state, step) }

    const states = pair.parts.map((part) => CardStepState(run.state, run.steps[part.position]))

    return {
      name: step.name,
      state: composedState(states),
      parts: pair.parts.map((part, at) => ({
        key: String(run.steps[part.position].id),
        label: part.label,
        state: states[at],
      })),
    }
  })

const runLine = (run: Run) => {
  if (run.state === 'Queued') return 'waiting to start'

  const step = run.steps[run.currentPosition ?? run.steps.length - 1]
  if (step === undefined) return undefined
  if (step.detail) return step.detail

  return run.state === 'Working' ? doing(run, step) : undefined
}

// STEP_VERB is keyed by the design system's own step names; these are the app's step kinds under
// them. A review is not here: it is worded by the stage it judges.
const VERB_KEY: Partial<Record<RunStepKind, string>> = {
  Plan: 'plan',
  Edit: 'implementation',
  Check: 'check',
  Land: 'delivery',
}

const doing = (run: Run, step: RunStep) => {
  // A review before any edit files under the plan-review stage, and the design system words the
  // plan's review apart from the code's; the stage names are its keys.
  const key =
    step.kind === 'Review'
      ? STAGE_LABEL[step.stage]
      : (VERB_KEY[step.kind] ?? step.name.toLowerCase())
  const verb = STEP_VERB[key] ?? key

  return step.performer === 'Agent' ? `${step.agent ?? run.agent}: ${verb}` : verb
}
