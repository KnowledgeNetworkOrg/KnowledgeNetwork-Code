import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import {
  BOARD_METRICS,
  BoardFrame,
  BoardFilterHit,
  BoardLoading,
  CardDropLine,
  CardDropVerdict,
  CardIntoView,
  CardPickRefusal,
  CardFocusMove,
  CardNumber,
  CardRunOf,
  CardRunState,
  CardSlot,
  ColumnRoles,
  ColumnSortStore,
  DoneColumn,
  DoneGroups,
  DoneVisibleCards,
  NeedsOwnDone,
  OwnDoneName,
  OWN_DONE_COLUMN,
  SortColumnCards,
  DRAG_SCROLL_SLOP,
  EMPTY_FILTER,
  EmptyColumn,
  FilterCard,
  FilterIsOn,
  FilterOptions,
  FilterRow,
  FilterWords,
  GitHubUnreachable,
  HeldCard,
  IssueCard,
  NoMatchNote,
  Notice,
  PillButton,
  RefreshButton,
  RepoLabels,
  RunWarning,
  SaveFailedNotice,
  type BoardFilter,
  type BoardFrameColumn,
  type RunWarningState,
} from '../ds/components'
import {
  closeIssue,
  fetchArchivedItems,
  moveCard,
  reopenIssue,
  type ArchivedItem,
  type BoardCard,
  type ProjectBoard,
} from '../api/board'
import {
  cancelRun,
  ended,
  gateOf,
  resumeRun,
  type Run,
} from '../api/runs'
import { messageOf, reasonOf } from '../api/http'
import { useBoardRead } from '../hooks/useBoardRead'
import { useRemoteRuns } from '../hooks/useRemoteRuns'
import { useNotice } from '../hooks/useNotice'
import { useSignedInLogin } from '../hooks/useSignedInLogin'
import type { SentChoice } from '../hooks/useHeldStart'
import { isMerging, mergePullRequest, MERGE_FAILED_TITLE, MERGED_NOT_MOVED_TITLE } from '../components/mergePullRequest'
import { HolderWarning } from '../components/HolderWarning'
import { otherHolders } from '../components/otherHolders'
import { OpenedCard } from '../components/OpenedCard'
import { hasChatMark } from '../components/cardChatParts'
import { useChatMarks } from '../hooks/useChatMarks'
import { GeneralChatPane } from '../components/GeneralChatPane'
import { boardChatKey } from '../components/chatThreads'
import { readChatPaneOpen, writeChatPaneOpen } from '../components/chatPaneOpen'
import { ColumnCard } from '../components/board/ColumnCard'
import {
  cardRemoteRun,
  cardRun,
  cardRuns,
  doneOf,
  hasIssue,
  isClosed,
  remoteRunOf,
  type CardActions,
} from '../components/board/cardParts'
import {
  heldAt,
  settled,
  withMerged,
  withPending,
  type Drag,
  type DropGap,
  type MoveIntent,
  type PendingMove,
} from './boardMoves'

/** A write GitHub did not take, for the save-failed notice. */
interface SaveFailure {
  /** Each failure its own notice, so a newer one replaces whatever the notice spot shows. */
  id: number
  intent: MoveIntent
  /** Which write did not happen: the move itself, or the issue close/reopen after it. */
  what: 'move' | 'close' | 'reopen'
  sentence: string
}

/** The one warning open on the board: a cancel, or the grown card's merge. */
interface Asking {
  act: 'cancel' | 'merge'
  run: Run
  /** The grown card whose merge it is; null for a cancel. */
  card: BoardCard | null
  /** Where a refusal is said: the popup has its own, since the board's is behind it. */
  report: (title: string, caught: unknown) => void
  /** Lets a caller waiting on this act go: at once when kept, when the act ends when confirmed. */
  settle: () => void
  /** What had focus when it opened, so a kept warning can give it back (`focusWhenEnabled`). */
  opener: Element | null
}

const FOCUS_KEYS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End']

/**
 * The project board: what needs doing, read straight from GitHub.
 *
 * A start waits behind the undo notice above this page, in the shell; the board only asks for one
 * and is told which cards are waiting.
 */
