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
}

/**
 * The drag rule, as code, and the only place it lives:
 *
 *   same column           always allowed: a reorder
 *   a card with a run     never leaves its column: "stop the run first" while it runs, "merge or
 *                         discard first" otherwise. Runs move their own cards
 *   into progress/review  refused: work starts from ▶ run
 *   backlog ↔ done        allowed: into Done closes the issue, out of Done reopens it
 *
 * `offline` means GitHub can't be reached, so every move, reorders included, is refused. Returns
 * `{ ok, reason }`; `reason` is one of `CARD_DROP_REASONS` when refused.
 */
export function CardDropVerdict(card: { run?: { state?: string } | null }, from: CardColumnRole, to: CardColumnRole, opts?: { offline?: boolean }): { ok: boolean; reason?: string } {
  if (opts && opts.offline) return { ok: false, reason: CARD_DROP_REASONS.offline }
  if (from === to) return { ok: true }
  const run = card && card.run && card.run.state && card.run.state !== 'none' ? card.run : null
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
  REASONS: typeof CARD_DROP_REASONS
  HeldCard: typeof HeldCard
  CardSlot: typeof CardSlot
  CardDropLine: typeof CardDropLine
  focusMove: typeof CardFocusMove
  roles: typeof ColumnRoles
}
export const BoardDrag: BoardDragApi = { verdict: CardDropVerdict, REASONS: CARD_DROP_REASONS, HeldCard, CardSlot, CardDropLine, focusMove: CardFocusMove, roles: ColumnRoles }
