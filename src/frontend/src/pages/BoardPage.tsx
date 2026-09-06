import { useCallback, useEffect, useState } from 'react'
import { AlertTriangle, ExternalLink, Loader2, RefreshCw, User } from 'lucide-react'
import clsx from 'clsx'
import { fetchBoard, type BoardCard, type ProjectBoard } from '../api/board'

/** Refresh interval. Polling is the phase-one sync; webhooks later change the trigger, not the page. */
const REFRESH_MS = 30_000

export function BoardPage() {
  const [board, setBoard] = useState<ProjectBoard | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)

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

    const timer = setInterval(() => void load(controller.signal), REFRESH_MS)

    return () => {
      controller.abort()
      clearInterval(timer)
    }
  }, [load])

  const isFirstLoad = board === null && error === null

  return (
    <div className="p-6">
      <header className="mb-6 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-gray-100">
            {board?.title ?? 'Board'}
          </h2>
          <p className="text-sm text-gray-400">
            {board
              ? `${countCards(board)} card${countCards(board) === 1 ? '' : 's'} · updated ${formatTime(board.fetchedAt)}`
              : 'Reading your GitHub project…'}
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
            <Column key={column.name} name={column.name} cards={column.cards} />
          ))}
        </div>
      )}
    </div>
  )
}

function Column({ name, cards }: { name: string; cards: BoardCard[] }) {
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
          cards.map((card) => <Card key={card.itemId} card={card} />)
        )}
      </div>
    </section>
  )
}

function Card({ card }: { card: BoardCard }) {
  return (
    <article className="rounded-lg border border-gray-700 bg-gray-900 p-3 transition-colors hover:border-gray-600">
      <div className="mb-2 flex items-center gap-2 text-xs text-gray-500">
        {card.number !== null && <span className="font-mono">#{card.number}</span>}
        {card.repository && <span className="truncate">{card.repository}</span>}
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
    </article>
  )
}

function Chip({ children, className }: { children: React.ReactNode; className: string }) {
  return (
    <span className={clsx('rounded px-1.5 py-0.5 text-xs font-medium', className)}>
      {children}
    </span>
  )
}

const countCards = (board: ProjectBoard) =>
  board.columns.reduce((total, column) => total + column.cards.length, 0)

const formatTime = (iso: string) =>
  new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
