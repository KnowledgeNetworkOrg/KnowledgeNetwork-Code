import { CSSProperties } from 'react'

/**
 * THE DRAG HANDLE BETWEEN TWO PANES OF A DESK, plus the clamp arithmetic a three-pane desk needs.
 * The owner's ruling (2026-09-09, OB-170): the desk's widths stop being a preset ratio and become
 * the professor's, because the professor knows which pane they are reading.
 *
 * WHAT THE HOST AROUND IT MUST DO:
 * 1. OWN THE WIDTHS. `PaneDivider` reports the pointer's px travel through `onDrag(delta)` and
 *    closes with `onDragEnd(delta)` — which hands the travel back precisely so you never read your
 *    own state in it. Run the delta through `clampDesk` and write your own layout state.
 * 2. DERIVE THE DRAWN WIDTH FROM THE MEASURED ROW, EVERY RENDER — never straight off the stored
 *    preference. The clamp only runs while a gesture is live, so a width restored into a smaller
 *    desk (a window resized between sessions, a pane collapsed) leaves one pane wider than its
 *    row and pushes the handle past the edge, where the body's `overflow: hidden` clips it: the
 *    handle you need in order to fix it is the thing that has gone missing. Both dividers this
 *    project already owns paid for this rule.
 * 3. NEVER RE-WRITE THE STORED VALUE AFTER CLAMPING. Persist what the professor dragged to, on
 *    `onDragEnd` only. A store rewritten with the clamped number means every narrow moment
 *    permanently shrinks the width they chose, and a desk that has been narrow once can never
 *    return to the layout they set.
 * 4. DECLARE EVERY PANE'S FIT. `clampDesk` needs one `PaneFit` per pane; a desk that passes none
 *    has a handle that can starve a pane to nothing, which moves the fault from the preset into
 *    the user's hand rather than fixing it. The fit belongs to the PANE — its numbers are
 *    measurements of its own content, and a desk may not override them.
 * 5. ONE CLAMP FOR EVERY GESTURE. Drag, keyboard nudge and any double-click reset all go through
 *    `clampDesk`. When a reset computed its own bounds once, a fit past the drag's cap snapped
 *    back on the first touch of the handle.
 */
export interface PaneFit {
  /** below this the pane still works but draws a LESSER READING — one sliding column instead of
   *  two, one text column instead of a band. The PANE reads this; a desk only needs to know it
   *  exists, so as not to park a pane just under it. */
  narrowBelow?: number
  /** below this the pane does not work at all. THE DRAG STOPS HERE. Required in practice: a fit
   *  that declares only `narrowBelow` has given a desk the interesting number and not the
   *  load-bearing one, and the clamp then has to invent a floor. A pane with no lesser reading to
   *  degrade to sets the two equal — which is a statement, not a gap: there is only working and
   *  not working. */
  floor?: number
}
/** normalises a `PaneFit`: fills a missing `floor` from `narrowBelow` and vice versa, so the
 *  clamp never reads `undefined` as zero. Published because a desk assembling fits from several
 *  panes needs the same normalisation the clamp uses. */
export function paneFit(fit?: PaneFit | null): { narrowBelow: number; floor: number }

/**
 * THE CLAMP — a pointer delta turned into the widths to draw. Pure; the state stays yours.
 *
 * A DRAG MOVES ONE BOUNDARY AND NEVER CASCADES, and this is the rule a three-pane desk adds to
 * everything the two internal dividers already knew. When the neighbour you are pushing into
 * reaches its floor, the handle STOPS; it does not begin pushing the pane beyond it. A cascading
 * drag moves two boundaries at once — the pane under the pointer keeps growing while a pane
 * nobody is touching shrinks, with nothing on screen to say why.
 *
 * THE TOTAL IS PRESERVED: two panes exchange width and every other entry comes back identical, so
 * a desk cannot re-fit its own layout mid-gesture.
 *
 * `index` is the BOUNDARY: `index` and `index + 1` are the panes either side of it. A positive
 * `delta` grows the pane BEFORE the handle, matching the pointer's direction.
 */
export function clampDesk(opts?: { sizes?: number[]; index?: number; delta?: number; fits?: (PaneFit | null | undefined)[] }): number[]
/** how far this boundary can travel, in the boundary's own coordinate (the left pane's width) —
 *  the same two numbers `clampDesk` clamps with, for `aria-valuemin`/`max` and for a readout that
 *  must not be able to disagree with the gesture. */
export function deskBounds(opts?: { sizes?: number[]; index?: number; fits?: (PaneFit | null | undefined)[] }): { now: number; min: number; max: number }