export function BoardPage({
  active = true,
  project,
  onProject,
  onShown,
  runs,
  waiting,
  holding,
  merged,
  onHold,
  onMerged,
  onRunsChanged: refreshRuns,
  onOffline,
  openItem = null,
  onOpenItem,
}: {
  active?: boolean
  /** The project the header shows; null reads the first listed board. */
  project: string | null
  /** Null forgets the picked project, when GitHub no longer has it. */
  onProject: (id: string | null) => void
  /** Told each board drawn, so the header names it and finds its project's profile. */
  onShown?: (board: ProjectBoard) => void
  runs: Run[]
  waiting: string[]
  /** The card whose start the undo notice holds: nothing is sent yet, and undo is the way out. */
  holding: string | null
  /** Cards just merged on this machine, drawn closed before GitHub says so (`useMergedCards`). */
  merged: string[]
  onHold: (card: BoardCard, choice: SentChoice | null) => void
  onMerged: (itemId: string) => void
  onRunsChanged: () => void
  /** Told when GitHub goes away and comes back, for the shell's own notices. */
  onOffline?: (offline: boolean) => void
  /** The card a bell pick asked the board to open: its bell entry's key. */
  openItem?: string | null
  /** Called once that request has been taken. */
  onOpenItem?: () => void
}) {
  const [actionError, setActionError] = useState<{ title: string; message: string } | null>(null)
  const [chatOpen, setChatOpen] = useState(() => {
    try {
      return readChatPaneOpen(window.localStorage)
    } catch {
      return false
    }
  })
  // A cancel that was taken but is still finishing: a plain notice, not an error.
  const [actionNotice, setActionNotice] = useState<{ title: string; message: string } | null>(null)
  // The runs whose cancel is still finishing in the background, by id: their Cancel stays out of
  // reach until the polled run has ended.
  const [stillCancelling, setStillCancelling] = useState<string[]>([])
  // A start held at the question about a card somebody else already holds.
  const [holderWarning, setHolderWarning] = useState<{
    card: BoardCard
    choice: SentChoice | null
    holders: string[]
  } | null>(null)
  const signedInLogin = useSignedInLogin()
  // The one warning open now: its act is sent only when it is confirmed.
  const [asking, setAsking] = useState<Asking | null>(null)
  // A filter is never stored: a reload starts with none, because a forgotten filter hides cards.
  const [filter, setFilter] = useState<BoardFilter>(EMPTY_FILTER)
  // One sort per column, keyed by the column's name. A sort is a temporary view, remembered on this
  // computer and never written to GitHub.
  const [sorts, setSorts] = useState<Record<string, string>>({})
  // The board id the stored sorts were taken for.
  const sortsSeed = useRef<string | null>(null)
  // The Done column's folded groups, kept in memory only: a reload starts fully open.
  const [doneOpen, setDoneOpen] = useState<Record<string, boolean>>({})
  // The project's archived items, read on the filter's first words, never with the board.
  const [archivedItems, setArchivedItems] = useState<ArchivedItem[] | null>(null)
  const [archivedState, setArchivedState] = useState<'loading' | 'failed' | undefined>(undefined)
  // Counted so a read still in flight for the old project cannot land under the new one's Done.
  const archiveReads = useRef(0)
  // An archive belongs to one project: switching board forgets the last one's matches. A layout
  // effect, so it runs before the remounted Done column's own effect asks the new board's archive.
  useLayoutEffect(() => {
    archiveReads.current += 1
    setArchivedItems(null)
    setArchivedState(undefined)
  }, [project])
  const [placedByHand, setPlacedByHand] = useState<{ id: string; column?: string } | null>(null)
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
  // The board's own focusable box, which holds the keys while a card is in hand by keyboard.
  const keysRef = useRef<HTMLDivElement>(null)
  const focusNext = useRef<string | null>(null)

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
  // A drag that moved must not also read as a click that grows the card, nor, released over another
  // column, as a click on the board's air.
  const justDragged = useRef(false)

  // What a good read does beyond the board itself: drop moves GitHub now shows, and take the popup
  // of a card that has left, so it does not spring open again if the card comes back.
  const onBoardRead = useCallback((next: ProjectBoard) => {
    setPending((moves) => settled(moves, next))
    setOpened((current) => (current !== null && cardOf(next, current) === undefined ? null : current))
    // Not remembered as a pick: with none, the first listed board is read, so Settings still steers it.
    if (next.projectId) onShown?.(next)
  }, [onShown])

  const { read, error, isRefreshing, offline, lastReached, load } = useBoardRead({
    active,
    project,
    onRead: onBoardRead,
    onOffline,
    onMissingProject: () => onProject(null),
  })

  // The board's own read says when to ask again; hidden, the remote runs have no reason to poll.
  const remoteRuns = useRemoteRuns(read, active)
  const { marks: chatMarks, note: noteChat } = useChatMarks(active, opened !== null)

  // A mark lives only until its run has ended (or gone): the cancel's own answer does not carry a
  // new run, so the polled list is what says the work came to rest.
  useEffect(() => {
    if (stillCancelling.length === 0) return

    const kept = stillCancelling.filter((id) => {
      const run = runs.find((one) => one.id === id)
      return run !== undefined && !ended(run.state)
    })

    if (kept.length === stillCancelling.length) return

    setStillCancelling(kept)
    if (kept.length === 0) setActionNotice(null)
  }, [runs, stillCancelling])

  // Closed as GitHub says, or as a merge here did; the board then draws the moves still saving.
  const known = read === null ? null : withMerged(read, merged)
  const base = known === null ? null : withPending(known, pending.map((move) => move.intent))
  // A board may rename Done or not have one, so the ROLE picks the column, never its name. When no
  // column plays done we add our own at the end and take the closed cards out of the columns they
  // sit in. The roles are read before that, so taking cards out never costs a column its role.
  const rawRoles = base === null ? [] : ColumnRoles(base.columns)
  const ownDone = NeedsOwnDone(rawRoles)
  const ownDoneIndex = ownDone ? rawRoles.length : -1
  const roles = ownDone ? [...rawRoles, 'done'] : rawRoles
  const board = base === null ? null : ownDone ? withOwnDone(base) : base

  const projectId = board?.projectId ?? null
  const chatKey = boardChatKey(board?.owner ?? null, board?.number ?? null)

  const toggleChat = () => {
    const next = !chatOpen
    setChatOpen(next)
    try {
      writeChatPaneOpen(window.localStorage, next)
    } catch {
      // The choice still holds for this visit; only the memory of it is refused.
    }
  }

  const configured = board?.configured ?? false
  const settingsRefusal = board?.settingsRefusal ?? null
  // The board's own id is unknown until the first read, so the stored sorts are taken the first time
  // it is, and only then: a later read of the same board must not overwrite a pick. Before paint, so
  // a reload never flashes GitHub's order first.
  useLayoutEffect(() => {
    if (projectId === null || sortsSeed.current === projectId) return
    sortsSeed.current = projectId
    setSorts(ColumnSortStore.read(projectId))
  }, [projectId])

  // A pick's new value, direction included, is stored as given.
  const setColumnSort = (column: string, sort: string) => {
    const next = { ...sorts, [column]: sort }
    setSorts(next)
    if (projectId !== null) ColumnSortStore.write(projectId, next)
  }

  // `ColumnSortStore.read` drops values this build does not know, so anything but `own` is a sort.
  // Done is drawn by close date and has no sort button, so a sort stored for it before is ignored.
  const sortedColumn = (index: number) => {
    if (board === null || roles[index] === 'done') return false
    const sort = sorts[board.columns[index].name]
    return sort !== undefined && sort !== 'own'
  }

  // Focus waits for the render that puts its target on the page. A popup that closed gives focus
  // back inside the card it opened from: the open pill, or the grown card after a double-click on
  // the face. A double-click on the grown card opened it from the face its first click shrank it
  // to, and the render replaces that face, so focus is put on the card here. Before paint, so a
  // key pressed between a commit and its passive effects cannot spend the request on the face the
  // next render replaces.
  useLayoutEffect(() => {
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
  const openedRuns = openedCard === undefined ? [] : cardRuns(openedCard, runs)
  const closePopup = (itemId: string) => {
    setOpened(null)
    // The popup gives focus back to what opened it, but a card that changed column while it was
    // open is a new card on the page, and what opened it is gone.
    focusNext.current = itemId
  }

  // A bell pick asks for a card by item id, answered once the board has read, so a pick made from
  // Settings opens it as soon as the board is back. A card this board does not hold, archived or
  // on another board, opens nothing, and the request is spent all the same: left waiting, it
  // would spring open whenever that card turned up.
  const intoViewFor = useRef<string | null>(null)
  useEffect(() => {
    if (openItem === null || board === null) return
    const picked = pickedCard(board, runs, openItem)
    if (picked !== undefined) {
      intoViewFor.current = picked.itemId
      setGrown(picked.itemId)
      setChoosing(false)
      setFocused(picked.itemId)
      setOpened(picked.itemId)
    }
    onOpenItem?.()
  }, [openItem, board, runs, onOpenItem])

  // Bring the picked card into view after the render that grew it, or that opened its popup on a
  // card already grown.
  useEffect(() => {
    const itemId = intoViewFor.current
    if (itemId === null || grown !== itemId) return
    intoViewFor.current = null
    CardIntoView(boardRef.current?.querySelector(`[data-open="${CSS.escape(itemId)}"]`) ?? null)
  })

  const grow = (itemId: string) => {
    // A pointer drag ends with a click on the card; that click must not also grow it.
    if (justDragged.current) return
    setGrown(itemId)
    setChoosing(false)
    setFocused(itemId)
    focusNext.current = itemId
  }

  // A double-click's first click has already grown the face, or shrunk the grown card, so opening
  // must leave the card grown: the popup's restore lands back on the card, not on its face.
  const open = (itemId: string) => {
    setGrown(itemId)
    setChoosing(false)
    setFocused(itemId)
    setOpened(itemId)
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
    setActionError({ title, message: messageOf(caught) })

  const beginRun = (card: BoardCard, choice: SentChoice | null) => {
    onHold(card, choice)
    setChoosing(false)
    // Closed with the start, so the undo notice is in plain view for its five seconds.
    setOpened(null)
    focusNext.current = card.itemId
  }

  const hold = (card: BoardCard, choice: SentChoice | null) => {
    const holders = card.number === null ? [] : otherHolders(card.assignees, signedInLogin)

    if (holders.length > 0) {
      setHolderWarning({ card, choice, holders })
      return
    }

    beginRun(card, choice)
  }

  // `report` is where a refusal is said: the popup has its own, since the board's is behind it. The
  // warning holds the run until it is answered; a caller waiting on this promise is let go when the
  // warning is kept, or when the confirmed cancel has ended.
  const cancel = (run: Run, report = fail) => {
    if (cancelling.current === run.id || asking !== null) return Promise.resolve()

    const opener = document.activeElement
    return new Promise<void>((settle) => setAsking({ act: 'cancel', run, card: null, report, settle, opener }))
  }

  const sendCancel = async (run: Run, report: (title: string, caught: unknown) => void) => {
    if (cancelling.current === run.id) return

    cancelling.current = run.id
    setActionError(null)

    try {
      const answer = await cancelRun(run.id)

      // 202: the agent was ended but the work it was doing is still coming to rest, so the run is
      // marked and every Cancel for it stays out of reach until the polled run has ended.
      if (answer && 'detail' in answer) {
        setActionNotice({ title: 'Cancelling the run', message: answer.detail })
        setStillCancelling((ids) => (ids.includes(run.id) ? ids : [...ids, run.id]))
      } else {
        refreshRuns()
      }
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

  // The grown card's merge: the same request and the same failure title as the popup's footer. A
  // press while either one's merge is on its way waits on that merge rather than asking again.
  const sendMerge = (card: BoardCard, run: Run) => {
    const pending = mergePullRequest(run)

    setActionError(null)

    return pending
      .then((notice) => {
        onMerged(card.itemId)
        // As the popup's merge does: the merge moves the card itself, past any drop still drawn.
        forget(card.itemId)
        changed(true)
        if (notice !== null) setActionNotice({ title: MERGED_NOT_MOVED_TITLE, message: notice })
      })
      .catch((caught) => fail(MERGE_FAILED_TITLE, caught))
  }

  // The pill waits on this promise: the warning holds it until the merge is answered.
  const merge = (card: BoardCard, run: Run) => {
    if (offline) return

    if (isMerging(run.id)) return sendMerge(card, run)
    if (asking !== null) return Promise.resolve()

    const opener = document.activeElement
    return new Promise<void>((settle) => setAsking({ act: 'merge', run, card, report: fail, settle, opener }))
  }

  // The button that opened it may still be disabled when the warning gives focus back (the popup's
  // while its cancel is asked, the merge pill's "merging…" until its promise settles), and focus
  // would fall to the page.
  const keepWarning = () => {
    const open = asking
    if (open === null) return

    setAsking(null)
    open.settle()
    if (open.opener instanceof HTMLElement) focusWhenEnabled(open.opener)
  }

  const confirmWarning = () => {
    const open = asking
    if (open === null) return

    setAsking(null)

    // A merge's warning always has its card.
    if (open.act === 'cancel') void sendCancel(open.run, open.report).finally(open.settle)
    else if (open.card !== null) void sendMerge(open.card, open.run).finally(open.settle)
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

  // The board filter reaches GitHub's archive, read on its first words and never before. Only the
  // newest read answers: an older one landing late would otherwise overwrite it.
  const readArchive = () => {
    const mine = ++archiveReads.current
    setArchivedState('loading')
    void fetchArchivedItems(project)
      .then((items) => {
        if (mine !== archiveReads.current) return
        setArchivedItems(items)
        setArchivedState(undefined)
      })
      .catch(() => {
        if (mine === archiveReads.current) setArchivedState('failed')
      })
  }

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

  // A draft has no issue to grow into, so it is outside the tab order too. The same sorted order the
  // columns are drawn in, so the arrow keys move the way the eye reads.
  const cardIds =
    board === null
      ? []
      : board.columns.map((column, index) =>
          // The Done column's arrows skip folded groups: only the cards a person can see are in its column.
          roles[index] === 'done'
            ? DoneVisibleCards(DoneGroups(column.cards), doneOpen).filter(hasIssue).map((card) => card.itemId)
            : SortColumnCards(column.cards, sorts[column.name]).filter(hasIssue).map((card) => card.itemId),
        )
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

    const run = CardRunOf(card, runs)
    const state = run === null ? null : CardRunState(run)
    const stage = run?.currentPosition == null ? null : (run.steps[run.currentPosition]?.stage ?? null)

    return state === null ? null : { state, stage }
  }

  // The card in hand draws its face exactly as the column does, run and all.
  const faceRun = (card: BoardCard) => {
    const run = CardRunOf(card, runs)
    if (run !== null) return cardRun(run)

    const remote = remoteRunOf(card, remoteRuns)

    return remote === null ? undefined : cardRemoteRun(remote)
  }

  // A move still saving draws its card closed before the issue is, and a close that failed must
  // not count the card's run as spent, so the rule reads the state from before the moves.
  const stateOf = (card: BoardCard) =>
    known?.columns.flatMap((column) => column.cards).find((one) => one.itemId === card.itemId)?.state ??
    card.state

  /** The drag rule, by role, so it lives in `CardDropVerdict`; the popup's reopen asks it too. */
  const verdictOf = (card: BoardCard, from: string, to: string, sortedReorder = false) =>
    CardDropVerdict({ state: stateOf(card), run: runOf(card) }, from, to, {
      offline,
      starting: holding === card.itemId,
      // A drop in the card's own column while it is sorted is a reorder that means nothing there.
      sortedReorder,
    })

  // Our own Done holds a card by its being closed, and only an issue is closed or reopened from
  // here, so a pull request or a draft never crosses into or out of it: nothing would be written,
  // and the card would hop back.
  const says = (card: BoardCard, from: string, to: number | null, sortedReorder = false) =>
    to === null || board === null
      ? { ok: false, reason: undefined }
      : ownDone && !isIssue(card) && (to === ownDoneIndex) !== isClosed(card)
        ? { ok: false, reason: isClosed(card) ? 'only an issue reopens from the board' : 'only an issue closes from the board' }
        : verdictOf(card, from, roles[to], sortedReorder)

  const afterAt = (cards: HTMLElement[], at: number) =>
    at > 0 ? (cards[at - 1].dataset.slot ?? null) : null

  const gapTop = (cards: HTMLElement[], at: number, emptyTop: number) =>
    at < cards.length
      ? cards[at].getBoundingClientRect().top - 5
      : cards.length
        ? cards[cards.length - 1].getBoundingClientRect().bottom + 5
        : emptyTop + 24

  // The frame's column wells, left to right, in the board's own order. A well's `data-column` is its
  // column's name, so a drop names a column by its place in this list.
  const wells = (root: HTMLElement | null) =>
    root === null ? [] : Array.from(root.querySelectorAll<HTMLElement>('[data-column]'))

  // Every card in a column holds a slot, grown or not; the one in hand holds none, so gaps skip it.
  const slotsIn = (column: Element) => Array.from(column.querySelectorAll<HTMLElement>('[data-slot]'))

  /** The gap a held card is over, from where a pointer is. */
  const gapAt = (x: number, y: number): DropGap | null => {
    const root = boardRef.current
    if (root === null) return null

    const columns = wells(root)
    const column = columns.findIndex((el) => {
      const box = el.getBoundingClientRect()

      return x >= box.left && x <= box.right
    })
    if (column < 0 || board === null) return null

    const box = columns[column].getBoundingClientRect()
    // A column scrolls on its own: a pointer above or below its well means its first or last card in sight.
    const seen = Math.max(box.top, Math.min(y, box.bottom))
    const cards = slotsIn(columns[column])
    const found = cards.findIndex((card) => {
      const at = card.getBoundingClientRect()

      return seen < at.top + at.height / 2
    })
    const at = found < 0 ? cards.length : found

    return { column, index: at, top: gapTop(cards, at, box.top), left: box.left + BOARD_METRICS.well, width: columns[column].clientWidth - 2 * BOARD_METRICS.well, after: afterAt(cards, at) }
  }

  /** The same gap, named by column and index, for the keyboard. */
  const gapOf = (column: number, index: number): DropGap | null => {
    const el = wells(boardRef.current)[column] ?? null
    if (el === null) return null

    const cards = slotsIn(el)
    const at = Math.max(0, Math.min(index, cards.length))
    const box = el.getBoundingClientRect()

    // The well is the column's full width (its bar is drawn over its right padding), and its padding is 16 each side; inset by `well` 10, the line overhangs the cards by 6 and ends short of the bar's thumb and arrows.
    return { column, index: at, top: gapTop(cards, at, box.top), left: box.left + BOARD_METRICS.well, width: el.clientWidth - 2 * BOARD_METRICS.well, after: afterAt(cards, at) }
  }

  const intentOf = (card: BoardCard, from: number, to: number, after: string | null): MoveIntent | null => {
    if (board === null) return null

    const fromRole = roles[from]
    const toRole = roles[to]

    // Into our own Done nothing moves on GitHub but the issue: the Status stays as it was, and the
    // card is ordered by its close date, so no place in the column is sent either. A card leaving
    // our column records its real GitHub column, not our key, which tells a later read where it was.
    const intoOwnDone = to === ownDoneIndex
    const fromStatus =
      from === ownDoneIndex ? (card.status ?? board.unsetColumnName) : board.columns[from].name

    return {
      card,
      fromStatus,
      fromRole,
      toStatus: intoOwnDone ? fromStatus : board.columns[to].name,
      after: intoOwnDone ? null : after,
      ownDone: intoOwnDone,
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

    // Into our own Done there is nowhere on GitHub to move the card: sending a move with no column
    // and no "after" would put it at the top of the column it really sits in. Only the close is sent.
    if (!intent.ownDone) {
      try {
        await moveCard(
          intent.card.itemId,
          intent.toStatus === intent.fromStatus ? null : intent.toStatus,
          intent.after,
          project,
        )
      } catch (caught) {
        forget(intent.card.itemId)
        if (aloud) say(`could not move to ${intent.toStatus}`)
        failedTo(intent, 'move', caught)
        await load()
        return
      }
    }

    if (aloud) say(intent.ownDone ? `moved to ${OWN_DONE_COLUMN.name}` : `moved to ${intent.toStatus}`)
    await finish(intent)
  }

  const finish = async (intent: MoveIntent) => {
    try {
      if (intent.closes) await closeIssue(intent.card.itemId, project)
      if (intent.reopens) await reopenIssue(intent.card.itemId, project)
    } catch (caught) {
      // Into our own Done the close was the only write, so nothing changed on GitHub and the card
      // is drawn where GitHub has it, not kept as a move.
      if (intent.ownDone) forget(intent.card.itemId)
      else confirm(intent.card.itemId, { closes: false, reopens: false })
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

    // Our own Done is drawn from the card's state, not its Status, so a failed write leaves the card
    // on the wrong side of it: a close that failed, open where it was; a reopen that failed after its
    // move landed, closed and back in our Done. The state says what is still owed.
    if (ownDone && board !== null && spot !== null && !moving) {
      if (failed.what === 'close' && intent.ownDone && spot.column !== ownDoneIndex) {
        const verdict = says(spot.card, roles[spot.column], ownDoneIndex)
        if (!verdict.ok) {
          setSaveFailed({ ...failed, sentence: verdict.reason ?? failed.sentence })
          return
        }
        const next = intentOf(spot.card, spot.column, ownDoneIndex, null)
        if (next !== null) void save(next)
        return
      }

      const out = board.columns.findIndex((column, index) => index !== ownDoneIndex && column.name === intent.toStatus)
      if (failed.what === 'reopen' && spot.column === ownDoneIndex && out >= 0) {
        // Its Status is already where it was dropped; only the reopen is sent.
        const next = { ...intent, card: spot.card, fromStatus: intent.toStatus, ownDone: false, closes: false, reopens: true }
        setSaveFailed(null)
        keep(next, true)
        void finish(next)
        return
      }

      // Closed since, or its column gone: nothing is owed that the rule below could place.
      if (intent.ownDone || spot.column === ownDoneIndex) {
        setSaveFailed(null)
        return
      }
    }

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

    const verdict = says(from.card, roles[from.column], gap.column, gap.column === from.column && sortedColumn(from.column))
    if (!verdict.ok) {
      // A refused drop puts the card back and says nothing; the keyboard is told why in the live region.
      if (held.keyboard) say(`refused: ${verdict.reason}`)
      return
    }

    // The Done column, ours or GitHub's, is drawn in close-date order, so a drop back into it means
    // nothing there: the card is put back and no move is written, whichever gap it was let go over.
    if (gap.column === from.column && roles[gap.column] === 'done') {
      if (held.keyboard) say(`put back in ${gap.column === ownDoneIndex ? OWN_DONE_COLUMN.name : board.columns[gap.column].name}`)
      return
    }

    if (gap.column === from.column && gap.after === held.fromAfter) {
      if (held.keyboard) say(`put back in ${board.columns[gap.column].name}`)
      return
    }

    const intent = intentOf(from.card, from.column, gap.column, gap.after)
    if (intent === null) return

    // A card the person dropped lands where it was put; only a card a run moves glides.
    if (gap.column !== from.column) {
      setPlacedByHand({ id: from.card.itemId, column: board.columns[gap.column].name })
    }
    // The frame spends the marker when the card lands from where it was seen, but a card in hand is
    // seen nowhere, so the marker is let go here, or it would keep that card from flying later.
    void save(intent, held.keyboard).then(() =>
      setPlacedByHand((placed) => (placed?.id === from.card.itemId ? null : placed)),
    )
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

  // Before paint, so an event between a commit and its passive effects cannot read the last one.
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
    // The frame re-arms the marker only when it changes, so a second drop of a card into the same
    // column would otherwise fly.
    setPlacedByHand(null)
    const box = event.currentTarget.getBoundingClientRect()
    const start = { x: event.clientX, y: event.clientY }
    // `index` is where the card is drawn; "the card above" is GitHub's, which a sort can differ from.
    const fromAfter = afterOf(column, spotOf(card.itemId)?.index ?? index)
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

  /** `index` is the card's place in GitHub's order; its first gap is where it is drawn, which a sort can move. */
  const pickByKeyboard = (card: BoardCard, column: number, index: number) => {
    const well = wells(boardRef.current)[column]
    const el = well?.querySelector<HTMLElement>(`[data-card="${CSS.escape(card.itemId)}"]`)
    const drawn = well === undefined ? -1 : slotsIn(well).findIndex((slot) => slot.dataset.slot === card.itemId)
    const box = el?.getBoundingClientRect()
    const width = box?.width ?? 250
    const height = box?.height ?? 74

    setPlacedByHand(null)
    setDrag({ card, fromAfter: afterOf(column, index), height, width, x: (box?.left ?? 0) + width / 2, y: (box?.top ?? 0) + height / 2, keyboard: true, over: gapOf(column, drawn < 0 ? index : drawn) })
  }

  const moveHeld = (key: string) => {
    if (drag === null || drag.over === null || board === null) return

    const { column, index } = drag.over
    const length = (of: number) => {
      const el = wells(boardRef.current)[of]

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

    // The held card goes where the eye can follow: the card it would go before (or the last) comes
    // into view first, scrolling its column and the board, so the gap is measured where it is drawn.
    // Not CardIntoView: that glides, and the gap is measured at once.
    const well = wells(boardRef.current)[next.column]
    const slots = well === undefined ? [] : slotsIn(well)
    ;(slots[Math.min(next.index, slots.length - 1)] ?? well)?.scrollIntoView({ block: 'nearest', inline: 'nearest' })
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
    // The keys' box also holds the title and filter rows; focus on those has left the cards.
    const to = event.relatedTarget
    if (drag?.keyboard && to instanceof Node && to !== event.currentTarget && !boardRef.current?.contains(to)) {
      cancelHold()
    }
  }

  const heldFrom = drag === null ? null : spotOf(drag.card.itemId)
  const heldVerdict =
    drag !== null && drag.over !== null && heldFrom !== null
      ? says(
          heldFrom.card,
          roles[heldFrom.column],
          drag.over.column,
          drag.over.column === heldFrom.column && sortedColumn(heldFrom.column),
        )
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
    keysRef.current?.focus({ preventScroll: true })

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
    open,
    choose,
    cancelChoosing,
    hold,
    cancel,
    resume,
    merge,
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

  const cards = board === null ? [] : board.columns.flatMap((column) => column.cards)
  const filterable = (card: BoardCard) => FilterCard(card, CardRunOf(card, runs))
  const hit = (card: BoardCard) => BoardFilterHit(filterable(card), filter)

  const readFailed = error !== null && board === null
  const noMatch = FilterIsOn(filter) && !cards.some(hit)
  // The frame draws its notice strip, air and all, for anything it is given.
  const noticeShown =
    readFailed || actionError !== null || actionNotice !== null || isFirstLoad || (board !== null && offline) || noMatch

  // The board filter reaches the closed items still in the project's archive. The read adds them
  // only once the filter has words; until then there are none.
  const archivedCards = (archivedItems ?? [])
    .filter((item) => item.state === 'CLOSED' || item.state === 'MERGED')
    .map((item) => ({
      number: item.number,
      title: item.title,
      url: item.url,
      repository: item.repository ?? undefined,
    }))

  // A card in the Done column is drawn exactly as its own column draws it, so a drag, a click and
  // the grown card all work there; its `index` is the place it holds, which the groups reorder.
  const renderDoneCard = (card: BoardCard, column: number) => {
    if (drag !== null && drag.card.itemId === card.itemId) {
      return <CardSlot key={card.itemId} height={drag.height} />
    }

    const spot = spotOf(card.itemId)

    return (
      <ColumnCard
        key={card.itemId}
        card={card}
        project={project}
        configured={configured}
        settingsRefusal={settingsRefusal}
        column={column}
        index={spot?.index ?? 0}
        runs={runs}
        remoteRuns={remoteRuns}
        filter={filter}
        isGrown={card.itemId === grown}
        isChoosing={choosing}
        isWaiting={waiting.includes(card.itemId)}
        isSaving={saving.includes(card.itemId)}
        offline={offline}
        repoLabels={repoLabels}
        tabIndex={card.itemId === tabStop ? 0 : -1}
        stillCancelling={stillCancelling}
        hasChat={hasChatMark(chatMarks, card.repository, card.number)}
        actions={actions}
      />
    )
  }

  const boardArchivedCount = board?.archivedCount ?? 0

  // The frame draws each column's title and well as one thing, so only the cards go in `children`,
  // each in the wrapper the frame finds it by.
  const columns: BoardFrameColumn[] =
    board === null
      ? []
      : board.columns.map((column, index) => {
          // The Done column, ours or GitHub's, draws its own grouped contents and carries no sort.
          if (roles[index] === 'done') {
            return {
              key: index === ownDoneIndex ? OWN_DONE_COLUMN.key : column.name,
              name: index === ownDoneIndex ? <OwnDoneName /> : column.name,
              count: column.cards.length,
              matches: FilterIsOn(filter) ? column.cards.filter(hit).length : undefined,
              children: (
                <DoneColumn
                  key={project ?? 'configured'}
                  cards={column.cards}
                  renderCard={(card) => renderDoneCard(card, index)}
                  open={doneOpen}
                  onOpenChange={setDoneOpen}
                  dropLine={
                    drag !== null && drag.over?.column === index && heldVerdict !== null ? (
                      <CardDropLine ok={heldVerdict.ok} />
                    ) : null
                  }
                  filterQuery={filter.query}
                  archived={archivedCards}
                  archivedCount={boardArchivedCount}
                  archivedUrl={board?.archivedUrl ?? undefined}
                  archivedState={archivedState}
                  onArchiveNeeded={readArchive}
                />
              ),
            }
          }

          // A new array: `column.cards` stays in GitHub's order, which every move is worked out in.
          const sort = sorts[column.name]
          const cards = SortColumnCards(column.cards, sort)

          return {
            key: column.name,
            name: column.name,
            count: column.cards.length,
            matches: FilterIsOn(filter) ? column.cards.filter(hit).length : undefined,
            sort,
            onSort: (next: string) => setColumnSort(column.name, next),
            children:
              cards.length === 0 ? (
                <EmptyColumn role={roles[index]}>
                  {drag !== null && drag.over?.column === index && heldVerdict !== null && (
                    <CardDropLine ok={heldVerdict.ok} />
                  )}
                </EmptyColumn>
              ) : (
                cards.map((card, at) =>
                  drag !== null && drag.card.itemId === card.itemId ? (
                    <CardSlot key={card.itemId} height={drag.height} />
                  ) : (
                    <ColumnCard
                      key={card.itemId}
                      card={card}
                      project={project}
                      configured={configured}
                      settingsRefusal={settingsRefusal}
                      column={index}
                      index={at}
                      runs={runs}
                      remoteRuns={remoteRuns}
                      filter={filter}
                      isGrown={card.itemId === grown}
                      isChoosing={choosing}
                      isWaiting={waiting.includes(card.itemId)}
                      isSaving={saving.includes(card.itemId)}
                      offline={offline}
                      repoLabels={repoLabels}
                      tabIndex={card.itemId === tabStop ? 0 : -1}
                      stillCancelling={stillCancelling}
                      hasChat={hasChatMark(chatMarks, card.repository, card.number)}
                      actions={actions}
                    />
                  ),
                )
              ),
          }
        })

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <div className="flex min-h-0 flex-1">
        {/* The board's own keys and focus: the frame draws the scroll row, so the handlers sit round it. */}
        <div
          ref={keysRef}
          tabIndex={-1}
          onKeyDown={moveFocus}
          onKeyDownCapture={boardKeys}
          onBlur={boardBlur}
          className="flex min-h-0 flex-1 min-w-0 flex-col outline-none"
        >
          <BoardFrame
            tools={
              <>
                <RefreshButton busy={isRefreshing} onClick={() => void load()} updated={board ? formatTime(board.fetchedAt) : undefined} />
                <PillButton size="md" selected={chatOpen} disabled={chatKey === null} title="Open or close the chat for this board" onClick={toggleChat}>chat</PillButton>
              </>
            }
            filters={
              <FilterRow
                value={filter}
                onChange={setFilter}
                options={FilterOptions(cards.map((card) => filterable(card)))}
              />
            }
            notice={
              noticeShown && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
                  {/* With a board on screen a failed read is the band's to say. */}
                  {readFailed && (
                    <Notice tone="danger" title="Could not read the board">
                      <span style={{ fontFamily: 'var(--font-mono)' }}>{error}</span>
                    </Notice>
                  )}

                  {actionError && (
                    <Notice tone="danger" title={actionError.title}>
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

                  {actionNotice && (
                    <Notice tone="info" title={actionNotice.title}>
                      <span style={{ display: 'block', fontFamily: 'var(--font-mono)' }}>
                        {actionNotice.message}
                      </span>
                      <span style={{ display: 'block', marginTop: 8 }}>
                        <PillButton size="sm" onClick={() => setActionNotice(null)}>
                          dismiss
                        </PillButton>
                      </span>
                    </Notice>
                  )}

                  {isFirstLoad && <BoardLoading />}

                  {board && offline && (
                    <GitHubUnreachable since={formatTime(lastReached ?? board.fetchedAt)} onRetry={() => void load()} />
                  )}

                  {noMatch && <NoMatchNote query={FilterWords(filter)} onClear={() => setFilter(EMPTY_FILTER)} />}
                </div>
              )
            }
            columns={columns}
            scrollRef={boardRef}
            // Under an open popup the board's air is behind its backdrop, so what reaches here is an Esc
            // pressed outside it, in the header: it closes the popup, as the popup's own Esc does.
            onBackgroundClick={
              openedCard !== undefined
                ? () => closePopup(openedCard.itemId)
                : () => !justDragged.current && grown !== null && shrink(grown)
            }
            placedByHand={placedByHand}
          />
        </div>
        {chatOpen && chatKey !== null && (
          <GeneralChatPane key={chatKey} boardKey={chatKey} onClose={toggleChat} />
        )}
      </div>

      {openedCard && (
        <OpenedCard
          // A pick from the bell can open another card over this one; its error and busy state are this card's.
          key={openedCard.itemId}
          card={openedCard}
          project={project}
          configured={configured}
          settingsRefusal={settingsRefusal}
          runs={openedRuns}
          remoteRun={openedRuns.length === 0 ? remoteRunOf(openedCard, remoteRuns) : null}
          isClosed={isClosed(openedCard)}
          prUrl={doneOf(openedCard).prUrl}
          isWaiting={waiting.includes(openedCard.itemId)}
          hidden={!active}
          offline={offline}
          saving={saving.includes(openedCard.itemId)}
          stillCancelling={stillCancelling}
          reopenTo={reopenTo(openedCard)}
          reopenRefusal={reopenRefusal(openedCard)}
          onShrink={() => closePopup(openedCard.itemId)}
          onHold={(choice) => hold(openedCard, choice)}
          onCancel={cancel}
          onChanged={(withBoard) => {
            // A reopen, discard or merge moves the card itself, past any drop still drawn.
            if (withBoard) forget(openedCard.itemId)
            changed(withBoard)
          }}
          onMerged={() => onMerged(openedCard.itemId)}
          onNotice={(title, message) => setActionNotice({ title, message })}
          onArchived={archived}
          onChatSent={noteChat}
        />
      )}

      {holderWarning !== null && holderWarning.card.number !== null && (
        <HolderWarning
          number={holderWarning.card.number}
          holders={holderWarning.holders}
          onStart={() => {
            const held = holderWarning
            setHolderWarning(null)
            beginRun(held.card, held.choice)
          }}
          onLeave={() => setHolderWarning(null)}
        />
      )}

      {asking !== null && (
        <RunWarning
          act={asking.act}
          pr={asking.run.pullRequestNumber}
          into={asking.run.baseBranch}
          state={asking.act === 'cancel' ? cancelStateOf(asking.run) : undefined}
          onConfirm={confirmWarning}
          onCancel={keepWarning}
        />
      )}

      {drag !== null &&
        createPortal(
          <>
            <div
              data-held=""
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

            {/* An empty column draws its own line, inside `EmptyColumn`; the Done column draws it in its drop group. */}
            {drag.over !== null &&
              heldVerdict !== null &&
              roles[drag.over.column] !== 'done' &&
              board?.columns[drag.over.column]?.cards.length !== 0 && (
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

/**
 * The card a bell entry names. Its key is the run's item id, or the run's card number when the run
 * has no item id, and an item id goes stale when a card is taken off the project and put back; so
 * a key that names no card finds it by its run, as the board pairs them.
 */
const pickedCard = (board: ProjectBoard, runs: Run[], key: string) => {
  const byItem = cardOf(board, key)
  if (byItem !== undefined) return byItem

  const run = runs.find((one) => String(one.itemId ?? one.cardNumber) === key)
  return run === undefined
    ? undefined
    : board.columns.flatMap((column) => column.cards).find((card) => CardRunOf(card, [run]) !== null)
}

const cardOf = (board: ProjectBoard, itemId: string) =>
  board.columns.flatMap((column) => column.cards).find((card) => card.itemId === itemId)

/** Where a cancel's run stands, in the order `RunWarningWords` reads a cancel's `state`. */
const cancelStateOf = (run: Run): RunWarningState =>
  run.state === 'Queued'
    ? 'queued'
    : run.state === 'Working'
      ? 'working'
      : gateOf(run) !== null
        ? 'waiting'
        : 'idle'

/**
 * Focus back on `el` when its `disabled` comes off, if focus is then on the page itself and nowhere
 * better. Watched rather than timed: the render that enables it comes after the warning has gone.
 * An `el` that is not disabled is left to the warning, whose own focus return reaches it.
 */
const focusWhenEnabled = (el: HTMLElement) => {
  if (!el.matches(':disabled')) return

  const watch = new MutationObserver(() => {
    if (el.matches(':disabled')) return

    watch.disconnect()
    const at = document.activeElement
    if (el.isConnected && (at === null || at === document.body)) el.focus({ preventScroll: true })
  })
  watch.observe(el, { attributes: true, attributeFilter: ['disabled'] })
}

const nameOf = (card: BoardCard) => (card.number !== null ? <CardNumber number={card.number} /> : `“${card.title}”`)

const isIssue = (card: BoardCard) =>
  !card.isPullRequest && card.number !== null && card.repository !== null

const focusCard = (root: HTMLElement | null, itemId: string) => {
  const id = CSS.escape(itemId)
  root?.querySelector<HTMLElement>(`[data-face="${id}"] > *, [data-open="${id}"]`)?.focus()
}

/**
 * The board with our own Done column: the closed issues and pull requests, taken out of the columns
 * they sit in and out of those columns' counts, appended at the end under `OWN_DONE_COLUMN.key`.
 */
const withOwnDone = (board: ProjectBoard): ProjectBoard => ({
  ...board,
  columns: [
    ...board.columns.map((column) => ({
      ...column,
      cards: column.cards.filter((card) => !isClosed(card)),
    })),
    { name: OWN_DONE_COLUMN.key, cards: board.columns.flatMap((column) => column.cards).filter(isClosed) },
  ],
})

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

const formatTime = (iso: string) =>
  new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
