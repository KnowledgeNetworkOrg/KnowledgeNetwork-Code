import React from 'react'
import { useClipped } from '../chrome/IconButton.jsx'
import { DomainDot } from '../graph/DomainDot.jsx'

/** One line of the containment tree. Single click selects, double click re-roots. */
/** The disclosure mark, drawn rather than set: two 1.5px strokes meeting at a
 *  right angle, rotated −45° closed and +45° open. Font chevrons and triangles
 *  both failed here — a fill out-inks the labels, and every hollow or angle-quote
 *  glyph is too small and too oddly proportioned at 15px to read as a shape.
 *
 *  THE TRANSLATE IS THE SAME IN BOTH STATES, AND THAT IS THE WHOLE POINT OF IT. The mark is an L
 *  of two 1.5px strips on a 6px box, so its ink sits at (3.964, 3.964) rather than at the box
 *  centre — offset (+0.964, +0.964). Translating by exactly the negative of that offset, IN THE
 *  ELEMENT'S OWN ROTATED FRAME, cancels it under any rotation: the ink lands on the box centre
 *  whichever way the mark points. One number, no per-state arithmetic.
 *
 *  It used to be `(-1, -1)` open and `(-1, +1)` closed — two hand-tuned pairs, and the sign flip
 *  on y meant THE STATES SAT 1.465px APART VERTICALLY (2.83px between their bounding boxes). The
 *  mark jumped as you toggled it, and an open caret read high beside its closed neighbours on a
 *  rail. Measured and derived in `guidelines/caret-baseline.html`. Do not re-tune these per state:
 *  if the mark needs to sit lower next to text, that is the CALLER's inset
 *  (`CARET_FIRST_LINE_INSET`), not the glyph's own centring. */
/** THE MARK'S INK OFFSET, one number, exported because a SECOND file wants it. The mark is an L
 *  of two 1.5px strips, so its ink centroid sits below and right of its box centre; this nudge,
 *  applied in the ELEMENT'S OWN ROTATED FRAME, cancels that at any rotation.
 *
 *  `CaretStack` below points the mark UP — a third ROTATION, not a third state — and so
 *  overrides the transform wholesale; the export remains for anything else that must do the
 *  same. Written as its own `1` in `NodeRail`'s old inline copy of the pair, it silently reintroduced the two-value drift this constant was created to remove
 *  (the app ported that literal faithfully and flagged it, 2026-08-21h). One number, one home:
 *  anything overriding the transform reads it from here. */
export const CARET_INK = 0.964

export function caretStyle(open) {
  return {
    width: 6, height: 6, boxSizing: 'border-box',
    borderRight: '1.5px solid currentColor', borderBottom: '1.5px solid currentColor',
    borderRadius: 1,
    transform: 'rotate(' + (open ? 45 : -45) + 'deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)',
    transition: 'transform var(--dur-hover) var(--ease-soft)',
  }
}

/** The same mark as an element, and the form to reach for. `caretStyle` stays exported
 *  because three components already spread it, but a style OBJECT can be copied wrong:
 *  written as `border` plus `borderTop: 'none'` it looks equivalent and is not — React
 *  diffs style objects key by key, so a re-render changing only the colour re-sets the
 *  shorthand and never re-sets the two sides that were switched off, and the caret fills
 *  in to a diamond the first time it is hovered. Nothing to copy, nothing to get wrong.
 *  Colour it on a WRAPPER; the mark is `currentColor`. */
export function Caret({ open, style }) {
  return <span style={style ? { ...caretStyle(open), ...style } : caretStyle(open)} />
}

/** THE NESTING PAIR — the act that opens or closes a whole LEVEL: the same disclosure mark,
 *  said twice, one level up from a single row's caret. Two pointing down for "expand all",
 *  two up for "collapse all". Said twice rather than drawn differently, so the pair cannot
 *  read as a new icon — the drawn set stays closed. The up-mark is a third ROTATION, not a
 *  third state, so it overrides the transform wholesale rather than asking `Caret` for a
 *  position a disclosure does not have; the translate stays `CARET_INK`, the same ink
 *  centring in the mark's own rotated frame, which is what keeps up and down on one line.
 *  AN ELEMENT BECAUSE THREE COPIES OF THE RECIPE EXISTED — `NodeRail`'s acts, the template's
 *  local `CaretStack`, and (until 2026-08-20) the kit's — and two drifted: one carried a
 *  hand-typed `1` where `CARET_INK` belongs, the other a stale `-1px` in a NUDGE table. A
 *  recipe retyped is a recipe that drifts; nothing to copy, nothing to get wrong.
 *  Colour it on a WRAPPER, exactly as `Caret`; the house box for the pair is 20px
 *  (`RAIL_METRICS.caretSlot`) — two 6px marks and their 1px gap crowd `IconButton`'s 18. */
const UP = { transform: 'rotate(225deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)' }
export function CaretStack({ up }) {
  return (
    <span style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 1 }}>
      <Caret open style={up ? UP : undefined} />
      <Caret open style={up ? UP : undefined} />
    </span>
  )
}

