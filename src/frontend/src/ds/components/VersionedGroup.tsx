// Only the maximize glyph from the design system's versioned-group module is here; the group itself is not ported.

/** Maximize as Windows draws it: one square, in the same 1.25px stroke and 10px box as its pair (two squares, restore), so the two swap without a jump. */
export function MaximizeMark() {
  return <span style={{ display: 'block', width: 10, height: 10, boxSizing: 'border-box', border: '1.25px solid currentColor', borderRadius: 1.5 }} />
}
