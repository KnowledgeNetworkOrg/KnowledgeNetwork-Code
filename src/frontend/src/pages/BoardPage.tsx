import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { AlertTriangle, Archive, ExternalLink, Loader2, Play, RefreshCw, User } from 'lucide-react'
import clsx from 'clsx'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { archiveCard, fetchBoard, type BoardCard, type ProjectBoard } from '../api/board'
import { startRun, type Run } from '../api/runs'

/** An agent and the model it runs with. */
interface AgentChoice {
  agent: string
  model: string
}

/** What the Run panel asks: who writes and fixes, and who reviews. */
interface RunChoice {
  writing: AgentChoice
  reviewing: AgentChoice
}

/** Refresh interval. Polling is the phase-one sync; webhooks later change the trigger, not the page. */
const REFRESH_MS = 30_000

/** The project board: what needs doing, read straight from GitHub. */
export function BoardPage({
  active = true,
  runs,
  onRunStarted,
}: {
  active?: boolean
  runs: Run[]
  onRunStarted: () => void
}) {
  const [board, setBoard] = useState<ProjectBoard | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)
  const navigate = useNavigate()
  // Only the newest read may draw: an older timed refresh landing after the reload that follows an
  // archive would put the archived card back.
  const latestLoad = useRef(0)

  const load = useCallback(async (signal?: AbortSignal) => {
    const thisLoad = ++latestLoad.current
    const isStale = () => signal?.aborted || thisLoad !== latestLoad.current
    setIsRefreshing(true)

    try {
      const next = await fetchBoard(signal)
      if (isStale()) return
      setBoard(next)
      setError(null)
    } catch (caught) {
      if (isStale()) return
      // Keep the last good board on screen: a failed refresh should not blank the page.
      setError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      if (!isStale()) setIsRefreshing(false)
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)

    // Both boards stay mounted so they can slide, so the hidden one stops asking GitHub for
    // something nobody is looking at.
    const timer = active ? setInterval(() => void load(controller.signal), REFRESH_MS) : undefined

    return () => {
      controller.abort()
      if (timer) clearInterval(timer)
    }
  }, [load, active])

  // No choice means the agents could not be asked, and the server's defaults are the same rule
  // the panel would have preselected with.
  const start = async (card: BoardCard, choice: RunChoice | null) => {
    await startRun({
      repository: card.repository ?? '',
      cardNumber: card.number,
      cardTitle: card.title,
      cardUrl: card.url,
      itemId: card.itemId,
      ...(choice && {
        agent: choice.writing.agent,
        model: choice.writing.model || undefined,
        reviewer: choice.reviewing.agent,
        reviewerModel: choice.reviewing.model || undefined,
      }),
    })

    onRunStarted()

    // Straight to the run board, because the thing worth watching is now over there.
    void navigate('/runs')
  }

  const isFirstLoad = board === null && error === null

  // A board drawing on a single repository says so once, up in the header, instead of printing
  // the same name on every card down every column.
  const repositories = board === null ? [] : repositoriesOf(board)

  return (
    <div className="p-6">
      <header className="mb-6 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-gray-100">{board?.title ?? 'Board'}</h2>
          <p className="text-sm text-gray-400">
            {board ? summarise(board, repositories) : 'Reading your GitHub project…'}
          </p>
        </div>

        <button
          type="button"
          onClick={() => void load()}
          disabled={isRefreshing}
          className="flex items-center gap-2 rounded-lg bg-gray-800 px-4 py-2 text-sm font-medium text-gray-200 transition-colors hover:bg-gray-700 disabled:opacity-50"
        >
          <RefreshCw size={16} className={clsx(isRefreshing && 'animate-spin')} />
          Refresh
        </button>
      </header>

      {error && (
        <div className="mb-6 flex items-start gap-3 rounded-lg border border-red-800 bg-red-950/50 px-4 py-3">
          <AlertTriangle size={18} className="mt-0.5 shrink-0 text-red-400" />
          <div>
            <p className="font-medium text-red-200">Could not read the board</p>
            <p className="mt-1 font-mono text-sm break-words text-red-300">{error}</p>
          </div>
        </div>
      )}

      {isFirstLoad && (
        <div className="flex items-center gap-3 text-gray-400">
          <Loader2 size={18} className="animate-spin" />
          Loading…
        </div>
      )}

      {board && (
        <div className="flex gap-4 overflow-x-auto pb-4">
          {board.columns.map((column) => (
            <Column
              key={column.name}
              name={column.name}
              cards={column.cards}
              showRepository={repositories.length > 1}
              runs={runs}
              onRun={start}
              onArchived={() => load()}
            />
          ))}
        </div>
      )}
    </div>
  )
}

