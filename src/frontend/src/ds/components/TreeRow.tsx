// Only the disclosure caret from the design system's tree-row module is here; the row itself is not ported.
import type { CSSProperties } from 'react'

/** The mark's ink offset. The mark is an L of two 1.5px strips on a 6px box, so its ink sits at
 *  (3.964, 3.964), not at the box centre. Translating by the negative of that, in the element's own
 *  rotated frame, cancels it under any rotation. Anything that overrides the caret's transform to
 *  point it another way must read this number rather than retype it. */
export const CARET_INK = 0.964

function caretStyle(open?: boolean): CSSProperties {
  return {
    width: 6, height: 6, boxSizing: 'border-box',
    borderRight: '1.5px solid currentColor', borderBottom: '1.5px solid currentColor',
    borderRadius: 1,
    transform: 'rotate(' + (open ? 45 : -45) + 'deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)',
    transition: 'transform var(--dur-hover) var(--ease-soft)',
  }
}

export interface CaretProps {
  open?: boolean
  /** merged over the mark, for `marginTop` and the like, never for the borders */
  style?: Record<string, string | number>
}

/**
 * The disclosure mark, drawn rather than set: two 1.5px strokes at a right angle, rotated -45°
 * closed and +45° open. Colour it on a wrapper; the mark is `currentColor`.
 *
 * Its borders are the two longhands `borderRight` and `borderBottom`. Written as `border` plus
 * `borderTop: 'none'` they look equivalent, but React diffs style keys one by one, so a re-render
 * that changes only the colour re-sets the shorthand and the caret fills in to a diamond.
 */
export function Caret({ open, style }: CaretProps) {
  return <span style={style ? { ...caretStyle(open), ...(style as CSSProperties) } : caretStyle(open)} />
}
