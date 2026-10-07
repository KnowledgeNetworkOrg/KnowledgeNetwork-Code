import { useCallback, useEffect, useRef, useState } from 'react'
import { ExternalLink, Play, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import {
  BoardLoading,
  CardFocusMove,
  CardNumber,
  CardRunState,
  CardStepState,
  ColumnRoles,
  EmptyColumn,
  GrownCard,
  IssueCard,
  LoadingLine,
  Notice,
  PillButton,
  RepoLabels,
  STEP_VERB,
  type IssueCardRun,
  type PipelineStep,
} from '../ds/components'
import { fetchBoard, type BoardCard, type ProjectBoard } from '../api/board'
import {
  cancelQuestion,
  cancelRun,
  canCancel,
  canResume,
  resumeRun,
  shownRun,
  STAGE_LABEL,
  type Run,
  type RunStep,
  type RunStepKind,
} from '../api/runs'
import { canStartWith, useAgentChoice } from '../hooks/useAgentChoice'
import type { RunChoice } from '../hooks/useHeldStart'
import { ArchiveButton } from '../components/ArchiveButton'
import { OpenedCard } from '../components/OpenedCard'
import { ConfirmationText, RunChoices } from '../components/RunChoices'

/** What a click on a card can do, so the page owns every change and the cards only ask. */
interface CardActions {
  grow: (itemId: string) => void
  shrink: (itemId: string) => void
  open: (itemId: string) => void
  choose: () => void
  cancelChoosing: () => void
  hold: (card: BoardCard, choice: RunChoice | null) => void
  cancel: (run: Run) => Promise<void>
  resume: (run: Run) => Promise<void>
  archiving: () => void
  archived: (itemId: string) => Promise<void>
  fail: (title: string, caught: unknown) => void
}

/** Refresh interval. Polling is the phase-one sync; webhooks later change the trigger, not the page. */
const REFRESH_MS = 30_000

const FOCUS_KEYS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End']

// Esc in one of these belongs to it, not to the grown card around it.
const KEEPS_ESCAPE = 'select, textarea, [contenteditable="true"], input:not([type="radio"]):not([type="checkbox"])'

/**
 * The project board: what needs doing, read straight from GitHub.
 *
 * A start waits behind the undo notice above this page, in the shell; the board only asks for one
 * and is told which cards are waiting.
 */
export function BoardPage({
  active = true,
  runs,
  waiting,
  merged,
  onHold,
  onMerged,
  onRunsChanged: refreshRuns,
}: {
  active?: boolean
  runs: Run[]
  waiting: string[]
  /** Cards just merged on this machine, drawn closed before GitHub says so (`useMergedCards`). */
  merged: string[]
  onHold: (card: BoardCard, choice: RunChoice | null) => void
  onMerged: (itemId: string) => void
  onRunsChanged: () => void
}) {
  const [read, setRead] = useState<ProjectBoard | null>(null)
  const board = read === null ? null : withMerged(read, merged)
  const [error, setError] = useState<string | null>(null)
  const [actionError, setActionError] = useState<{ title: string; message: string } | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)
  // By project item id, not issue number: numbers repeat across repositories and drafts have none.
  const [grown, setGrown] = useState<string | null>(null)
  const [opened, setOpened] = useState<string | null>(null)
  // The card open now, for an archive that lands later: what was open when it was pressed may not be.
  const openedNow = useRef(opened)
  useEffect(() => {
    openedNow.current = opened
  })
  const [choosing, setChoosing] = useState(false)
  // The one card in the tab order.
  const [focused, setFocused] = useState<string | null>(null)
  // The run being cancelled or resumed, so a second click while the first is on its way sends nothing.
  const cancelling = useRef<string | null>(null)
  const resuming = useRef<string | null>(null)
  const boardRef = useRef<HTMLDivElement>(null)
  const focusNext = useRef<string | null>(null)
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
      setRead(next)
      // A card that has left the board, archived or removed on GitHub, takes its popup with it, so
      // it does not spring open again if the card comes back.
      setOpened((current) => (current !== null && cardOf(next, current) === undefined ? null : current))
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

  // Focus waits for the render that puts its target on the page. A popup that closed has already
  // given it back to the square that opened it, which is inside the card, so that one is left alone.
  useEffect(() => {
    const itemId = focusNext.current
    if (itemId === null) return
    if (!document.activeElement?.closest(`[data-open="${CSS.escape(itemId)}"]`)) {
      focusCard(boardRef.current, itemId)
    }
    focusNext.current = null
  })

  const shrink = useCallback((itemId: string) => {
    setGrown(null)
    setChoosing(false)
    setFocused(itemId)
    focusNext.current = itemId
  }, [])

  const openedCard = opened === null || board === null ? undefined : cardOf(board, opened)
  const popupDrawn = openedCard !== undefined

  useEffect(() => {
    // The popup owns Esc while it is drawn: it goes back to the grown card, not past it. A card
    // that has left the board draws no popup, so Esc is the board's again.
    if (grown === null || !active || popupDrawn) return

    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return
      if (event.target instanceof Element && event.target.closest(KEEPS_ESCAPE)) return
      shrink(grown)
    }

    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [grown, active, popupDrawn, shrink])

  const grow = (itemId: string) => {
    setGrown(itemId)
    setChoosing(false)
    setFocused(itemId)
    focusNext.current = itemId
  }

  const choose = () => {
    setChoosing(true)
    focusNext.current = grown
  }

  const cancelChoosing = () => {
    setChoosing(false)
    focusNext.current = grown
  }

  const fail = (title: string, caught: unknown) =>
    setActionError({ title, message: caught instanceof Error ? caught.message : String(caught) })

  const hold = (card: BoardCard, choice: RunChoice | null) => {
    onHold(card, choice)
    setChoosing(false)
    // Closed with the start, so the undo notice is in plain view for its five seconds.
    setOpened(null)
    focusNext.current = card.itemId
  }

  // `report` is where a refusal is said: the popup has its own, since the board's is behind it.
  const cancel = async (run: Run, report = fail) => {
    if (cancelling.current === run.id) return

    // Asks first, in the Runs page's words for the same cancel.
    if (!window.confirm(cancelQuestion(run))) return

    cancelling.current = run.id
    setActionError(null)

    try {
      await cancelRun(run.id)
      refreshRuns()
    } catch (caught) {
      report('Could not cancel the run', caught)
    } finally {
      cancelling.current = null
    }
  }

  // Resume asks nothing: it only brings the decision's three choices back.
  const resume = async (run: Run) => {
    if (resuming.current === run.id) return

    resuming.current = run.id
    setActionError(null)

    try {
      await resumeRun(run.id)
      refreshRuns()
    } catch (caught) {
      fail('Could not resume the run', caught)
    } finally {
      resuming.current = null
    }
  }

  // A discard puts the card back and a merge closes it, which only GitHub can say, so the board is
  // read again after either.
  const changed = (withBoard: boolean) => {
    refreshRuns()
    if (withBoard) void load()
  }

  const archiving = () => setActionError(null)

  // Focus moves to a neighbour, since the card it was on is leaving the board. Only when the
  // person is still there: a card grown while the archive was on its way stays grown and focused.
  const archived = async (itemId: string) => {
    const neighbour = FOCUS_KEYS.slice(0, 4)
      .map((key) => CardFocusMove(cardIds, itemId, key))
      .find((id) => id !== itemId)

    await load()
    setGrown((current) => (current === itemId ? null : current))
    setOpened((current) => (current === itemId ? null : current))

    const active = document.activeElement
    const stillThere =
      openedNow.current === itemId ||
      active === null ||
      active === document.body ||
      active.closest(`[data-open="${CSS.escape(itemId)}"]`) !== null

    if (neighbour !== undefined && stillThere) {
      setFocused(neighbour)
      focusNext.current = neighbour
    }
  }

  const actions: CardActions = {
    grow,
    shrink,
    open: setOpened,
    choose,
    cancelChoosing,
    hold,
    cancel,
    resume,
    archiving,
    archived,
    fail,
  }

  // Only a card itself moves focus, its face or the grown card's frame: inside a grown card or
  // the Run panel the arrows belong to the controls there.
  const moveFocus = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (!FOCUS_KEYS.includes(event.key)) return

    const target = event.target as HTMLElement
    const holder = target.parentElement
    const id =
      holder?.dataset.face !== undefined && holder.firstElementChild === target
        ? holder.dataset.face
        : target.dataset.open
    if (id === undefined) return

    event.preventDefault()
    const next = CardFocusMove(cardIds, id, event.key)
    setFocused(next)
    focusCard(boardRef.current, next)
  }

  const isFirstLoad = board === null && error === null

  const roles = board === null ? [] : ColumnRoles(board.columns)

  // A draft has no issue to grow into, so it is outside the tab order too.
  const cardIds =
    board === null
      ? []
      : board.columns.map((column) => column.cards.filter(hasIssue).map((card) => card.itemId))
  const tabStop =
    focused !== null && cardIds.some((ids) => ids.includes(focused)) ? focused : cardIds.flat()[0]

  // A board drawing on a single repository says so once, up in the header, instead of printing
  // the same name on every card down every column.
  const repositories = board === null ? [] : repositoriesOf(board)
  const repoLabels = RepoLabels(repositories)

  return (
    <div className="p-6">
      <header className="mb-6 flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-ink-1">{board?.title ?? 'Board'}</h2>
          <p className="text-sm text-ink-2">
            {board ? summarise(board, repositories) : 'Reading your GitHub project…'}
          </p>
        </div>

        <button
          type="button"
          onClick={() => void load()}
          disabled={isRefreshing}
          className="flex items-center gap-2 rounded-lg border border-rule bg-raised px-4 py-2 text-sm font-medium text-ink-1 transition-colors hover:bg-hover-raised disabled:opacity-50"
        >
          <RefreshCw size={16} className={clsx(isRefreshing && 'animate-spin')} />
          Refresh
        </button>
      </header>

      {error && (
        <Notice tone="danger" title="Could not read the board" style={{ marginBottom: 24 }}>
          <span style={{ fontFamily: 'var(--font-mono)' }}>{error}</span>
        </Notice>
      )}

      {actionError && (
        <Notice tone="danger" title={actionError.title} style={{ marginBottom: 24 }}>
          <span style={{ display: 'block', fontFamily: 'var(--font-mono)' }}>
            {actionError.message}
          </span>
          <span style={{ display: 'block', marginTop: 8 }}>
            <PillButton size="sm" onClick={() => setActionError(null)}>
              dismiss
            </PillButton>
          </span>
        </Notice>
      )}

      {isFirstLoad && <BoardLoading />}

      {board && (
        <div ref={boardRef} onKeyDown={moveFocus} className="flex gap-4 overflow-x-auto pb-4">
          {board.columns.map((column, index) => (
            <Column
              key={column.name}
              name={column.name}
              role={roles[index]}
              cards={column.cards}
              runs={runs}
              grown={grown}
              choosing={choosing}
              waiting={waiting}
              repoLabels={repoLabels}
              tabStop={tabStop}
              actions={actions}
            />
          ))}
        </div>
      )}

      {openedCard && (
        <OpenedCard
          card={openedCard}
          runs={runsFor(openedCard, runs)}
          isClosed={isClosed(openedCard)}
          prUrl={doneOf(openedCard).prUrl}
          isWaiting={waiting.includes(openedCard.itemId)}
          hidden={!active}
          onShrink={() => {
            setOpened(null)
            // The popup gives focus back to what opened it, but a card that changed column while it
            // was open is a new card on the page, and what opened it is gone.
            focusNext.current = openedCard.itemId
          }}
          onHold={(choice) => hold(openedCard, choice)}
          onCancel={cancel}
          onChanged={changed}
          onMerged={() => onMerged(openedCard.itemId)}
          onArchived={archived}
        />
      )}
    </div>
  )
}