function Column({
  name,
  cards,
  showRepository,
  runs,
  onRun,
  onArchived,
}: {
  name: string
  cards: BoardCard[]
  showRepository: boolean
  runs: Run[]
  onRun: (card: BoardCard, choice: RunChoice | null) => Promise<void>
  onArchived: () => Promise<void>
}) {
  return (
    <section className="flex w-80 shrink-0 flex-col rounded-xl bg-gray-800/60">
      <header className="flex items-center justify-between border-b border-gray-700 px-4 py-3">
        <h3 className="font-medium text-gray-200">{name}</h3>
        <span className="rounded-full bg-gray-700 px-2 py-0.5 text-xs text-gray-300">
          {cards.length}
        </span>
      </header>

      <div className="flex flex-col gap-3 p-3">
        {cards.length === 0 ? (
          <p className="px-1 py-6 text-center text-sm text-gray-600">Nothing here</p>
        ) : (
          cards.map((card) => (
            <Card
              key={card.itemId}
              card={card}
              showRepository={showRepository}
              runs={runsFor(card, runs)}
              onRun={onRun}
              onArchived={onArchived}
            />
          ))
        )}
      </div>
    </section>
  )
}

/**
 * The runs that belong to a card.
 *
 * Matched on the issue number and repository rather than on the project item, because a run is
 * against a repository and a card is a view of an issue. Draft cards have no issue behind them
 * and therefore never match.
 */
const runsFor = (card: BoardCard, runs: Run[]) =>
  card.number === null || card.repository === null
    ? []
    : runs.filter((run) => run.cardNumber === card.number && run.repository === card.repository)

/**
 * Shared by the ordinary "Run" button and the two buttons the Run panel shows, so a card asking
 * who runs it still looks like one footer rather than a different control bolted on.
 */
const RUN_BUTTON_CLASS =
  'flex shrink-0 items-center gap-1.5 rounded px-2 py-1 text-xs font-medium text-gray-300 transition-colors hover:bg-gray-800 hover:text-white disabled:cursor-not-allowed disabled:text-gray-700 disabled:hover:bg-transparent'