/** WHERE A CARET'S TOP GOES when it is pinned to the FIRST LINE of a name rather than centred on a
 *  single line — a wrapped chip, or the rail's head pill. Derived twice and agreeing to 0.04px
 *  (`guidelines/caret-baseline.html`): measured, and computed from the glyph's ink centroid.
 *
 *  `DOT_FIRST_LINE_INSET` (4.83) cannot be reused here. It was measured for a 7px DISC, and this
 *  mark is a 6px box rotated 45° — an 8.49px bounding box whose ink sits somewhere else again.
 *  Reusing it left the caret 1.46px high on a three-line chip.
 *
 *  A CENTRED CARET NEEDS NO CORRECTION AT ALL, and that is the part worth reading, because the
 *  obvious measurement says it needs 1.92px. `caretStyle`'s `translate(-1px, -1px)` runs AFTER its
 *  45° rotation, so it resolves to 1.414px straight up on screen — and that is not a bug to undo:
 *  the mark is an L of two 1.5px strips, so its INK CENTROID sits 1.364px below the box centre
 *  once rotated, and the translate cancels it to within 0.05px. It is an optical centring of the
 *  glyph in its own box. Measure the bounding box and you read 1.414px of "error" that is the
 *  correction doing its job; the true residual on a one-line chip is 0.51px, and on TreeRow's own
 *  slot 0.50px — both under what a 1.5px stroke can show. **Nudging those by the measured 1.92
 *  would have pushed the mark 1.4px LOW.** Transforms are invisible to layout, so `marginTop`
 *  positions the untransformed 6px box: this number is relative to that, not to what you see. */
export const CARET_FIRST_LINE_INSET = 6.29

/** THE NESTING REFERENCE, as two numbers rather than a sentence. Everywhere this system
 *  nests — the containment tree, the instrument palette, the connections rail — it is a
 *  16px caret slot plus 16px of indent per level, and this row is where those numbers
 *  live. Anything else that nests reads them from here rather than picking its own step:
 *  two nesting grammars in one product read as a bug in whichever one you saw second, and
 *  the 16px slot is also what lines a caret up with the 12px bullet column beside it. */
export const NESTING = { slot: 16, indent: 16 }

export function TreeRow({ title, domain, depth = 0, container, expanded, current, linkCount, onSelect, onToggle, onZoom, root }) {
  const [hot, setHot] = React.useState(false)
  const clip = useClipped(title)
  return (
    <div
      onClick={onSelect}
      onDoubleClick={onZoom}
      onMouseEnter={() => setHot(true)}
      onMouseLeave={() => setHot(false)}
      style={{
        display: 'flex', alignItems: 'center', gap: 7, minHeight: 'var(--hit-min)',
        padding: '4px 10px 4px ' + (10 + depth * NESTING.indent) + 'px',
        marginInline: 6, borderRadius: 'var(--radius-sm)', cursor: 'pointer',
        background: current ? 'var(--accent-primary-wash)' : hot ? 'var(--surface-hover)' : 'transparent',
        transition: 'var(--transition-wash)', fontFamily: 'var(--font-ui)', fontSize: 'var(--fs-body)',
      }}>
      {container ? (
        <button type="button" onClick={(e) => { e.stopPropagation(); onToggle && onToggle() }} style={{
          width: NESTING.slot, height: NESTING.slot, flexShrink: 0, display: 'grid', placeItems: 'center', padding: 0,
          border: 'none', background: 'transparent', color: 'var(--text-3)', cursor: 'pointer', lineHeight: 1,
        }}><Caret open={expanded} /></button>
      ) : <span style={{ width: NESTING.slot, flexShrink: 0 }} />}
      {/* THE MARK IS A COMPONENT, and this row drew its own until 2026-08-21h. Same 8px, same
          hue, one recipe — `DomainDot` exists precisely so the smallest unit of identity is not
          re-typed per surface, and a style object is what invites the equivalent-looking rewrite. */}
      {/* THE ROOT ROW IS THIS ROW, at depth 0 with a colourless mark — the corpus node above the
          top-level topics (owner, 2026-09-15). It is not a heading and not a special component:
          it selects, discloses and re-roots like every other row, which is the whole point of
          the ruling. `DomainDot`'s own docblock carries why the mark is hollow rather than grey. */}
      <DomainDot domain={domain} root={root} size={8} />
      {/* clipped rows say what they say: a title only while the name is actually cut */}
      <span {...clip} style={{
        flex: 1, minWidth: 0, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis',
        fontWeight: current ? 'var(--fw-bold)' : 'var(--fw-medium)',
        color: current ? 'var(--accent-primary-ink)' : 'var(--text-1)',
      }}>{title}</span>
      {linkCount ? (
        <span style={{ flexShrink: 0, display: 'inline-flex', alignItems: 'center', gap: 3, fontSize: 'var(--fs-micro)', color: 'var(--text-3)', fontVariantNumeric: 'var(--tnum)' }}>
          {'\u2933'} {linkCount}
        </span>
      ) : null}
    </div>
  )
}
