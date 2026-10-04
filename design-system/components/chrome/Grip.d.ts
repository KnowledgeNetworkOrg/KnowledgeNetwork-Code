import { CSSProperties } from 'react'

/**
 * THE MARK THAT SAYS A PANE CAN BE MOVED OR RESIZED.
 *
 * Asked for by the owner on 2026-08-21, reading the chrome card: a `grabbable` pane and a
 * fixed one look identical at rest, so the only affordance was the cursor. That means you
 * have to already suspect a pane is draggable in order to discover that it is. **A cursor
 * is feedback, not an affordance** — it arrives one gesture too late.
 *
 * THE VOCABULARY IS THE DOT. A grip is not a hand icon or a pair of arrows: it is the same
 * 2px dot `Bullet` and `DomainDot` already use, repeated, with the ARRANGEMENT saying which
 * gesture is on offer. `bar` is 2×2 — a square, AFTER the title — for a drag handle beside a
 * pane's name. `corner` is the lower-right TRIANGLE, which points at the corner it drags and
 * so needs no arrow — drawn as three HAIRLINES rather than dots.
 *
 * WHY THE CORNER IS LINES — AND THE CORRECTION THAT MATTERS MORE. "The resize icon looks
 * darker than the grabbable one" (owner, 2026-08-21). The answer written here was ink density:
 * six dots in a 10px triangle carry more ink per unit area than four in a loose 6px square, so
 * equal colour reads as unequal weight. The redraw to hairlines went in, the prose said the
 * pair now matched — and the owner reported the same fault again on 21c, because the real
 * cause was never the drawing. `Pane` was passing `color: 'inherit'` into the corner, which
 * overwrote `--bark-400` with the pane's TEXT colour: the mark had been painting near-black
 * all along, while five files agreed in writing that it was bark-400.
 *
 * **A colour override on one of a matched pair is invisible in the source and only shows up
 * in the pixels.** The measurement that settled it took one crop of a screenshot and two
 * pixel means (ink 141 for the dots, 48 for the corner); the theory it replaced had survived
 * a day of confident prose. Measure before explaining. `ownTone` in the `.jsx` now drops any
 * `color` a caller passes, so the class of bug is closed rather than described.
 *
 * The hairlines STAY — they are a good drawing and nothing is wrong with them — but they were
 * a fix for a problem that did not exist. The six-dot triangle is available again if the
 * corner ever wants more mass. (The corner also spent an hour as a three-dot diagonal, which
 * failed for a real reason: a diagonal is a LINE and read as a crease beside the curve, where
 * a triangle reads as a mass belonging to the corner.)
 *
 * FOUR DOTS, NOT SIX, AND IT FOLLOWS THE TITLE. Both were the owner's calls on 2026-08-21,
 * and both are about WEIGHT. A 2×3 rectangle is 6×10 against an 11px legend — enough mass to
 * compete with the title it labels — and a mark placed BEFORE the title reads as a bullet on
 * the pane's name rather than as a handle. A square, trailing, is the quieter of the two and
 * loses nothing: nobody mistakes four dots for anything but a grip.
 *
 * IT IS A MARK AND NOTHING ELSE — no cursor, no pointer handlers, no positioning. Those
 * belong to whoever owns the gesture: `PaneHeader` for the grab, `Pane` for the resize.
 * Same split those two already make with their own hosts. You will not normally render this
 * directly: `<Pane grabbable>` and `<Pane resizable>` place it for you, correctly, and that
 * is the supported path. Reach for it by hand only for a gesture surface the pane does not
 * own (a splitter between two panes, a drag handle on a row).
 *
 * ONE TONE, OWNED HERE, NOT PASSABLE. Every dot and every hairline is `currentColor` at
 * `--bark-400`, and a `color` in `style` is DROPPED with a console warning — see the
 * correction above for what a single toned instance cost. There is also no hover step: it
 * briefly darkened to `--text-1` on approach and the owner cut that on 2026-08-21, rightly,
 * since the cursor already answers the hover and a mark that also darkens is asking to be
 * noticed twice.
 *
 * TO MAKE A GRIP QUIETER, LOWER THE DEFAULT — both marks move together, which is what makes
 * them a pair. Three levers were tried on 2026-08-21 and only tone held; the other two are
 * closed, and knowing why saves rediscovering them:
 *  - **Fading** costs legibility AND looks broken. `opacity: 0.5` measures 1.80:1 on
 *    `--surface-paper` and read as a smudge. A lower tone is a chosen colour; a fade is a
 *    half-erased one.
 *  - **Shrinking** costs uniformity. A 1.5px dot cannot land on a device pixel, so the
 *    browser rounds each against its own grid position: some render 1px, some 2px, and the
 *    mark reads as mismatched specks. `dot` and `gap` are rounded internally now.
 *  - **Removing dots** costs the SHAPE. Half the ink, and the corner stopped reading as a
 *    corner-grip at all.
 * `--bark-400` measures 2.35:1 on paper, under WCAG 1.4.11's 3:1 for a UI affordance. That is
 * a DELIBERATE exception, not an oversight: the gesture is carried three other ways too (the
 * `grab` / `nwse-resize` cursor, a 21px target, the pane's own visible frame), so the mark is
 * a hint at a redundant affordance rather than the only route in. Do not move it back up the
 * ramp without saying why.
 */
export interface GripProps {
  /** `bar` (default) — 2×2 dots for a drag handle, placed AFTER a title or at the end of a
   *  row. `corner` — a triangle of three hairlines for a resize handle in a frame's corner */
  variant?: 'bar' | 'corner'
  /** `corner` only: the triangle's side in px, default 9. The size and the placement are one
   *  decision: a `--radius-lg` curve cuts R − R/√2 ≈ 5.86px deep on the diagonal and this
   *  triangle is size/√2 ≈ 6.36px deep, so it is off the arc once its tip clears the box
   *  corner by 0.51px on the diagonal. `Pane` sits it 2px out per axis, which is a LOOK and
   *  not that minimum: at the minimum the hairlines graze the border, and 2px leaves ~2px of
   *  paper between the hypotenuse and it. Grow the triangle and both numbers grow with it */
  size?: number
  /** `corner` only: px between hairline centres, default 3. The lines are antialiased (they
   *  are 45° diagonals — unavoidable, and NOT the fractional-dot problem, which rounded each
   *  dot to a different whole pixel and broke the mark's uniformity) */
  pitch?: number
  /** dot diameter in px, default 2 — the system's dot. Rounded to a whole pixel internally,
   *  because a fractional dot renders unevenly across the grid; pass a whole number. Do NOT
   *  reach here to reduce emphasis — TONE is the lever, and the default is already low */
  dot?: number
  /** px between dots, default 2. Rounded to a whole pixel, same reason as `dot` */
  gap?: number
  /** position and layout only. **A `color` here is IGNORED** (dropped, with a console
   *  warning): the two marks are a matched pair at `--bark-400`, and a single toned instance
   *  is what made the resize corner paint in the pane's text colour for two days. Change the
   *  default in the `.jsx` if the pair should shift. Not a background, a border or padding
   *  either: the surface that owns the gesture owns those, and a grip with its own box
   *  becomes a button that does nothing */
  style?: CSSProperties
}
export function Grip(props: GripProps): JSX.Element
