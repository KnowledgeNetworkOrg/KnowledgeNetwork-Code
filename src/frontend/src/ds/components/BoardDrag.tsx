/* eslint-disable react-refresh/only-export-components -- the port exports the design system's rules, reasons and namespace object beside the components, as its module does. */
import type { CSSProperties, ReactNode } from 'react'
import { DropLine, DropRefusal, VERDICT_METRICS } from './DropVerdict'

/** A column's role, which the host maps its GitHub columns onto: 'backlog', 'progress' (In progress), 'review' (In review), 'done'. */
export type CardColumnRole = string

/** The refusals as the pill says them: short, read in motion, and each says WHY rather than an
 *  instruction that needs context ("starts with ▶ run" was confusing in the pill, because nothing
 *  about the drag mentions starting). Pass these to `HeldCard`'s `refusal`; never retype them. */
export const CARD_DROP_REASONS = {
  /** into In progress or In review from another column: work starts from ▶ run, never a drag */
  run: 'only a run moves cards here',
  /** a card whose run is going, out of its column */
  running: 'stop its run first',
  /** a card with a run that is not going (ready, failed, needs answer) out of its column, or into Done */
  open: 'merge or discard its run first',
  /** GitHub can't be reached: nothing moves until it is back */
  offline: 'GitHub can’t be reached',
  /** ▶ run was just pressed and the start is held for undo: there is no run to stop yet, and the way out is undo */
  starting: 'its run is about to start',
  /** a run in its plan or review stage, stopped for a person: an answer or a decision moves it on, not a drag */
  waiting: 'its run is waiting on you',
  /** a reorder inside a column the person has sorted: a sort is a view, and a drop place in it means nothing. Moving to ANOTHER column is unaffected */
  sorted: 'sorted: clear the sort to move cards',
}

/** The run stages whose card stays put even while the run waits on a person. `run.stage` is the
 *  stage of the run's current step. Chosen, not derived. */
export const CARD_HELD_STAGES = ['Plan', 'PlanReview', 'Review']

/**
 * Whether a card may be picked up at all, reorders included: not while its run is going, nor
 * while the run sits in its plan or review stage waiting on a person. `run.stage` is the stage of
 * the run's current step. A closed card's run is spent. Null when it may; else the reason.
 */
export function CardPickRefusal(card: { state?: string | null; run?: { state?: string; stage?: string | null } | null }): string | null {
  const closed = card && (card.state === 'CLOSED' || card.state === 'MERGED')
  const run = !closed && card && card.run ? card.run : null
  if (!run) return null
  if (run.state === 'running') return CARD_DROP_REASONS.running
  if ((run.state === 'asks' || run.state === 'paused') && run.stage && CARD_HELD_STAGES.includes(run.stage)) return CARD_DROP_REASONS.waiting
  return null
}

/**
 * The drag rule, as code, and the only place it lives:
 *
 *   a card that may not   refused with `CardPickRefusal`'s reason, first after `offline`: a card
 *   be picked up          already in hand when its run took it is refused on drop too
 *   a sorted reorder      refused, "sorted: clear the sort to move cards" (`opts.sortedReorder`):
 *                         the drop is inside the card's own column and it is sorted
 *   same role             otherwise always allowed: a reorder, or a move between two columns of one role
 *   a start held for undo refused: "its run is about to start" (`opts.starting`)
 *   a card with a run     never leaves its role: "stop its run first" while it runs, "merge or
 *                         discard its run first" otherwise. Runs move their own cards
 *   a closed card         its last run is spent and counts as no run, so a merged card leaves Done
 *   into progress/review  refused: work starts from ▶ run
 *   backlog ↔ done        allowed: into Done closes the issue, out of Done reopens it
 *
 * `offline` means GitHub can't be reached, so every move, reorders included, is refused. The
 * popup's reopen asks it too, as `CardDropVerdict(card, 'done', 'backlog', opts)`. Returns
 * `{ ok, reason }`; `reason` is one of `CARD_DROP_REASONS` when refused.
 */
export function CardDropVerdict(card: { state?: string | null; run?: { state?: string; stage?: string | null } | null }, from: CardColumnRole, to: CardColumnRole, opts?: { offline?: boolean; starting?: boolean; sortedReorder?: boolean }): { ok: boolean; reason?: string } {
  if (opts && opts.offline) return { ok: false, reason: CARD_DROP_REASONS.offline }
  // A card already in hand when its run took it, so the drop is refused too.
  const held = CardPickRefusal(card)
  if (held) return { ok: false, reason: held }
  // `sortedReorder`: the drop column IS the card's own column and that column is sorted. Asked by the host, because two columns can share a role and only it knows which column is which.
  if (opts && opts.sortedReorder) return { ok: false, reason: CARD_DROP_REASONS.sorted }
  if (from === to) return { ok: true }
  if (opts && opts.starting) return { ok: false, reason: CARD_DROP_REASONS.starting }
  const closed = card && (card.state === 'CLOSED' || card.state === 'MERGED')
  const run = !closed && card && card.run && card.run.state && card.run.state !== 'none' ? card.run : null
  if (run) return { ok: false, reason: run.state === 'running' ? CARD_DROP_REASONS.running : CARD_DROP_REASONS.open }
  if (to === 'progress' || to === 'review') return { ok: false, reason: CARD_DROP_REASONS.run }
  return { ok: true }
}

