import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { ExternalLink, Play, RefreshCw } from 'lucide-react'
import clsx from 'clsx'
import {
  BoardLoading,
  CardDropLine,
  CardDropVerdict,
  CardPickRefusal,
  CARD_DROP_REASONS,
  CardFocusMove,
  CardNumber,
  CardRunState,
  CardSlot,
  CardStepState,
  ColumnRoles,
  DRAG_SCROLL_SLOP,
  EmptyColumn,
  GitHubUnreachable,
  GrownCard,
  HeldCard,
  IssueCard,
  LoadingLine,
  Notice,
  PillButton,
  RepoLabels,
  SaveFailedNotice,
  STEP_VERB,
  type IssueCardRun,
  type PipelineStep,
} from '../ds/components'
import {
  closeIssue,
  fetchBoard,
  moveCard,
  reopenIssue,
  type BoardCard,
  type ProjectBoard,
} from '../api/board'
import {
  cancelQuestion,
  cancelRun,
  canCancel,
  cancelWaitsOffline,
  canResume,
  resumeRun,
  shownRun,
  STAGE_LABEL,
  type Run,
  type RunStep,
  type RunStepKind,
} from '../api/runs'
import { canStartWith, useAgentChoice } from '../hooks/useAgentChoice'
import { reasonOf } from '../api/http'
import { useNotice } from '../hooks/useNotice'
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
  /** Pick a card up with the pointer; the board owns the gesture from there. */
  pick: (card: BoardCard, column: number, index: number, event: React.PointerEvent<HTMLDivElement>) => void
}

/** Where a held card would land: which column, the gap in it, and what it would sit after. */
interface DropGap {
  column: number
  index: number
  top: number
  left: number
  width: number
  after: string | null
}

/** A card in hand, by pointer or keyboard, until it is dropped or cancelled. */
interface Drag {
  card: BoardCard
  /** What it sat after when picked up, so a drop back in the same gap writes nothing. */
  fromAfter: string | null
  height: number
  width: number
  x: number
  y: number
  keyboard: boolean
  over: DropGap | null
}

/** A move the page is making on GitHub. */
interface MoveIntent {
  card: BoardCard
  fromStatus: string
  /** The role of the column it left, for asking the drop rule again on a retry. */
  fromRole: string
  toStatus: string
  after: string | null
  closes: boolean
  reopens: boolean
}

/**
 * A move drawn before GitHub's read shows it: while it saves, and once saved until a read agrees,
 * because GitHub's project reads can lag its own writes.
 */
interface PendingMove {
  intent: MoveIntent
  saved: boolean
  reads: number
}

/** A write GitHub did not take, for the save-failed notice. */
interface SaveFailure {
  /** Each failure its own notice, so a newer one replaces whatever the notice spot shows. */
  id: number
  intent: MoveIntent
  /** Which write did not happen: the move itself, or the issue close/reopen after it. */
  what: 'move' | 'close' | 'reopen'
  sentence: string
}

