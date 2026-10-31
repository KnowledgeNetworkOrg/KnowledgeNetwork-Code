import type { StepState } from '../ds/components'
import type { Run, RunStep } from '../api/runs'

/** Which reviewer of a round a step is. The wire's null is read as `Journey`. */
export type ReviewRole = 'Journey' | 'Second'

/** One reviewer of a composed stop: where its step sits, which one it is, and what the switch calls it. */
export interface ReviewPart {
  position: number
  role: ReviewRole
  label: 'reviewer' | 'second reviewer'
}

/** The two reviewers of one review round, in the order the engine laid them out. */
export interface ReviewPair {
  /** the journey reviewer's position, which is the composed stop's stop */
  position: number
  parts: [ReviewPart, ReviewPart]
}

// A second reviewer is added only beside a block (LoopRules.AddedReview), so the stage decides
// nothing: a run with no block has none.
const isSecondReview = (step: RunStep) => step.kind === 'Review' && step.blockPart === 'Reviews' && step.reviewerRole === 'Second'

const isJourneyReview = (step: RunStep) => step.kind === 'Review' && step.blockPart === 'Reviews' && step.reviewerRole !== 'Second'

const partOf = (position: number, role: ReviewRole): ReviewPart => ({
  position,
  role,
  label: role === 'Second' ? 'second reviewer' : 'reviewer',
})

// Every builder lays the pair out adjacent (LoopRules.AddSomeSteps), and a sign-off follows the
// journey review straight away, so adjacency is the rule. A round test would lose the sign-off
// after the workflow's first Review: its round is 0 beside the journey review's none.
/** The review rounds that ran two reviewers, left to right; a step joins at most one pair. */
export const reviewPairs = (run: Run): ReviewPair[] => {
  const pairs: ReviewPair[] = []

  for (let at = 0; at + 1 < run.steps.length; at += 1) {
    if (!isJourneyReview(run.steps[at]) || !isSecondReview(run.steps[at + 1])) continue

    pairs.push({
      position: at,
      parts: [partOf(at, 'Journey'), partOf(at + 1, 'Second')],
    })
    at += 1
  }

  return pairs
}

/** The pair a reviewer's position belongs to, or undefined for a step that stands alone. */
export const reviewPairAt = (run: Run, position: number) =>
  reviewPairs(run).find((pair) => pair.parts.some((part) => part.position === position))

export const reviewPartOf = (pair: ReviewPair, role: ReviewRole) =>
  pair.parts.find((part) => part.role === role)

/** The position of the stop a step belongs to: the journey reviewer's when it is the second one. */
export const reviewStopPosition = (run: Run, position: number) =>
  reviewPairAt(run, position)?.position ?? position

/** Every stop's lead step, in order, with each second reviewer folded into its pair's stop. */
export const foldedReviewSteps = (run: Run) => {
  const pairs = reviewPairs(run)
  const leads = new Map(pairs.map((pair) => [pair.position, pair]))
  const seconds = new Set(pairs.map((pair) => pair.parts[1].position))

  return run.steps.flatMap((_, position): Array<{ position: number; pair?: ReviewPair }> => {
    if (seconds.has(position)) return []

    const pair = leads.get(position)

    return [pair === undefined ? { position } : { position, pair }]
  })
}

const stopPositions = (run: Run) => foldedReviewSteps(run).map((stop) => stop.position)

/**
 * The stop's place among the run's stops of that name, a pair counted once, for its "×n":
 * undefined the first. Reviews are counted by reviews (ADR-013 §4), never by the stored round,
 * which test rounds share.
 */
export const stopCountOf = (run: Run, position: number): number | undefined => {
  const at = reviewStopPosition(run, position)
  const name = run.steps[at].name.toLowerCase()
  const times = stopPositions(run)
    .filter((one) => one <= at && run.steps[one].name.toLowerCase() === name)
    .length

  return times > 1 ? times : undefined
}

/** The reviewer the switch opens on: the failed one, else the running one, else the journey reviewer. */
export const defaultReviewPart = (run: Run, pair: ReviewPair) => {
  const stateOf = (part: ReviewPart) => run.steps[part.position].state
  const failed = pair.parts.find((part) => stateOf(part) === 'Failed')
  const running = pair.parts.find((part) => stateOf(part) === 'Running')

  return (failed ?? running ?? pair.parts[0]).position
}

// From the top, so the rail never hides the alarming reviewer. asks and fix cannot reach a Review;
// they are here so the order is total over the state type.
const ALARM: StepState[] = ['failed', 'asks', 'fix', 'paused', 'running', 'cancelled', 'skipped']

/**
 * A pair's state as one stop's: an alarm wins in `ALARM`'s order, otherwise all done, all not
 * started, or a pair under way.
 */
export const composedState = (states: StepState[]): StepState => {
  const alarm = ALARM.find((state) => states.includes(state))
  if (alarm !== undefined) return alarm
  if (states.every((state) => state === 'done')) return 'done'
  if (states.every((state) => state === 'next')) return 'next'

  return 'running'
}
