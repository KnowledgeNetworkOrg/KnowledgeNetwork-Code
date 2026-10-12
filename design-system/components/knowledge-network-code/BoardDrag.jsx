import React from 'react'
import { DropLine, DropRefusal, VERDICT_METRICS } from '../graph/DropVerdict.jsx'

/** THE REFUSALS, as the pill says them: short, read in motion, and each says WHY rather than an
 *  instruction that needs context (owner 2026-10-04: "starts with ▶ run" was confusing in the pill,
 *  because nothing about the drag mentions starting). One line each. */
export const CARD_DROP_REASONS = {
  /** into In progress or In review from another column: work starts from ▶ run, never a drag */
  run: 'only a run moves cards here',
  /** a card whose run is going, out of its column */
  running: 'stop its run first',
  /** a card with a run that is not going (ready, failed, needs answer) out of its column, or into Done */
  open: 'merge or discard its run first',
  /** GitHub can't be reached: nothing moves until it is back (owner 2026-10-04) */
  offline: 'GitHub can’t be reached',
  /** ▶ run was just pressed and the start is held for undo (`UndoNotice`): there is no run to stop
   *  yet, and the way out is undo (owner 2026-10-07, KC-011's question 3) */
  starting: 'its run is about to start',
  /** a run stopped in its plan or review stage for a person: an answer or a decision moves it on,
   *  never a drag (owner 2026-10-07, in the app's PR #308; adopted here 2026-10-09) */
  waiting: 'its run is waiting on you',
  /** a reorder inside a column the person has sorted (owner 2026-10-12): a sort is a view, and a
   *  drop place in it means nothing. Moving to ANOTHER column is unaffected */
  sorted: 'sorted: clear the sort to move cards',
}

/** THE STAGES WHERE A WAITING RUN HOLDS ITS CARD (owner 2026-10-07): a run that has stopped for a
 *  person in one of these keeps its card where it is. `run.stage` is the stage of the run's
 *  current step, as the app names it. CHOSEN, not derived. */
export const CARD_HELD_STAGES = ['Plan', 'PlanReview', 'Review']

/**
 * MAY THIS CARD BE PICKED UP AT ALL? (owner 2026-10-07, in the app's PR #308; adopted 2026-10-09.)
 * Asked BEFORE the drag starts, by pointer or Space, so reorders are covered too: this reverses
 * "reordering within a column is always allowed" for these two cases.
 *
 *   a closed card             its run is spent: may be picked up (the same rule as `CardDropVerdict`)
 *   its run is going          refused, "stop its run first"
 *   its run waits on a person refused, "its run is waiting on you", when the run's state is `asks`
 *   in a held stage           (or the app's `paused`) and its `stage` is one of `CARD_HELD_STAGES`
 *   anything else             may be picked up
 *
 * Returns null when it may; otherwise the reason, one of `CARD_DROP_REASONS`. Capitalised, so it
 * reaches the namespace.
 */
export function CardPickRefusal(card) {
  const closed = card && (card.state === 'CLOSED' || card.state === 'MERGED')
  const run = !closed && card && card.run ? card.run : null
  if (!run) return null
  if (run.state === 'running') return CARD_DROP_REASONS.running
  if ((run.state === 'asks' || run.state === 'paused') && run.stage && CARD_HELD_STAGES.indexOf(run.stage) >= 0) return CARD_DROP_REASONS.waiting
  return null
}

/**
 * THE RULE, as code (owner 2026-10-04). `from` and `to` are column ROLES, which the host maps its
 * GitHub columns onto: 'backlog', 'progress' (In progress), 'review' (In review), 'done'.
 *
 *   a card that may not   refused with `CardPickRefusal`'s reason, first after `offline`: a card
 *   be picked up          already in hand when its run took it is refused on drop too
 *   a sorted reorder      refused, "sorted: clear the sort to move cards" (`opts.sortedReorder`,
 *                         owner 2026-10-12): the drop is inside the card's own column and it is sorted
 *   same ROLE             otherwise always allowed: a reorder, or a move between two columns of one role
 *                         (owner 2026-10-07, KC-011's question 1: compared by role on purpose,
 *                         so a card with a run may move between two backlog-role columns)
 *   a start held for undo refused, "its run is about to start" (`opts.starting`)
 *   a card with a run     never leaves its role: "stop its run first" while it runs, "merge or
 *                         discard its run first" otherwise. Runs move their own cards
 *   a CLOSED card         its last run is spent and counts as no run (owner 2026-10-07, KC-011's
 *                         question 2: a merged card's run still reads ready, and it refused
 *                         every drag out of Done). The same rule as `NeedsYouEntry`
 *   into progress/review  refused, "only a run moves cards here"
 *   backlog ↔ done        allowed: into Done closes the issue, out of Done reopens it
 *
 * Returns `{ ok, reason }`; `reason` is one of `CARD_DROP_REASONS` when refused. Capitalised, so it
 * reaches the namespace. The popup's reopen asks it too, as `CardDropVerdict(card, 'done', 'backlog')`.
 */