function Card({
  card,
  showRepository,
  runs,
  onRun,
  onArchived,
}: {
  card: BoardCard
  showRepository: boolean
  runs: Run[]
  onRun: (card: BoardCard, choice: RunChoice | null) => Promise<void>
  onArchived: () => Promise<void>
}) {
  const [isStarting, setIsStarting] = useState(false)
  const [failedToStart, setFailedToStart] = useState<string | null>(null)
  const [isArchiving, setIsArchiving] = useState(false)
  const [failedToArchive, setFailedToArchive] = useState<string | null>(null)
  const [choosing, setChoosing] = useState(false)

  const live = runs.filter((run) => run.state === 'Working' || run.state === 'Idle')
  const canRun = card.repository !== null

  // Whether the work is over is GitHub's answer, not the column's. The last column is called
  // "Done" here and something else on somebody else's board, and a card can be closed while still
  // sitting in Backlog, so reading the column name would be reading the wrong thing.
  const isFinished = card.state === 'CLOSED' || card.state === 'MERGED'

  // The panel stays open when the server refuses, so the person can pick again beside its sentence.
  const run = async (choice: RunChoice | null) => {
    setIsStarting(true)
    setFailedToStart(null)

    try {
      await onRun(card, choice)
      setChoosing(false)
    } catch (caught) {
      setFailedToStart(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsStarting(false)
    }
  }

  // No confirmation step: archiving is undone in one click on GitHub.
  const archive = async () => {
    setIsArchiving(true)
    setFailedToArchive(null)

    try {
      await archiveCard(card.itemId)
      await onArchived()
    } catch (caught) {
      setFailedToArchive(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsArchiving(false)
    }
  }

  const cancel = () => {
    setChoosing(false)
    setFailedToStart(null)
  }

  return (
    <article className="rounded-lg border border-gray-700 bg-gray-900 transition-colors hover:border-gray-600">
      <div className="p-3">
        <div className="mb-2 flex items-center gap-2 text-xs text-gray-500">
          {card.number !== null && <span className="font-mono">#{card.number}</span>}
          {showRepository && card.repository && (
            <span className="truncate" title={card.repository}>
              {shortName(card.repository)}
            </span>
          )}
          {card.url && (
            <a
              href={card.url}
              target="_blank"
              rel="noreferrer"
              className="ml-auto text-gray-500 transition-colors hover:text-blue-400"
              aria-label="Open on GitHub"
            >
              <ExternalLink size={14} />
            </a>
          )}
        </div>

        <p className="text-sm leading-snug text-gray-100">{card.title}</p>

        {(card.priority || card.size || card.labels.length > 0) && (
          <div className="mt-3 flex flex-wrap gap-1.5">
            {card.priority && <Chip className="bg-amber-900/50 text-amber-200">{card.priority}</Chip>}
            {card.size && <Chip className="bg-indigo-900/50 text-indigo-200">{card.size}</Chip>}
            {card.labels.map((label) => (
              <Chip key={label} className="bg-gray-700 text-gray-300">
                {label}
              </Chip>
            ))}
          </div>
        )}

        {card.assignees.length > 0 && (
          <div className="mt-3 flex items-center gap-1.5 text-xs text-gray-500">
            <User size={12} />
            {card.assignees.join(', ')}
          </div>
        )}

        {failedToStart && (
          <p className="mt-3 text-xs leading-relaxed text-red-300">{failedToStart}</p>
        )}

        {failedToArchive && (
          <p className="mt-3 text-xs leading-relaxed text-red-300">{failedToArchive}</p>
        )}
      </div>

      {/*
        Every card gets a footer. An open card offers Run there; a finished one offers Archive,
        since offering to run work GitHub has already closed invites something nobody means to do.
        A finished card with no runs says nothing on the left: "no runs" beside finished work is a
        fact about work that is over.
      */}
      <div className="border-t border-gray-800 px-3 py-1.5">
        {choosing ? (
          <>
            {/*
              A card that already has a run says so above the choices. Starting a second run on
              purpose stays within reach, but it is never the default click, since that second
              run is what opened a competing pull request before.
            */}
            {runs.length > 0 && (
              <p className="mb-1.5 text-xs leading-relaxed text-gray-400">
                <ConfirmationText runs={runs} />
              </p>
            )}
            <RunPanel
              isAgain={runs.length > 0}
              isStarting={isStarting}
              onCancel={cancel}
              onStart={(choice) => void run(choice)}
            />
          </>
        ) : (
          <div className="flex items-center justify-between gap-2">
            {/* Says a run exists for this card without repeating what the run board already shows. */}
            {live.length > 0 ? (
              <span className="flex min-w-0 items-center gap-1.5 text-xs text-blue-300">
                <Play size={10} className="shrink-0 fill-current" />
                <span className="truncate">
                  {live.length === 1
                    ? `at ${live[0].currentStep?.toLowerCase() ?? 'the end'}`
                    : `${live.length} runs`}
                </span>
              </span>
            ) : (
              !(isFinished && runs.length === 0) && (
                <span className="text-xs text-gray-700">
                  {runs.length === 0
                    ? 'no runs'
                    : `${runs.length} run${runs.length === 1 ? '' : 's'}, none live`}
                </span>
              )
            )}

            {!isFinished && (
              <button
                type="button"
                onClick={() => setChoosing(true)}
                disabled={isStarting || !canRun}
                title={
                  canRun
                    ? 'Choose who writes the change and who reviews it, then start a run'
                    : 'This card is a draft on the project, so there is no repository to run against'
                }
                className={RUN_BUTTON_CLASS}
              >
                {isStarting ? <Loader2 size={12} className="animate-spin" /> : <Play size={12} />}
                Run
              </button>
            )}

            {isFinished && (
              <button
                type="button"
                onClick={() => void archive()}
                disabled={isArchiving}
                title="Take this card off the board. It stays on GitHub and can be restored from the project's archived items."
                className={clsx(RUN_BUTTON_CLASS, 'ml-auto')}
              >
                {isArchiving ? <Loader2 size={12} className="animate-spin" /> : <Archive size={12} />}
                Archive
              </button>
            )}
          </div>
        )}
      </div>
    </article>
  )
}

/**
 * Between pressing Run and the run starting: which agent and model write and fix, and which
 * review.
 *
 * The agents are asked each time the panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162).
 */
function RunPanel({
  isAgain,
  isStarting,
  onCancel,
  onStart,
}: {
  isAgain: boolean
  isStarting: boolean
  onCancel: () => void
  onStart: (choice: RunChoice | null) => void
}) {
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()

    fetchAgents(controller.signal)
      .then(setAgents)
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setError(caught instanceof Error ? caught.message : String(caught))
      })

    return () => controller.abort()
  }, [])

  if (agents !== null) {
    return (
      <Choices
        agents={agents}
        isAgain={isAgain}
        isStarting={isStarting}
        onCancel={onCancel}
        onStart={onStart}
      />
    )
  }

  return (
    <>
      {error === null ? (
        <p className="flex items-center gap-1.5 text-xs text-gray-400">
          <Loader2 size={12} className="animate-spin" />
          Asking the agents which models they offer…
        </p>
      ) : (
        <p className="text-xs leading-relaxed text-gray-400">
          <span className="block break-words text-red-300">{error}</span>
          Could not ask the agents, so Start uses the defaults.
        </p>
      )}
      <PanelButtons
        canStart={error !== null}
        isAgain={isAgain}
        isStarting={isStarting}
        onCancel={onCancel}
        onStart={() => onStart(null)}
      />
    </>
  )
}