export interface PaneDividerProps {
  /** `vertical` (default) sits between two columns and resizes their widths; `horizontal` sits
   *  between two rows. The cursor, the keys and the axis all follow it. */
  orientation?: 'vertical' | 'horizontal'
  /** every pointer move and every key nudge: the px travelled since the gesture began, signed so
   *  positive grows the pane BEFORE the handle. Feed it to `clampDesk`. */
  onDrag?: (delta: number) => void
  /** the gesture ended, and it hands back the gesture's TOTAL TRAVEL in px. THE ONLY MOMENT TO
   *  PERSIST — a store written on every move records a hundred widths for one drag. Also fires
   *  after each keyboard nudge, which is one whole gesture.
   *
   *  A CANCELLED POINTER (`pointercancel`: a touch the browser took, a lost capture) ENDS THE
   *  GESTURE AT ZERO: `onDrag(0)` then `onDragEnd(0)`. Treat 0 as "nothing was chosen" — a host
   *  that stores on every end re-stores the width it started with; one that stores only on a real
   *  move (as `RailFrame` does) stores nothing.
   *
   *  RE-RUN `clampDesk` WITH THIS DELTA; DO NOT READ YOUR OWN STATE HERE. On a key nudge both
   *  callbacks fire inside one event, so the `setState` from `onDrag` has not rendered and a host
   *  reading its widths in this callback reads the values from BEFORE the gesture — it then
   *  persists the wrong ones, and a re-derivation from those stale numbers can move the boundary
   *  BACKWARDS. Measured on this project's own card, 2026-09-16, before the delta was handed
   *  back. Same delta, same clamp, same answer, nothing to be stale. */
  onDragEnd?: (delta: number) => void
  /** double-click, Enter or Space: the "fit" gesture both internal dividers already have. What a
   *  reset means is yours (content fit, preset ratio, equal thirds) — but it must go through
   *  `clampDesk` like everything else. */
  onReset?: () => void
  /** announcement only (`aria-valuenow`/`min`/`max`): spread a `deskBounds(...)` answer straight
   *  in — its keys ARE these three names. Omitted, the separator is still operable and simply
   *  silent about where it stands. */
  now?: number
  min?: number
  max?: number
  /** @deprecated pass `now` instead — same meaning, and the name is what `deskBounds` returns.
   *  The two disagreed for a day, so every documented spread landed `min`/`max` and dropped the
   *  position: a separator announced with bounds and no value. */
  value?: number
  /** the separator's accessible name. Default "resize the panes"; name the two panes when a desk
   *  has more than one handle ("resize map and connections"), since "separator" alone tells a
   *  screen-reader user nothing about which boundary they are on. */
  label?: string
  /** a boundary that cannot move right now (a collapsed neighbour): no drag, no keys, no cursor
   *  change, and nothing drawn in any state. The strip STAYS IN THE LAYOUT — removing it would
   *  shift both panes by its width at the moment a pane collapses. */
  disabled?: boolean
  style?: CSSProperties
}
/**
 * A 14px hit strip whose hairline appears only under a gesture: `ew-resize` (`ns-resize` when
 * horizontal), `role="separator"`, `tabIndex=0`. NEVER `col-resize` / `row-resize` (owner
 * 2026-10-20): Chrome on Windows draws those as its own grey bitmap, which reads as greyed out.
 *
 * NOTHING IS DRAWN AT REST (owner, 2026-09-20). The boundary between two panes is already drawn
 * by the two panes' own frames, so a resting hairline is a third line repeating them down the
 * full height of the desk — "quite distracting" was the report, and the mark had no job at rest.
 * It fades in on hover AND on keyboard focus (`--border-frame`, 2px) and takes
 * `--accent-primary` while dragging.
 *
 * THE STRIP IS WIDER THAN THE MARK ON PURPOSE — a 1px target is not a target, and that is now the
 * whole of how the boundary is found: 14px of resize cursor and a mark that answers the pointer.
 * The band itself never paints; a 14px tint reads as a gutter between two documents.
 *
 * THE HOST MUST NOT COMPENSATE by drawing its own resting rule in the gutter — that is the line
 * this change removes, put back by another hand.
 *
 * KEYBOARD IS NOT AN EXTRA. Arrows nudge by `PANE_DIVIDER_METRICS.keyStep` (Shift: `keyStepBig`),
 * Home/End run to the bounds, Enter/Space reset — all through the SAME `onDrag`/`onDragEnd` pair
 * as the pointer, so a nudge cannot escape the clamp a drag obeys. Home/End deliberately ask for
 * more travel than exists and let the clamp answer: the handle does not know the bounds, and a
 * number it computed itself could disagree with the one the gesture obeys.
 *
 * AND `onDragEnd` HANDS BACK THE TRAVEL rather than expecting you to look at your own state,
 * because on a key nudge both callbacks fire in one event — see `onDragEnd`.
 *
 * IT NEVER POSITIONS ITSELF. The handle sits where your flex layout puts it — see host obligation
 * 2; a handle that placed itself from a stored width would reintroduce the fault that rule exists
 * to prevent.
 */
export function PaneDivider(props: PaneDividerProps): JSX.Element

/** the strip (`hit` 14), the mark inside it (`line` 1, `lineHover` 2, `inset` 6 — `line` is the
 *  width it fades in AT, not a resting rule; nothing is drawn at rest) and the keyboard nudges
 *  (`keyStep` 16, `keyStepBig` 64). Published because a desk reserves the strip's width in its
 *  own layout arithmetic, and a retyped number drifts. */
export const PANE_DIVIDER_METRICS: {
  hit: number; line: number; lineHover: number; inset: number; keyStep: number; keyStepBig: number
}
/** the same arithmetic under a reachable name — `{ fit, clamp, bounds, METRICS }`, the identical
 *  function objects. FOR THIS SIDE ONLY (cards and probes); a port imports the functions. */
export const DeskMath: {
  fit: typeof paneFit
  clamp: typeof clampDesk
  bounds: typeof deskBounds
  METRICS: typeof PANE_DIVIDER_METRICS
}
