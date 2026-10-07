import { Fragment, useState } from 'react'
import {
  Ban,
  Bot,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Circle,
  CornerDownRight,
  ExternalLink,
  GitBranch,
  GitMerge,
  GitPullRequest,
  MinusCircle,
  Pause as PauseIcon,
  Play,
  PowerOff,
  RotateCcw,
  Send,
  Trash2,
  UserRound,
  Wrench,
  XCircle,
} from 'lucide-react'
import clsx from 'clsx'
import { CARD_DROP_REASONS, Notice, Spinner } from '../ds/components'
import {
  STAGES,
  STAGE_LABEL,
  STAGE_PURPOSE,
  answerRun,
  canCancel,
  cancelWaitsOffline,
  canDiscard,
  canResume,
  canRetry,
  cancelQuestion,
  cancelRun,
  cardHeldByOtherRun,
  discardRun,
  discardSentence,
  drawnState,
  gateOf,
  isDecision,
  mergeRun,
  releaseRunQueue,
  retryRun,
  resumeRun,
  type DecideAnswer,
  type DrawnStepState,
  type Run,
  type RunColumn,
  type RunQueue,
  type RunState,
  type RunStep,
  type RunStepKind,
  type StepWords,
} from '../api/runs'
import type { RunEvent } from '../api/runEvents'
import { useRunEvents } from '../hooks/useRunEvents'
import { useRunWords } from '../hooks/useRunWords'
import { StepTranscript } from '../components/StepTranscript'

/**
 * The run board. Its columns are the five stages every run's steps are grouped into, which are
 * facts about a process.
 *
 * The point of drawing it this way rather than as a log is that every step is on screen before it
 * runs. A view of only what has already happened leaves the shape of the run in the reader's head,
 * which is the part GitHub Actions and Azure DevOps already do better than any transcript.
 *
 * The test this screen has to keep passing: can you glance at a run and know where it is and
 * whether to worry, without reading a line of output? If not, the screen is wrong.
 */

export function RunsPage({
  runs,
  queue,
  error,
  hasLoaded,
  onChanged,
  onMerged,
  offline = false,
}: {
  runs: Run[]
  /** The runs waiting to start, or null until the first poll has answered. */
  queue: RunQueue | null
  error: string | null
  hasLoaded: boolean
  /** Called after a run changes on this machine — discarded, merged, answered, cancelled — so the list catches up. */
  onChanged: () => void
  /** After a merge, with the card's project item: the board draws it closed before GitHub does. */
  onMerged: (itemId: string) => void
  /** GitHub can't be reached, as the board last read: what writes to it waits until it is back. */
  offline?: boolean
}) {
  const [expanded, setExpanded] = useState<string | null>(null)

  // In the order they will start, which is the server's to say. A run the list has not caught up
  // with yet is left out rather than drawn from half the facts.
  const byId = new Map(runs.map((run) => [run.id, run]))
  const waiting = (queue?.waiting ?? [])
    .map((id) => byId.get(id))
    .filter((run): run is Run => run !== undefined)

  return (
    <div className="p-6">
      <header className="mb-5">
        <h2 className="text-xl font-semibold text-ink-1">Runs</h2>
        <p className="text-sm text-ink-2">
          {hasLoaded
            ? `${runs.length} run${runs.length === 1 ? '' : 's'} on this machine, kept even if the tool restarts`
            : 'Reading…'}
        </p>
      </header>

      {error && (
        <Notice tone="danger" title="Could not read the runs" style={{ marginBottom: 24 }}>
          <span style={{ fontFamily: 'var(--font-mono)' }}>{error}</span>
        </Notice>
      )}

      {queue && (queue.held || waiting.length > 0) && (
        <WaitingToStart queue={queue} waiting={waiting} onChanged={onChanged} />
      )}

      <Legend />

      <div className="flex gap-4 overflow-x-auto pb-4">
        {STAGES.map((stage) => (
          <StepColumn
            key={stage}
            stage={stage}
            // A waiting run has not reached any stage, so no column is where it is.
            runs={runs.filter((run) => run.state !== 'Queued' && columnOf(run) === stage)}
            cardHeldByOtherRun={(run) => cardHeldByOtherRun(run, runs)}
            expanded={expanded}
            onToggle={(id) => setExpanded((current) => (current === id ? null : id))}
            onChanged={onChanged}
            onMerged={onMerged}
            offline={offline}
          />
        ))}
      </div>

      {hasLoaded && runs.length === 0 && (
        <p className="mt-2 text-sm text-ink-3">
          Nothing has been run yet. Open the project board and press <b>Run</b> on a card.
        </p>
      )}
    </div>
  )
}

/**
 * Which column a run sits in: the stage of the step at its current position.
 *
 * By position rather than name, so two steps sharing a name are never confused. A run that
 * finished everything has no current position, so it is shown under the stage of its last step —
 * which is Land, because that is always the last step of a runnable list.
 */
const columnOf = (run: Run): RunColumn => {
  const step =
    run.currentPosition !== null ? run.steps[run.currentPosition] : run.steps[run.steps.length - 1]

  return step.stage
}

/**
 * The agent that performed a step: the step's own name, or the run's default. A blank name counts
 * as no name, because that is how the backend reads it (`RunAgents.Of`).
 */