export function CardDropVerdict(card, from, to, opts) {
  if (opts && opts.offline) return { ok: false, reason: CARD_DROP_REASONS.offline }
  const held = CardPickRefusal(card)
  if (held) return { ok: false, reason: held }
  /* `sortedReorder`: the drop column IS the card's own column and that column is sorted. Asked by
     the host, because two columns can share a role and only it knows which column is which */
  if (opts && opts.sortedReorder) return { ok: false, reason: CARD_DROP_REASONS.sorted }
  if (from === to) return { ok: true }
  if (opts && opts.starting) return { ok: false, reason: CARD_DROP_REASONS.starting }
  const closed = card && (card.state === 'CLOSED' || card.state === 'MERGED')
  const run = !closed && card && card.run && card.run.state && card.run.state !== 'none' ? card.run : null
  if (run) return { ok: false, reason: run.state === 'running' ? CARD_DROP_REASONS.running : CARD_DROP_REASONS.open }
  if (to === 'progress' || to === 'review') return { ok: false, reason: CARD_DROP_REASONS.run }
  return { ok: true }
}

/** THE CARD IN HAND: lifted (`--lift-3`), never coloured (the graph's rule: a verdict ring would
 *  collide with the selection ring). With `refusal`, the system's refusal pill travels under it,
 *  `VERDICT_METRICS.dropGap` below, centred. Width is the column's, so the card does not reflow. */
export function HeldCard({ refusal, width = 250, children, style }) {
  return (
    <div style={{ width, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: VERDICT_METRICS.dropGap, pointerEvents: 'none', ...style }}>
      <div style={{ width: '100%', borderRadius: 12, boxShadow: 'var(--lift-3)' }}>{children}</div>
      {refusal ? <DropRefusal reason={refusal} /> : null}
    </div>
  )
}

/** WHERE THE CARD CAME FROM, held open while it is in hand: a dashed outline of the card's own
 *  height (dashed means conditional in this system: the card may come back). Nothing reflows
 *  until the drop lands. */
export function CardSlot({ height }) {
  return <div aria-hidden="true" style={{ height, boxSizing: 'border-box', border: '1.5px dashed var(--border-dashed)', borderRadius: 12 }} />
}

/** WHERE IT WOULD LAND: the system's drop line, in the gap between two cards. `ok` false draws it
 *  struck, in the refusal's colour. Sits in the column's own gap, so nothing moves. */
export function CardDropLine({ ok }) {
  return <div aria-hidden="true" style={{ height: 0, position: 'relative' }}><DropLine ok={ok} style={{ position: 'absolute', left: 0, right: 0, top: -1 }} /></div>
}

/** MOVING BETWEEN CARDS WITH THE KEYBOARD (owner 2026-10-04): the board is a grid of columns, and
 *  arrow keys move focus card to card. Up and Down within a column; Left and Right to the next
 *  column that has cards, at the same row or its last card if shorter; Home and End to the first
 *  and last card of the column. `columns` is the board as arrays of card ids, left to right;
 *  returns the id to focus, or `at` when there is nowhere to go. Capitalised: reaches the namespace. */
export function CardFocusMove(columns, at, key) {
  const cols = (columns || []).map((c) => c || [])
  let ci = cols.findIndex((c) => c.indexOf(at) >= 0)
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

/** WHICH ROLE EACH COLUMN PLAYS (2026-10-04), until Settings lets a person choose: the drag rule,
 *  the empty-column words and the Done layout all ask this, so it lives ONCE. `columns`: the board's
 *  columns left to right, each `{ name, cards }` with `cards[].state` GitHub's (OPEN/CLOSED/MERGED).
 *  Returns one role per column. "In progress" → progress, "In review" → review (case and spaces
 *  ignored); the column named "Done", or else the LAST column whose cards are mostly closed, → done;
 *  everything else → backlog. */
export function ColumnRoles(columns) {
  const key = (n) => String(n || '').toLowerCase().replace(/\s+/g, '')
  const roles = (columns || []).map((c) => key(c.name) === 'inprogress' ? 'progress' : key(c.name) === 'inreview' ? 'review' : 'backlog')
  let done = (columns || []).findIndex((c) => key(c.name) === 'done')
  if (done < 0) for (let i = (columns || []).length - 1; i >= 0; i--) { const cs = columns[i].cards || []; if (cs.length && cs.filter((x) => x.state === 'CLOSED' || x.state === 'MERGED').length * 2 > cs.length) { done = i; break } }
  if (done >= 0) roles[done] = 'done'
  return roles
}

/** THE PIECES AS ONE OBJECT, the file's own name: the same function objects, not copies (the
 *  pattern `DropVerdict` uses). */
export const BoardDrag = { verdict: CardDropVerdict, pick: CardPickRefusal, HELD_STAGES: CARD_HELD_STAGES, REASONS: CARD_DROP_REASONS, HeldCard, CardSlot, CardDropLine, focusMove: CardFocusMove, roles: ColumnRoles }
