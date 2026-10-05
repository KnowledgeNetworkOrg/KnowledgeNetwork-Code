import { useCallback, useEffect, useRef, useState } from 'react'
import { ExternalLink, Play, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import {
  BoardLoading,
  CardFocusMove,
  CardRunState,
  CardStepState,
  ColumnRoles,
  EmptyColumn,
  GrownCard,
  IssueCard,
  LoadingLine,
  Notice,
  PillButton,
  RadioGroup,
  Select,
  STEP_VERB,
  type IssueCardRun,
  type PipelineStep,
} from '../ds/components'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { archiveCard, fetchBoard, type BoardCard, type ProjectBoard } from '../api/board'
import {
  cancelRun,
  STAGE_LABEL,
  type Run,
  type RunStep,
  type RunStepKind,
} from '../api/runs'
import { WRITER, type AgentChoice, type RunChoice } from '../hooks/useHeldStart'

/** What a click on a card can do, so the page owns every change and the cards only ask. */
interface CardActions {
  grow: (itemId: string) => void
  shrink: (itemId: string) => void
  choose: () => void
  cancelChoosing: () => void
  hold: (card: BoardCard, choice: RunChoice | null) => void
  stop: (run: Run) => Promise<void>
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
  onHold,
  onRunsChanged: refreshRuns,
}: {
  active?: boolean
  runs: Run[]
  waiting: string[]
  onHold: (card: BoardCard, choice: RunChoice | null) => void
  onRunsChanged: () => void
}) {
  const [board, setBoard] = useState<ProjectBoard | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [actionError, setActionError] = useState<{ title: string; message: string } | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)
  // By project item id, not issue number: numbers repeat across repositories and drafts have none.
  const [grown, setGrown] = useState<string | null>(null)
  const [choosing, setChoosing] = useState(false)
  // The one card in the tab order.
  const [focused, setFocused] = useState<string | null>(null)
  // The run being stopped, so a second click while the first is on its way sends nothing.
  const stopping = useRef<string | null>(null)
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

  // Focus waits for the render that puts its target on the page.
  useEffect(() => {
    if (focusNext.current === null) return
    focusCard(boardRef.current, focusNext.current)
    focusNext.current = null
  })

  const shrink = useCallback((itemId: string) => {
    setGrown(null)
    setChoosing(false)
    setFocused(itemId)
    focusNext.current = itemId
  }, [])

  useEffect(() => {
    if (grown === null || !active) return

    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return
      if (event.target instanceof Element && event.target.closest(KEEPS_ESCAPE)) return
      shrink(grown)
    }

    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [grown, active, shrink])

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
    focusNext.current = card.itemId
  }

  const stop = async (run: Run) => {
    if (stopping.current === run.id) return

    // Asks first, in the Runs page's words for the same cancel.
    const question =
      run.state === 'Queued'
        ? 'Cancel this run? It never starts.'
        : 'Cancel this run? The agent is ended now, and what it has done so far is committed and pushed.'
    if (!window.confirm(question)) return

    stopping.current = run.id
    setActionError(null)

    try {
      await cancelRun(run.id)
      refreshRuns()
    } catch (caught) {
      fail('Could not stop the run', caught)
    } finally {
      stopping.current = null
    }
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

    const active = document.activeElement
    const stillThere =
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
    choose,
    cancelChoosing,
    hold,
    stop,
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
              namesRepository={repositories.length > 1}
              tabStop={tabStop}
              actions={actions}
            />
          ))}
        </div>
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
  namesRepository,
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
  namesRepository: boolean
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
              namesRepository={namesRepository}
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

// A run a person cancelled says nothing about where the card stands now.
const shownRun = (runs: Run[]) =>
  mostRecentFirst(runs.filter((run) => run.state !== 'Cancelled')).at(0)

const hasIssue = (card: BoardCard) => card.number !== null

// Whether the work is over is GitHub's answer, not the column's. The last column is called
// "Done" here and something else on somebody else's board, and a card can be closed while still
// sitting in Backlog, so reading the column name would be reading the wrong thing.
const isClosed = (card: BoardCard) => card.state === 'CLOSED' || card.state === 'MERGED'