const agentOf = (run: Run, step: RunStep): string =>
  step.agent && step.agent.trim() ? step.agent : run.agent

/**
 * A step's agent as a reader sees it, spelled the way the backend's `RunAgents.Label` spells it.
 * Once the step has run, what it ran with — `claude-code 2.1.269 · claude-sonnet-5 · effort xhigh`;
 * before that, the agent it asked for and its model if it named one. Unknown parts are left out.
 */
const labelOf = (run: Run, step: RunStep): string => {
  const ran = step.ranWith

  const parts = ran
    ? [ran.program, ran.model, ran.effort?.trim() ? `effort ${ran.effort}` : null]
    : [agentOf(run, step), step.model]

  return parts.filter((part): part is string => !!part && !!part.trim()).join(' · ')
}

/**
 * Every distinct agent the run's agent steps used, in the order they appear. Mirrors the backend's
 * `RunAgents.Performed`: tool steps are skipped, and two names that differ only in case are one
 * agent, so the board's "mixed" always agrees with the run's record.
 */
const agentsOf = (run: Run): string[] => {
  const seen = new Map<string, string>()

  for (const step of run.steps) {
    if (step.performer !== 'Agent') {
      continue
    }

    const agent = agentOf(run, step)
    const key = agent.toLowerCase()

    if (!seen.has(key)) {
      seen.set(key, agent)
    }
  }

  return [...seen.values()]
}

/** The suffix after a last digit of 0, 1, 2 or 3; every other last digit takes `th`. */
const SUFFIXES = ['th', 'st', 'nd', 'rd']

/** 1 as `1st`, 2 as `2nd`, 11 as `11th`: where a waiting run stands in the line. */
const ordinal = (place: number) => {
  const teen = place % 100 >= 11 && place % 100 <= 13
  const last = place % 10

  return `${place}${teen || last > 3 ? 'th' : SUFFIXES[last]}`
}

/**
 * The runs waiting to start, in the order they will start, and — when a run running out of
 * allowance is holding them — the one thing a person does about it.
 *
 * Drawn above the columns rather than in one, because a column says where a run is and a waiting
 * run has not got anywhere yet. It is the board's answer to "why has my run not started?".
 */
function WaitingToStart({
  queue,
  waiting,
  onChanged,
}: {
  queue: RunQueue
  waiting: Run[]
  onChanged: () => void
}) {
  const [isReleasing, setIsReleasing] = useState(false)
  const [releaseError, setReleaseError] = useState<string | null>(null)

  const release = async () => {
    setIsReleasing(true)
    setReleaseError(null)

    try {
      await releaseRunQueue()
      onChanged()
    } catch (caught) {
      // The server's sentence, kept where the person is looking: it says the queue was already released.
      setReleaseError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsReleasing(false)
    }
  }

  return (
    <section className="mb-5 rounded-xl bg-sunken p-4">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
        <h3 className="font-medium text-ink-1">Waiting to start</h3>
        <p className="text-xs text-ink-3">
          Runs under way: {queue.working} of {queue.runsAtOnce}.
        </p>
      </div>

      {queue.held && (
        <Notice
          tone="caution"
          size="sm"
          title="Queue held: the allowance ran out."
          style={{ marginTop: 12 }}
        >
          No waiting run starts until you release it. Release it once the allowance has reset.
          <div className="mt-2">
            <button
              type="button"
              onClick={() => void release()}
              disabled={isReleasing}
              className="flex items-center gap-1.5 rounded border border-rule bg-raised px-2 py-1 text-xs font-medium text-ink-1 transition-colors hover:bg-hover-raised disabled:opacity-50"
            >
              {isReleasing && <Spinner size={12} />}
              Release the queue
            </button>
          </div>

          {releaseError && (
            <p className="mt-2 text-xs leading-relaxed break-words text-danger">{releaseError}</p>
          )}
        </Notice>
      )}

      <ol className="mt-3 flex flex-col gap-2">
        {waiting.map((run, index) => (
          <WaitingRun key={run.id} run={run} place={index + 1} onChanged={onChanged} />
        ))}
      </ol>
    </section>
  )
}

function WaitingRun({
  run,
  place,
  onChanged,
}: {
  run: Run
  place: number
  onChanged: () => void
}) {
  const [isCancelling, setIsCancelling] = useState(false)
  const [cancelError, setCancelError] = useState<string | null>(null)

  const cancel = async () => {
    // Asks first, as Merge does: this run has no working copy to retry from, so running the card
    // again is the only way back.
    if (!window.confirm(cancelQuestion(run))) {
      return
    }

    setIsCancelling(true)
    setCancelError(null)

    try {
      await cancelRun(run.id)
      onChanged()
    } catch (caught) {
      // The server's sentence says whether the run started in the meantime.
      setCancelError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsCancelling(false)
    }
  }

  return (
    <li className="rounded-lg border border-rule bg-raised px-3 py-2">
      <div className="flex items-center gap-3 text-sm">
        <span className="shrink-0 text-xs text-ink-3">{ordinal(place)} in line</span>
        {run.cardNumber !== null && (
          <span className="shrink-0 font-mono text-xs text-ink-3">#{run.cardNumber}</span>
        )}
        <span className="min-w-0 flex-1 truncate text-ink-1">{run.cardTitle || run.repository}</span>
        <button
          type="button"
          onClick={() => void cancel()}
          disabled={isCancelling}
          title="Never start this run"
          className="flex shrink-0 items-center gap-1 text-xs text-ink-3 transition-colors hover:text-ink-1 disabled:opacity-50"
        >
          {isCancelling ? <Spinner size={13} /> : <Ban size={13} />}
          Cancel
        </button>
      </div>

      {cancelError && (
        <p className="mt-1.5 text-xs leading-relaxed break-words text-danger">{cancelError}</p>
      )}
    </li>
  )
}