function Column({
  name,
  role,
  cards,
  runs,
  grown,
  choosing,
  waiting,
  repoLabels,
  tabStop,
  actions,
}: {
  name: string
  role: string
  cards: BoardCard[]
  runs: Run[]
  grown: string | null
  choosing: boolean
  waiting: string[]
  /** Each repository's label for the GitHub link, or none on a board of one repository. */
  repoLabels: Record<string, string>
  tabStop: string
  actions: CardActions
}) {
  return (
    <section className="flex w-80 shrink-0 flex-col rounded-xl bg-sunken">
      <header className="flex items-center justify-between border-b border-hair px-4 py-3">
        <h3 className="font-medium text-ink-1">{name}</h3>
        <span className="rounded-full bg-sunken-2 px-2 py-0.5 text-xs text-ink-2">
          {cards.length}
        </span>
      </header>

      <div className="flex flex-col gap-3 p-3">
        {cards.length === 0 ? (
          <EmptyColumn role={role} />
        ) : (
          cards.map((card) => (
            <ColumnCard
              key={card.itemId}
              card={card}
              runs={runsFor(card, runs)}
              isGrown={card.itemId === grown}
              isChoosing={choosing}
              isWaiting={waiting.includes(card.itemId)}
              repoLabels={repoLabels}
              tabIndex={card.itemId === tabStop ? 0 : -1}
              actions={actions}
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

const hasIssue = (card: BoardCard) => card.number !== null

const cardOf = (board: ProjectBoard, itemId: string) =>
  board.columns.flatMap((column) => column.cards).find((card) => card.itemId === itemId)

/** The board as GitHub is about to say it: a card merged here is drawn closed already. */
const withMerged = (board: ProjectBoard, merged: string[]): ProjectBoard =>
  merged.length === 0
    ? board
    : {
        ...board,
        columns: board.columns.map((column) => ({
          ...column,
          cards: column.cards.map((card) =>
            merged.includes(card.itemId) && !isClosed(card) ? { ...card, state: 'CLOSED' } : card,
          ),
        })),
      }

// Whether the work is over is GitHub's answer, not the column's. The last column is called
// "Done" here and something else on somebody else's board, and a card can be closed while still
// sitting in Backlog, so reading the column name would be reading the wrong thing.
const isClosed = (card: BoardCard) => card.state === 'CLOSED' || card.state === 'MERGED'

// The board carries no closing date, reason or linked pull request for an issue, so only a card
// that is itself a merged pull request can be told apart from a plain closed one.
const doneOf = (card: BoardCard) =>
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

const focusCard = (root: HTMLElement | null, itemId: string) => {
  const id = CSS.escape(itemId)
  root?.querySelector<HTMLElement>(`[data-face="${id}"] > *, [data-open="${id}"]`)?.focus()
}

// The board reads no run events, so a run has no last-activity time here and is never called quiet.
const cardRun = (run: Run): (IssueCardRun & { steps: PipelineStep[] }) | undefined => {
  const state = CardRunState(run)
  if (state === null) return undefined

  return {
    state,
    steps: run.steps.map((step) => ({ name: step.name, state: CardStepState(run.state, step) })),
    line: runLine(run),
    ...(run.state !== 'Queued' && { startedAt: new Date(run.startedAt).getTime() }),
  }
}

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

/** A card on the board: its face, or grown in the same place, or the Run panel in place of that. */
function ColumnCard({
  card,
  runs,
  isGrown,
  isChoosing,
  isWaiting,
  repoLabels,
  tabIndex,
  actions,
}: {
  card: BoardCard
  runs: Run[]
  isGrown: boolean
  isChoosing: boolean
  isWaiting: boolean
  /** Each repository's label for the GitHub link, or none on a board of one repository. */
  repoLabels: Record<string, string>
  tabIndex: number
  actions: CardActions
}) {
  const closed = isClosed(card)
  const run = shownRun(runs)
  const drawn = run === undefined ? undefined : cardRun(run)

  // "Cancel run" is wired only where the server would accept it. Publishing is short, and half of it
  // is worse.
  const canCancelRun = run !== undefined && canCancel(run)

  if (!isGrown) {
    return (
      <div data-face={card.itemId}>
        <IssueCard
          number={card.number}
          title={card.title}
          priority={card.priority ?? undefined}
          size={card.size ?? undefined}
          done={closed}
          run={drawn}
          tabIndex={tabIndex}
          onClick={hasIssue(card) ? () => actions.grow(card.itemId) : undefined}
        />
      </div>
    )
  }

  return (
    <div
      data-open={card.itemId}
      tabIndex={tabIndex}
      className="flex flex-col gap-2 rounded-xl outline-none focus-visible:outline-2 focus-visible:outline-solid focus-visible:outline-offset-2 focus-visible:outline-ink-accent"
    >
      {isChoosing ? (
        <RunPanelCard
          card={card}
          runs={runs}
          isWaiting={isWaiting}
          onCancel={actions.cancelChoosing}
          onStart={(choice) => actions.hold(card, choice)}
        />
      ) : (
        <>
          <GrownCard
            number={card.number}
            title={card.title}
            priority={card.priority ?? undefined}
            size={card.size ?? undefined}
            labels={card.labels}
            run={drawn && { ...drawn, now: drawn.line ? { title: drawn.line } : undefined }}
            done={closed ? doneOf(card) : undefined}
            issueUrl={card.url ?? undefined}
            repository={card.repository !== null ? repoLabels[card.repository] : undefined}
            onOpen={() => actions.open(card.itemId)}
            onShrink={() => actions.shrink(card.itemId)}
            onRun={actions.choose}
            onCancel={canCancelRun && run ? () => void actions.cancel(run) : undefined}
            onResume={run && canResume(run) ? () => void actions.resume(run) : undefined}
          />

          {closed && (
            <div className="flex justify-end gap-2">
              <ArchiveButton
                card={card}
                onArchiving={actions.archiving}
                onArchived={actions.archived}
                onFailed={(caught) => actions.fail('Could not archive the card', caught)}
              />
            </div>
          )}
        </>
      )}
    </div>
  )
}

/** Between pressing ▶ run and the run starting, drawn where the grown card was. */
function RunPanelCard({
  card,
  runs,
  isWaiting,
  onCancel,
  onStart,
}: {
  card: BoardCard
  runs: Run[]
  isWaiting: boolean
  onCancel: () => void
  onStart: (choice: RunChoice | null) => void
}) {
  // A start the undo notice still holds, or one sent that has not reached the runs list, has no
  // run yet, but it becomes the second one if this panel starts again.
  const isAgain = runs.length > 0 || isWaiting

  return (
    <div
      className="rounded-xl border border-frame bg-raised p-3"
      style={{ boxShadow: '0 0 0 1px var(--border-frame), var(--lift-2)' }}
    >
      <p className="mb-2 text-xs text-ink-3">
        <span className="font-mono">
          <CardNumber number={card.number} />
        </span>{' '}
        {card.title}
      </p>

      {/*
        A card that already has a run says so above the choices, since a second run is what
        opened a competing pull request before. ▶ run is drawn here only on a card with no run,
        since every run, a cancelled one too, stays on its card, so only a start still held shows
        a warning; the opened card's sheet draws the same text for a run again, where the others
        come back: already working, an earlier pull request, failed at, and finished without one.
      */}
      {isAgain && (
        <p className="mb-1.5 text-xs leading-relaxed text-ink-2">
          <ConfirmationText runs={runs} isWaiting={isWaiting} />
        </p>
      )}

      <RunPanel isAgain={isAgain} onCancel={onCancel} onStart={onStart} />
    </div>
  )
}

const RUN_BUTTON_CLASS =
  'flex shrink-0 items-center gap-1.5 rounded px-2 py-1 text-xs font-medium text-ink-2 transition-colors hover:bg-hover hover:text-ink-1 disabled:cursor-not-allowed disabled:text-ink-3 disabled:hover:bg-transparent'

/**
 * Between pressing Run and the run starting: which agent and model write and fix, and which
 * review.
 *
 * The agents are asked each time the panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162).
 */
function RunPanel({
  isAgain,
  onCancel,
  onStart,
}: {
  isAgain: boolean
  onCancel: () => void
  onStart: (choice: RunChoice | null) => void
}) {
  const { agents, error, choice, setChoice, reviewerPicked, setReviewerPicked } = useAgentChoice()

  if (agents !== null && choice !== null) {
    return (
      <>
        <RunChoices
          agents={agents}
          choice={choice}
          reviewerPicked={reviewerPicked}
          onChange={setChoice}
          onReviewerPicked={() => setReviewerPicked(true)}
        />
        <PanelButtons
          canStart={canStartWith(agents, choice)}
          isAgain={isAgain}
          onCancel={onCancel}
          onStart={() => onStart(choice)}
        />
      </>
    )
  }

  return (
    <>
      {error === null ? (
        <LoadingLine size="sm">Asking the agents which models they offer…</LoadingLine>
      ) : (
        <p className="text-xs leading-relaxed text-ink-2">
          <span className="block break-words text-danger">{error}</span>
          Could not ask the agents, so Start uses the defaults.
        </p>
      )}
      <PanelButtons
        canStart={error !== null}
        isAgain={isAgain}
        onCancel={onCancel}
        onStart={() => onStart(null)}
      />
    </>
  )
}

/**
 * Cancel and Start. On a card that already has a run, Start says Run again, so the click that
 * starts a competing run never reads the same as the one that starts a first run.
 */
function PanelButtons({
  canStart,
  isAgain,
  onCancel,
  onStart,
}: {
  canStart: boolean
  isAgain: boolean
  onCancel: () => void
  onStart: () => void
}) {
  return (
    <div className="mt-2 flex items-center justify-end gap-2">
      <button type="button" onClick={onCancel} className={RUN_BUTTON_CLASS}>
        Cancel
      </button>
      <button type="button" onClick={onStart} disabled={!canStart} className={RUN_BUTTON_CLASS}>
        <Play size={12} />
        {isAgain ? 'Run again' : 'Start'}
      </button>
    </div>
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
