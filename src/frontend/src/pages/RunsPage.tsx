import { useState } from 'react'
import {
  AlertTriangle,
  Bot,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Circle,
  ExternalLink,
  GitBranch,
  GitPullRequest,
  Loader2,
  MinusCircle,
  Trash2,
  Wrench,
  XCircle,
} from 'lucide-react'
import clsx from 'clsx'
import {
  RUN_STEPS,
  STEP_PERFORMER,
  STEP_PURPOSE,
  discardRun,
  type Run,
  type RunColumn,
  type RunState,
  type RunStep,
  type RunStepName,
  type RunStepState,
} from '../api/runs'
import type { RunEvent } from '../api/runEvents'
import { useRunEvents } from '../hooks/useRunEvents'
import { StepTranscript } from '../components/StepTranscript'

/**
 * The run board: the second of two boards, and deliberately not the same board.
 *
 * Its columns are the five steps of a run, which are facts about a process. The GitHub board's
 * columns are decisions a person made. Neither is derived from the other, so neither can drift.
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
        {RUN_STEPS.map((step) => (
          <StepColumn
            key={step}
            step={step}
            runs={runs.filter((run) => columnOf(run) === step)}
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
 * Which column a run sits in: the kind of the first step it has not finished.
 *
 * By kind rather than name, so a run whose steps a person renamed, or one stored under the old
 * names, still lands in the right column. A run that finished everything is shown under land,
 * because that is where a person last saw it and where its result lives. A kind with no column of
 * its own — review or approve, which no default run has — is shown under land too until the board
 * draws those kinds.
 */
const columnOf = (run: Run): RunColumn => {
  const kind = run.steps.find((step) => step.state !== 'Succeeded')?.kind ?? 'Land'

  return (RUN_STEPS as readonly string[]).includes(kind) ? (kind as RunColumn) : 'Land'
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
        <span className="h-2 w-6 rounded-full bg-gray-700" />
        not reached yet
      </span>
    </div>
  )
}

function StepColumn({
  step,
  runs,
  expanded,
  onToggle,
  onDiscarded,
}: {
  step: RunColumn
  runs: Run[]
  expanded: string | null
  onToggle: (id: string) => void
  onDiscarded: () => void
}) {
  const isTool = STEP_PERFORMER[step] === 'Tool'

  return (
    <section className="flex w-80 shrink-0 flex-col rounded-xl bg-gray-800/60">
      <header
        className={clsx(
          'rounded-t-xl border-t-2 border-b border-gray-700 px-4 py-3',
          isTool ? 'border-t-cyan-500/70' : 'border-t-violet-500/70',
        )}
      >
        <div className="flex items-center justify-between">
          <h3 className="flex items-center gap-2 font-medium text-gray-200">
            {isTool ? (
              <Wrench size={14} className="text-cyan-400" />
            ) : (
              <Bot size={14} className="text-violet-400" />
            )}
            {step.toLowerCase()}
          </h3>
          <span className="rounded-full bg-gray-700 px-2 py-0.5 text-xs text-gray-300">
            {runs.length}
          </span>
        </div>
        <p className="mt-1 text-xs text-gray-500">{STEP_PURPOSE[step]}</p>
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
  const acting = run.steps.find((step) => step.state === 'Running')
  const lastSaid = acting ?? [...run.steps].reverse().find((step) => step.detail !== null)

  // One connection for the whole run, opened only while a step's transcript is actually showing,
  // and reused across switching which step is open — never one connection per card on the board.
  const [openStep, setOpenStep] = useState<RunStepName | null>(null)
  const events = useRunEvents(openStep ? run.id : null)

  const discard = async () => {
    setIsDiscarding(true)

    try {
      await discardRun(run.id)
    } finally {
      setIsDiscarding(false)
      onDiscarded()
    }
  }

  return (
    <article className="rounded-lg border border-gray-700 bg-gray-900 transition-colors hover:border-gray-600">
      <div className="p-3">
        <div className="mb-2 flex items-center gap-2 text-xs text-gray-500">
          {run.cardNumber !== null && <span className="font-mono">#{run.cardNumber}</span>}
          <RunStatePill state={run.state} />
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

        {/* The whole run in one strip: five segments, one per step, in order. */}
        <div className="mt-3 flex gap-0.5" aria-hidden>
          {run.steps.map((step) => (
            <span
              key={step.name}
              className={clsx('h-1.5 flex-1 rounded-full', segmentColour(step.state))}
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
      </div>

      <div className="flex items-center justify-between border-t border-gray-800 px-3 py-1.5">
        <button
          type="button"
          onClick={onToggle}
          className="flex items-center gap-1 text-xs text-gray-500 transition-colors hover:text-gray-300"
        >
          {isExpanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          {isExpanded ? 'Hide steps' : 'All five steps'}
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
          {run.steps.map((step) => (
            <StepRow
              key={step.name}
              step={step}
              isOpen={openStep === step.name}
              onToggleOpen={() =>
                setOpenStep((current) => (current === step.name ? null : step.name))
              }
              events={events.filter((event) => event.step === step.name)}
            />
          ))}
        </ol>
      )}
    </article>
  )
}

function StepRow({
  step,
  isOpen,
  onToggleOpen,
  events,
}: {
  step: RunStep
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
            {step.performer === 'Tool' ? (
              <Wrench size={11} className="shrink-0 text-cyan-500/70" aria-label="the tool" />
            ) : (
              <Bot size={11} className="shrink-0 text-violet-500/70" aria-label="the agent" />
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