function Legend() {
  return (
    <div className="mb-4 flex flex-wrap items-center gap-x-5 gap-y-2 text-xs text-ink-3">
      <span className="flex items-center gap-1.5">
        <Wrench size={13} className="text-hue-teal" />
        the tool does this, as deterministic git and GitHub calls
      </span>
      <span className="flex items-center gap-1.5">
        <Bot size={13} className="text-hue-violet" />
        the agent does this, and it edits files and nothing else
      </span>
      <span className="flex items-center gap-1.5">
        <UserRound size={13} className="text-walk" />
        a person does this, and the run waits until they answer
      </span>
      <span className="flex items-center gap-1.5">
        <span className="h-2 w-6 rounded-full bg-sunken-2" />
        not reached yet
      </span>
    </div>
  )
}

/**
 * The run's agent, summarised: one name when every agent step used the same agent, and "mixed"
 * when they did not. Tool steps carry no agent, so they are not counted. Each step below shows the
 * agent and model that did it, which is where the detail lives.
 */
function RunAgent({ run }: { run: Run }) {
  const agents = agentsOf(run)

  if (agents.length === 0) {
    return null
  }

  const mixed = agents.length > 1

  return (
    <span
      className="flex items-center gap-1 font-mono text-xs text-ink-3"
      title={mixed ? `steps used ${agents.join(', ')}` : undefined}
    >
      <Bot size={11} className="shrink-0 text-hue-violet" aria-label="the agent" />
      {mixed ? 'mixed' : agents[0]}
    </span>
  )
}

function StepColumn({
  stage,
  runs,
  cardHeldByOtherRun,
  expanded,
  onToggle,
  onChanged,
  onMerged,
  offline,
}: {
  stage: RunColumn
  runs: Run[]
  cardHeldByOtherRun: (run: Run) => boolean
  expanded: string | null
  onToggle: (id: string) => void
  onChanged: () => void
  onMerged: (itemId: string) => void
  /** GitHub can't be reached, as the board last read: what writes to it waits until it is back. */
  offline: boolean
}) {
  return (
    <section className="flex w-80 shrink-0 flex-col rounded-xl bg-sunken">
      <header className="rounded-t-xl border-t-2 border-b border-hair border-t-frame px-4 py-3">
        <div className="flex items-center justify-between">
          <h3 className="font-medium text-ink-1">{STAGE_LABEL[stage]}</h3>
          <span className="rounded-full bg-sunken-2 px-2 py-0.5 text-xs text-ink-2">
            {runs.length}
          </span>
        </div>
        <p className="mt-1 text-xs text-ink-3">{STAGE_PURPOSE[stage]}</p>
      </header>

      <div className="flex flex-col gap-3 p-3">
        {runs.length === 0 ? (
          <p className="px-1 py-6 text-center text-sm text-ink-3">Nothing here</p>
        ) : (
          runs.map((run) => (
            <RunCard
              key={run.id}
              run={run}
              cardHeldByOtherRun={cardHeldByOtherRun(run)}
              isExpanded={expanded === run.id}
              onToggle={() => onToggle(run.id)}
              onChanged={onChanged}
              onMerged={onMerged}
              offline={offline}
            />
          ))
        )}
      </div>
    </section>
  )
}

