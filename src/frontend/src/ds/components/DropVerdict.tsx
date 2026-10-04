/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics beside the components, as its module does. */
// Only the two drag-verdict marks and their numbers from the design system's drop-verdict module are here.
import type { CSSProperties } from 'react'

/** A caller picks a verdict, never a hue. A valid drop says where it lands and nothing else, so
 *  the yes verdict has only a line: there is no green pill to paint, and no field to ask for one. */
function verdictPaint(ok: boolean): { line: string; wash?: string; hair?: string; ink?: string } {
  return ok
    ? { line: 'var(--verdict-yes)' }
    : { line: 'var(--verdict-no)', wash: 'var(--verdict-no-wash)', hair: 'var(--verdict-no-hair)', ink: 'var(--verdict-no-ink)' }
}

/** `stroke` 2 is chosen: heavier than the 1.5 scaffolding it replaces, without becoming a bar.
 *  `dropGap` 4 is chosen: the pill must read as belonging to the node above it, and at 8 it read as
 *  detached; 4 still clears the held card's own shadow. `glyphPx` 11 lets the ⊘ read at the
 *  pill's size without out-weighing the words. */
export const VERDICT_METRICS = { stroke: 2, dropGap: 4, glyphPx: 11 }

export interface DropLineProps {
  /** `true` draws a solid line, `false` a struck one. Struck, not absent: an empty gap reads as a broken drag, a dashed line reads as "not here" */
  ok: boolean
  /** the gap's own width (or height, running `right`); omit for `100%`. Pass the arrow's width so the column does not reflow when the drag begins */
  width?: number | string
  /** default `'down'` */
  direction?: 'down' | 'right'
  style?: CSSProperties
}

/** The landing line, drawn in place of the gap's arrow for the length of a drag. */
export function DropLine({ ok, width, direction = 'down', style }: DropLineProps) {
  const p = verdictPaint(ok)
  const down = direction !== 'right'
  const bar = down
    ? { width: width == null ? '100%' : width, height: ok ? VERDICT_METRICS.stroke : 0 }
    : { height: width == null ? '100%' : width, width: ok ? VERDICT_METRICS.stroke : 0 }
  const strike = ok ? undefined : VERDICT_METRICS.stroke + 'px dashed ' + p.line
  const edge: CSSProperties = down ? { borderTop: strike } : { borderLeft: strike }
  return (
    <span aria-hidden="true" style={{
      display: 'block', flex: 'none', borderRadius: 1,
      background: ok ? p.line : 'transparent',
      ...edge,
      ...bar, ...style,
    }} />
  )
}

/** What the refusal says when the host gives it nothing: the same node twice in a row. It names the relationship, not the node, so it cannot be read as "this node is a copy". */
const REFUSAL_ADJACENT = 'already adjacent'

export interface DropRefusalProps {
  /** one line, never wrapping, read in motion under a moving pointer; it must not name a side, because the same refusal happens above a twin or below it */
  reason?: string
  style?: CSSProperties
}

/** The refusal: one short sentence under the held node. It takes no verdict, so it can never be used to draw a valid drop. */
export function DropRefusal({ reason = REFUSAL_ADJACENT, style }: DropRefusalProps) {
  const p = verdictPaint(false)
  return (
    <span role="status" style={{
      display: 'inline-flex', alignItems: 'center', gap: 5,
      background: p.wash, border: '1px solid ' + p.line, borderRadius: 'var(--radius-sm)',
      padding: '3px 8px', fontFamily: 'var(--font-ui)', fontSize: 'var(--fs-micro)',
      lineHeight: 'var(--lh-snug)', color: p.ink, whiteSpace: 'nowrap',
      boxShadow: 'var(--lift-1)', userSelect: 'none', WebkitUserSelect: 'none', ...style,
    }}>
      <span aria-hidden="true" style={{ fontSize: VERDICT_METRICS.glyphPx, lineHeight: VERDICT_METRICS.glyphPx + 'px' }}>⊘</span>
      {reason}
    </span>
  )
}
