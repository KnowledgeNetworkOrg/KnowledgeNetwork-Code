import React from 'react'

/** THE ✕, DRAWN. Every round icon control in this system used the Unicode character
 *  U+2715 until 2026-09-16, when the owner reported the glyph reading off-centre inside
 *  its circle. Measured, and it was: the ink sat about 1.5px above the button's centre in
 *  an 18px control.
 *
 *  THE CAUSE IS NOT OURS TO TUNE. A text ✕ has no descender, so its ink fills the top of
 *  the line box and leaves the descender's room empty underneath — `placeItems: center`
 *  centres the LINE BOX, and the ink inside it is then high by half that empty room. Worse,
 *  U+2715 is not in the latin subsets of Nunito (see `tokens/fonts.css`): it was always
 *  served by whatever the platform fell back to, so the offset differed per machine and no
 *  number could have fixed it for everyone. A drawn mark is centred by construction, at
 *  every size, on every machine, and it finally matches the weight of the other marks
 *  beside it (`FindMark`, `ExpandMark`) instead of a stranger's idea of a cross.
 *
 *  THE SPAN IS 0.72 OF THE BOX, which is the ink height the text glyph had at the same
 *  `glyphSize` — so nothing appears to change weight. CHOSEN to match, not derived. */
export function CloseMark({ size = 10, style }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" style={{ display: 'block', flexShrink: 0, ...style }}>
      <path d="M1.7 1.7 10.3 10.3M10.3 1.7 1.7 10.3" />
    </svg>
  )
}
