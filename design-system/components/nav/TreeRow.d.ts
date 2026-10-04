/**
 * One indented row of the containment tree — the literal list reading of the corpus.
 */
export interface TreeRowProps {
  title: string
  /** a ring hue name (`'teal'`) or one of the shipped example palette's codes (`'net'`) —
   *  resolved by `domainToken()`, ring names first. **Typed `string` since 2026-08-21j:** the
   *  six-code union was compiled into the adherence lint, so a general corpus passing a ring hue
   *  was reported as an invalid prop. The NAME is still wrong — this is a topic, not a domain —
   *  and OB-061 decides the rename on both sides at once rather than half-renaming six props. */
  domain: string
  /** indentation level; 16px per step. This component is the REFERENCE for nesting
   *  anywhere in the system — a 16px caret slot plus 16px of indent per level. Anything
   *  else that nests matches those two numbers rather than picking its own step.
   *
   *  DEPTH 0 IS THE CORPUS ROOT, NOT A TOP-LEVEL TOPIC (owner, 2026-09-15). A full corpus tree
   *  starts at the one node above everything — `Computer Science` in the shipped example — so a
   *  TERRITORY is `depth={1}`, a module 2, a topic 3. A tree that starts its territories at 0 is
   *  drawing the hierarchy one level short, which is exactly the fault the owner found on the map:
   *  the highest level on screen was the corpus's SECOND level, and nothing said so. A pane that
   *  deliberately shows a subtree (re-rooted by a double click) starts its own root at 0 — the
   *  rule is that depth is measured from whatever this pane calls the root, and a pane showing the
   *  whole corpus has exactly one. */
  depth?: number
  /** has children — draws the disclosure caret (`caretStyle`, rotated when expanded) and answers to double-click */
  container?: boolean
  expanded?: boolean
  /** this row is the bus's focus */
  current?: boolean
  /** typed links touching this node; nonzero only at the topic level */
  linkCount?: number
  /** this row is the corpus ROOT — its mark draws colourless (hollow ring) because it has no
   *  topic of its own. Everything else about the row is unchanged: it selects, it discloses,
   *  it re-roots. The owner's ruling (2026-09-15) is that the root is a node like any other and
   *  a ROW rather than a pane heading, so there is no second component for it and nothing here
   *  suppresses the caret or the click. See `DomainDot`'s `root` for why the mark is hollow
   *  rather than grey. */
  root?: boolean
  onSelect?: () => void
  onToggle?: () => void
  onZoom?: () => void
}
/** A CLIPPED ROW TITLE SAYS WHAT IT SAYS: when the line is actually cut, hovering it shows the
 *  full string as a native tooltip (`useClipped`, measured on pointer entry — never an
 *  unconditional `title`, which repeats a line you can already read on every hover). */
export function TreeRow(props: TreeRowProps): JSX.Element
/**
 * The house disclosure mark, drawn rather than typed: a 6px square wearing two 1.5px
 * borders, rotated −45° closed and +45° open. Spread it onto a `<span>` inside a 16px
 * slot and colour it on the WRAPPER (the mark is `currentColor`) — `--text-3` at rest,
 * `--text-2` when open. It is the system's ONLY disclosure: never a typed ▾/▸, never an
 * SVG chevron. The act that opens or closes a whole LEVEL is two of this mark stacked —
 * down for expand, up for collapse — not a third drawn shape: `CaretStack` is that pair
 * as an element.
 *
 * Lower case, so it does NOT reach `window.<Namespace>`: a consuming page gets the mark
 * by using `Caret` or the components that draw it. **If you must spread it, spread the
 * LONGHANDS.** `caretStyle` sets `borderRight` and `borderBottom` and nothing else.
 * Writing it as `border` plus `borderTop: 'none'` looks equivalent and is not: React
 * diffs style objects key by key, so a re-render that changes only the shorthand's
 * colour re-sets `border` and never re-sets the two sides that were switched off — the
 * mark fills in, and the caret becomes a diamond the first time it is hovered.
 * `Caret` exists so there is nothing to spread.
 */
export function caretStyle(open?: boolean): Record<string, string | number>
/**
 * The disclosure mark as an element — the form to reach for. Colour it on a WRAPPER;
 * the mark is `currentColor` (`--text-3` at rest, `--text-2` when open).
 */