/** How many reads after a save may still show the old place; the one after them is believed. */
const SETTLE_READS = 2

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
  holding,
  merged,
  onHold,
  onMerged,
  onRunsChanged: refreshRuns,
  onOffline,
}: {
  active?: boolean
  runs: Run[]
  waiting: string[]
  /** The card whose start the undo notice holds: nothing is sent yet, and undo is the way out. */
  holding: string | null
  /** Cards just merged on this machine, drawn closed before GitHub says so (`useMergedCards`). */
  merged: string[]
  onHold: (card: BoardCard, choice: RunChoice | null) => void
  onMerged: (itemId: string) => void
  onRunsChanged: () => void
  /** Told when GitHub goes away and comes back, for the shell's own notices. */
  onOffline?: (offline: boolean) => void
}) {
  const [read, setRead] = useState<ProjectBoard | null>(null)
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

  // GitHub can't be reached: two failed reads in a row while a board is on screen bring the band up.
  const [offline, setOffline] = useState(false)
  const [lastReached, setLastReached] = useState<string | null>(null)
  const misses = useRef(0)
  const hadBoard = useRef(false)
  // Each card's move by item, so a second drop while the first saves leaves the first alone.
  const [pending, setPending] = useState<PendingMove[]>([])
  const saving = pending.filter((move) => !move.saved).map((move) => move.intent.card.itemId)
  const [saveFailed, setSaveFailed] = useState<SaveFailure | null>(null)
  const notice = useNotice(saveFailed?.id ?? null, () => setSaveFailed(null))
  const [drag, setDrag] = useState<Drag | null>(null)
  // Ends the pointer gesture under way, listeners and all.
  const gesture = useRef<(() => void) | null>(null)
  // Counted, so the same sentence twice in a row is a new node and is read out again.
  const [announce, setAnnounce] = useState({ text: '', count: 0 })
  const say = (text: string) => setAnnounce((last) => ({ text, count: last.count + 1 }))
  // A drag that moved must not also read as a click that grows the card.
  const justDragged = useRef(false)

  useEffect(() => {
    hadBoard.current = read !== null
  }, [read])

  // The Runs page and the shell's notices go by the board's word. Gone, to Settings, it has none.
  useEffect(() => {
    onOffline?.(offline)
  }, [offline, onOffline])
  useEffect(() => () => onOffline?.(false), [onOffline])

  // Closed as GitHub says, or as a merge here did; the board then draws the moves still saving.
  const known = read === null ? null : withMerged(read, merged)
  const board = known === null ? null : withPending(known, pending.map((move) => move.intent))

  const load = useCallback(async (signal?: AbortSignal) => {
    const thisLoad = ++latestLoad.current
    const isStale = () => signal?.aborted || thisLoad !== latestLoad.current
    setIsRefreshing(true)

    try {
      const next = await fetchBoard(signal)
      if (isStale()) return
      // A good read ends an offline stretch at once; the last one is what "Last reached" says.
      misses.current = 0
      setOffline(false)
      setLastReached(next.fetchedAt)
      setRead(next)
      setPending((moves) => settled(moves, next))
      // A card that has left the board, archived or removed on GitHub, takes its popup with it, so
      // it does not spring open again if the card comes back.
      setOpened((current) => (current !== null && cardOf(next, current) === undefined ? null : current))
      setError(null)
    } catch (caught) {
      if (isStale()) return
      // Keep the last good board on screen: a failed refresh should not blank the page.
      setError(caught instanceof Error ? caught.message : String(caught))
      misses.current += 1
      if (hadBoard.current && misses.current >= 2) setOffline(true)
    } finally {
      if (!isStale()) setIsRefreshing(false)
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)

    // Out of sight it keeps reading: its reads are the only word on whether GitHub is there, and
    // the Runs page's writes go by that word.
    const timer = setInterval(() => void load(controller.signal), REFRESH_MS)

    return () => {
      controller.abort()
      clearInterval(timer)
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
    // A pointer drag ends with a click on the card; that click must not also grow it.
    if (justDragged.current) return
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

  const isFirstLoad = board === null && error === null

  const roles = board === null ? [] : ColumnRoles(board.columns)

  // A card reopened from its popup leaves Done for the first backlog column. The column of cards
  // with no Status is only the way out when the board has no other: it clears the card's Status
  // rather than sets one.
  const reopenTo = (card: BoardCard) => {
    const spot = spotOf(card.itemId)
    if (board === null || spot === null || roles[spot.column] !== 'done') return null

    const unset = board.unsetColumnName
    const back = board.columns.find((column, index) => roles[index] === 'backlog' && column.name !== unset)

    return back?.name ?? unset
  }

  // The popup's reopen is a drag out of Done, so the drag rule says whether it may go.
  const reopenRefusal = (card: BoardCard) => {
    const verdict = verdictOf(card, 'done', 'backlog')

    return verdict.ok ? null : (verdict.reason ?? null)
  }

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

  // The run a card carries, and the stage it is in, shaped for `CardDropVerdict`.
  const runOf = (card: BoardCard) => {
    // A start already sent is a run before the list has it: it starts where the card is now.
    if (waiting.includes(card.itemId) && holding !== card.itemId) return { state: 'running' }

    const run = shownRun(runsFor(card, runs))
    const state = run === undefined ? null : CardRunState(run)
    const stage = run?.currentPosition == null ? null : (run.steps[run.currentPosition]?.stage ?? null)

    return state === null ? null : { state, stage }
  }

  // The card in hand draws its face exactly as the column does, run and all.
  const faceRun = (card: BoardCard) => {
    const run = shownRun(runsFor(card, runs))

    return run === undefined ? undefined : cardRun(run)
  }

  // A move still saving draws its card closed before the issue is, and a close that failed must
  // not count the card's run as spent, so the rule reads the state from before the moves.
  const stateOf = (card: BoardCard) =>
    known?.columns.flatMap((column) => column.cards).find((one) => one.itemId === card.itemId)?.state ??
    card.state

  /** The drag rule, by role, so it lives in `CardDropVerdict`; the popup's reopen asks it too. */
  const verdictOf = (card: BoardCard, from: string, to: string) =>
    CardDropVerdict({ state: stateOf(card), run: runOf(card) }, from, to, {
      offline,
      starting: holding === card.itemId,
    })

  const says = (card: BoardCard, from: string, to: number | null) =>
    to === null || board === null ? { ok: false, reason: undefined } : verdictOf(card, from, roles[to])

  const afterAt = (cards: HTMLElement[], at: number) =>
    at > 0 ? (cards[at - 1].dataset.slot ?? null) : null

  const gapTop = (cards: HTMLElement[], at: number, emptyTop: number) =>
    at < cards.length
      ? cards[at].getBoundingClientRect().top - 5
      : cards.length
        ? cards[cards.length - 1].getBoundingClientRect().bottom + 5
        : emptyTop + 24

  // Every card in a column holds a slot, grown or not; the one in hand holds none, so gaps skip it.
  const slotsIn = (column: Element) => Array.from(column.querySelectorAll<HTMLElement>('[data-slot]'))

  /** The gap a held card is over, from where a pointer is. */
  const gapAt = (x: number, y: number): DropGap | null => {
    const root = boardRef.current
    if (root === null) return null

    const columns = Array.from(root.querySelectorAll<HTMLElement>('[data-column]'))
    const column = columns.findIndex((el) => {
      const box = el.getBoundingClientRect()

      return x >= box.left && x <= box.right
    })
    if (column < 0 || board === null) return null

    const cards = slotsIn(columns[column])
    const found = cards.findIndex((card) => {
      const box = card.getBoundingClientRect()

      return y < box.top + box.height / 2
    })
    const at = found < 0 ? cards.length : found
    const box = (columns[column].querySelector<HTMLElement>('[data-well]') ?? columns[column]).getBoundingClientRect()

    return { column, index: at, top: gapTop(cards, at, box.top), left: box.left + 4, width: box.width - 8, after: afterAt(cards, at) }
  }

  /** The same gap, named by column and index, for the keyboard. */
  const gapOf = (column: number, index: number): DropGap | null => {
    const el = boardRef.current?.querySelector<HTMLElement>(`[data-column="${column}"]`)
    if (el === undefined || el === null) return null

    const cards = slotsIn(el)
    const at = Math.max(0, Math.min(index, cards.length))
    const box = (el.querySelector<HTMLElement>('[data-well]') ?? el).getBoundingClientRect()

    return { column, index: at, top: gapTop(cards, at, box.top), left: box.left + 4, width: box.width - 8, after: afterAt(cards, at) }
  }

  const intentOf = (card: BoardCard, from: number, to: number, after: string | null): MoveIntent | null => {
    if (board === null) return null

    const fromRole = roles[from]
    const toRole = roles[to]

    return {
      card,
      fromStatus: board.columns[from].name,
      fromRole,
      toStatus: board.columns[to].name,
      after,
      closes: toRole === 'done' && fromRole !== 'done' && isIssue(card),
      reopens: fromRole === 'done' && toRole !== 'done' && isIssue(card),
    }
  }

  // A new drop is the newest move and is drawn last. A save that lands, or a retry, keeps its
  // move's turn, so a card dropped after it meanwhile still finds it there.
  const keep = (intent: MoveIntent, inTurn = false) =>
    setPending((moves) => {
      const entry = { intent, saved: false, reads: 0 }
      const mine = (move: PendingMove) => move.intent.card.itemId === intent.card.itemId

      return inTurn && moves.some(mine)
        ? moves.map((move) => (mine(move) ? entry : move))
        : [...moves.filter((move) => !mine(move)), entry]
    })

  const confirm = (itemId: string, change: Partial<MoveIntent> = {}) =>
    setPending((moves) =>
      moves.map((move) =>
        move.intent.card.itemId === itemId ? { ...move, saved: true, intent: { ...move.intent, ...change } } : move,
      ),
    )

  const forget = (itemId: string) =>
    setPending((moves) => moves.filter((move) => move.intent.card.itemId !== itemId))

  const failures = useRef(0)
  const failedTo = (intent: MoveIntent, what: SaveFailure['what'], caught: unknown) =>
    setSaveFailed({ id: ++failures.current, intent, what, sentence: reasonOf(caught) })

  /**
   * Move the card, then close or reopen its issue, and read the board back.
   *
   * A move GitHub refused puts the card back, since the board still holds it where it was. A
   * refusal after the move cannot undo it, so that case keeps the card where it went and names
   * only the step that did not happen. `aloud` says the outcome in the live region.
   */
  const save = async (intent: MoveIntent, aloud = false) => {
    // A failure stays until it is dealt with: another card's save leaves it, and only this card's
    // own save answers it.
    setSaveFailed((failed) => (failed !== null && failed.intent.card.itemId === intent.card.itemId ? null : failed))
    keep(intent)

    try {
      await moveCard(
        intent.card.itemId,
        intent.toStatus === intent.fromStatus ? null : intent.toStatus,
        intent.after,
      )
    } catch (caught) {
      forget(intent.card.itemId)
      if (aloud) say(`could not move to ${intent.toStatus}`)
      failedTo(intent, 'move', caught)
      await load()
      return
    }

    if (aloud) say(`moved to ${intent.toStatus}`)
    await finish(intent)
  }

  const finish = async (intent: MoveIntent) => {
    try {
      if (intent.closes) await closeIssue(intent.card.itemId)
      if (intent.reopens) await reopenIssue(intent.card.itemId)
    } catch (caught) {
      confirm(intent.card.itemId, { closes: false, reopens: false })
      failedTo(intent, intent.closes ? 'close' : 'reopen', caught)
      await load()
      return
    }

    confirm(intent.card.itemId)
    await load()
  }

  // "Try again" asks the rule again, as the board is now: the card may have moved or gained a run
  // since. A close is retried only on a card still in Done, and a reopen only on one still out.
  // Closing is entering Done to the rule, so a card that has gained a run keeps its issue open.
  const retry = (failed: SaveFailure) => {
    const { intent } = failed
    const moving = failed.what === 'move'
    const spot = spotOf(intent.card.itemId)
    const to = moving ? (board?.columns.findIndex((column) => column.name === intent.toStatus) ?? -1) : (spot?.column ?? -1)
    const stillOwed = moving || (roles[to] === 'done') === (failed.what === 'close')
    if (board === null || spot === null || to < 0 || !stillOwed) {
      setSaveFailed(null)
      return
    }

    // A move whose answer was lost may have reached GitHub, and its issue is still owed the write.
    const arrived = moving && spot.column === to
    const closes = moving ? arrived && intent.closes && !isClosed(spot.card) : failed.what === 'close'
    const reopens = moving ? arrived && intent.reopens && isClosed(spot.card) : failed.what === 'reopen'

    const refused = [
      moving ? says(spot.card, roles[spot.column], to) : null,
      closes ? says(spot.card, intent.fromRole, to) : null,
    ].find((verdict) => verdict !== null && !verdict.ok)
    if (refused) {
      setSaveFailed({ ...failed, sentence: refused.reason ?? failed.sentence })
      return
    }

    if (!moving) {
      // The card stays where it is drawn; only its issue is written.
      const here = board.columns[to].name
      const next = { ...intent, card: spot.card, fromStatus: here, toStatus: here, after: afterOf(to, spot.index) }
      setSaveFailed(null)
      keep({ ...next, closes, reopens }, true)
      void finish({ ...next, closes, reopens })
      return
    }

    // The card it went after may have left the column since; then it goes to the top.
    const stillThere = board.columns[to].cards.some(
      (card) => card.itemId === intent.after && card.itemId !== intent.card.itemId,
    )
    // An arrived card counts as coming from where it was dropped from, so its close asks the rule again.
    const next = intentOf(spot.card, spot.column, to, stillThere ? intent.after : null)
    if (next !== null) {
      const fromRole = arrived ? intent.fromRole : next.fromRole
      void save({ ...next, fromRole, closes: next.closes || closes, reopens: next.reopens || reopens })
    }
  }

  const drop = (held: Drag, gap: DropGap | null) => {
    // Where the card is now, not the column index it was picked from: a read mid-hold can add or
    // take away a column ahead of it.
    const from = spotOf(held.card.itemId)
    if (board === null || gap === null || from === null) return

    const verdict = says(from.card, roles[from.column], gap.column)
    if (!verdict.ok) {
      // A refused drop puts the card back and says nothing; the keyboard is told why in the live region.
      if (held.keyboard) say(`refused: ${verdict.reason}`)
      return
    }

    if (gap.column === from.column && gap.after === held.fromAfter) {
      if (held.keyboard) say(`put back in ${board.columns[gap.column].name}`)
      return
    }

    const intent = intentOf(from.card, from.column, gap.column, gap.after)
    if (intent !== null) void save(intent, held.keyboard)
  }

  // A gesture outlives the render it started in, so it reads the page as it is now: a run that
  // started, or GitHub going away, mid-drag changes the verdict at the drop as well as on screen.
  const now = useRef<{ drop: typeof drop; gapAt: typeof gapAt; cancel: (refocus?: boolean) => void }>({
    drop,
    gapAt,
    cancel: () => {},
  })

  // `refocus` gives the keys back to the card, for a hold ended without anything else taking them.
  const cancelHold = (refocus = false) => {
    if (gesture.current !== null) gesture.current()
    else setDrag(null)

    if (refocus && drag?.keyboard) {
      setFocused(drag.card.itemId)
      focusNext.current = drag.card.itemId
    }
  }

  // Before paint, so an event between a render and its passive effects cannot read the last one.
  useLayoutEffect(() => {
    now.current = { drop, gapAt, cancel: cancelHold }
  })

  // A board slid out of sight puts the card in hand back.
  useEffect(() => {
    if (!active) now.current.cancel()
  }, [active])

  const afterOf = (column: number, index: number) =>
    index > 0 && board !== null ? board.columns[column].cards[index - 1].itemId : null

  // Why a card can't be picked up: its run has it, while going or waiting on a person in its plan
  // or review stage. Null when it can.
  const pickRefusal = (card: BoardCard) => CardPickRefusal({ state: stateOf(card), run: runOf(card) })

  // One card in hand at a time, and never one still saving: its next move would race the last.
  const canPick = (card: BoardCard) =>
    drag === null && gesture.current === null && !saving.includes(card.itemId) && pickRefusal(card) === null

  const pick = (card: BoardCard, column: number, index: number, event: React.PointerEvent<HTMLDivElement>) => {
    if (event.button !== 0 || popupDrawn || !canPick(card)) return

    justDragged.current = false
    const box = event.currentTarget.getBoundingClientRect()
    const start = { x: event.clientX, y: event.clientY }
    const fromAfter = afterOf(column, index)
    // Only the pointer that pressed moves the card: a second finger or a hovering pen does nothing.
    const pointer = event.pointerId
    let held: Drag | null = null

    const move = (moving: PointerEvent) => {
      if (moving.pointerId !== pointer) return
      // No button down means the release was missed, while the window was away: nothing is dropped.
      if (moving.buttons === 0) {
        cancel()
        return
      }
      if (held === null && Math.hypot(moving.clientX - start.x, moving.clientY - start.y) < DRAG_SCROLL_SLOP) return
      justDragged.current = true
      held = { card, fromAfter, height: box.height, width: box.width, x: moving.clientX, y: moving.clientY, keyboard: false, over: now.current.gapAt(moving.clientX, moving.clientY) }
      setDrag(held)
    }

    // The click that ends this gesture is dispatched after pointerup, so the guard it hits is
    // lifted on the next turn: a later Enter on a card must grow it again.
    const settle = () => {
      window.setTimeout(() => {
        justDragged.current = false
      }, 0)
    }

    const end = (up: PointerEvent) => {
      if (up.pointerId !== pointer) return
      const dropped = held
      stop()
      if (dropped === null) return
      setDrag(null)
      now.current.drop(dropped, now.current.gapAt(up.clientX, up.clientY))
      settle()
    }

    // The browser taking the gesture over (a pan, a native drag) sends pointercancel and no
    // pointerup, and the window losing focus may lose the pointerup; Esc is the person's own cancel.
    // Either way the card goes back and nothing is written.
    const cancel = () => {
      stop()
      setDrag(null)
      settle()
    }

    const lost = (taken: PointerEvent) => {
      if (taken.pointerId === pointer) cancel()
    }

    const escape = (key: KeyboardEvent) => {
      if (key.key !== 'Escape' || held === null) return
      key.preventDefault()
      key.stopPropagation()
      cancel()
    }

    const hold = (native: Event) => native.preventDefault()

    const stop = () => {
      window.removeEventListener('pointermove', move)
      window.removeEventListener('pointerup', end)
      window.removeEventListener('pointercancel', lost)
      window.removeEventListener('blur', cancel)
      window.removeEventListener('keydown', escape, true)
      document.removeEventListener('selectstart', hold)
      document.removeEventListener('dragstart', hold)
      gesture.current = null
    }

    window.addEventListener('pointermove', move)
    window.addEventListener('pointerup', end)
    window.addEventListener('pointercancel', lost)
    window.addEventListener('blur', cancel)
    window.addEventListener('keydown', escape, true)
    // A press that drags selects text, and selected text drags natively, which cancels the gesture.
    document.addEventListener('selectstart', hold)
    document.addEventListener('dragstart', hold)
    gesture.current = cancel

    // The board's own pan sits on the same press; a card is not the air it scrolls.
    event.stopPropagation()
  }

  const spotOf = (itemId: string) => {
    if (board === null) return null

    for (let column = 0; column < board.columns.length; column++) {
      const index = board.columns[column].cards.findIndex((card) => card.itemId === itemId)
      if (index >= 0) return { card: board.columns[column].cards[index], column, index }
    }

    return null
  }

  const pickByKeyboard = (card: BoardCard, column: number, index: number) => {
    const el = boardRef.current?.querySelector<HTMLElement>(
      `[data-column="${column}"] [data-card="${CSS.escape(card.itemId)}"]`,
    )
    const box = el?.getBoundingClientRect()
    const width = box?.width ?? 250
    const height = box?.height ?? 74

    setDrag({ card, fromAfter: afterOf(column, index), height, width, x: (box?.left ?? 0) + width / 2, y: (box?.top ?? 0) + height / 2, keyboard: true, over: gapOf(column, index) })
  }

  const moveHeld = (key: string) => {
    if (drag === null || drag.over === null || board === null) return

    const { column, index } = drag.over
    const length = (of: number) => {
      const el = boardRef.current?.querySelector(`[data-column="${of}"]`)

      return el ? slotsIn(el).length : 0
    }
    let next = { column, index }

    if (key === 'ArrowUp') next = { column, index: Math.max(0, index - 1) }
    else if (key === 'ArrowDown') next = { column, index: Math.min(length(column), index + 1) }
    else if (key === 'Home') next = { column, index: 0 }
    else if (key === 'End') next = { column, index: length(column) }
    else if (key === 'ArrowLeft' || key === 'ArrowRight') {
      const to = column + (key === 'ArrowLeft' ? -1 : 1)
      if (to >= 0 && to < board.columns.length) next = { column: to, index: Math.min(index, length(to)) }
    }

    // The held card goes where the eye can follow: a column off screen comes into view first, so
    // the gap is measured where it is drawn.
    boardRef.current
      ?.querySelector(`[data-column="${next.column}"]`)
      ?.scrollIntoView({ block: 'nearest', inline: 'nearest' })
    setDrag({ ...drag, over: gapOf(next.column, next.index) })
  }

  // Space picks a focused card up, Enter still grows it, and while a card is held the arrows move it.
  const boardKeys = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (!active) return

    if (drag !== null) {
      // A pointer drag keeps its own keys: Esc is caught before it gets here.
      if (!drag.keyboard) return

      if (event.key === ' ' || event.key === 'Escape') {
        event.preventDefault()
        event.stopPropagation()
        // Space held down repeats: only its first press picks up, and only a fresh one drops.
        if (event.repeat) return
        const held = drag
        setDrag(null)
        setFocused(held.card.itemId)
        focusNext.current = held.card.itemId
        if (event.key === ' ') drop(held, held.over)
      } else if (FOCUS_KEYS.includes(event.key)) {
        event.preventDefault()
        event.stopPropagation()
        moveHeld(event.key)
      }

      return
    }

    if (event.key === ' ') {
      // Only a card's own face picks up; Space on a button in a grown card is that button's.
      const holder = (event.target as HTMLElement).closest<HTMLElement>('[data-card]')
      const id = holder?.dataset.card
      if (id === undefined) return
      const spot = spotOf(id)
      if (spot === null) return
      // Space is never the card's own grow, even on a card that cannot be picked up just now.
      event.preventDefault()
      event.stopPropagation()
      if (event.repeat) return
      const refusal = pickRefusal(spot.card)
      if (canPick(spot.card)) pickByKeyboard(spot.card, spot.column, spot.index)
      else if (saving.includes(id)) say('still saving')
      else if (refusal !== null) say(`refused: ${refusal}`)
    }
  }

  // Focus leaving the board takes the keys with it, so the card goes back rather than hang there.
  const boardBlur = (event: React.FocusEvent<HTMLDivElement>) => {
    if (drag?.keyboard && event.relatedTarget instanceof Node && !event.currentTarget.contains(event.relatedTarget)) {
      cancelHold()
    }
  }

  const heldFrom = drag === null ? null : spotOf(drag.card.itemId)
  const heldVerdict =
    drag !== null && drag.over !== null && heldFrom !== null
      ? says(heldFrom.card, roles[heldFrom.column], drag.over.column)
      : null
  const refused = drag !== null && (heldVerdict === null || !heldVerdict.ok)
  const pointerHeld = drag !== null && !drag.keyboard

  useEffect(() => {
    if (!pointerHeld) return
    // Every card sets its own `cursor` inline, which the body's cannot beat, so the drag cursor is
    // a rule strong enough to win and is lifted with the gesture.
    const style = document.createElement('style')
    style.textContent = `*{cursor:${refused ? 'no-drop' : 'grabbing'}!important;user-select:none!important}`
    document.head.appendChild(style)

    return () => style.remove()
  }, [pointerHeld, refused])

  // A card picked up by keyboard is replaced by its slot, which takes focus with it; the board
  // keeps it so the arrows, Space and Esc still arrive. A press anywhere puts the card back.
  useEffect(() => {
    if (drag === null || !drag.keyboard) return
    boardRef.current?.focus({ preventScroll: true })

    // The window losing focus, to the browser's own bar or another program, takes the keys too.
    const away = () => now.current.cancel()
    const left = () => now.current.cancel(true)
    document.addEventListener('pointerdown', away, true)
    window.addEventListener('blur', left)

    return () => {
      document.removeEventListener('pointerdown', away, true)
      window.removeEventListener('blur', left)
    }
  }, [drag])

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
    pick,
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

      {/* With a board on screen a failed read is the band's to say. */}
      {error && board === null && (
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

      {board && offline && (
        <GitHubUnreachable
          since={formatTime(lastReached ?? board.fetchedAt)}
          onRetry={() => void load()}
          style={{ marginBottom: 24 }}
        />
      )}

      {board && (
        <div
          ref={boardRef}
          tabIndex={-1}
          onKeyDown={moveFocus}
          onKeyDownCapture={boardKeys}
          onBlur={boardBlur}
          className="flex gap-4 overflow-x-auto pb-4 outline-none"
        >
          {board.columns.map((column, index) => (
            <Column
              key={column.name}
              name={column.name}
              role={roles[index]}
              column={index}
              cards={column.cards}
              runs={runs}
              grown={grown}
              choosing={choosing}
              waiting={waiting}
              repoLabels={repoLabels}
              tabStop={tabStop}
              drag={drag}
              line={drag !== null && drag.over?.column === index && heldVerdict !== null ? heldVerdict.ok : null}
              saving={saving}
              offline={offline}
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
          offline={offline}
          saving={saving.includes(openedCard.itemId)}
          reopenTo={reopenTo(openedCard)}
          reopenRefusal={reopenRefusal(openedCard)}
          onShrink={() => {
            setOpened(null)
            // The popup gives focus back to what opened it, but a card that changed column while it
            // was open is a new card on the page, and what opened it is gone.
            focusNext.current = openedCard.itemId
          }}
          onHold={(choice) => hold(openedCard, choice)}
          onCancel={cancel}
          onChanged={(withBoard) => {
            // A reopen, discard or merge moves the card itself, past any drop still drawn.
            if (withBoard) forget(openedCard.itemId)
            changed(withBoard)
          }}
          onMerged={() => onMerged(openedCard.itemId)}
          onArchived={archived}
        />
      )}

      {drag !== null &&
        createPortal(
          <>
            <div
              style={{
                position: 'fixed',
                ...heldAt(drag),
                zIndex: 60,
                pointerEvents: 'none',
              }}
            >
              <HeldCard
                width={drag.width}
                refusal={heldVerdict !== null && !heldVerdict.ok ? heldVerdict.reason : undefined}
              >
                <IssueCard
                  number={drag.card.number}
                  title={drag.card.title}
                  priority={drag.card.priority ?? undefined}
                  size={drag.card.size ?? undefined}
                  done={isClosed(drag.card)}
                  run={faceRun(drag.card)}
                />
              </HeldCard>
            </div>

            {/* An empty column draws its own line, inside `EmptyColumn`. */}
            {drag.over !== null && heldVerdict !== null && board?.columns[drag.over.column]?.cards.length !== 0 && (
              <div
                style={{
                  position: 'fixed',
                  left: drag.over.left,
                  top: drag.over.top,
                  width: drag.over.width,
                  zIndex: 59,
                  pointerEvents: 'none',
                }}
              >
                <CardDropLine ok={heldVerdict.ok} />
              </div>
            )}
          </>,
          document.body,
        )}

      {saveFailed &&
        notice.shown &&
        notice.element !== null &&
        createPortal(
          <SaveFailedNotice
            reason={saveFailed.sentence}
            onRetry={offline ? undefined : () => retry(saveFailed)}
            onDismiss={() => setSaveFailed(null)}
          >
            Couldn't {saveFailed.what} {nameOf(saveFailed.intent.card)}
            {saveFailed.what === 'move' && ` to ${saveFailed.intent.toStatus}`}.
          </SaveFailedNotice>,
          notice.element,
        )}

      <div
        role="status"
        aria-live="polite"
        style={{ position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)', whiteSpace: 'nowrap' }}
      >
        <span key={announce.count}>{announce.text}</span>
      </div>
    </div>
  )
}

function Column({
  name,
  role,
  column,
  cards,
  runs,
  grown,
  choosing,
  waiting,
  repoLabels,
  tabStop,
  drag,
  line,
  saving,
  offline,
  actions,
}: {
  name: string
  role: string
  /** The column's place on the board, which is what a drop names. */
  column: number
  cards: BoardCard[]
  runs: Run[]
  grown: string | null
  choosing: boolean
  waiting: string[]
  /** Each repository's label for the GitHub link, or none on a board of one repository. */
  repoLabels: Record<string, string>
  tabStop: string
  /** The card in hand, whose place here is held open by a `CardSlot`. */
  drag: Drag | null
  /** The drop line in this column, ok or struck, or null when the card in hand is not over it. */
  line: boolean | null
  /** The cards waiting for GitHub to confirm a move. */
  saving: string[]
  offline: boolean
  actions: CardActions
}) {
  return (
    <section data-column={column} className="flex w-80 shrink-0 flex-col rounded-xl bg-sunken">
      <header className="flex items-center justify-between border-b border-hair px-4 py-3">
        <h3 className="font-medium text-ink-1">{name}</h3>
        <span className="rounded-full bg-sunken-2 px-2 py-0.5 text-xs text-ink-2">
          {cards.length}
        </span>
      </header>

      <div data-well="" className="flex flex-col gap-3 p-3">
        {cards.length === 0 ? (
          <EmptyColumn role={role}>{line !== null && <CardDropLine ok={line} />}</EmptyColumn>
        ) : (
          cards.map((card, index) =>
            drag !== null && drag.card.itemId === card.itemId ? (
              <CardSlot key={card.itemId} height={drag.height} />
            ) : (
              <ColumnCard
                key={card.itemId}
                card={card}
                column={column}
                index={index}
                runs={runsFor(card, runs)}
                isGrown={card.itemId === grown}
                isChoosing={choosing}
                isWaiting={waiting.includes(card.itemId)}
                isSaving={saving.includes(card.itemId)}
                offline={offline}
                repoLabels={repoLabels}
                tabIndex={card.itemId === tabStop ? 0 : -1}
                actions={actions}
              />
            ),
          )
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

const holds = (board: ProjectBoard, itemId: string) =>
  board.columns.some((column) => column.cards.some((card) => card.itemId === itemId))

/**
 * The board with moves already made, so a card sits where it was dropped while GitHub confirms.
 * A card dropped into Done reads closed, and one pulled out reads open, the way GitHub will say it.
 */
const withPending = (board: ProjectBoard, moves: MoveIntent[]): ProjectBoard =>
  moves.reduce((drawn, move) => {
    // A column renamed or removed meanwhile has nowhere to draw the card, so GitHub's place stands;
    // a card gone from the read, archived or deleted, is not brought back.
    if (!drawn.columns.some((column) => column.name === move.toStatus)) return drawn
    if (!holds(drawn, move.card.itemId)) return drawn

    const moved: BoardCard = {
      ...move.card,
      status: move.toStatus,
      ...(move.closes ? { state: 'CLOSED' } : {}),
      ...(move.reopens ? { state: 'OPEN' } : {}),
    }

    return {
      ...drawn,
      columns: drawn.columns.map((column) => {
        const cards = column.cards.filter((card) => card.itemId !== move.card.itemId)

        if (column.name !== move.toStatus) return { ...column, cards }

        const at = placeIn(column.cards, cards, move)

        return { ...column, cards: [...cards.slice(0, at), moved, ...cards.slice(at)] }
      }),
    }
  }, board)

/**
 * Where a moving card goes among a column's other cards: after the one it was dropped after. If
 * that one has left the column since, GitHub's own place for it is the best word left, or the top.
 */
const placeIn = (read: BoardCard[], others: BoardCard[], move: MoveIntent) => {
  if (move.after === null) return 0

  const after = others.findIndex((card) => card.itemId === move.after)
  if (after >= 0) return after + 1

  return Math.max(0, read.findIndex((card) => card.itemId === move.card.itemId))
}

const shows = (board: ProjectBoard, move: MoveIntent) => {
  const cards = board.columns.find((column) => column.name === move.toStatus)?.cards ?? []
  const at = cards.findIndex((card) => card.itemId === move.card.itemId)
  if (at < 0) return false

  const before = at === 0 ? null : cards[at - 1].itemId

  return before === move.after || (move.after !== null && !cards.some((card) => card.itemId === move.after))
}

/** The moves still to draw after a good read: saving ones, and saved ones the read does not show yet. */
const settled = (moves: PendingMove[], board: ProjectBoard) =>
  moves.flatMap((move) => {
    if (!move.saved) return [move]
    // A card the read has in neither column was moved again since, by a run or on GitHub, and
    // that later move stands.
    const { fromStatus, toStatus, card } = move.intent
    const moved = !board.columns.some(
      (column) =>
        (column.name === fromStatus || column.name === toStatus) &&
        column.cards.some((one) => one.itemId === card.itemId),
    )
    const gone =
      !board.columns.some((column) => column.name === toStatus) || !holds(board, card.itemId) || moved
    if (gone || shows(board, move.intent) || move.reads >= SETTLE_READS) return []

    return [{ ...move, reads: move.reads + 1 }]
  })

/** Where the card in hand is drawn: under the pointer, or for the keyboard just below its gap. */
const heldAt = (drag: Drag) => {
  const at =
    drag.keyboard && drag.over !== null
      ? { x: drag.over.left + drag.over.width / 2, y: drag.over.top + 8 + drag.height / 2 }
      : drag

  return { left: at.x - drag.width / 2, top: at.y - drag.height / 2 }
}

const nameOf = (card: BoardCard) => (card.number !== null ? <CardNumber number={card.number} /> : `“${card.title}”`)

// Whether the work is over is GitHub's answer, not the column's. The last column is called
// "Done" here and something else on somebody else's board, and a card can be closed while still
// sitting in Backlog, so reading the column name would be reading the wrong thing.
const isClosed = (card: BoardCard) => card.state === 'CLOSED' || card.state === 'MERGED'

const isIssue = (card: BoardCard) =>
  !card.isPullRequest && card.number !== null && card.repository !== null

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
  column,
  index,
  runs,
  isGrown,
  isChoosing,
  isWaiting,
  isSaving,
  offline,
  repoLabels,
  tabIndex,
  actions,
}: {
  card: BoardCard
  column: number
  index: number
  runs: Run[]
  isGrown: boolean
  isChoosing: boolean
  isWaiting: boolean
  isSaving: boolean
  offline: boolean
  /** Each repository's label for the GitHub link, or none on a board of one repository. */
  repoLabels: Record<string, string>
  tabIndex: number
  actions: CardActions
}) {
  const closed = isClosed(card)
  const run = shownRun(runs)
  const drawn = run === undefined ? undefined : cardRun(run)

  // "Cancel run" is wired only where the server would accept it. Publishing is short, and half of it
  // is worse. A paused run, or one at a gate, has no agent going, and cancelling it closes its
  // draft on GitHub, so offline it waits; GrownCard's pills have no disabled state, so it is left out.
  const canCancelRun = run !== undefined && canCancel(run) && !(offline && cancelWaitsOffline(run))

  if (!isGrown) {
    return (
      <div
        data-face={card.itemId}
        data-card={card.itemId}
        data-slot={card.itemId}
        onPointerDown={(event) => actions.pick(card, column, index, event)}
      >
        <IssueCard
          number={card.number}
          title={card.title}
          priority={card.priority ?? undefined}
          size={card.size ?? undefined}
          done={closed}
          run={drawn}
          saving={isSaving}
          tabIndex={tabIndex}
          onClick={hasIssue(card) ? () => actions.grow(card.itemId) : undefined}
        />
      </div>
    )
  }

  return (
    <div
      data-open={card.itemId}
      data-slot={card.itemId}
      tabIndex={tabIndex}
      className="flex flex-col gap-2 rounded-xl outline-none focus-visible:outline-2 focus-visible:outline-solid focus-visible:outline-offset-2 focus-visible:outline-ink-accent"
    >
      {isChoosing ? (
        <RunPanelCard
          card={card}
          runs={runs}
          isWaiting={isWaiting}
          offline={offline}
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
            // GrownCard's ▶ run has no disabled state, so offline it is left out.
            onRun={offline ? undefined : actions.choose}
            onCancel={canCancelRun && run ? () => void actions.cancel(run) : undefined}
            onResume={run && canResume(run) ? () => void actions.resume(run) : undefined}
          />

          {closed && (
            <div className="flex justify-end gap-2">
              <ArchiveButton
                card={card}
                offline={offline}
                saving={isSaving}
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
  offline,
  onCancel,
  onStart,
}: {
  card: BoardCard
  runs: Run[]
  isWaiting: boolean
  offline: boolean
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

      <RunPanel isAgain={isAgain} offline={offline} onCancel={onCancel} onStart={onStart} />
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
  offline,
  onCancel,
  onStart,
}: {
  isAgain: boolean
  offline: boolean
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
          offline={offline}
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
        offline={offline}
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
  offline,
  onCancel,
  onStart,
}: {
  canStart: boolean
  isAgain: boolean
  offline: boolean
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
        disabled={!canStart || offline}
        title={offline ? CARD_DROP_REASONS.offline : undefined}
        className={RUN_BUTTON_CLASS}
      >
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
