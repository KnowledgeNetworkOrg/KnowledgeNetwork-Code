import type { BoardCard, ProjectBoard } from '../api/board'
import { isClosed } from '../components/board/cardParts'

/** Where a held card would land: which column, the gap in it, and what it would sit after. */
export interface DropGap {
  column: number
  index: number
  top: number
  left: number
  width: number
  after: string | null
}

/** A card in hand, by pointer or keyboard, until it is dropped or cancelled. */
export interface Drag {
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
export interface MoveIntent {
  card: BoardCard
  fromStatus: string
  /** The role of the column it left, for asking the drop rule again on a retry. */
  fromRole: string
  toStatus: string
  after: string | null
  /** The destination is the app's own Done column, which GitHub has no column for: only the issue's
   *  close is written, never a move. */
  ownDone: boolean
  closes: boolean
  reopens: boolean
}

/**
 * A move drawn before GitHub's read shows it: while it saves, and once saved until a read agrees,
 * because GitHub's project reads can lag its own writes.
 */
export interface PendingMove {
  intent: MoveIntent
  saved: boolean
  reads: number
}

/** How many reads after a save may still show the old place; the one after them is believed. */
export const SETTLE_READS = 2

/** The board as GitHub is about to say it: a card merged here is drawn closed already. */
export const withMerged = (board: ProjectBoard, merged: string[]): ProjectBoard =>
  merged.length === 0
    ? board
    : {
        ...board,
        columns: board.columns.map((column) => ({
          ...column,
          cards: column.cards.map((card) =>
            merged.includes(card.itemId) && !isClosed(card)
              // Closing a card dates it today, so the Done column's groups put it in "This week".
              ? { ...card, state: 'CLOSED', closedAt: new Date().toISOString() }
              : card,
          ),
        })),
      }

const holds = (board: ProjectBoard, itemId: string) =>
  board.columns.some((column) => column.cards.some((card) => card.itemId === itemId))

/**
 * The board with moves already made, so a card sits where it was dropped while GitHub confirms.
 * A card dropped into Done reads closed, and one pulled out reads open, the way GitHub will say it.
 */
export const withPending = (board: ProjectBoard, moves: MoveIntent[]): ProjectBoard =>
  moves.reduce((drawn, move) => {
    // A column renamed or removed meanwhile has nowhere to draw the card, so GitHub's place stands;
    // a card gone from the read, archived or deleted, is not brought back.
    if (!drawn.columns.some((column) => column.name === move.toStatus)) return drawn
    if (!holds(drawn, move.card.itemId)) return drawn

    const moved: BoardCard = {
      ...move.card,
      status: move.toStatus,
      // A card drawn closed before GitHub says so is dated today, so its group is "This week" and
      // never the folded "Earlier"; a reopen takes the date back off it.
      ...(move.closes ? { state: 'CLOSED', closedAt: new Date().toISOString() } : {}),
      ...(move.reopens ? { state: 'OPEN', closedAt: null } : {}),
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
export const placeIn = (read: BoardCard[], others: BoardCard[], move: MoveIntent) => {
  if (move.after === null) return 0

  const after = others.findIndex((card) => card.itemId === move.after)
  if (after >= 0) return after + 1

  return Math.max(0, read.findIndex((card) => card.itemId === move.card.itemId))
}

export const shows = (board: ProjectBoard, move: MoveIntent) => {
  const cards = board.columns.find((column) => column.name === move.toStatus)?.cards ?? []
  const at = cards.findIndex((card) => card.itemId === move.card.itemId)
  if (at < 0) return false

  const before = at === 0 ? null : cards[at - 1].itemId

  return before === move.after || (move.after !== null && !cards.some((card) => card.itemId === move.after))
}

/** The moves still to draw after a good read: saving ones, and saved ones the read does not show yet. */
export const settled = (moves: PendingMove[], board: ProjectBoard) =>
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

/**
 * Where the card in hand is drawn: under the pointer, or for the keyboard just below its gap, and
 * just above it where the window ends first, as it does below the last card of a long column.
 */
export const heldAt = (drag: Drag) => {
  if (!drag.keyboard || drag.over === null) return { left: drag.x - drag.width / 2, top: drag.y - drag.height / 2 }

  const below = drag.over.top + 8
  const fits = below + drag.height <= window.innerHeight

  return {
    left: drag.over.left + (drag.over.width - drag.width) / 2,
    top: fits ? below : drag.over.top - 8 - drag.height,
  }
}