function RunCard({
  run,
  cardHeldByOtherRun,
  isExpanded,
  onToggle,
  onChanged,
  onMerged,
  offline,
}: {
  run: Run
  cardHeldByOtherRun: boolean
  isExpanded: boolean
  onToggle: () => void
  onChanged: () => void
  onMerged: (itemId: string) => void
  /** GitHub can't be reached, as the board last read: what writes to it waits until it is back. */
  offline: boolean
}) {
  const [isDiscarding, setIsDiscarding] = useState(false)
  const [discardError, setDiscardError] = useState<string | null>(null)
  const [isConfirmingDiscard, setIsConfirmingDiscard] = useState(false)
  const [isMerging, setIsMerging] = useState(false)
  const [mergeError, setMergeError] = useState<string | null>(null)
  const [isConfirmingCancel, setIsConfirmingCancel] = useState(false)
  const [isCancelling, setIsCancelling] = useState(false)
  const [cancelError, setCancelError] = useState<string | null>(null)
  const attempts = run.steps.reduce((sum, step) => sum + step.attempt, 0)
  // Where the run stood when a retry or a resume was pressed. The buttons stay off until the
  // refreshed run has moved on, so a second press cannot reach the server before the poll does.
  const [pressedAt, setPressedAt] = useState<{ attempts: number; state: RunState } | null>(null)
  const [moveError, setMoveError] = useState<string | null>(null)

  // The press is let go of once the run has left where it stood. A resume does not change the
  // attempts, so a run paused again would otherwise match the old press and never be resumable.
  const hasMovedOn =
    pressedAt !== null && (pressedAt.attempts !== attempts || pressedAt.state !== run.state)
  if (hasMovedOn) setPressedAt(null)
  const isMoving = pressedAt !== null && !hasMovedOn
  const acting = run.steps.find((step) => step.state === 'Running')
  const lastSaid = acting ?? [...run.steps].reverse().find((step) => step.detail !== null)

  // Tracked by position, not name, because two steps in one run can share a name.
  const [openPosition, setOpenPosition] = useState<number | null>(null)
  const events = useRunEvents(openPosition !== null ? run.id : null, attempts)

  const gate = gateOf(run)

  // Read again at each gate, even one the run reaches with no poll catching it in between.
  const { words, error: wordsError } = useRunWords(gate !== null ? run.id : null, {
    version: gate ?? -1,
  })

  const move = async (send: (id: string) => Promise<unknown>) => {
    setPressedAt({ attempts, state: run.state })
    setMoveError(null)

    try {
      await send(run.id)
      onChanged()
    } catch (caught) {
      setPressedAt(null)
      setMoveError(caught instanceof Error ? caught.message : String(caught))
    }
  }

  const retry = () => move(retryRun)
  const resume = () => move(resumeRun)

  const cancel = async () => {
    setIsCancelling(true)
    setCancelError(null)

    try {
      await cancelRun(run.id)
      setIsConfirmingCancel(false)
      onChanged()
    } catch (caught) {
      // Kept where the person is looking: the server's sentence says whether the run ended by
      // itself in the meantime or had started publishing.
      setCancelError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsCancelling(false)
    }
  }

  const discard = async () => {
    setIsDiscarding(true)
    setDiscardError(null)

    try {
      await discardRun(run.id)
      setIsConfirmingDiscard(false)
    } catch (caught) {
      setDiscardError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsDiscarding(false)

      // Also after a refusal: a run another tab discarded is gone, and should leave the board.
      onChanged()
    }
  }

  const merge = async () => {
    // The one act on this board that cannot be undone, and it also clears the run away, so it asks
    // first. A mistaken Discard can be redone by running the card again; a mistaken merge cannot.
    if (!window.confirm(`Merge pull request #${run.pullRequestNumber}? This cannot be undone.`)) {
      return
    }

    setIsMerging(true)
    setMergeError(null)

    try {
      await mergeRun(run.id)
      if (run.itemId !== null) onMerged(run.itemId)
      onChanged()
    } catch (caught) {
      // Kept on the card rather than thrown away: GitHub's own sentence is what a person needs to
      // see, and it is the difference between a conflict and a failed check.
      setMergeError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsMerging(false)
    }
  }

  return (
    <article className="rounded-lg border border-rule bg-raised transition-colors hover:border-frame">
      <div className="p-3">
        <div className="mb-2 flex items-center gap-2 text-xs text-ink-3">
          {run.cardNumber !== null && <span className="font-mono">#{run.cardNumber}</span>}
          <RunStatePill state={run.state} />
          <RunAgent run={run} />
          {run.cardUrl && (
            <a
              href={run.cardUrl}
              target="_blank"
              rel="noreferrer"
              className="ml-auto text-ink-3 transition-colors hover:text-selected"
              aria-label="Open the card on GitHub"
            >
              <ExternalLink size={14} />
            </a>
          )}
        </div>

        <p className="text-sm leading-snug text-ink-1">{run.cardTitle || run.repository}</p>

        {/* The whole run in one strip: one segment per step, in order, keyed by position because
            two steps can share a name. A wider gap marks where the stage changes, so the strip
            reads as groups. */}
        <div className="mt-3 flex gap-0.5" aria-hidden>
          {run.steps.map((step, index) => (
            <span
              key={index}
              className={clsx(
                'h-1.5 flex-1 rounded-full',
                segmentColour(drawnState(run.state, step)),
                index > 0 && run.steps[index - 1].stage !== step.stage && 'ml-1.5',
              )}
            />
          ))}
        </div>

        {lastSaid?.detail && (
          <p className="mt-2.5 text-xs leading-relaxed break-words text-ink-2">{lastSaid.detail}</p>
        )}

        {run.branch && (
          <p className="mt-2 flex items-center gap-1.5 truncate font-mono text-xs text-ink-3">
            <GitBranch size={12} className="shrink-0" />
            {run.branch}
          </p>
        )}

        {/* The one thing anyone wants from a finished run, so it is a link rather than a sentence. */}
        {run.pullRequestUrl && (
          <a
            href={run.pullRequestUrl}
            target="_blank"
            rel="noreferrer"
            className="mt-2 flex items-center gap-1.5 text-xs font-medium text-ink-accent transition-colors hover:text-primary"
          >
            <GitPullRequest size={12} className="shrink-0" />
            Pull request #{run.pullRequestNumber}
          </a>
        )}

        {/* The window a waiting run is answered in: the run has stopped here and will not move
            without an answer. It appears only while the run is waiting at this step, so the same
            page reloaded mid-wait shows the same box with nothing sent. */}
        {gate !== null && (
          <AnswerWindow
            run={run}
            position={gate}
            words={words}
            wordsError={wordsError}
            offline={offline}
            onAnswered={onChanged}
          />
        )}

        {/* The last thing anyone does with a run: merge the pull request it opened, which also
            clears the run away. Only while there is a pull request to merge. */}
        {run.pullRequestNumber !== null && run.state === 'Finished' && (
          <button
            type="button"
            onClick={() => void merge()}
            disabled={isMerging || offline}
            title={offline ? CARD_DROP_REASONS.offline : "Merge this run's pull request and clear the run away"}
            className="mt-2 flex w-full items-center justify-center gap-1.5 rounded-lg bg-primary px-3 py-1.5 text-xs font-medium text-ink-inverse transition-colors hover:bg-primary-ink disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
          >
            {isMerging ? <Spinner size={13} /> : <GitMerge size={13} />}
            {isMerging ? 'Merging…' : 'Merge pull request'}
          </button>
        )}

        {mergeError && (
          <p className="mt-2 text-xs leading-relaxed break-words text-danger">{mergeError}</p>
        )}
      </div>

      {/* Cancelling asks first, in the card itself rather than in a pop-up: the footer swaps for
          what cancelling does and two buttons, the way a project card's footer swaps for its Run
          panel. */}
      {isConfirmingCancel ? (
        <div className="border-t border-hair px-3 py-2">
          <p className="text-xs leading-relaxed text-ink-2">{cancelQuestion(run)}</p>

          {cancelError && (
            <p className="mt-1.5 text-xs leading-relaxed break-words text-danger">{cancelError}</p>
          )}

          <div className="mt-2 flex items-center justify-end gap-2">
            <button
              type="button"
              onClick={() => {
                setIsConfirmingCancel(false)
                setCancelError(null)
              }}
              disabled={isCancelling}
              className="rounded px-2 py-1 text-xs font-medium text-ink-2 transition-colors hover:bg-hover hover:text-ink-1 disabled:opacity-50"
            >
              Go back
            </button>
            <button
              type="button"
              onClick={() => void cancel()}
              disabled={isCancelling}
              className="flex items-center gap-1.5 rounded border border-rule bg-raised px-2 py-1 text-xs font-medium text-ink-1 transition-colors hover:bg-hover-raised disabled:opacity-50"
            >
              {isCancelling ? <Spinner size={12} /> : <Ban size={12} />}
              {isCancelling ? 'Cancelling…' : 'Cancel run'}
            </button>
          </div>
        </div>
      ) : isConfirmingDiscard ? (
        <div className="border-t border-hair px-3 py-2">
          <p className="text-xs leading-relaxed text-ink-2">{discardSentence(run, cardHeldByOtherRun)}</p>

          {discardError && (
            <p className="mt-1.5 text-xs leading-relaxed break-words text-danger">{discardError}</p>
          )}

          <div className="mt-2 flex items-center justify-end gap-2">
            <button
              type="button"
              onClick={() => {
                setIsConfirmingDiscard(false)
                setDiscardError(null)
              }}
              disabled={isDiscarding}
              className="rounded px-2 py-1 text-xs font-medium text-ink-2 transition-colors hover:bg-hover hover:text-ink-1 disabled:opacity-50"
            >
              Go back
            </button>
            <button
              type="button"
              onClick={() => void discard()}
              disabled={isDiscarding}
              className="flex items-center gap-1.5 rounded border border-danger/40 bg-danger-wash px-2 py-1 text-xs font-medium text-danger transition-colors hover:bg-danger hover:text-ink-inverse disabled:opacity-50"
            >
              {isDiscarding ? <Spinner size={12} /> : <Trash2 size={12} />}
              {isDiscarding ? 'Discarding…' : 'Discard run'}
            </button>
          </div>
        </div>
      ) : (
        <div className="flex items-center justify-between border-t border-hair px-3 py-1.5">
          <button
            type="button"
            onClick={onToggle}
            className="flex items-center gap-1 text-xs text-ink-3 transition-colors hover:text-ink-1"
          >
            {isExpanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
            {isExpanded ? 'Hide steps' : `All ${run.steps.length} steps`}
          </button>

          <div className="flex items-center gap-3">
            {/* A going run stays cancellable offline; a paused one, or one at a gate, has no agent
                going, and its cancel closes the draft on GitHub, so it waits. */}
            {canCancel(run) && (
              <button
                type="button"
                onClick={() => setIsConfirmingCancel(true)}
                disabled={offline && cancelWaitsOffline(run)}
                title={
                  offline && cancelWaitsOffline(run)
                    ? CARD_DROP_REASONS.offline
                    : run.state === 'Working'
                      ? 'End the agent now and keep what it has done'
                      : 'End this run here'
                }
                className="flex items-center gap-1 text-xs text-ink-3 transition-colors hover:text-ink-1 disabled:opacity-50"
              >
                <Ban size={13} />
                Cancel
              </button>
            )}

            {canResume(run) && (
              <button
                type="button"
                onClick={() => void resume()}
                disabled={isMoving}
                title="Bring back the three choices at this run's decision"
                className="flex items-center gap-1 text-xs text-ink-3 transition-colors hover:text-ink-1 disabled:opacity-50"
              >
                {isMoving ? <Spinner size={13} /> : <Play size={13} />}
                Resume
              </button>
            )}

            {canRetry(run) && (
              <button
                type="button"
                onClick={() => void retry()}
                disabled={isMoving || offline}
                title={offline ? CARD_DROP_REASONS.offline : 'Retry this run from the step that ended it'}
                className="flex items-center gap-1 text-xs text-ink-3 transition-colors hover:text-ink-1 disabled:opacity-50"
              >
                {isMoving ? <Spinner size={13} /> : <RotateCcw size={13} />}
                Retry
              </button>
            )}

            {canDiscard(run) && (
              <button
                type="button"
                onClick={() => setIsConfirmingDiscard(true)}
                disabled={isDiscarding || isMoving || offline}
                title={
                  offline
                    ? CARD_DROP_REASONS.offline
                    : 'Forget this run, undo what it published and delete its working copy'
                }
                className="flex items-center gap-1 text-xs text-ink-3 transition-colors hover:text-danger disabled:opacity-50"
              >
                <Trash2 size={13} />
                Discard
              </button>
            )}
          </div>
        </div>
      )}

      {(canResume(run) || canRetry(run)) && moveError && (
        <p className="border-t border-hair px-3 py-2 text-xs leading-relaxed break-words text-danger">
          {moveError}
        </p>
      )}

      {isExpanded && (
        <ol className="border-t border-hair px-3 py-2">
          {run.steps.map((step, index) => {
            const startsStage = index === 0 || run.steps[index - 1].stage !== step.stage

            return (
              <Fragment key={index}>
                {startsStage && (
                  <li className="mt-2 mb-1 list-none text-[11px] font-semibold tracking-wide text-ink-3 uppercase first:mt-0">
                    {STAGE_LABEL[step.stage]}
                  </li>
                )}
                <StepRow
                  step={step}
                  drawn={drawnState(run.state, step)}
                  agent={labelOf(run, step)}
                  isOpen={openPosition === index}
                  onToggleOpen={() =>
                    setOpenPosition((current) => (current === index ? null : index))
                  }
                  events={events.filter((event) => event.position === index)}
                />
              </Fragment>
            )
          })}
        </ol>
      )}
    </article>
  )
}

/**
 * The position of the nearest earlier step of a kind, or null when there is none.
 *
 * The nearest, and never one further back: an older plan is not this run's plan. The engine reads
 * its handovers the same way (`AgentStepRunner.LastBefore`), so the page shows what the next step
 * would be handed.
 */
const lastBefore = (run: Run, position: number, kind: RunStepKind): number | null => {
  for (let earlier = position - 1; earlier >= 0; earlier--) {
    if (run.steps[earlier].kind === kind) {
      return earlier
    }
  }

  return null
}

/**
 * The window a waiting run is answered in: the material a person is deciding on, and one box.
 *
 * The primary entrance to a gate (#57) — the pull-request comment is the second — so it shows the
 * words themselves rather than linking to them. Sending is the only act here, and a second answer
 * cannot race the first: the endpoint refuses anything but the waiting step (#145), and the box
 * goes as soon as the run is no longer waiting at it.
 */
function AnswerWindow({
  run,
  position,
  words,
  wordsError,
  offline,
  onAnswered,
}: {
  run: Run
  /** The position of the waiting step; the material is what the steps before it said. */
  position: number
  /** The run's words, or null while they are being read. */
  words: StepWords[] | null
  wordsError: string | null
  /** GitHub can't be reached: an answer that carries the run on waits; Pause writes nothing there. */
  offline: boolean
  /** Called once the answer is taken, so the board stops drawing a run that is no longer waiting. */
  onAnswered: () => void
}) {
  const [answer, setAnswer] = useState('')
  const [isSending, setIsSending] = useState(false)
  const [refusal, setRefusal] = useState<string | null>(null)

  const step = run.steps[position]
  const plan = lastBefore(run, position, 'Plan')
  const review = lastBefore(run, position, 'Review')

  const deciding = isDecision(step)

  // A check pause is answered on the Check directly before it, which did not pass; a review pause
  // shows the last review instead. A Land-loop pause shows neither: its reason already names the
  // conflicted files, and the last review says nothing about the base branch.
  const check =
    deciding && step.origin === 'CheckLoop' && position > 0 && run.steps[position - 1].kind === 'Check'
      ? position - 1
      : null

  const showReview = check === null && review !== null && !(deciding && step.origin === 'LandLoop')

  const saidAt = (at: number) => words?.find((said) => said.position === at)?.words ?? null

  const send = async (choice?: DecideAnswer) => {
    setIsSending(true)
    setRefusal(null)

    try {
      // Continue with feedback sends the words in the box; Continue without resolution and Pause
      // have no words of their own.
      await answerRun(
        run.id,
        choice === undefined || choice === 'ContinueWithFeedback' ? answer : '',
        choice,
      )
      setAnswer('')
      onAnswered()
    } catch (caught) {
      // The server's own sentence, kept where the person is looking: it is the difference between
      // a run already answered and a working copy that is gone.
      setRefusal(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsSending(false)
    }
  }

  return (
    <div className="mt-3 rounded-lg border border-border-walk bg-walk-wash p-3">
      <p className="mb-2 flex items-center gap-1.5 text-xs font-medium text-ink-walk">
        <UserRound size={13} className="shrink-0 text-walk" />
        {step.name.toLowerCase()} — waiting for your answer
      </p>

      {wordsError && (
        <p className="mb-2 text-xs leading-relaxed break-words text-danger">{wordsError}</p>
      )}

      {words === null && !wordsError && (
        <p className="mb-2 text-xs text-ink-3">Reading what the run has said…</p>
      )}

      {/* Nothing about the material until it has been read: an unread plan and one the run never
          recorded must not look the same, or someone answers a gate without looking for a plan
          that exists. */}
      {words !== null && plan !== null && (
        <Material
          title="The plan"
          text={saidAt(plan)}
          missing="No plan was recorded for this run."
        />
      )}

      {/* The reason the loop stopped to ask: the category and question the reviewer or fixer named,
          or the tool's own reason (no progress, the review bound, or the check bound). */}
      {deciding && (
        <Material title="Why the loop stopped" text={step.detail} missing="No reason was kept." />
      )}

      {words !== null && deciding && check !== null && (
        <Material
          title="The check that did not pass"
          text={saidAt(check)}
          missing="This check left no words."
        />
      )}

      {words !== null && showReview && review !== null && (
        <Material title="The last review" text={saidAt(review)} missing="This review left no words." />
      )}

      <textarea
        value={answer}
        onChange={(event) => setAnswer(event.target.value)}
        disabled={isSending}
        rows={3}
        placeholder={deciding ? 'Answer and continue with feedback…' : 'Type your answer…'}
        aria-label="Your answer"
        className="w-full resize-y rounded-md border border-rule bg-sunken px-2 py-1.5 text-xs leading-relaxed text-ink-1 transition-colors placeholder:text-ink-3 focus:border-walk focus:outline-none disabled:opacity-60"
      />

      <button
        type="button"
        onClick={() => void send(deciding ? 'ContinueWithFeedback' : undefined)}
        disabled={isSending || answer.trim().length === 0 || offline}
        title={offline ? CARD_DROP_REASONS.offline : deciding ? 'Another round, carrying your words' : undefined}
        className="mt-2 flex w-full items-center justify-center gap-1.5 rounded-lg bg-walk px-3 py-1.5 text-xs font-medium text-ink-inverse transition-colors hover:bg-ink-walk disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
      >
        {isSending ? <Spinner size={13} /> : <Send size={13} />}
        {isSending ? 'Sending…' : deciding ? 'Continue with feedback' : 'Send'}
      </button>

      {/* A decision has two other choices: continue without resolution, or rest the run. */}
      {deciding && (
        <div className="mt-2 flex gap-2">
          <button
            type="button"
            onClick={() => void send('ContinueWithoutResolution')}
            disabled={isSending || offline}
            title={
              offline ? CARD_DROP_REASONS.offline : 'End the loop with the problem still open and carry the run on'
            }
            className="flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-rule bg-raised px-3 py-1.5 text-xs font-medium text-ink-1 transition-colors hover:bg-hover-raised disabled:cursor-not-allowed disabled:opacity-60"
          >
            Continue without resolution
          </button>
          <button
            type="button"
            onClick={() => void send('Pause')}
            disabled={isSending}
            title="Rest the run here and keep its draft pull request open; resume or cancel it from the card"
            className="flex flex-1 items-center justify-center gap-1.5 rounded-lg border border-rule bg-raised px-3 py-1.5 text-xs font-medium text-ink-1 transition-colors hover:bg-hover-raised disabled:cursor-not-allowed disabled:opacity-60"
          >
            Pause run
          </button>
        </div>
      )}

      {refusal && (
        <p className="mt-2 text-xs leading-relaxed break-words text-danger">{refusal}</p>
      )}
    </div>
  )
}

/** One piece of the material a person is deciding on: what it is, and the step's own words. */
function Material({ title, text, missing }: { title: string; text: string | null; missing: string }) {
  return (
    <div className="mb-2">
      <p className="mb-1 text-[11px] font-semibold tracking-wide text-ink-3 uppercase">{title}</p>
      {text ? (
        <pre className="max-h-40 overflow-y-auto rounded-md bg-sunken px-2 py-1.5 font-sans text-xs leading-relaxed break-words whitespace-pre-wrap text-ink-2">
          {text}
        </pre>
      ) : (
        <p className="text-xs text-ink-3">{missing}</p>
      )}
    </div>
  )
}

function StepRow({
  step,
  drawn,
  agent,
  isOpen,
  onToggleOpen,
  events,
}: {
  step: RunStep
  /** The step's state as it is drawn: skipped, when it is waiting in a run that has ended. */
  drawn: DrawnStepState
  /**
   * Who performed this step, already resolved against the run's default: what it ran with once it
   * has run, or the agent and model it asked for before that.
   */
  agent: string
  isOpen: boolean
  onToggleOpen: () => void
  events: RunEvent[]
}) {
  // Prepare and land are one deterministic git or GitHub action each, already fully said by the
  // one sentence above — there is nothing inside them to open. Only the agent's three steps have a
  // transcript worth showing.
  const canOpen = step.performer === 'Agent'

  return (
    <li className="py-1.5">
      <div className="flex gap-2.5">
        <span className="mt-0.5 shrink-0">
          <StepIcon state={drawn} />
        </span>

        <div className="min-w-0 flex-1">
          <div className="flex items-baseline gap-2">
            <span className="text-xs font-medium text-ink-2">{step.name.toLowerCase()}</span>
            {step.attempt > 1 && (
              <span className="font-mono text-[11px] text-ink-3">attempt {step.attempt}</span>
            )}
            {step.performer === 'Tool' && (
              <Wrench size={11} className="shrink-0 text-hue-teal" aria-label="the tool" />
            )}
            {/* A person's step names no agent: there was none. Drawing it as one would say the
                machine answered its own gate. */}
            {step.performer === 'Person' && (
              <UserRound size={11} className="shrink-0 text-walk" aria-label="a person" />
            )}
            {step.performer === 'Agent' && (
              <>
                <Bot size={11} className="shrink-0 text-hue-violet" aria-label="the agent" />
                {/* Cut short rather than wrapped on a narrow card; the whole label is on hover. */}
                <span className="min-w-0 truncate font-mono text-[11px] text-ink-3" title={agent}>
                  {agent}
                </span>
              </>
            )}
            {step.durationSeconds !== null && (
              <span className={clsx('font-mono text-xs text-ink-3', !canOpen && 'ml-auto')}>
                {step.durationSeconds}s
              </span>
            )}
            {canOpen && (
              <button
                type="button"
                onClick={onToggleOpen}
                className="ml-auto flex items-center gap-0.5 text-xs text-ink-3 transition-colors hover:text-ink-1"
              >
                {isOpen ? <ChevronDown size={12} /> : <ChevronRight size={12} />}
                {isOpen ? 'Hide' : 'What happened'}
              </button>
            )}
          </div>

          {step.detail && (
            <p className="mt-0.5 text-xs leading-relaxed break-words text-ink-3">{step.detail}</p>
          )}

          {canOpen && isOpen && (
            <div className="mt-1.5">
              <StepTranscript events={events} state={drawn} />
            </div>
          )}
        </div>
      </div>
    </li>
  )
}

function StepIcon({ state }: { state: DrawnStepState }) {
  // Named for a screen reader, since the colour and the shape are all a sighted reader gets. An
  // image by role too, or some readers pass over a label on an SVG.
  const named = { role: 'img', 'aria-label': STEP_STATE_WORDS[state] }

  switch (state) {
    case 'Running':
      return (
        <span className="text-selected" {...named}>
          <Spinner size={13} />
        </span>
      )
    case 'Succeeded':
      return <CheckCircle2 size={13} className="text-primary" {...named} />
    case 'FixRequested':
      // A fix was asked for, and follows in a step of its own; this step is not run again. Not the
      // wrench, which the legend gives to the tool's own steps.
      return <CornerDownRight size={13} className="text-walk" {...named} />
    case 'Failed':
      return <XCircle size={13} className="text-danger" {...named} />
    case 'Interrupted':
      return <PowerOff size={13} className="text-ink-3" {...named} />
    case 'Paused':
      return <PauseIcon size={13} className="text-walk" {...named} />
    case 'Skipped':
      return <MinusCircle size={13} className="text-ink-3" {...named} />
    case 'Cancelled':
      return <Ban size={13} className="text-ink-3" {...named} />
    default:
      return <Circle size={13} className="text-ink-3" {...named} />
  }
}

const STEP_STATE_WORDS: Record<DrawnStepState, string> = {
  Waiting: 'waiting',
  Running: 'running',
  Succeeded: 'succeeded',
  FixRequested: 'a fix was asked for',
  Failed: 'failed',
  Interrupted: 'interrupted',
  Skipped: 'skipped',
  Cancelled: 'cancelled',
  Paused: 'paused',
}

function RunStatePill({ state }: { state: RunState }) {
  // "Waiting" rather than "idle": nothing is wrong, but nothing will move it either, and that has
  // to be distinguishable from work in progress at a glance. Cancelled is neutral on purpose: a
  // person's decision, and never to be mistaken for the red of a failure. Interrupted shares that
  // look: the tool stopping, or the allowance running out, is neither a fault nor a decision, so it
  // is never red either. Paused is the walk colour: the run rests, and a person's Resume or Cancel
  // is what moves it.
  const look = {
    Idle: { label: 'waiting', className: 'bg-walk-wash text-ink-walk' },
    Working: { label: 'working', className: 'bg-selected-wash text-ink-1' },
    Failed: { label: 'failed', className: 'bg-danger-wash text-danger' },
    Finished: { label: 'finished', className: 'bg-primary-wash text-primary-ink' },
    Cancelled: { label: 'cancelled', className: 'bg-sunken text-ink-2' },
    Interrupted: { label: 'interrupted', className: 'bg-sunken text-ink-2' },
    Paused: { label: 'paused', className: 'bg-walk-wash text-ink-walk' },
    Queued: { label: 'waiting to start', className: 'bg-sunken text-ink-2' },
  }[state]

  return (
    <span className={clsx('rounded px-1.5 py-0.5 text-xs font-medium', look.className)}>
      {look.label}
    </span>
  )
}

const segmentColour = (state: DrawnStepState) =>
  ({
    Waiting: 'bg-sunken-2',
    Running: 'bg-selected animate-pulse',
    Succeeded: 'bg-primary',
    FixRequested: 'bg-walk',
    Failed: 'bg-danger',
    Interrupted: 'bg-ink-3',
    Skipped: 'bg-sunken',
    Cancelled: 'bg-frame',
    Paused: 'bg-walk',
  })[state]
