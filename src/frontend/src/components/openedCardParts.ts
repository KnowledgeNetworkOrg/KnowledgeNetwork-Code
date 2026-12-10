import {
  CARD_STOP,
  CardStepState,
  STEP_PAINT,
  type IssueCardRun,
  type PipelineStep,
  type StepEvent,
  type StepState,
} from '../ds/components'
import type { RunEvent } from '../api/runEvents'
import {
  endedUnfinished,
  gateOf,
  type AttemptSpend,
  type HeldFileAnswer,
  type PullRequestRun,
  type PullRequestRunStep,
  type Run,
  type RunBlockStepState,
  type RunPauseConcern,
  type RunStep,
  type RunStepKind,
  type WorkflowStepApi,
} from '../api/runs'
import { compactionName } from '../api/settings'
import type { RunChoice } from '../hooks/useHeldStart'
import { attemptFactsOf } from './spending'
import { timesOf } from './stepRepeats'
import {
  composedState,
  foldedReviewSteps,
  reviewStopPosition,
  stopCountOf,
} from './reviewStops'

export { ago } from './howLongAgo'

// A loop inserts its Fix and Review into the list while the reader looks on, so a position would
// slide under the stop they picked; the second "check" stays the second.
const keyOf = (name: string, nth: number) => `step-${name.toLowerCase()}-${nth}`

/**
 * A stop's key in the pipeline: the step's name and which time it has come up in the run. Either
 * reviewer of a pair answers with the composed stop's key, its journey reviewer's.
 */
export const stopKey = (run: Run, position: number) => {
  const at = reviewStopPosition(run, position)

  return keyOf(run.steps[at].name, timesOf(run, at))
}

/** The position a stop stands for in the run, or null for the card. */
export const positionOf = (run: Run | undefined, key: string) => {
  const at = run?.steps.findIndex((_, position) => stopKey(run, position) === key) ?? -1

  return at < 0 ? null : at
}

// A person's step the run waits at stays Waiting in the store, so the card's own mapping calls it
// "next"; the run's own gate rule is what says it is asking.
export const stopState = (run: Run, position: number): StepState =>
  gateOf(run) === position ? 'asks' : CardStepState(run.state, run.steps[position])

/**
 * One stop per step, in order; the two reviewers of one review round are one stop, with a part
 * each. A step that runs again, a Fix, or a round with one reviewer keeps its own.
 */
export const stopsOf = (run: Run | undefined): PipelineStep[] => {
  if (run === undefined) return []

  return foldedReviewSteps(run).map(({ position, pair }): PipelineStep => {
    const step = run.steps[position]

    if (pair === undefined) {
      return {
        key: stopKey(run, position),
        name: step.name.toLowerCase(),
        state: stopState(run, position),
        round: stopCountOf(run, position),
      }
    }

    const states = pair.parts.map((part) => stopState(run, part.position))

    return {
      key: stopKey(run, position),
      name: step.name.toLowerCase(),
      state: composedState(states),
      round: stopCountOf(run, position),
      detail: 'two reviewers',
      parts: pair.parts.map((part, at) => ({
        key: keyOf(run.steps[part.position].name, timesOf(run, part.position)),
        label: part.label,
        state: states[at],
      })),
    }
  })
}

const AGENT_KINDS: ReadonlySet<RunStepKind> = new Set(['Plan', 'Edit', 'Check', 'Review'])

// The description is the person's to edit, and a word the board has no paint for would take the
// popup down. A step with a sentence has run, and a not-started stop cannot be opened to read it;
// skipped claims neither success nor failure.
const paintedState = (step: PullRequestRunStep): RunBlockStepState => {
  const word = String(step.state).trim().toLowerCase()

  if (Object.hasOwn(STEP_PAINT, word)) return word as RunBlockStepState

  return step.sentence?.trim() ? 'skipped' : 'next'
}

/** A run block with every state one the board can paint. */
export const paintable = (block: PullRequestRun): PullRequestRun => ({
  ...block,
  steps: block.steps.map((step) => ({ ...step, state: paintedState(step) })),
})

/** Whether this computer has the record of the run a done card's pull request carries. */
export const hasItsRecord = (runs: Run[], block: PullRequestRun) =>
  runs.some(
    (run) =>
      run.state === 'Finished' &&
      run.pullRequestNumber !== null &&
      (block.pullRequest === undefined || run.pullRequestNumber === block.pullRequest),
  )

/** Where a done card's merged run ended: its last step, or the card when it carries none. */
export const prCurrentStop = (block: PullRequestRun) => block.steps.at(-1)?.key ?? CARD_STOP

