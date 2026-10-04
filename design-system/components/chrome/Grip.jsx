import React from 'react'

/** THE DOT, which is the whole vocabulary. A grip is not an icon of a hand or a pair of
 *  arrows: it is the same 2px dot `Bullet` and `DomainDot` already use, repeated. That is
 *  deliberate — a system with one mark for "a thing" reads as a system, and a grip is
 *  just several of them arranged so the arrangement says which gesture is on offer.
 *
 *  WHOLE PIXELS ONLY, and this is not fussiness. A 1.5px dot cannot land on a device pixel:
 *  the browser rounds each one against its own position in the grid, so some come out 1px
 *  and some 2px, and the mark reads as a handful of mismatched specks (owner, 2026-08-21 —
 *  "some dots are longer than others"). Both `dot` and `gap` are rounded here so a caller
 *  cannot reintroduce it. */
const Dot = ({ d }) => <span style={{ width: d, height: d, borderRadius: '50%', background: 'currentColor' }} />

const BAR = { cols: 2, cells: [1, 1, 1, 1] }

/** THE CORNER MARK IS LINES, NOT DOTS — and that is what fixed "the resize icon looks darker
 *  than the grabbable one" (owner, 2026-08-21). Both were the same `--bark-400`; six dots
 *  packed into a 10px triangle simply carry more ink per unit area than four in a loose 6px
 *  square, so equal colour read as unequal weight. **Ink density, not colour, is what makes
 *  two marks look like a matched pair.** Three hairlines parallel to the corner carry the
 *  same triangular silhouette at a fraction of the mass.
 *
 *  It is a repeating gradient clipped to the lower-right triangle rather than three drawn
 *  elements: one box, no per-line rounding, and the lines stay parallel at any size. The
 *  diagonals are antialiased — unavoidable at 45° and not the same defect as the fractional
 *  DOT, which rounded each dot to a different whole pixel and broke the mark's uniformity. */
/** THE TONE IS THE COMPONENT'S, NOT THE CALLER'S, and this function is why the rule can no
 *  longer be broken. `Pane` passed `color: 'inherit'` into the corner mark, which overwrote
 *  `--bark-400` with the pane's TEXT colour: the corner painted in near-black beside dots
 *  painting in bark-400, and every file involved — both docblocks, the `.d.ts`, the readme —
 *  said bark-400 throughout. The owner reported it as "the resize icon looks darker than the
 *  grab icon" TWICE, and the first fix redrew the mark from six dots to three hairlines on an
 *  ink-density theory that was measuring the wrong thing (2026-08-21 → 21c).
 *
 *  A colour override on ONE of a matched pair is invisible in the source of either file and
 *  only shows up in the pixels, which is exactly the silent class CLAUDE.md says to turn into
 *  code. So a passed `color` is dropped, with a console warning naming the fault — a silent
 *  strip would be its own surprise. If a grip needs to be quieter or louder, change the
 *  default below; every grip in the app moves together, which is the point of a pair. */
const ownTone = (style) => {
  if (!style || !('color' in style)) return style
  console.warn('[Grip] color: ' + style.color + ' was passed to a grip and has been ignored. '
    + 'The move and resize marks are a matched pair at --bark-400; toning one instance is how '
    + "the resize corner spent two days painting in the pane's text colour. Change Grip's "
    + 'default if the pair should shift.', style)
  const { color, ...rest } = style
  return rest
}

const cornerFace = (size, pitch) => ({
  width: size, height: size,
  backgroundImage: `repeating-linear-gradient(-45deg, currentColor 0 1px, transparent 1px ${pitch}px)`,
  clipPath: 'polygon(100% 0, 100% 100%, 0 100%)',
})

/** THE MARK THAT SAYS A PANE CAN BE MOVED OR RESIZED. Asked for by the owner on
 *  2026-08-21, reading the chrome card: a `grabbable` pane and a fixed one look identical
 *  at rest, so the only affordance was the cursor — which means you have to already
 *  suspect the pane is draggable to discover that it is. A cursor is FEEDBACK, not an
 *  affordance; it arrives one gesture too late.
 *
 *  Two arrangements, one mark:
 *   - `bar` — 2×2 dots, for a drag handle sitting in the pane's legend AFTER its title. A
 *     square, not the 2×3 rectangle this shipped with for an hour: at 6×10 against an 11px
 *     legend it carried enough weight to compete with the title it labels, and placed
 *     BEFORE the title it read as a bullet on the pane's name rather than as a handle
 *     (owner, 2026-08-21). Four dots, trailing, is the quieter mark and loses nothing.
 *   - `corner` — the lower-right triangle, for a resize handle in the frame's corner. The
 *     shape points at the corner it drags, which is why neither form needs an arrow.
 *
 *  It is a MARK and nothing else: no cursor, no pointer handlers, no positioning. Those
 *  belong to whoever owns the gesture (`PaneHeader` for the grab, `Pane` for the resize),
 *  the same split those two already make with their hosts — the component owns the
 *  affordance, the host owns the coordinates. `currentColor` throughout, so a caller tones
 *  it with `color`.
 *
 *  ONE TONE FOR BOTH ARRANGEMENTS, and a caller cannot override it — see `ownTone` above.
 *  The two marks are read as a pair, so the tone is a property of the pair rather than of an
 *  instance.
 *
 *  IT DOES NOT REACT TO THE POINTER, and it is deliberately sparse. Both were the owner's
 *  calls on 2026-08-21: a grip that darkens on approach is a grip asking to be noticed
 *  twice, and the cursor already answers the hover. So there is no hover step anywhere in
 *  the component or in the two that place it — one tone, always.
 *
 *  EMPHASIS COMES OFF THE TONE, and this mark sits below the system's text ramp on purpose:
 *  `--bark-400`, not `--text-3`. That is the third answer to "make it quieter" and the one
 *  that held — the other two are closed off above and below this line. It measures 2.35:1 on
 *  `--surface-paper`, under WCAG 1.4.11's 3:1 for a UI affordance, and that is a DELIBERATE
 *  exception rather than an oversight: the gesture stays discoverable three other ways (the
 *  `grab` / `nwse-resize` cursor, a 21px target, and the pane's own visible frame), and the
 *  mark is a hint at a redundant affordance rather than the only route to it. Do not "fix"
 *  it back up the ramp without saying why. What it must not do is FADE — `opacity` on a
 *  grip was tried and read as a smudge; a lower tone is a chosen colour, a fade is a
 *  half-erased one. */
export function Grip({ variant = 'bar', dot = 2, gap = 2, size = 9, pitch = 3, style, ...rest }) {
  if (variant === 'corner') {
    return <span aria-hidden="true" title="drag to resize" {...rest} style={{ ...cornerFace(size, pitch), ...ownTone(style), color: 'var(--bark-400)' }} />
  }
  const d = Math.max(1, Math.round(dot)), g = Math.max(1, Math.round(gap))
  return (
    <span aria-hidden="true" title="drag to move" {...rest} style={{
      display: 'grid', gridTemplateColumns: `repeat(${BAR.cols}, ${d}px)`,
      gap: g, justifyItems: 'center', alignItems: 'center',
      ...ownTone(style), color: 'var(--bark-400)',
    }}>
      {BAR.cells.map((on, i) => <Dot key={i} d={d} />)}
    </span>
  )
}