/** The two choices, preselected, once the agents have answered. */
function Choices({
  agents,
  isAgain,
  isStarting,
  onCancel,
  onStart,
}: {
  agents: AgentEntry[]
  isAgain: boolean
  isStarting: boolean
  onCancel: () => void
  onStart: (choice: RunChoice) => void
}) {
  const [writing, setWriting] = useState(() => defaultFor(agents, WRITER))
  const [reviewing, setReviewing] = useState(() => defaultFor(agents, otherThan(agents, WRITER)))

  // Once the person has picked a reviewer themselves, changing the agent no longer overrides it.
  const [reviewerChosen, setReviewerChosen] = useState(false)

  const pickWriter = (agent: string) => {
    setWriting(defaultFor(agents, agent))
    if (!reviewerChosen) setReviewing(defaultFor(agents, otherThan(agents, agent)))
  }

  const pickReviewer = (next: AgentChoice) => {
    setReviewerChosen(true)
    setReviewing(next)
  }

  const canStart = isAvailable(agents, writing.agent) && isAvailable(agents, reviewing.agent)

  return (
    <>
      <div className="flex flex-col gap-3">
        <Role
          title="Agent"
          purpose="writes and fixes"
          agents={agents}
          choice={writing}
          onAgent={pickWriter}
          onModel={(model) => setWriting({ ...writing, model })}
        />
        <Role
          title="Reviewer"
          purpose="reviews"
          agents={agents}
          choice={reviewing}
          onAgent={(agent) => pickReviewer(defaultFor(agents, agent))}
          onModel={(model) => pickReviewer({ ...reviewing, model })}
        />
      </div>
      <PanelButtons
        canStart={canStart}
        isAgain={isAgain}
        isStarting={isStarting}
        onCancel={onCancel}
        onStart={() => onStart({ writing, reviewing })}
      />
    </>
  )
}