// A block lists every step of the workflow, so a run under way is not at its last. A fix Check was
// moved past, and a skipped step never started in a run that ended before it.
const PASSED_OVER: ReadonlySet<RunBlockStepState> = new Set(['done', 'fix', 'skipped'])

/** Where a run on another computer is: its first step not passed over, or its last once all are. */
export const remoteCurrentStop = (block: PullRequestRun) =>
  (block.steps.find((step) => !PASSED_OVER.has(step.state)) ?? block.steps.at(-1))?.key ?? CARD_STOP

/** One stop per step a pull request's run block carries, keyed as the record's stops are. */
export const prStopsOf = (block: PullRequestRun): PipelineStep[] =>
  block.steps.map((step) => ({
    key: step.key,
    name: step.name,
    state: step.state,
    detail: step.who,
    round: step.round !== undefined && step.round > 1 ? step.round : undefined,
  }))

/** A block step's facts: the agent and the model only, because the block carries no time or cost. */
export const prFactsOf = (step: PullRequestRunStep) =>
  AGENT_KINDS.has(step.kind) && step.who
    ? [
        { label: 'agent', value: step.who },
        ...(step.model ? [{ label: 'model', value: step.model }] : []),
      ]
    : []

// As RunCoordinator.Stamped decides at start: a step that names its own agent keeps it.
const plannedDetailOf = (step: WorkflowStepApi, choice: RunChoice | null): string | undefined => {
  if (step.performer !== 'Agent') return undefined

  const review = step.kind === 'Review'
  const agent = step.agent?.trim() || (review ? choice?.reviewing.agent : choice?.writing.agent)

  if (!agent) return undefined

  return review ? `${agent} reviews` : agent
}

export const plannedStopsOf = (steps: WorkflowStepApi[], choice: RunChoice | null): PipelineStep[] => {
  const times = new Map<string, number>()

  return steps.map((step): PipelineStep => {
    const name = step.name.toLowerCase()
    const nth = (times.get(name) ?? 0) + 1
    times.set(name, nth)

    return { key: keyOf(name, nth), name, state: 'next', detail: plannedDetailOf(step, choice) }
  })
}

/** Where the run stands: the step it is at, or its last once every step has succeeded; the card with no run. */
export const currentStop = (run: Run | undefined) =>
  run === undefined || run.steps.length === 0
    ? CARD_STOP
    : stopKey(run, run.currentPosition ?? run.steps.length - 1)

// The step's own states have more words than the chip's five; the rest are told by the label.
const CHIP_STATE: Partial<Record<StepState, IssueCardRun['state']>> = {
  done: 'ready',
  running: 'running',
  asks: 'asks',
  paused: 'paused',
  failed: 'failed',
}

export const chipOf = (state: StepState) => ({
  state: CHIP_STATE[state] ?? 'none',
  label: STEP_PAINT[state].label,
})

