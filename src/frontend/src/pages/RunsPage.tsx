import { Fragment, useState } from 'react'
import {
  AlertTriangle,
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
  Loader2,
  MinusCircle,
  PowerOff,
  RotateCcw,
  Send,
  Trash2,
  UserRound,
  Wrench,
  XCircle,
} from 'lucide-react'
import clsx from 'clsx'
import {
  STAGES,
  STAGE_LABEL,
  STAGE_PURPOSE,
  answerRun,
  drawnState,
  cancelRun,
  discardRun,
  endedUnfinished,
  mergeRun,
  resumeRun,
  type DecideAnswer,
  type DrawnStepState,
  type Run,
  type RunColumn,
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
  error,
  hasLoaded,
  onChanged,
}: {
  runs: Run[]
  error: string | null
  hasLoaded: boolean
  /** Called after a run changes on this machine — discarded, merged, answered, cancelled — so the list catches up. */
  onChanged: () => void
}) {
  const [expanded, setExpanded] = useState<string | null>(null)

  return (
    <div className="p-6">
      <header className="mb-5">
        <h2 className="text-xl font-semibold text-gray-100">Runs</h2>
        <p className="text-sm text-gray-400">
          {hasLoaded
            ? `${runs.length} run${runs.length === 1 ? '' : 's'} on this machine, kept even if the tool restarts`
            : 'Reading…'}
        </p>
      </header>

      {error && (
        <div className="mb-6 flex items-start gap-3 rounded-lg border border-red-800 bg-red-950/50 px-4 py-3">
          <AlertTriangle size={18} className="mt-0.5 shrink-0 text-red-400" />
          <div>
            <p className="font-medium text-red-200">Could not read the runs</p>
            <p className="mt-1 font-mono text-sm break-words text-red-300">{error}</p>
          </div>
        </div>
      )}

      <Legend />

      <div className="flex gap-4 overflow-x-auto pb-4">
        {STAGES.map((stage) => (
          <StepColumn
            key={stage}
            stage={stage}
            runs={runs.filter((run) => columnOf(run) === stage)}
            expanded={expanded}
            onToggle={(id) => setExpanded((current) => (current === id ? null : id))}
            onChanged={onChanged}
          />
        ))}
      </div>

      {hasLoaded && runs.length === 0 && (
        <p className="mt-2 text-sm text-gray-500">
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

function Legend() {
  return (
    <div className="mb-4 flex flex-wrap items-center gap-x-5 gap-y-2 text-xs text-gray-500">
      <span className="flex items-center gap-1.5">
        <Wrench size={13} className="text-cyan-400" />
        the tool does this, as deterministic git and GitHub calls
      </span>
      <span className="flex items-center gap-1.5">
        <Bot size={13} className="text-violet-400" />
        the agent does this, and it edits files and nothing else
      </span>
      <span className="flex items-center gap-1.5">
        <UserRound size={13} className="text-amber-400" />
        a person does this, and the run waits until they answer
      </span>
      <span className="flex items-center gap-1.5">
        <span className="h-2 w-6 rounded-full bg-gray-700" />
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
      className="flex items-center gap-1 font-mono text-xs text-gray-500"
      title={mixed ? `steps used ${agents.join(', ')}` : undefined}
    >
      <Bot size={11} className="shrink-0 text-violet-500/70" aria-label="the agent" />
      {mixed ? 'mixed' : agents[0]}
    </span>
  )
}

function StepColumn({
  stage,
  runs,
  expanded,
  onToggle,
  onChanged,
}: {
  stage: RunColumn
  runs: Run[]
  expanded: string | null
  onToggle: (id: string) => void
  onChanged: () => void
}) {
  return (
    <section className="flex w-80 shrink-0 flex-col rounded-xl bg-gray-800/60">
      <header className="rounded-t-xl border-t-2 border-b border-gray-700 border-t-gray-500/70 px-4 py-3">
        <div className="flex items-center justify-between">
          <h3 className="font-medium text-gray-200">{STAGE_LABEL[stage]}</h3>
          <span className="rounded-full bg-gray-700 px-2 py-0.5 text-xs text-gray-300">
            {runs.length}
          </span>
        </div>
        <p className="mt-1 text-xs text-gray-500">{STAGE_PURPOSE[stage]}</p>
      </header>

      <div className="flex flex-col gap-3 p-3">
        {runs.length === 0 ? (
          <p className="px-1 py-6 text-center text-sm text-gray-600">Nothing here</p>
        ) : (
          runs.map((run) => (
            <RunCard
              key={run.id}
              run={run}
              isExpanded={expanded === run.id}
              onToggle={() => onToggle(run.id)}
              onChanged={onChanged}
            />
          ))
        )}
      </div>
    </section>
  )
}

function RunCard({
  run,
  isExpanded,
  onToggle,
  onChanged,
}: {
  run: Run
  isExpanded: boolean
  onToggle: () => void
  onChanged: () => void
}) {
  const [isDiscarding, setIsDiscarding] = useState(false)
  const [isMerging, setIsMerging] = useState(false)
  const [mergeError, setMergeError] = useState<string | null>(null)
  const [isConfirmingCancel, setIsConfirmingCancel] = useState(false)
  const [isCancelling, setIsCancelling] = useState(false)
  const [cancelError, setCancelError] = useState<string | null>(null)
  // The attempts a resume was pressed at: the button stays off until the refreshed run counts one more.
  const [resumedAt, setResumedAt] = useState<number | null>(null)
  const [resumeError, setResumeError] = useState<string | null>(null)
  const acting = run.steps.find((step) => step.state === 'Running')
  const lastSaid = acting ?? [...run.steps].reverse().find((step) => step.detail !== null)

  // Tracked by position, not name, because two steps in one run can share a name.
  const [openPosition, setOpenPosition] = useState<number | null>(null)
  const attempts = run.steps.reduce((sum, step) => sum + step.attempt, 0)
  const isResuming = resumedAt === attempts
  const events = useRunEvents(openPosition !== null ? run.id : null, attempts)

  // The gate, as the engine itself decides it (`RunCoordinator.WaitingAt`): the step the run has
  // actually reached, an approve step — which only a person performs — and still waiting. Every
  // step starts waiting, so the moment it began is what keeps a gate the run has not walked to yet
  // from opening its box early.
  const at = run.currentPosition
  const gate =
    at !== null &&
    run.steps[at].performer === 'Person' &&
    run.steps[at].state === 'Waiting' &&
    run.steps[at].startedAt !== null
      ? at
      : null

  const { words, error: wordsError } = useRunWords(gate !== null ? run.id : null)

  // The server's own rule (`RunCoordinator.Uncancellable`): a run that is working or waiting at a
  // person's step, whose last step has not started. Publishing is short, and half of it is worse.
  const canCancel =
    (run.state === 'Working' || gate !== null) && run.steps[run.steps.length - 1].state === 'Waiting'

  // The server's rule; the page never works out the starting point itself.
  const canResume = endedUnfinished(run.state) && run.directory !== null

  const resume = async () => {
    setResumedAt(attempts)
    setResumeError(null)

    try {
      await resumeRun(run.id)
      onChanged()
    } catch (caught) {
      setResumedAt(null)
      setResumeError(caught instanceof Error ? caught.message : String(caught))
    }
  }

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

    try {
      await discardRun(run.id)
    } finally {
      setIsDiscarding(false)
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
    <article className="rounded-lg border border-gray-700 bg-gray-900 transition-colors hover:border-gray-600">
      <div className="p-3">
        <div className="mb-2 flex items-center gap-2 text-xs text-gray-500">
          {run.cardNumber !== null && <span className="font-mono">#{run.cardNumber}</span>}
          <RunStatePill state={run.state} />
          <RunAgent run={run} />
          {run.cardUrl && (
            <a
              href={run.cardUrl}
              target="_blank"
              rel="noreferrer"
              className="ml-auto text-gray-500 transition-colors hover:text-blue-400"
              aria-label="Open the card on GitHub"
            >
              <ExternalLink size={14} />
            </a>
          )}
        </div>

        <p className="text-sm leading-snug text-gray-100">{run.cardTitle || run.repository}</p>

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
          <p className="mt-2.5 text-xs leading-relaxed text-gray-400">{lastSaid.detail}</p>
        )}

        {run.branch && (
          <p className="mt-2 flex items-center gap-1.5 truncate font-mono text-xs text-gray-600">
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
            className="mt-2 flex items-center gap-1.5 text-xs font-medium text-emerald-400 transition-colors hover:text-emerald-300"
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
            onAnswered={onChanged}
          />
        )}

        {/* The last thing anyone does with a run: merge the pull request it opened, which also
            clears the run away. Only while there is a pull request to merge. */}
        {run.pullRequestNumber !== null && run.state === 'Finished' && (
          <button
            type="button"
            onClick={() => void merge()}
            disabled={isMerging}
            title="Merge this run's pull request and clear the run away"
            className="mt-2 flex w-full items-center justify-center gap-1.5 rounded-lg bg-emerald-600 px-3 py-1.5 text-xs font-medium text-white transition-colors hover:bg-emerald-500 disabled:cursor-not-allowed disabled:bg-gray-700 disabled:text-gray-400"
          >
            {isMerging ? <Loader2 size={13} className="animate-spin" /> : <GitMerge size={13} />}
            {isMerging ? 'Merging…' : 'Merge pull request'}
          </button>
        )}

        {mergeError && (
          <p className="mt-2 text-xs leading-relaxed break-words text-red-300">{mergeError}</p>
        )}
      </div>

      {/* Cancelling asks first, in the card itself rather than in a pop-up: the footer swaps for
          what cancelling does and two buttons, the way a project card's footer swaps for its Run
          panel. */}
      {isConfirmingCancel ? (
        <div className="border-t border-gray-800 px-3 py-2">
          <p className="text-xs leading-relaxed text-gray-400">
            {gate !== null
              ? 'Cancel this run? It ends here instead of waiting for an answer.'
              : 'Cancel this run? The agent is ended now, and what it has done so far is committed and pushed.'}
          </p>

          {cancelError && (
            <p className="mt-1.5 text-xs leading-relaxed break-words text-red-300">{cancelError}</p>
          )}

          <div className="mt-2 flex items-center justify-end gap-2">
            <button
              type="button"
              onClick={() => {
                setIsConfirmingCancel(false)
                setCancelError(null)
              }}
              disabled={isCancelling}
              className="rounded px-2 py-1 text-xs font-medium text-gray-300 transition-colors hover:bg-gray-800 hover:text-white disabled:opacity-50"
            >
              Go back
            </button>
            <button
              type="button"
              onClick={() => void cancel()}
              disabled={isCancelling}
              className="flex items-center gap-1.5 rounded bg-gray-700 px-2 py-1 text-xs font-medium text-gray-100 transition-colors hover:bg-gray-600 disabled:opacity-50"
            >
              {isCancelling ? <Loader2 size={12} className="animate-spin" /> : <Ban size={12} />}
              {isCancelling ? 'Cancelling…' : 'Cancel run'}
            </button>
          </div>
        </div>
      ) : (
        <div className="flex items-center justify-between border-t border-gray-800 px-3 py-1.5">
          <button
            type="button"
            onClick={onToggle}
            className="flex items-center gap-1 text-xs text-gray-500 transition-colors hover:text-gray-300"
          >
            {isExpanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
            {isExpanded ? 'Hide steps' : `All ${run.steps.length} steps`}
          </button>

          <div className="flex items-center gap-3">
            {canCancel && (
              <button
                type="button"
                onClick={() => setIsConfirmingCancel(true)}
                title="End the agent now and keep what it has done"
                className="flex items-center gap-1 text-xs text-gray-500 transition-colors hover:text-gray-200"
              >
                <Ban size={13} />
                Cancel
              </button>
            )}

            {canResume && (
              <button
                type="button"
                onClick={() => void resume()}
                disabled={isResuming}
                title="Continue this run from the step that ended it"
                className="flex items-center gap-1 text-xs text-gray-500 transition-colors hover:text-gray-200 disabled:opacity-50"
              >
                {isResuming ? <Loader2 size={13} className="animate-spin" /> : <RotateCcw size={13} />}
                Resume
              </button>
            )}

            <button
              type="button"
              onClick={() => void discard()}
              disabled={isDiscarding || isResuming}
              title="Forget this run and delete its working copy"
              className="flex items-center gap-1 text-xs text-gray-600 transition-colors hover:text-red-400 disabled:opacity-50"
            >
              <Trash2 size={13} />
              Discard
            </button>
          </div>
        </div>
      )}

      {canResume && resumeError && (
        <p className="border-t border-gray-800 px-3 py-2 text-xs leading-relaxed break-words text-red-300">
          {resumeError}
        </p>
      )}

      {isExpanded && (
        <ol className="border-t border-gray-800 px-3 py-2">
          {run.steps.map((step, index) => {
            const startsStage = index === 0 || run.steps[index - 1].stage !== step.stage

            return (
              <Fragment key={index}>
                {startsStage && (
                  <li className="mt-2 mb-1 list-none text-[11px] font-semibold tracking-wide text-gray-600 uppercase first:mt-0">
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
  onAnswered,
}: {
  run: Run
  /** The position of the waiting step; the material is what the steps before it said. */
  position: number
  /** The run's words, or null while they are being read. */
  words: StepWords[] | null
  wordsError: string | null
  /** Called once the answer is taken, so the board stops drawing a run that is no longer waiting. */
  onAnswered: () => void
}) {
  const [answer, setAnswer] = useState('')
  const [isSending, setIsSending] = useState(false)
  const [refusal, setRefusal] = useState<string | null>(null)

  const step = run.steps[position]
  const plan = lastBefore(run, position, 'Plan')
  const review = lastBefore(run, position, 'Review')

  // A pause is an approve step a loop inserted, recognised by its origin and not its name — the
  // same way a Fix is an Edit named "Fix". It is the one gate a person answers with three choices
  // rather than one; a workflow's own approve step is answered with words alone.
  const deciding = step.kind === 'Approve' && step.origin !== 'Workflow'

  const saidAt = (at: number) => words?.find((said) => said.position === at)?.words ?? null

  const send = async (choice?: DecideAnswer) => {
    // Stopping ends the run for good, so it asks first, the way Discard and Merge do: a mistaken
    // Continue or Accept can be undone by another answer, a Stop cannot.
    if (choice === 'Stop' && !window.confirm('Stop this run? It is cancelled and will not move again.')) {
      return
    }

    setIsSending(true)
    setRefusal(null)

    try {
      // Continue sends the words in the box; Accept and Stop have no words of their own.
      await answerRun(run.id, choice === 'Accept' || choice === 'Stop' ? '' : answer, choice)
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
    <div className="mt-3 rounded-lg border border-amber-900/60 bg-amber-950/20 p-3">
      <p className="mb-2 flex items-center gap-1.5 text-xs font-medium text-amber-200">
        <UserRound size={13} className="shrink-0 text-amber-400" />
        {step.name.toLowerCase()} — waiting for your answer
      </p>

      {wordsError && (
        <p className="mb-2 text-xs leading-relaxed break-words text-red-300">{wordsError}</p>
      )}

      {words === null && !wordsError && (
        <p className="mb-2 text-xs text-gray-500">Reading what the run has said…</p>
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

      {/* The reason the review loop paused: the category and question the reviewer or fixer named,
          or the tool's own reason (no progress, or the bound). Shown above the last review. */}
      {deciding && (
        <Material title="Why the run paused" text={step.detail} missing="The pause left no reason." />
      )}

      {words !== null && review !== null && (
        <Material title="The last review" text={saidAt(review)} missing="This review left no words." />
      )}

      <textarea
        value={answer}
        onChange={(event) => setAnswer(event.target.value)}
        disabled={isSending}
        rows={3}
        placeholder={deciding ? 'Answer and continue…' : 'Type your answer…'}
        aria-label="Your answer"
        className="w-full resize-y rounded-md border border-gray-700 bg-gray-950/60 px-2 py-1.5 text-xs leading-relaxed text-gray-200 transition-colors placeholder:text-gray-600 focus:border-amber-600 focus:outline-none disabled:opacity-60"
      />

      <button
        type="button"
        onClick={() => void send(deciding ? 'Continue' : undefined)}
        disabled={isSending || answer.trim().length === 0}
        className="mt-2 flex w-full items-center justify-center gap-1.5 rounded-lg bg-amber-600 px-3 py-1.5 text-xs font-medium text-white transition-colors hover:bg-amber-500 disabled:cursor-not-allowed disabled:bg-gray-700 disabled:text-gray-400"
      >
        {isSending ? <Loader2 size={13} className="animate-spin" /> : <Send size={13} />}
        {isSending ? 'Sending…' : deciding ? 'Continue' : 'Send'}
      </button>

      {/* A pause has two other choices: accept the change as it is, or cancel the run. */}
      {deciding && (
        <div className="mt-2 flex gap-2">
          <button
            type="button"
            onClick={() => void send('Accept')}
            disabled={isSending}
            className="flex flex-1 items-center justify-center gap-1.5 rounded-lg bg-gray-700 px-3 py-1.5 text-xs font-medium text-gray-100 transition-colors hover:bg-gray-600 disabled:cursor-not-allowed disabled:opacity-60"
          >
            Accept as it is
          </button>
          <button
            type="button"
            onClick={() => void send('Stop')}
            disabled={isSending}
            className="flex flex-1 items-center justify-center gap-1.5 rounded-lg bg-red-800/60 px-3 py-1.5 text-xs font-medium text-red-100 transition-colors hover:bg-red-700/60 disabled:cursor-not-allowed disabled:opacity-60"
          >
            Stop
          </button>
        </div>
      )}

      {refusal && (
        <p className="mt-2 text-xs leading-relaxed break-words text-red-300">{refusal}</p>
      )}
    </div>
  )
}

/** One piece of the material a person is deciding on: what it is, and the step's own words. */
function Material({ title, text, missing }: { title: string; text: string | null; missing: string }) {
  return (
    <div className="mb-2">
      <p className="mb-1 text-[11px] font-semibold tracking-wide text-gray-500 uppercase">{title}</p>
      {text ? (
        <pre className="max-h-40 overflow-y-auto rounded-md bg-gray-950/60 px-2 py-1.5 font-sans text-xs leading-relaxed break-words whitespace-pre-wrap text-gray-300">
          {text}
        </pre>
      ) : (
        <p className="text-xs text-gray-600">{missing}</p>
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
            <span className="text-xs font-medium text-gray-300">{step.name.toLowerCase()}</span>
            {step.attempt > 1 && (
              <span className="font-mono text-[11px] text-gray-600">attempt {step.attempt}</span>
            )}
            {step.performer === 'Tool' && (
              <Wrench size={11} className="shrink-0 text-cyan-500/70" aria-label="the tool" />
            )}
            {/* A person's step names no agent: there was none. Drawing it as one would say the
                machine answered its own gate. */}
            {step.performer === 'Person' && (
              <UserRound size={11} className="shrink-0 text-amber-500/70" aria-label="a person" />
            )}
            {step.performer === 'Agent' && (
              <>
                <Bot size={11} className="shrink-0 text-violet-500/70" aria-label="the agent" />
                {/* Cut short rather than wrapped on a narrow card; the whole label is on hover. */}
                <span className="min-w-0 truncate font-mono text-[11px] text-gray-500" title={agent}>
                  {agent}
                </span>
              </>
            )}
            {step.durationSeconds !== null && (
              <span className={clsx('font-mono text-xs text-gray-600', !canOpen && 'ml-auto')}>
                {step.durationSeconds}s
              </span>
            )}
            {canOpen && (
              <button
                type="button"
                onClick={onToggleOpen}
                className="ml-auto flex items-center gap-0.5 text-xs text-gray-600 transition-colors hover:text-gray-300"
              >
                {isOpen ? <ChevronDown size={12} /> : <ChevronRight size={12} />}
                {isOpen ? 'Hide' : 'What happened'}
              </button>
            )}
          </div>

          {step.detail && (
            <p className="mt-0.5 text-xs leading-relaxed break-words text-gray-500">{step.detail}</p>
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
      return <Loader2 size={13} className="animate-spin text-blue-400" {...named} />
    case 'Succeeded':
      return <CheckCircle2 size={13} className="text-emerald-400" {...named} />
    case 'FixRequested':
      // A fix was asked for, and follows in a step of its own; this step is not run again. Not the
      // wrench, which the legend gives to the tool's own steps.
      return <CornerDownRight size={13} className="text-amber-400" {...named} />
    case 'Failed':
      return <XCircle size={13} className="text-red-400" {...named} />
    case 'Interrupted':
      return <PowerOff size={13} className="text-gray-400" {...named} />
    case 'Skipped':
      return <MinusCircle size={13} className="text-gray-700" {...named} />
    case 'Cancelled':
      return <Ban size={13} className="text-gray-400" {...named} />
    default:
      return <Circle size={13} className="text-gray-700" {...named} />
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
}

function RunStatePill({ state }: { state: RunState }) {
  // "Waiting" rather than "idle": nothing is wrong, but nothing will move it either, and that has
  // to be distinguishable from work in progress at a glance. Cancelled is neutral on purpose: a
  // person's decision, and never to be mistaken for the red of a failure. Interrupted shares that
  // look: the tool stopping is neither a fault nor a decision, so it is never red either.
  const look = {
    Idle: { label: 'waiting', className: 'bg-amber-900/50 text-amber-200' },
    Working: { label: 'working', className: 'bg-blue-900/50 text-blue-200' },
    Failed: { label: 'failed', className: 'bg-red-900/50 text-red-200' },
    Finished: { label: 'finished', className: 'bg-emerald-900/50 text-emerald-200' },
    Cancelled: { label: 'cancelled', className: 'bg-gray-700 text-gray-200' },
    Interrupted: { label: 'interrupted', className: 'bg-gray-700 text-gray-200' },
  }[state]

  return (
    <span className={clsx('rounded px-1.5 py-0.5 text-xs font-medium', look.className)}>
      {look.label}
    </span>
  )
}

const segmentColour = (state: DrawnStepState) =>
  ({
    Waiting: 'bg-gray-700',
    Running: 'bg-blue-500 animate-pulse',
    Succeeded: 'bg-emerald-500',
    FixRequested: 'bg-amber-500',
    Failed: 'bg-red-500',
    Interrupted: 'bg-gray-500',
    Skipped: 'bg-gray-800',
    Cancelled: 'bg-gray-400',
  })[state]