/** The card in hand: lifted, never coloured, because a verdict ring would collide with the
 *  selection ring. With `refusal`, the refusal pill travels under it, `VERDICT_METRICS.dropGap`
 *  below and centred. The width is the column's, so the card does not reflow. */
export function HeldCard({ refusal, width = 250, children, style }: { refusal?: string; width?: number; children?: ReactNode; style?: Record<string, string | number> }) {
  return (
    <div style={{ width, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: VERDICT_METRICS.dropGap, pointerEvents: 'none', ...(style as CSSProperties) }}>
      <div style={{ width: '100%', borderRadius: 12, boxShadow: 'var(--lift-3)' }}>{children}</div>
      {refusal ? <DropRefusal reason={refusal} /> : null}
    </div>
  )
}

/** Where the card came from, held open while it is in hand: a dashed outline of the card's own
 *  height (dashed means conditional here: the card may come back). Nothing reflows until the drop lands. */
export function CardSlot({ height }: { height: number }) {
  return <div aria-hidden="true" style={{ height, boxSizing: 'border-box', border: '1.5px dashed var(--border-dashed)', borderRadius: 12 }} />
}

/** Where it would land: the drop line in the gap between two cards, struck when refused. It sits in the column's own gap, so nothing moves. */
export function CardDropLine({ ok }: { ok: boolean }) {
  return <div aria-hidden="true" style={{ height: 0, position: 'relative' }}><DropLine ok={ok} style={{ position: 'absolute', left: 0, right: 0, top: -1 }} /></div>
}

/**
 * Moving between cards with the keyboard: the board is a grid of columns and arrow keys move focus
 * card to card. Up and Down within a column; Left and Right to the next column that has cards, at
 * the same row or its last card if shorter; Home and End to the first and last card of the
 * column. `columns` is the board as arrays of card ids, left to right. Returns the id to focus,
 * or `at` when there is nowhere to go.
 */
export function CardFocusMove<T extends string | number>(columns: T[][] | null | undefined, at: T, key: string): T {
  const cols = (columns || []).map((c) => c || [])
  const ci = cols.findIndex((c) => c.indexOf(at) >= 0)
  if (ci < 0) return at
  const ri = cols[ci].indexOf(at)
  if (key === 'ArrowUp') return cols[ci][Math.max(0, ri - 1)]
  if (key === 'ArrowDown') return cols[ci][Math.min(cols[ci].length - 1, ri + 1)]
  if (key === 'Home') return cols[ci][0]
  if (key === 'End') return cols[ci][cols[ci].length - 1]
  if (key === 'ArrowLeft' || key === 'ArrowRight') {
    const step = key === 'ArrowLeft' ? -1 : 1
    for (let j = ci + step; j >= 0 && j < cols.length; j += step) if (cols[j].length) return cols[j][Math.min(ri, cols[j].length - 1)]
  }
  return at
}

/**
 * Which role each column plays, until Settings lets a person choose: the drag rule, the
 * empty-column words and the Done layout all ask this, so it lives once. `columns` is the board's
 * columns left to right, each `{ name, cards }` with `cards[].state` as GitHub has it
 * (OPEN/CLOSED/MERGED). "In progress" is progress and "In review" is review (case and spaces
 * ignored); the column named "Done", or else the LAST column whose cards are mostly closed, is
 * done; everything else is backlog.
 */
export function ColumnRoles(columns: { name: string; cards?: { state?: string | null }[] }[]): string[] {
  const key = (n: unknown) => String(n || '').toLowerCase().replace(/\s+/g, '')
  const roles: string[] = (columns || []).map((c) => key(c.name) === 'inprogress' ? 'progress' : key(c.name) === 'inreview' ? 'review' : 'backlog')
  let done = (columns || []).findIndex((c) => key(c.name) === 'done')
  if (done < 0) for (let i = (columns || []).length - 1; i >= 0; i--) { const cs = columns[i].cards || []; if (cs.length && cs.filter((x) => x.state === 'CLOSED' || x.state === 'MERGED').length * 2 > cs.length) { done = i; break } }
  if (done >= 0) roles[done] = 'done'
  return roles
}

export interface BoardDragApi {
  verdict: typeof CardDropVerdict
  pick: typeof CardPickRefusal
  HELD_STAGES: typeof CARD_HELD_STAGES
  REASONS: typeof CARD_DROP_REASONS
  HeldCard: typeof HeldCard
  CardSlot: typeof CardSlot
  CardDropLine: typeof CardDropLine
  focusMove: typeof CardFocusMove
  roles: typeof ColumnRoles
}
export const BoardDrag: BoardDragApi = { verdict: CardDropVerdict, pick: CardPickRefusal, HELD_STAGES: CARD_HELD_STAGES, REASONS: CARD_DROP_REASONS, HeldCard, CardSlot, CardDropLine, focusMove: CardFocusMove, roles: ColumnRoles }