/** Elapsed time as a clock: "0:04", "14:32", "1:02:09". */
export const clock = (seconds: number) => {
  const whole = Math.max(0, Math.round(seconds))
  const hours = Math.floor(whole / 3600)
  const minutes = Math.floor((whole % 3600) / 60)
  const rest = String(whole % 60).padStart(2, '0')

  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`
}

/** What a step says about itself: who did it and with what, how long it took, and what it spent. */
export const factsOf = (run: Run, step: RunStep, attempt?: AttemptSpend) => {
  const facts: Array<{ label: string; value: string }> = []

  if (step.performer === 'Agent') {
    if (step.kind === 'Review' && step.reviewerRole === 'Second') {
      facts.push({ label: 'role', value: 'second reviewer' })
    }

    facts.push({ label: 'agent', value: step.agent?.trim() || run.agent })

    const model = step.ranWith?.model ?? step.model
    if (model) facts.push({ label: 'model', value: model })

    if (typeof step.compactAt === 'number') {
      facts.push({ label: 'compact at', value: compactionName(step.compactAt) })
    }
  }

  if (step.durationSeconds !== null) {
    facts.push({ label: 'time', value: clock(step.durationSeconds) })
  }

  if (attempt !== undefined) facts.push(...attemptFactsOf(attempt))

  return facts
}

const percent = (fraction: number | null) =>
  fraction === null ? 'an unknown share' : `${Math.round(fraction * 100)}%`

// Said in words, one verb each, the way the step's events read in the transcript. An event with
// nothing to say is left out rather than drawn as a blank row.
const eventOf = (event: RunEvent): Omit<StepEvent, 'at'> | null => {
  switch (event.kind) {
    case 'started':
      return { kind: 'started', text: `as ${event.model ?? 'an unknown model'}` }
    case 'said':
    case 'thought':
    case 'refused':
    case 'finished':
      return event.text ? { kind: event.kind, text: event.text } : null
    case 'usedTool': {
      const text = [event.tool, event.summary].filter(Boolean).join(' ')
      return text ? { kind: 'used', text } : null
    }
    case 'toolReturned':
      return event.summary
        ? {
            kind: 'returned',
            text: event.summary,
            ...(event.failed && { outcome: 'failed', tone: 'bad' as const }),
          }
        : null
    case 'allowance':
      return {
        kind: 'allowance',
        text: `${percent(event.fiveHourUsed)} of 5 hours, ${percent(event.sevenDayUsed)} of 7 days used`,
      }
    case 'trouble':
      return event.text ? { kind: 'trouble', text: event.text, tone: 'bad' } : null
  }
}

/** One step's events, oldest first, timed from when the step began. */
export const eventsOf = (step: RunStep, events: RunEvent[]): StepEvent[] => {
  const began = Date.parse(step.startedAt ?? events[0]?.at ?? '')

  return events.flatMap((event) => {
    const said = eventOf(event)
    if (said === null) return []

    const elapsed = Number.isNaN(began) ? 0 : (Date.parse(event.at) - began) / 1000
    return [{ at: clock(elapsed), ...said }]
  })
}

/** The last few things that went wrong in a step, in the words they were said in. */
export const troubleOf = (events: RunEvent[]) =>
  events
    .filter((event) => event.kind === 'trouble' && event.text)
    .slice(-3)
    .map((event) => event.text ?? '')

/** What a run came to, as one phrase that reads on its own: "failed at check". */
export const runWords = (run: Run) => {
  const at = (run.currentStep ?? 'the end').toLowerCase()

  switch (run.state) {
    case 'Queued':
      return 'waiting to start'
    case 'Working':
      return 'working'
    case 'Idle':
      return 'waiting for an answer'
    case 'Paused':
      return 'paused'
    case 'Finished':
      return run.pullRequestNumber !== null
        ? `finished, pull request #${run.pullRequestNumber}`
        : 'finished without a pull request'
    case 'Failed':
      return `failed at ${at}`
    case 'Interrupted':
      return `interrupted at ${at}`
    case 'Cancelled':
      return `cancelled at ${at}`
  }
}

/** Whether an ended run's working copy has been released, so it can no longer be retried. */
export const workingCopyReleased = (run: Run) =>
  endedUnfinished(run.state) && Boolean(run.branch) && !run.directory

/** The card's runs numbered as the picker says them: the oldest is run 1, a cancelled run included. */
export const numbered = (runs: Run[]) =>
  [...runs]
    .sort((a, b) => Date.parse(a.startedAt) - Date.parse(b.startedAt))
    .map((run, index) => ({ run, n: index + 1 }))

/**
 * The held files left unanswered, with the answer chosen beside each, as the request carries them.
 * A choice is kept by its concern's id, so one made at another pause never rides along.
 */
export function heldAnswers(
  pause: Run['pauses'][number] | undefined,
  choices: Record<string, 'Allow' | 'Drop'>,
): HeldFileAnswer[] {
  if (pause === undefined) return []

  return pause.concerns
    .filter(
      (concern) =>
        concern.kind === 'LockedFiles' &&
        concern.file !== null &&
        concern.answer === null &&
        choices[concern.id] !== undefined,
    )
    .map((concern) => ({ file: concern.file as string, answer: choices[concern.id] }))
}

/**
 * The Allow or Drop chosen for an outside-card concern left unanswered, sent beside the pause's own
 * choice. A choice made at another pause never rides along, because it is kept by concern id.
 */
export function cardAnswerOf(
  pause: Run['pauses'][number] | undefined,
  choices: Record<string, 'Allow' | 'Drop'>,
): 'Allow' | 'Drop' | undefined {
  if (pause === undefined) return undefined

  const concern = pause.concerns.find(
    (one) => one.kind === 'OutsideCard' && one.answer === null && choices[one.id] !== undefined,
  )

  return concern === undefined ? undefined : choices[concern.id]
}

/**
 * Whether the live card differs from the text an outside-card concern stored. The stored text is the
 * title, a newline, and the body; a GitHub title has no newline, so the first one splits them.
 */
export function cardChangedSince(
  concern: RunPauseConcern,
  liveTitle: string,
  liveBody: string,
): boolean {
  if (concern.cardText === null) return false

  const newline = concern.cardText.indexOf('\n')
  const title = newline < 0 ? concern.cardText : concern.cardText.slice(0, newline)
  const body = newline < 0 ? '' : concern.cardText.slice(newline + 1)

  return title !== liveTitle || body !== liveBody
}