/**
 * One choice: an agent, and one of its models.
 *
 * Every agent is shown, so a person can see why one is missing: one that cannot run here cannot be
 * picked, and says why beside it.
 */
function Role({
  title,
  purpose,
  agents,
  choice,
  onAgent,
  onModel,
}: {
  title: string
  purpose: string
  agents: AgentEntry[]
  choice: AgentChoice
  onAgent: (agent: string) => void
  onModel: (model: string) => void
}) {
  const group = useId()
  const chosen = agents.find((entry) => entry.name === choice.agent)

  return (
    <fieldset className="text-xs">
      <legend className="mb-1 text-gray-300">
        {title} <span className="text-gray-500">— {purpose}</span>
      </legend>

      {agents.map((entry) => (
        <label
          key={entry.name}
          className={clsx(
            'flex items-start gap-1.5 py-0.5',
            entry.available ? 'cursor-pointer text-gray-200' : 'cursor-not-allowed text-gray-600',
          )}
        >
          <input
            type="radio"
            name={group}
            value={entry.name}
            checked={entry.name === choice.agent}
            disabled={!entry.available}
            onChange={() => onAgent(entry.name)}
            className="mt-0.5"
          />
          <span className="min-w-0">
            {entry.name}
            {!entry.available && entry.unavailableReason && (
              <span className="block leading-relaxed break-words">{entry.unavailableReason}</span>
            )}
          </span>
        </label>
      ))}

      {chosen && chosen.models.length > 0 && (
        <select
          value={choice.model}
          onChange={(event) => onModel(event.target.value)}
          aria-label={`${title} model`}
          className="mt-1 w-full rounded border border-gray-700 bg-gray-900 px-2 py-1 text-xs text-gray-100 focus:border-blue-500 focus:outline-none"
        >
          {chosen.models.map((model) => (
            <option key={model} value={model}>
              {model === chosen.defaultModel ? `${model} (default)` : model}
            </option>
          ))}
        </select>
      )}
    </fieldset>
  )
}

/**
 * Cancel and Start. On a card that already has a run, Start says Run again, so the click that
 * starts a competing run never reads the same as the one that starts a first run.
 */
function PanelButtons({
  canStart,
  isAgain,
  isStarting,
  onCancel,
  onStart,
}: {
  canStart: boolean
  isAgain: boolean
  isStarting: boolean
  onCancel: () => void
  onStart: () => void
}) {
  return (
    <div className="mt-2 flex items-center justify-end gap-2">
      <button type="button" onClick={onCancel} className={RUN_BUTTON_CLASS}>
        Cancel
      </button>
      <button
        type="button"
        onClick={onStart}
        disabled={!canStart || isStarting}
        className={RUN_BUTTON_CLASS}
      >
        {isStarting ? <Loader2 size={12} className="animate-spin" /> : <Play size={12} />}
        {isAgain ? 'Run again' : 'Start'}
      </button>
    </div>
  )
}

/** The agent preselected to write and fix (#163). */
const WRITER = 'claude'

/**
 * The reviewer preselected for a writer: the other agent when it can run, so the review is
 * independent of the writing, and the same agent when it cannot. The server applies the same rule
 * to a start request that names no reviewer.
 */
const otherThan = (agents: AgentEntry[], writer: string) =>
  agents.find((entry) => entry.available && entry.name !== writer)?.name ?? writer

