import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { AlertTriangle, ExternalLink, Loader2, Play, RefreshCw, User } from 'lucide-react'
import clsx from 'clsx'
import { fetchBoard, type BoardCard, type ProjectBoard } from '../api/board'
import { startRun, type Run } from '../api/runs'

/** Refresh interval. Polling is the phase-one sync; webhooks later change the trigger, not the page. */
const REFRESH_MS = 30_000

/**
 * The project board: what needs doing, read straight from GitHub.
 *
 * The first of two boards. This one is a projection of something GitHub already owns, so it can
 * never drift. The second — the run board — holds what this machine is doing, and the two are
 * never merged.
 */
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

  const load = useCallback(async (signal?: AbortSignal) => {
    setIsRefreshing(true)

    try {
      const next = await fetchBoard(signal)
      if (signal?.aborted) return
      setBoard(next)
      setError(null)
    } catch (caught) {
      if (signal?.aborted) return
      // Keep the last good board on screen: a failed refresh should not blank the page.
      setError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      if (!signal?.aborted) setIsRefreshing(false)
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

  const start = async (card: BoardCard) => {
    await startRun({
      repository: card.repository ?? '',
      cardNumber: card.number,
      cardTitle: card.title,
      cardUrl: card.url,
      itemId: card.itemId,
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
}: {
  name: string
  cards: BoardCard[]
  showRepository: boolean
  runs: Run[]
  onRun: (card: BoardCard) => Promise<void>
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
 * Shared by the ordinary "Run" button and the two buttons the confirmation footer shows, so a
 * card asking twice still looks like one footer rather than a different control bolted on.
 */
const RUN_BUTTON_CLASS =
  'flex shrink-0 items-center gap-1.5 rounded px-2 py-1 text-xs font-medium text-gray-300 transition-colors hover:bg-gray-800 hover:text-white disabled:cursor-not-allowed disabled:text-gray-700 disabled:hover:bg-transparent'

function Card({
  card,
  showRepository,
  runs,
  onRun,
}: {
  card: BoardCard
  showRepository: boolean
  runs: Run[]
  onRun: (card: BoardCard) => Promise<void>
}) {
  const [isStarting, setIsStarting] = useState(false)
  const [failedToStart, setFailedToStart] = useState<string | null>(null)
  const [confirming, setConfirming] = useState(false)

  const live = runs.filter((run) => run.state === 'Working' || run.state === 'Idle')
  const canRun = card.repository !== null

  // Whether the work is over is GitHub's answer, not the column's. The last column is called
  // "Done" here and something else on somebody else's board, and a card can be closed while still
  // sitting in Backlog, so reading the column name would be reading the wrong thing.
  const isFinished = card.state === 'CLOSED' || card.state === 'MERGED'

  const run = async () => {
    setIsStarting(true)
    setFailedToStart(null)

    try {
      await onRun(card)
    } catch (caught) {
      setFailedToStart(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsStarting(false)
    }
  }

  // A card with no runs starts one immediately, as it always has. A card that already has a run
  // asks first — starting a second run on purpose stays one click away, but it is no longer the
  // default click, since that second run is what opened a competing pull request before this.
  const handleRunPressed = () => {
    if (runs.length === 0) {
      void run()
    } else {
      setConfirming(true)
    }
  }

  const runAgain = () => {
    setConfirming(false)
    void run()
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
      </div>

      {/*
        A finished card with no runs behind it gets no footer at all. Offering to run an issue
        GitHub has already closed invites something nobody means to do, and "no runs" next to it is
        a fact about work that is over.
      */}
      {(!isFinished || runs.length > 0) && (
        <div className="border-t border-gray-800 px-3 py-1.5">
          {confirming ? (
            <>
              <p className="text-xs leading-relaxed text-gray-400">
                <ConfirmationText runs={runs} />
              </p>
              <div className="mt-1.5 flex items-center justify-end gap-2">
                <button type="button" onClick={() => setConfirming(false)} className={RUN_BUTTON_CLASS}>
                  Cancel
                </button>
                <button
                  type="button"
                  onClick={runAgain}
                  disabled={isStarting}
                  className={RUN_BUTTON_CLASS}
                >
                  {isStarting ? <Loader2 size={12} className="animate-spin" /> : <Play size={12} />}
                  Run again
                </button>
              </div>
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
                <span className="text-xs text-gray-700">
                  {runs.length === 0
                    ? 'no runs'
                    : `${runs.length} run${runs.length === 1 ? '' : 's'}, none live`}
                </span>
              )}

              {!isFinished && (
                <button
                  type="button"
                  onClick={handleRunPressed}
                  disabled={isStarting || !canRun}
                  title={
                    canRun
                      ? 'Copy the repository, cut a branch, and start a run'
                      : 'This card is a draft on the project, so there is no repository to run against'
                  }
                  className={RUN_BUTTON_CLASS}
                >
                  {isStarting ? <Loader2 size={12} className="animate-spin" /> : <Play size={12} />}
                  Run
                </button>
              )}
            </div>
          )}
        </div>
      )}
    </article>
  )
}

/**
 * The question the confirmation footer asks, in the order the card sets: a run still going beats
 * an earlier pull request beats however the last run simply ended. Only one of these is ever
 * true at once for a given card, since the branches are checked in that order.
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
  const ending =
    mostRecent.state === 'Failed'
      ? `failed at ${(mostRecent.currentStep ?? 'the end').toLowerCase()}`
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

  return [
    `${cards} card${cards === 1 ? '' : 's'}`,
    repositories.length === 1 ? repositories[0] : null,
    `updated ${formatTime(board.fetchedAt)}`,
  ]
    .filter((part) => part !== null)
    .join(' · ')
}

const formatTime = (iso: string) =>
  new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