export interface CaretProps {
  open?: boolean
  /** merged over the mark — for `marginTop` and the like, never for the borders */
  style?: Record<string, string | number>
}
export function Caret(props: CaretProps): JSX.Element
/**
 * THE NESTING PAIR — the act that opens or closes a whole LEVEL: the same mark said twice,
 * pointing down for "expand all" (`<CaretStack />`), up for "collapse all" (`<CaretStack up />`).
 * Never a new drawn chevron: saying the mark twice is what keeps the pair inside the closed
 * drawn set. Colour on a WRAPPER, exactly as `Caret`. The house box for it is 20px
 * (`RAIL_METRICS.caretSlot`) — two 6px marks and their 1px gap crowd `IconButton`'s 18px default.
 *
 * WHAT A CALLER MUST NOT DO: redraw the stack from `caretStyle` with its own up-rotation. The
 * up-mark's transform must carry `CARET_INK` in the element's own rotated frame, and both hand
 * copies of this recipe drifted exactly there — one to a typed `1`, one to a stale `-1px` — which
 * is why it is an element. Capitalised, so it reaches `window.<Namespace>`.
 */
export interface CaretStackProps {
  /** point the pair up — collapse. Default down — expand */
  up?: boolean
}
export function CaretStack(props: CaretStackProps): JSX.Element
/**
 * THE NESTING REFERENCE, as two numbers rather than a sentence. Everywhere this system
 * nests — the containment tree, the instrument palette, the connections rail — it is a
 * 16px caret slot plus 16px of indent per level, and `TreeRow` is where they live.
 *
 * WHAT A CALLER MUST DO: read them from here rather than picking its own step. Two
 * nesting grammars in one product read as a bug in whichever one you saw second, and the
 * 16px slot is also what keeps a caret aligned with the 12px `Bullet` column beside it.
 * Capitalised, so it reaches `window.<Namespace>`.
 */
export const NESTING: { slot: number; indent: number }
/**
 * WHERE A CARET'S TOP GOES when it is pinned to the FIRST LINE of a name instead of centred on a
 * single line — a wrapped `NodeChip`, `NodeRail`'s head pill. Applied as the mark wrapper's
 * `marginTop`. Derived twice and agreeing to 0.04px (`guidelines/caret-baseline.html`).
 *
 * WHAT A CALLER MUST NOT DO, both learned the hard way:
 *
 *   1. DO NOT REUSE THE DOT'S 4.83. `DOT_FIRST_LINE_INSET` was measured for a 7px DISC; this mark
 *      is a 6px box rotated 45° to an 8.49px bounding box, and borrowing the disc's number left
 *      the caret 1.46px high on a three-line chip.
 *   2. DO NOT CORRECT A CENTRED CARET AT ALL. Measure its bounding box against the name's
 *      x-height band and you will read 1.92px of error in every context — and it is not there.
 *      `caretStyle`'s `translate` runs AFTER the 45° rotation, so it lifts the box
 *      1.414px on screen; the mark is an L of two 1.5px strips whose ink centroid sits 1.364px
 *      below the box centre once rotated, and the translate cancels it to 0.05px. It is an
 *      optical centring of the glyph. The true residual is 0.51px on a chip and 0.50px in
 *      TreeRow's own slot — under what a 1.5px stroke can show. "Fixing" the 1.92 pushes the mark
 *      1.4px LOW, and it measures as fixed.
 *
 * The tell for (2), if it comes up again on another mark: a constant offset across three
 * different layouts is the glyph's own geometry. A real misalignment varies with its context.
 *
 * Transforms are invisible to layout, so `marginTop` positions the untransformed 6px box — this
 * number is relative to that, not to what you see. Capitalised, so it reaches `window.<Namespace>`.
 */
export const CARET_FIRST_LINE_INSET: number
/**
 * THE MARK'S INK OFFSET — 0.964, the nudge `caretStyle` applies in the element's OWN ROTATED
 * FRAME so the ink lands on the box centre whichever way the mark points. One number, and the
 * reason it is exported rather than inlined: anything that overrides the transform to point the
 * mark a THIRD way needs the same offset, and `NodeRail`'s collapse-all pair does exactly that.
 * Written as its own `1` there it reintroduced the two-value drift this constant removed (the
 * states used to sit 1.465px apart) — caught 2026-08-21h, by the app porting the literal
 * faithfully and saying so. **If you override `caretStyle`'s transform, read the offset from
 * here.** Capitalised, so it reaches `window.<Namespace>`.
 */
export const CARET_INK: number