/** An agent with its own default model. */
const defaultFor = (agents: AgentEntry[], agent: string): AgentChoice => ({
  agent,
  model: agents.find((entry) => entry.name === agent)?.defaultModel ?? '',
})

const isAvailable = (agents: AgentEntry[], agent: string) =>
  agents.some((entry) => entry.name === agent && entry.available)

/**
 * What the Run panel warns of when the card already has runs, in the order the card sets: a run
 * still going beats an earlier pull request beats however the last run simply ended. Only one of
 * these is ever true at once for a given card, since the branches are checked in that order.
 */
function ConfirmationText({ runs }: { runs: Run[] }) {
  const live = runs.some((run) => run.state === 'Working' || run.state === 'Idle')
  if (live) return <>A run is already working on this card.</>

  const byRecency = mostRecentFirst(runs)
  const withPullRequest = byRecency.find(
    (run) => run.pullRequestNumber !== null && run.pullRequestUrl !== null,
  )

  if (withPullRequest && withPullRequest.pullRequestUrl !== null) {
    return (
      <>
        An earlier run opened pull request{' '}
        <a
          href={withPullRequest.pullRequestUrl}
          target="_blank"
          rel="noreferrer"
          className="font-medium text-emerald-400 hover:text-emerald-300"
        >
          #{withPullRequest.pullRequestNumber}
        </a>
        .
      </>
    )
  }

  const mostRecent = byRecency[0]
  const at = (mostRecent.currentStep ?? 'the end').toLowerCase()
  const ending =
    mostRecent.state === 'Failed'
      ? `failed at ${at}`
      : mostRecent.state === 'Interrupted'
        ? `was interrupted at ${at}`
        : mostRecent.state === 'Cancelled'
          ? `was cancelled at ${at}`
          : 'finished without a pull request'

  return (
    <>
      {runs.length > 1 ? `${runs.length} earlier runs; the last ${ending}.` : `The last run ${ending}.`}
    </>
  )
}

/** Newest first, so "the most recent run" is simply the first element. */
const mostRecentFirst = (runs: Run[]) =>
  [...runs].sort((a, b) => new Date(b.startedAt).getTime() - new Date(a.startedAt).getTime())

function Chip({ children, className }: { children: React.ReactNode; className: string }) {
  return (
    <span className={clsx('rounded px-1.5 py-0.5 text-xs font-medium', className)}>{children}</span>
  )
}

const countCards = (board: ProjectBoard) =>
  board.columns.reduce((total, column) => total + column.cards.length, 0)

/**
 * The distinct repositories the board's cards come from. Draft cards belong to none, so they are
 * left out rather than counted as an absence.
 */
const repositoriesOf = (board: ProjectBoard) => [
  ...new Set(
    board.columns
      .flatMap((column) => column.cards)
      .map((card) => card.repository)
      .filter((name): name is string => name !== null),
  ),
]

/** "owner/name" is the identifier; "name" is the part a person reads. */
const shortName = (repository: string) => repository.split('/').pop() || repository

/** The line under the board's title: how much, from where, as of when. */
const summarise = (board: ProjectBoard, repositories: string[]) => {
  const cards = countCards(board)
  const parts: React.ReactNode[] = [`${cards} card${cards === 1 ? '' : 's'}`]

  // Hidden cards leave no trace on the board, so the count says they exist and the link is where
  // they are restored.
  if (board.archivedCount > 0 && board.archivedUrl !== null) {
    parts.push(
      <a
        key="archived"
        href={board.archivedUrl}
        target="_blank"
        rel="noreferrer"
        className="inline-flex items-center gap-1 underline-offset-2 hover:underline"
      >
        {board.archivedCount} archived
        <ExternalLink size={14} />
      </a>,
    )
  }

  if (repositories.length === 1) parts.push(repositories[0])

  parts.push(`updated ${formatTime(board.fetchedAt)}`)

  return parts.flatMap((part, index) => (index === 0 ? [part] : [' · ', part]))
}

const formatTime = (iso: string) =>
  new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
