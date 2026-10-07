import type { ReactNode } from 'react'

/**
 * Dragging cards on the board (owner 2026-10-04: a drag only changes the column on GitHub, never
 * starts a run; cards reorder within a column; Done takes a card with no open run). Built from the
 * system's drag verdict (`graph/DropVerdict`): the landing line, and the refusal pill under the
 * card in hand. A valid drop is SILENT: no green pill, no toast.
 *
 * WHAT THE HOST MUST DO
 * - OWN THE GESTURE. Map each GitHub column to a role ('backlog', 'progress', 'review', 'done') and
 *   ask `CardDropVerdict(card, fromRole, toRole)` on every move over a gap. Refused: draw
 *   `CardDropLine ok={false}` in the gap, put the reason in `HeldCard`'s `refusal`, set the cursor
 *   to `no-drop`, and on release put the card back with NOTHING reported. Allowed: `CardDropLine ok`,
 *   cursor `grabbing`, and on release write the column (and the order) to the GitHub project.
 * - Into Done closes the issue; out of Done reopens it. Say neither with a toast: the card moving is
 *   the message.
 * - Hold the card's slot with `CardSlot` at its measured height while it is in hand, so the column
 *   does not close up under the pointer.
 * - Keep `CardDropVerdict` as the only place the rule lives. A run moving a card (start → In
 *   progress, PR → In review, merge → Done) is not a drag and does not ask it. THE POPUP'S REOPEN
 *   ASKS IT TOO (owner 2026-10-07): `CardDropVerdict(card, 'done', 'backlog', opts)`; refused, the
 *   button is disabled with the reason as its `title`.
 * - Pass the card WITH its GitHub `state` (OPEN/CLOSED/MERGED): a closed card's last run counts as no
 *   run, so a merged card leaves Done. Pass `{ starting: true }` while this card's ▶ run is held for
 *   undo (`UndoNotice` showing for it).
 * - Keyboard: a card is picked up with Space, moved with the arrow keys (up/down within a column,
 *   left/right between columns), dropped with Space and cancelled with Esc, asking the same verdict.
 *   Announce "refused: <reason>" or "moved to <column>" in a live region.
 */
export type CardColumnRole = string
/** `run` 'only a run moves cards here', `running` 'stop its run first', `open` 'merge or discard its
 *  run first', `starting` 'its run is about to start' (reworded 2026-10-04: say why, not an
 *  instruction). Pass these to `HeldCard`'s `refusal`; never retype them */
export const CARD_DROP_REASONS: { run: string; running: string; open: string; offline: string; starting: string }
/** may this card go from one column role to another? Same ROLE: always (a reorder, or between two
 *  columns of one role; owner 2026-10-07, on purpose). A start held for undo: refused. A card with a
 *  run never leaves its role, unless the card is CLOSED/MERGED (its run is spent). Into 'progress'
 *  or 'review': refused. 'backlog' ↔ 'done': allowed */
export function CardDropVerdict(card: { state?: string | null; run?: { state?: string } | null }, from: CardColumnRole, to: CardColumnRole, /** `offline`: GitHub can't be reached, so every move, reorders included, is refused with `CARD_DROP_REASONS.offline`. `starting`: this card's ▶ run is held for undo; every move out is refused with `CARD_DROP_REASONS.starting` */ opts?: { offline?: boolean; starting?: boolean }): { ok: boolean; reason?: string }
/** the card in hand: lifted, never coloured; with `refusal`, the system's refusal pill under it */
export function HeldCard(props: { refusal?: string; width?: number; children?: ReactNode; style?: Record<string, string | number> }): JSX.Element
/** where the card came from, held open: a dashed outline at the card's own height */
export function CardSlot(props: { height: number }): JSX.Element
/** where it would land: the system's drop line in the gap between two cards; struck when refused */
export function CardDropLine(props: { ok: boolean }): JSX.Element
/** the pieces as one object, under the file's name: the same function objects */
export interface BoardDragApi {
  verdict: typeof CardDropVerdict
  REASONS: typeof CARD_DROP_REASONS
  HeldCard: typeof HeldCard
  CardSlot: typeof CardSlot
  CardDropLine: typeof CardDropLine
  focusMove: typeof CardFocusMove
  roles: typeof ColumnRoles
}
export const BoardDrag: BoardDragApi
/** the card to focus after an arrow key, Home or End on the board (owner 2026-10-04). `columns`: card
 *  ids per column, left to right. Up/Down within a column; Left/Right to the nearest column with
 *  cards, same row or its last; Home/End the column's first/last. Returns `at` when there is
 *  nowhere to go.
 *
 *  WHAT THE HOST MUST DO: ROVING FOCUS. Only ONE card is in the tab order (`IssueCard tabIndex={0}`,
 *  every other card `tabIndex={-1}`); Tab enters the board at the last focused card and leaves it in
 *  one press. On an arrow, Home or End, call this, move `tabIndex` 0 to the result and focus it.
 *  Enter grows the focused card (it already does). While a card is picked up for a drag (Space),
 *  the arrows move the CARD instead, as the drag rules above say */
/** which role each column plays, one per column, left to right (2026-10-04): "In progress" →
 *  'progress', "In review" → 'review', "Done" (or else the last column whose cards are mostly
 *  closed) → 'done', the rest 'backlog'. Ask THIS for the drag verdict, `EmptyColumn`'s role and
 *  anything else that needs a role; never compare column names elsewhere. Settings will override it */
export function ColumnRoles(columns: { name: string; cards?: { state?: string | null }[] }[]): string[]
export function CardFocusMove(columns: string[][] | number[][], at: string | number, key: string): string | number
