import { Fragment, useState } from 'react'
import {
  AlertTriangle,
  Bot,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Circle,
  ExternalLink,
  GitBranch,
  GitMerge,
  GitPullRequest,
  Loader2,
  MinusCircle,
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
  discardRun,
  mergeRun,
  type Run,
  type RunColumn,
  type RunState,
  type RunStep,
  type RunStepState,
} from '../api/runs'
import type { RunEvent } from '../api/runEvents'
import { useRunEvents } from '../hooks/useRunEvents'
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
  /** Called after a run is discarded, so the list stops showing something that is gone. */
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
            onDiscarded={onChanged}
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
  onDiscarded,
}: {
  stage: RunColumn
  runs: Run[]
  expanded: string | null
  onToggle: (id: string) => void
  onDiscarded: () => void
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
              onDiscarded={onDiscarded}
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
  onDiscarded,
}: {
  run: Run
  isExpanded: boolean
  onToggle: () => void
  onDiscarded: () => void
}) {
  const [isDiscarding, setIsDiscarding] = useState(false)
  const [isMerging, setIsMerging] = useState(false)
  const [mergeError, setMergeError] = useState<string | null>(null)
  const acting = run.steps.find((step) => step.state === 'Running')
  const lastSaid = acting ?? [...run.steps].reverse().find((step) => step.detail !== null)

  // Tracked by position, not name, because two steps in one run can share a name.
  const [openPosition, setOpenPosition] = useState<number | null>(null)
  const events = useRunEvents(openPosition !== null ? run.id : null)

  const discard = async () => {
    setIsDiscarding(true)

    try {
      await discardRun(run.id)
    } finally {
      setIsDiscarding(false)
      onDiscarded()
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
      onDiscarded()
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
                segmentColour(step.state),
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

      <div className="flex items-center justify-between border-t border-gray-800 px-3 py-1.5">
        <button
          type="button"
          onClick={onToggle}
          className="flex items-center gap-1 text-xs text-gray-500 transition-colors hover:text-gray-300"
        >
          {isExpanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          {isExpanded ? 'Hide steps' : `All ${run.steps.length} steps`}
        </button>

        <button
          type="button"
          onClick={() => void discard()}
          disabled={isDiscarding}
          title="Forget this run and delete its working copy"
          className="flex items-center gap-1 text-xs text-gray-600 transition-colors hover:text-red-400 disabled:opacity-50"
        >
          <Trash2 size={13} />
          Discard
        </button>
      </div>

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

function StepRow({
  step,
  agent,
  isOpen,
  onToggleOpen,
  events,
}: {
  step: RunStep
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
          <StepIcon state={step.state} />
        </span>

        <div className="min-w-0 flex-1">
          <div className="flex items-baseline gap-2">
            <span className="text-xs font-medium text-gray-300">{step.name.toLowerCase()}</span>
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
              <StepTranscript events={events} state={step.state} />
            </div>
          )}
        </div>
      </div>
    </li>
  )
}

function StepIcon({ state }: { state: RunStepState }) {
  switch (state) {
    case 'Running':
      return <Loader2 size={13} className="animate-spin text-blue-400" />
    case 'Succeeded':
      return <CheckCircle2 size={13} className="text-emerald-400" />
    case 'Failed':
      return <XCircle size={13} className="text-red-400" />
    case 'Skipped':
      return <MinusCircle size={13} className="text-gray-700" />
    default:
      return <Circle size={13} className="text-gray-700" />
  }
}

function RunStatePill({ state }: { state: RunState }) {
  // "Waiting" rather than "idle": nothing is wrong, but nothing will move it either, and that has
  // to be distinguishable from work in progress at a glance.
  const look = {
    Idle: { label: 'waiting', className: 'bg-amber-900/50 text-amber-200' },
    Working: { label: 'working', className: 'bg-blue-900/50 text-blue-200' },
    Failed: { label: 'failed', className: 'bg-red-900/50 text-red-200' },
    Finished: { label: 'finished', className: 'bg-emerald-900/50 text-emerald-200' },
  }[state]

  return (
    <span className={clsx('rounded px-1.5 py-0.5 text-xs font-medium', look.className)}>
      {look.label}
    </span>
  )
}

const segmentColour = (state: RunStepState) =>
  ({
    Waiting: 'bg-gray-700',
    Running: 'bg-blue-500 animate-pulse',
    Succeeded: 'bg-emerald-500',
    Failed: 'bg-red-500',
    Skipped: 'bg-gray-800',
  })[state]
