/* eslint-disable react-refresh/only-export-components -- the port exports the design system's check helper and marks beside `MaximizeMark`, as its module does. */
// Only the check and the window marks from the design system's versioned-group module are here; the group itself is not ported.
import type { CSSProperties } from 'react'

/** The check, as a border-corner mark rather than a glyph, so it is centred by construction. */
export function checkStyle(): CSSProperties {
  return {
    width: 9, height: 5, boxSizing: 'border-box',
    borderLeft: '1.75px solid currentColor', borderBottom: '1.75px solid currentColor',
    transform: 'rotate(-45deg) translate(0, -1px)',
  }
}

export function Check({ style }: { style?: CSSProperties }) {
  return <span style={style ? { ...checkStyle(), ...style } : checkStyle()} />
}

/** Maximize as Windows draws it: one square, in the same 1.25px stroke and 10px box as its pair (two squares, restore), so the two swap without a jump. */
export function MaximizeMark() {
  return <span style={{ display: 'block', width: 10, height: 10, boxSizing: 'border-box', border: '1.25px solid currentColor', borderRadius: 1.5 }} />
}

/** Minimize as Windows draws it: one flat line, the square's width and its 1.25px stroke, centred in the same 10px box, so it sits level beside `MaximizeMark`. */
export function MinimizeMark() {
  return <span style={{ display: 'flex', alignItems: 'center', width: 10, height: 10 }}><span style={{ display: 'block', width: 10, height: 0, borderTop: '1.25px solid currentColor' }} /></span>
}