// The board carries no closing date, reason or linked pull request for an issue, so only a card
// that is itself a merged pull request can be told apart from a plain closed one.
const doneOf = (card: BoardCard) =>
  card.state === 'MERGED' && card.number !== null
    ? { line: `Merged as PR #${card.number}.`, prUrl: card.url ?? undefined }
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
  namesRepository,
  tabIndex,
  actions,
}: {
  card: BoardCard
  runs: Run[]
  isGrown: boolean
  isChoosing: boolean
  isWaiting: boolean
  namesRepository: boolean
  tabIndex: number
  actions: CardActions
}) {
  const closed = isClosed(card)
  const run = shownRun(runs)
  const drawn = run === undefined ? undefined : cardRun(run)

  // The grown card shows every run it is given, ended or not, but its run body offers only "stop
  // run". So an ended run gets "run again" beside it, and "stop run" is wired only where the
  // server would accept it: the Runs page's rule (`RunCoordinator.Uncancellable`), a run waiting
  // to start, or one working or waiting on a person whose last step has not started. Publishing
  // is short, and half of it is worse.
  const live = drawn?.state === 'running' || drawn?.state === 'asks'
  const canStop =
    run !== undefined &&
    (run.state === 'Queued' || (live && run.steps.at(-1)?.state === 'Waiting'))

  // A draft has no number, and the face then prints a bare "#" rather than a made-up one.
  const number = card.number as number

  if (!isGrown) {
    return (
      <div data-face={card.itemId}>
        <IssueCard
          number={number}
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
            number={number}
            title={card.title}
            priority={card.priority ?? undefined}
            size={card.size ?? undefined}
            labels={card.labels}
            run={drawn && { ...drawn, now: drawn.line ? { title: drawn.line } : undefined }}
            done={closed ? doneOf(card) : undefined}
            onShrink={() => actions.shrink(card.itemId)}
            onRun={actions.choose}
            onStop={canStop && run ? () => void actions.stop(run) : undefined}
          />

          <div className="flex justify-end gap-2">
            {drawn && !live && !closed && (
              <PillButton tone="quiet" onClick={actions.choose}>
                run again
              </PillButton>
            )}
            {card.url !== null && (
              <OnGitHubButton card={card} namesRepository={namesRepository} />
            )}
            {closed && (
              <ArchiveButton
                card={card}
                onArchiving={actions.archiving}
                onArchived={actions.archived}
                onFailed={(caught) => actions.fail('Could not archive the card', caught)}
              />
            )}
          </div>
        </>
      )}
    </div>
  )
}

/**
 * The way back to the issue on GitHub, which the grown card has no place for until its popup
 * (KC-010). On a board drawing on several repositories it names the repository, since two cards
 * can share a number and the card's face does not say which is which.
 */
function OnGitHubButton({ card, namesRepository }: { card: BoardCard; namesRepository: boolean }) {
  const where = card.repository ?? 'GitHub'

  return (
    <PillButton
      tone="quiet"
      title={`Open #${card.number} in ${where} on GitHub`}
      onClick={() => window.open(card.url ?? undefined, '_blank', 'noopener,noreferrer')}
    >
      {namesRepository && card.repository !== null ? card.repository : 'on GitHub'} ↗
    </PillButton>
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
        <span className="font-mono">#{card.number}</span> {card.title}
      </p>

      {/*
        A card that already has a run says so above the choices. Starting a second run on
        purpose stays within reach, but it is never the default click, since that second
        run is what opened a competing pull request before.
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

function ArchiveButton({
  card,
  onArchiving,
  onArchived,
  onFailed,
}: {
  card: BoardCard
  onArchiving: () => void
  onArchived: (itemId: string) => Promise<void>
  onFailed: (caught: unknown) => void
}) {
  const [isArchiving, setIsArchiving] = useState(false)

  // No confirmation step: archiving is undone in one click on GitHub.
  const archive = async () => {
    setIsArchiving(true)
    onArchiving()

    try {
      await archiveCard(card.itemId)
      await onArchived(card.itemId)
    } catch (caught) {
      onFailed(caught)
    } finally {
      setIsArchiving(false)
    }
  }

  return (
    <PillButton
      tone="quiet"
      disabled={isArchiving}
      title="Take this card off the board. It stays on GitHub and can be restored from the project's archived items."
      onClick={() => void archive()}
    >
      archive
    </PillButton>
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
      <Choices agents={agents} isAgain={isAgain} onCancel={onCancel} onStart={onStart} />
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

/** The two choices, preselected, once the agents have answered. */
function Choices({
  agents,
  isAgain,
  onCancel,
  onStart,
}: {
  agents: AgentEntry[]
  isAgain: boolean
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
  const chosen = agents.find((entry) => entry.name === choice.agent)

  return (
    <div>
      <RadioGroup
        legend={title}
        hint={purpose}
        value={choice.agent}
        onChange={onAgent}
        options={agents.map((entry) => ({
          value: entry.name,
          label: entry.name,
          disabled: !entry.available,
          detail: entry.available ? null : entry.unavailableReason,
        }))}
      />

      {chosen && chosen.models.length > 0 && (
        <Select
          size="sm"
          value={choice.model}
          onChange={onModel}
          ariaLabel={`${title} model`}
          style={{ marginTop: 4 }}
          options={chosen.models.map((model) => ({
            value: model,
            label: model === chosen.defaultModel ? `${model} (default)` : model,
          }))}
        />
      )}
    </div>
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
 * still going beats a run waiting to start beats an earlier pull request beats however the last
 * run simply ended. Only one of
 * these is ever true at once for a given card, since the branches are checked in that order.
 */
function ConfirmationText({ runs, isWaiting }: { runs: Run[]; isWaiting: boolean }) {
  const live = runs.some((run) => run.state === 'Working' || run.state === 'Idle')
  if (live) return <>A run is already working on this card.</>

  if (isWaiting || runs.some((run) => run.state === 'Queued')) {
    return <>A run of this card is already waiting to start.</>
  }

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
          className="font-medium text-ink-accent hover:text-primary"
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
