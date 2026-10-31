import {
  CardNumber,
  CardRunOf,
  CardRunState,
  CardStepState,
  STEP_VERB,
  type IssueCardRun,
  type PipelineStep,
} from '../../ds/components'
import { STAGE_LABEL, type Run, type RunStep, type RunStepKind } from '../../api/runs'
import type { BoardCard } from '../../api/board'
import type { SentChoice } from '../../hooks/useHeldStart'
import { composedState, foldedReviewSteps } from '../reviewStops'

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
