/**
 * A nested subgroup that holds several versions of itself, exactly one of which is
 * on screen. Four rows: the group's name with its tally and fold control, the
 * group's one description, the version picker, then the contents chained by arrows.
 *
 * THE TALLY AND THE RECEDING CONTROLS SHARE ONE RIGHT-HAND SLOT (2026-09-18, owner: the
 * reserved strip beside the tally read as an empty gap). At rest the slot holds the figure;
 * the moment the card is live — pointer inside, focus inside, edit mode, menu open — the
 * buttons cross-fade in and the figure steps out. Nothing reflows, because the slot is
 * reserved at the width of the wider occupant in both states. Two consequences for a caller:
 * the count is a REST-STATE readout and is not on screen while the card is being acted on
 * (so it is never the only place a number the user needs appears), and a host computing head
 * geometry subtracts `max(controls, tally)` and ONE gap, not both plus two — which is what
 * `titleColumn`/`headHeight` now do, given `GroupSpec.closable`.
 *
 * The contents hang off one hairline rail under the picker, because they follow the
 * version rather than the group.
 *
 * The card's own face is `--surface-raised` in both states (2026-08-21 — open used
 * to be a recessed `--surface-sunken` well; the two states now share one white
 * face, and nesting shows instead as a depth-tinted strip peeking from behind the
 * card). Folded or open, tally still showing. No domain dot — a group's contents can
 * span domains, and one dot on the head would claim one of them for all of it.
 *
 * WHAT THE HOST AROUND IT MUST KNOW
 *
 * 1. **A DOUBLE-CLICK OVER THIS CARD IS THE CARD'S. TAKE YOURS IN THE CAPTURE PHASE.**
 *    A host gesture bound the ordinary way — `onDoubleClick` on an ancestor, bubbling — will
 *    NOT fire when the double-click lands on the title line, and WILL fire everywhere else on
 *    the card, which is the worst shape a bug can have: it reads as a dead spot rather than as
 *    a rule. React stops dispatching its synthetic `dblclick` somewhere inside this subtree.
 *    Measured on the app side and reported in `receipts/b319861.md`, not inferred: the native
 *    event bubbles to the host wrapper every time (a capture listener on the wrapper sees it),
 *    React's handler on that same wrapper runs 0 times over the title line and 1 time
 *    elsewhere, and it is NOT `InlineText`'s own `onDoubleClick` — replacing that with a no-op
 *    that stops nothing leaves the 0 in place. The card keeps its
 *    `onDoubleClick={(e) => e.stopPropagation()}` over the editable lines deliberately: a
 *    double-click on a word you can edit belongs to the word. So bind the host's gesture with
 *    `onDoubleClickCapture` (or a native listener with `{ capture: true }`) — correct either
 *    way, since a host gesture should not depend on the internals of a component it does not
 *    own. Their road took its folded-card reopen in capture for exactly this reason.
 */
export interface GroupVersion {
  id: string
  /** the version's own name — authored text, verbatim. Wraps to two lines, and a name longer
   *  than that cap ends in "…" — same mechanism as `title`, and this is the row where it matters
   *  most, since a version name is often the only thing telling two versions apart. Cut against
   *  the column the picker row really leaves, never `headHeight()`'s `pcol`: the published
   *  column is computed for the HEIGHT and runs wider than the room the row hands over.
   *  OMIT IT (or `''`) for a freshly-added version with no name yet — pair with the group's
   *  `versionNamePlaceholder`, same convention as `title`/`titlePlaceholder`. */
  name?: string
  /** a short designation of the version's own (`v2`) — mono, tabular. Normally
   *  omitted: the name tells versions apart, and an ordinal goes stale on delete */
  label?: string
}
export interface VersionedGroupProps {
  /** the group's name — rank 4, editable on click. Wraps to two lines open, three
   *  folded. The number is NOT part of it.
   *  **A NAME LONGER THAN ITS CAP ENDS IN "…", AND THE CUT IS MADE IN THE STRING, NOT IN CSS.**
   *  Owner's ask 2026-08-19: a reader has to be able to see that a title was cut. There is no CSS
   *  route to it here and a port should not go looking — all three were measured again on the day
   *  (Chrome 148): `display: -webkit-box` computes `flow-root`, so `-webkit-line-clamp` is inert;
   *  `-webkit-line-clamp` on a plain block draws no ellipsis; standard `line-clamp` is
   *  unsupported. So the component cuts the string itself with `clampToLines()`, measuring with
   *  `wrappedLines` — the same canvas measurement `headHeight()` wraps the title in. **THE WIDTH
   *  IS NOT THE SAME, and a port that reuses the published one reintroduces the defect:** the cut
   *  is made against the column the title ROW really leaves, measured off the title box while the
   *  full string is on screen, and never `titleColumn()`'s column — which is computed for the
   *  HEIGHT and runs wider, so a title the arithmetic thinks fits in two lines can draw three and
   *  the CSS cap then clips the third with no ellipsis at all. Same rule as `GroupVersion.name`,
   *  one row up. (Until 2026-08-21 this sentence read "read at the shell's own measured width",
   *  which is the wording a faithful port would implement — and the `.jsx` carried the same stale
   *  paragraph beside code that already passed the measured column. Reported in
   *  `receipts/b319861.md`: two readings of one decision in one file, and the stale one is the
   *  one a porter meets first.)
   *  The CSS cap stays: this decides what to DRAW and never how tall the box is, so a measurement one
   *  word out cannot move a card.
   *  Three consequences a port must keep. The TOOLTIP is the whole name (it always was). The OPEN
   *  line is the whole name — releasing the cap while typing is the same rule that releases the
   *  height clamp, and a display compromise has no business hiding characters from the person
   *  typing them; the card therefore GROWS while an over-long name is being edited, by design.
   *  And before the shell has been measured the full string stands: guessing a column would put
   *  an ellipsis on a title that fits.
   *
   *  OMIT IT (or pass `''`) FOR A GROUP THAT HAS NO NAME YET, and pair it with
   *  `titlePlaceholder`. Unlike `description` this used to have NO placeholder path at all —
   *  every caller had to hand it a real string, so "a new group starts unnamed" meant seeding
   *  `title` with literal copy like `"name this stage"`, which the reader has to select and
   *  delete before typing a real name. `title=''` + `titlePlaceholder` draws that same invitation
   *  in the description's own italic `--text-3`, and editing it opens on a genuinely BLANK field
   *  (see `InlineText`'s placeholder overlay) — nothing to delete first. AN EMPTY COMMIT CLEARS
   *  THE TITLE, same as `description` (changed 2026-08-28 — it used to be refused, "a group must
   *  have a name"; that stood in the way of the one thing the empty state is FOR).
   *  onRetitle('') and the placeholder takes over. */
  title?: string
  /** shown, italic, wherever `title` is empty — the same convention `descPlaceholder` set: the
   *  border and geometry are real, the words are an invitation, not content. Default `'untitled'`,
   *  which is also `title`'s own historical fallback, so a caller that adds nothing here draws
   *  exactly what it always drew, just now genuinely a placeholder rather than baked-in text a
   *  first edit has to clear. */
  titlePlaceholder?: string
  /** AT REST (no `editMode`), an empty title draws nothing at all — same as `description`.
   *  The placeholder WORD only appears once `editMode` opens the field, in italic `--text-3`,
   *  so the invitation is there exactly when someone can act on it and not before. Applies
   *  the same way to `versionNamePlaceholder`. (Briefly drew a bare dash at rest instead;
   *  dropped 2026-08-28 — blank reads more cleanly than a mark with no other meaning
    *  in the system.)
   *  the group's position among its siblings ("2."). Derived, mono, never editable.
   *  The children's own numbers come from it: 2. contains 2.1, 2.2, 2.3
   *
   *  PASS THE NUMBER, NOT THE NOTATION: the trailing dot is the system's since 2026-09-21.
   *  `index="2"` and `index="2."` both draw `2.`, so a head can no longer disagree with the
   *  chips under it — which is exactly what the running walk editor did, a head reading `2`
   *  over pills reading `3.` `4.` `5.` (owner, 2026-09-21). A host passing a dotted path
   *  under `numberScope="path"` keeps every number of it and gains the final dot. */
  index?: string
  /** pass false to stop handing step numbers down to the children */
  numberSteps?: boolean
  /** the body is a `NodeChain`: pass this and the caller owns the order of the
   *  version's nodes; omit it and the chain keeps its own */
  onReorderNodes?: (from: number, to: number) => void
  /** how wide the group may grow. Default 300 */
  maxWidth?: number | string
  /** how tall the contents may grow before they scroll. Default 260 */
  bodyMaxHeight?: number | string
  /** how tall the version menu may grow before it scrolls. Default 240 */
  menuMaxHeight?: number | string
  /** floor width while folded, so the title cannot be squeezed to one word per
   *  line. Default 190 — below that the head's index and control cluster leave the
   *  title too little room to wrap */
  foldedMinWidth?: number | string
  /** drag the right edge, bottom edge or corner to resize. Default true; folded
   *  groups are not resizable. BECAUSE THE DEFAULT IS TRUE, EVERY HOST OWES THE SIZE A HOME
   *  (owner, 2026-09-23): store what `onResize` reports with the group itself (the walk it is
   *  part of) and pass it back as `width`/`bodyHeight`, or pass `resizable={false}`. A size left
   *  in this component's own state is lost on reload. */
  resizable?: boolean
  /** drag bounds: width floor 200, width ceiling 680, body-height floor 72 */
  minWidth?: number
  resizeMaxWidth?: number
  minBodyHeight?: number
  /** drag the group's own background to move it. Default true. The component
   *  applies a transform; pass `offset` to own the position yourself, or
   *  `movable={false}` if the container would rather run the drag itself */
  movable?: boolean
  /** fired on pointer-up with the offset the group was carried to */
  onMove?: (offset: { x: number; y: number }) => void
  /** fired on pointer-up with the size the user settled on, and on a double-click
   *  reset with `null` on the axis that went back to automatic */
  onResize?: (size: { width: number | null; height: number | null }) => void
  /** CONTROLLED SIZE. Omit and the group keeps whatever the user dragged it to;
   *  pass these and the caller's numbers win — which is what a canvas needs, since
   *  a size held in this component's own state cannot be saved across a reload,
   *  undone, or read by anything that aligns or packs cards. The drag itself always
   *  runs on own state (routing every pointermove out to a caller and back is what
   *  makes a controlled drag lag) and `onResize` reports on pointer-up; at rest the
   *  prop is authoritative, so a caller that ignores the report gets the snap-back a
   *  controlled input gives. `null` on an axis hands it back to automatic, the same
   *  as double-clicking that edge */
  width?: number | null
  bodyHeight?: number | null
  /** CONTROLLED POSITION, pairing with `onMove` on the same terms as `width` */
  offset?: { x: number; y: number } | null
  /** the tally drops to its own line below ~250px. Left undefined the group measures
   *  itself; pass this and the `ResizeObserver` is never installed. A caller that
   *  computes its own layout already knows the width, and one that must predict this
   *  head's height before rendering it cannot also wait on the head to measure itself */
  narrow?: boolean
  /** where to render the version menu. **Defaults to `document.body`** — the group's
   *  shell is `position:relative; z-index:1` (the folded peek stacks behind it), which
   *  makes every group a stacking context, so a listbox rendered inside the card can
   *  never paint over anything outside it and a neighbouring group slices it. Rendered
   *  out, the list is `position: fixed`, measured from the picker's rect: it opens
   *  where you clicked, matches the picker's width, and flips above the picker when
   *  the viewport has no room below. Pass another node to send it elsewhere (it must
   *  be outside any transformed ancestor, or fixed resolves against that ancestor
   *  rather than the viewport); pass `null` for the old in-card behaviour, correct
   *  only when the group is the topmost thing on screen */
  menuPortal?: Element | null
  /** THE OPEN MENU CLOSES WHEN AN ANCESTOR SCROLLS (its own inner scroll excepted).
   *  A portaled menu is `position: fixed`, and a fixed panel cannot be glued to an
   *  anchor that scrolls: the browser scrolls on the compositor and dispatches
   *  `scroll` to the main thread afterwards, so anything JS re-places from that event
   *  trails the content it is pinned to. Getting out of the way is the only cure that
   *  does not put the list back inside the clipping context the portal escapes.
   *  `menuPortal={null}` positions the menu in the card instead, where it scrolls with
   *  the card and stays open — correct only when the group is the topmost thing on
   *  screen. Nothing to pass either way; noted because a host that scrolls a board
    *  will see it.
   *  the group's description — one editable line under the title, true of every
   *  version. Optional; omit `onDescribe` to make it read-only, and both to drop
   *  the line entirely.
   *  IT IS SET TIGHTER THAN EVERY OTHER ROW, and deliberately: `--lh-tight`, no vertical
   *  padding, and it absorbs the head's 4px row gap above it and 2px of the gap below
   *  (`GROUP_METRICS.descLine`, `descPullUp`, `descPullUnder`). One line under the name it
   *  describes is not a paragraph, and at this length the space around it is distance from its
   *  subject rather than readability — worst when EMPTY, where the reserved line left a void as
   *  tall as the title row. The row contributes 22.2px → **11.8px**. A port that "corrects" this
   *  to `--lh-snug` with 1px padding and no pulls puts 10.4px back into every card and re-opens
   *  the gap.
   *  IT IS ALSO INDENTED TO THE TITLE, not to the card: it starts where the name starts, past
   *  the derived `index` in the head row. Aligned to the card's own padding it sits under the
   *  NUMBER, which reads as a second item in the head rather than as a line belonging to the
   *  title. The offset is measured from the index string with the same expression `titleColumn`
   *  subtracts for it, so the head and the description cannot drift apart.
   *  AND IT IS EDITED IN PLACE, WITH NO FIELD — as are the title and the live version's name.
   *  A click makes the line itself editable: same type, same position, same wrapping, no fill, and
   *  a blue OUTLINE around the words (`--state-editing`, pond's vivid step) with room at its ends
   *  — an edge that says the text is live, transparent inside. An outline rather than a border
   *  because an outline paints outside the box without joining the layout: nothing moves, and
   *  there is no used border width to cancel. THE END ROOM IS ASYMMETRIC ON PURPOSE: the head row
   *  leaves 4px between the index's last glyph and the title's first, so the left inset is the
   *  outline's own 3px offset and the right adds 4px of padding handed straight back as a negative
   *  margin — wrap width and row height untouched. A port must not widen the index gap to
   *  balance it: that gap is published geometry (`titleColumn`, and the description's indent reads
   *  the same expression), so an editing state would be reshaping the resting card. Plus a caret
   *  (accent) and, on the description, a step from `--text-2` to `--text-1`. **The caret lands
   *  where the pointer was**, not over
   *  the whole string: a click halfway through a sentence means "here", and select-all is one
   *  keystroke from losing the text. **On the description, the WHOLE ROW opens the line** — its
   *  open editor fills the row, so the blank stretch past the last word is where the edit box
   *  will be, and clicking there puts the caret at the end of that line. (That strip is therefore
   *  no longer part of the card's drag surface; the head row, the picker and the card's own
   *  padding still are.) The title and a version name keep the click on their words, because
   *  their open lines are sized to their own text — the rule is "the I-beam belongs to wherever
   *  the editor will be", which is not always the whole row.
   *  the whole string: a click halfway through a sentence means "here", and select-all is one
   *  keystroke from losing the text. Enter or blur commits, Escape reverts, whitespace is
   *  normalised on the way out, a paste arrives as plain words, and the open line's clamp comes
   *  off so a name longer than its cap is legible while it is being changed. Three consequences
   *  for a CALLER:
   *    • the open row is the resting row, so `headHeight()`/`openHeight()` are exact while the
   *      user types — a board reserves nothing extra for editing, and nothing moves on the
   *      click. Do not wrap any of these rows in anything that pins a height.
   *    • a port must not substitute an `<input>` or a `<textarea>` for ANY of the three. It
   *      cannot be made to fit: all three strings WRAP (the description to three lines, the
   *      title to two and three folded, a version name to two), a single-line field collapses
   *      them to one — 14.5px of jump, measured — and cancelling a field's own border needs the
   *      border's USED width, which is sub-pixel on a scaled board (0.667px for a `1px` rule).
   *      Three passes at that arithmetic failed before the fields were removed.
   *    • the caret placement needs the click's viewport point, which only maps because nothing
   *      is re-laid out between the click and the caret. It is a property of editing in place,
   *      not an extra: a field would have reflowed the text first.
   *    • A DESCRIPTION MAY HOLD EXPLICIT LINE BREAKS — Shift+Enter, Enter still commits — and the
   *      row draws them (`white-space: pre-wrap`); the title and a version name refuse both
   *      spellings, because a hand-typed break in a NAME is a layout decision made in the wrong
   *      place. `headHeight()`/`openHeight()` count the breaks (`linesOf` splits on `\n` before
   *      it wraps each segment), so a board's reservation and the drawn row agree on a
   *      description with breaks exactly as they do on one that only wraps — a port that measures
   *      wrapping alone will run a whole line light per break.
   *    • THE OPEN LINE SUPPRESSES THE FOCUS RING. `base.css` gives every `:focus-visible`
   *      element `--ring-focus` and a `--radius-sm` corner, and Chrome counts an editable
   *      element as focus-visible even when a click opened it — so an open line drew that ring
   *      on top of its own outline, a second edge from a global rule rather than from the
   *      component. `boxShadow: 'none'`, one edge, declared in one place. Safe only because these
   *      lines are opened by POINTER: none is tab-reachable, and a port that gives one a
   *      tabIndex owes it a focus signal distinct from the editing edge — the outline means
   *      "editing", not "focused". The whole recipe is published as `INLINE_EDIT_STYLE`. */
  description?: string
  /** what an empty version says. A new version starts with no nodes, so this is
   *  the common case, not an error state — a dashed placeholder awaiting a node */
  emptyLabel?: string
  /** the invitation shown while `description` is empty — italic, --text-3, and
   *  hidden at rest: it fades in and out with the head's – and ✕, on the same
   *  condition and the same duration, so a board of undescribed groups is not a
   *  board of repeated instructions. Selection does not reveal it; the controls
   *  it sits with do not appear on selection either. The row keeps its height
   *  either way, so revealing it changes no geometry — the row contributes 11.8px whether
   *  the invitation is visible or not (it was 22.2 until 2026-08-19; see `description`).
   *  A filled `description` is content
   *  and always shows. Nothing to pass — the reveal is the component's.
   *  IT SURVIVES THE CLICK THAT OPENS THE EDITOR, and a port must keep that. The invitation is
   *  the empty line's only content, so blanking it on open leaves a caret in empty space with
   *  nothing to say what the row is for — reported as "it bugs when I click in it". It is drawn
   *  as an overlay BEHIND the caret, never as text inside the editable element: as text it
   *  would be selectable, committable, and "enter description" is the last thing anyone means
   *  to save. It takes no pointer events, the open line spans the full row so a click on the
   *  words it shows lands on the editor rather than on the card, and it leaves on the first
   *  keystroke. */
  descPlaceholder?: string
  /** THE MENU'S ROWS CLIP, AND A CLIPPED ROW SAYS WHAT IT SAYS. The listbox is 220px and a
   *  version name can be a sentence, so this is where the system ellipsises most often; hovering
   *  a row whose name is really cut shows the whole name (`useClipped`, from IconButton.jsx —
   *  never an unconditional `title`). The live version's name in the picker and the group's own
   *  title already carry theirs, from the in-place editor's tooltip. */
  versions: GroupVersion[]
  /** the version on screen; falls back to the first */
  activeId?: string
  /** how many items are inside — defaults to the child count, override when the
   *  body renders something other than one element per item */
  count?: number
  /** the word beside the tally, plural. Singular is derived. Default "nodes" */
  countLabel?: string
  /** controlled fold state; leave undefined and the fold button owns it */
  folded?: boolean
  defaultFolded?: boolean
  /** the last row of the menu; lower-case verb phrase, set in italic */
  addLabel?: string
  /** open the version menu on mount — for specimens and screenshots only */
  defaultOpen?: boolean
  /** fired on Enter or blur after the title is edited in place — there is no field; see
   *  `description` for what that means. An EMPTY commit clears the title back to its
   *  placeholder, same as `description` (changed 2026-08-28; it used to be refused). */
  onRetitle?: (title: string) => void
  /** fired on Enter or blur after the description line is edited in place — there is no field;
   *  see `description`. The string arrives whitespace-normalised and trimmed, and empty is a
    *  legitimate value: it clears the line back to its invitation.
   *  A CARD RENDERED WITHOUT THIS OPENS NO DESCRIPTION, even in `editMode` — the row's field is
   *  gated on the handler, not on the mode (2026-09-06, found by the app's OB-110 port; OB-160).
   *  Passing `editMode` alone opened a line that could not be committed and then called an
   *  undefined handler on save. A caller does nothing for this; it is stated because a port that
   *  forwards `editMode` straight through reproduces it and looks correct in the source. */
  onDescribe?: (description: string) => void
  onSelect?: (id: string) => void
  /** THE NAME FIELD BELONGS TO THE VERSION SHOWING, NOT TO THE EDIT SESSION (2026-09-06, found by
   *  the app's OB-110 port; OB-160). The field seeds its value ONCE, when editing opens, so a
   *  version picked from the picker WHILE editing must remount it — this file keys it on the
   *  version's id. A port that keeps the seed-once field but drops the key shows the previous
   *  version's name and, on commit, writes that name onto the newly-picked version. An effect
    *  dependency cannot express it: the version changes without `editing` changing.
   *  fired on Enter or blur after the live version's name is edited in place — one click opens
   *  it, there is no field, and an EMPTY commit clears the name back to its placeholder, same
   *  as `title`/`description` (changed 2026-08-28; it used to be refused) */
  onRename?: (id: string, name: string) => void
  /** shown, italic, wherever the ACTIVE version's `name` is empty — same convention as
   *  `titlePlaceholder`, and the closed picker menu's own rows draw it too for any version with
   *  no name. Default `'untitled'`. */
  versionNamePlaceholder?: string
  /** create a version and select it — the picker then opens its name for editing */
  onAddVersion?: () => void
  /** delete a version. The row's ✕ appears only while the group has more than one,
   *  and only when this is passed. If the deleted version was live, select another */
  onDeleteVersion?: (id: string) => void
  /** overrides the ungroup confirmation's wording. It is a QUESTION — whatever you pass
   *  has to read sensibly above a "keep" and an "ungroup" button */
  ungroupConfirmLabel?: string
  /** @deprecated the old name for `ungroupConfirmLabel`, from when the act was REFUSED
   *  while a group held more than one version. Still honoured, so no call site breaks —
   *  but text written for that refusal ("cannot ungroup — 3 versions live here; delete
   *  all but one first") now sits above a button that ungroups. Re-word it as a question
   *  and move to `ungroupConfirmLabel` */
  ungroupBlockedLabel?: string
  /** ask before deleting a version, in the row itself. Default true */
  confirmDelete?: boolean
  /** fired with the next fold state; the component folds itself regardless */
  onToggleFold?: (folded: boolean) => void
  /** ungroup: pass a handler to add the `✕` beside the minimize button. Called with
   *  the version to spill and how many nodes it holds — replace the group with those
   *  nodes, in order, in the slot the group occupied; they inherit the parent's
   *  numbering. With more than one version the component ASKS first, naming the cost in
   *  figures, and calls this only if the user answers "ungroup" */
  onClose?: (spill: { versionId: string; count: number }) => void
  /* ── CHROME-ONLY MODE ─────────────────────────────────────────────────── */
  /** `'local'` (default) — the group shows its own ordinal and numbers its children from
   *  it ("2." holding "2.1", "2.2"), at whatever depth it sits. `'path'` keeps a full
   *  dotted path ("2.2.2.1."), which is four numbers to read before the name, grows with
   *  every level, and repeats what the nesting already shows on screen. Pass `'path'` only
   *  where a citable address is the point */
  numberScope?: 'local' | 'path'
  /** WHOLE-CARD EDIT MODE. One pencil, next to minimize and ungroup in the head, replaces
   *  the old per-field click-to-edit: turning it on makes the title, the description and the
   *  live version's name all editable AT ONCE, instead of one field opening at a time on its
   *  own click. Clicking any of the three no longer opens anything by itself — only the pencil
   *  does.
   *
   *  THE PENCIL'S ON STATE IS THE EDITING PAIR, NOT A NEUTRAL FILL (2026-09-18):
   *  `--state-editing-wash` face, `--state-editing` edge and ink — the same colours the three
   *  open fields wear, so the toggle carries the state it turned on. It was
   *  `--surface-sunken-2`, which is this system's INERT surface, and an active control drawn
   *  on the disabled colour is the fault the owner reported. Do not substitute the primary
   *  (moss) ramp: moss is the live-version check in the same head.
   *
   *  Turning it OFF (pencil again, or a click outside the card) COMMITS all three: focus
   *  leaving a field already fires that field's own blur-commit, so by the time the pencil or
   *  an outside click is seen, whichever field had focus has already saved — nothing further
   *  to do. ESCAPE IS DIFFERENT: it discards, reverting all three to their last-committed
   *  values, because a remount is what reads them back from props. Escape from inside one of
   *  the three fields does this through that field's own `onCancel`; Escape from anywhere else
   *  in the card (a control has focus, nothing does) is caught by the same effect that installs
   *  the outside-click listener.
   *
   *  Only ONE field takes focus when edit mode turns on — the title, so a fresh card is ready
   *  to be named immediately. The description and the version name become editable at the same
   *  moment but do not steal it; click into either, or Tab there.
   *
   *  Switching versions from the picker WHILE editing does not exit edit mode: the version-name
   *  field simply now belongs to the newly-picked version, still editable.
   *
   *  Uncontrolled by default (the pencil owns it); pass this to own it yourself, on the same
   *  terms as `folded`/`selected`. */
  editMode?: boolean
  /** the starting state when the group keeps its own — pass `true` for a FRESHLY CREATED group
   *  (and, symmetrically, `onAddVersion` puts an existing card into edit mode itself when a new
   *  version is added, no prop needed there). Default false. */
  defaultEditMode?: boolean
  /** the toggle's report, controlled or not */
  onEditModeChange?: (editing: boolean) => void
  /** PICKED. A 2px `--state-selected` outline at 2px offset around the card's own edge
   *  — head and body, open or folded: the whole group is what got picked. An outline
   *  rather than a border because it takes no layout, so picking a card cannot move it
   *  or its neighbours. A child that is itself selected wears its own outline inside
   *  this one; the child's domain border is identity, not state, so it stays whatever
   *  its domain says either way.
   *
   *  A GROUP IS ALWAYS SELECTABLE — there is no `selectable` prop, unlike `NodeChip`,
   *  because there is no surface where a group is only being read. Clicking its own
   *  chrome (the well between the rows, the empty part of the head row — the same
   *  `data-grab` surface the drag uses) toggles it; a control, a name or a child stops
   *  the click first, and a pointerup that moved more than 3px is a drag, not a pick.
   *  Pass this and the caller owns the selection, as a board holding more than one must;
   *  omit it and the state lives here */
  selected?: boolean
  /** the starting state when the group keeps its own. Default false */
  defaultSelected?: boolean
  /** the toggle's report, controlled or not */
  onSelectedChange?: (selected: boolean) => void
  /** Draw the card but not the body: the head, description, picker, menu, well,
   *  ancestry rail and empty-version zone are the group's; the body area is left
   *  empty for the caller to position its own nodes into, and `onBodySlot`
   *  reports where it is.
   *
   *  For a board that CANNOT hand its nodes over as `children` — one that floats
   *  them as its own siblings so a click inside one never bubbles into a parent
   *  group, and lays every box out in one arithmetic pass. `AuthorRoad` is that
   *  board. Without this the only way for it to own the body was to redraw the
   *  head as well, which is what its ~230 hand-written lines are.
   *
   *  `count` becomes REQUIRED — there are no children left to count. Default false. */
  bodySlot?: boolean
  /** how much room to leave for the caller's nodes, in px. Ignored once the user
   *  drags the bottom edge (`bodyHeight` wins, as it does anyway) */
  slotHeight?: number
  /** the slot's box, relative to the group's own box: `{ left, top, width, height }`.
   *  **OPTIONAL, and a whole class of host does not want it.** A board that lays out
   *  arithmetically in one pass positions from the published geometry
   *  (`openHeight().bodyTop`) before anything renders, and a callback that arrives after
   *  the commit is of no use to it. Subscribing is for hosts that position FROM the
   *  measured box. If you do not subscribe you own the two things the box hands over:
   *  pass `depth` yourself when you nest a card in a slot, and hide your own body when
   *  the card folds — you know both, since you computed the layout.
   *  It is the slot's CONTENT area — the card's lead above the first node and its
   *  right margin are outside it, so `top` is where a node should begin and `height`
   *  is what can be filled. It equals `openHeight(spec).bodyTop`, so the prediction
   *  and the DOM place content in the same spot.
   *  Called on mount, on the next frame, on any size change of slot or shell, and once
   *  on fold with `visible: false`.
   *  MEMOIZE IT — an inline arrow re-subscribes the observers every render.
   *
   *  GIVE WHAT YOU RENDER INTO THE SLOT A `z-index` ABOVE 1. The group's shell is
   *  `z-index: 1` — it has to be, so the folded peek plate can sit behind it — so a
   *  sibling at `auto` paints behind the card. This bites in a way that looks like
   *  anything but z-order: a `NodeChain` in the slot kept its chips (the chain gives its
   *  slots `z-index: 1`) and lost its ARROWS, so the body read as loose nodes */
  onBodySlot?: (box: {
    left: number; top: number; width: number; height: number
    /** THE STACKING FLOOR, handed over rather than described. The card's shell is
     *  `position: relative; z-index: 1` so the folded peek plate can sit behind it,
     *  which means anything positioned into the slot at `auto` paints BEHIND the card.
     *  It does not present as a z-order problem: a `NodeChain` in the slot keeps its
     *  chips (the chain gives its own slots `z-index: 1`) and silently loses its
     *  arrows, so the body reads as loose nodes. Put this on your wrapper. */
    zIndex: number
    /** THE DEPTH A GROUP PLACED IN THIS SLOT SHOULD TAKE, for the same reason and by
     *  the same means. The card's own face stays white at every depth; it is the tint
     *  PEEKING FROM BEHIND the card that steps by depth so two nested cards are never
     *  backed by the same colour, and the group counts its depth through React context —
     *  which reaches a `children` group and never reaches one the board positions, since
     *  that card is a SIBLING of this one in the DOM. Pass this straight back as `depth`
     *  on the nested group. Skip it and the nested peek paints the tint of the peek it
     *  sits in front of: no error, no misplacement, just containment that has stopped
     *  being visible. */
    depth: number
    /** FALSE WHILE THE CARD IS FOLDED, and the box is zeroed with it. A folded card has
     *  no body, so there is nothing to draw into — but your content is your own DOM and
     *  the group cannot hide it. Before this field the callback simply went quiet on
     *  fold, which leaves you holding the last box you were handed and drawing at it:
     *  a folded card with its nodes still stacked underneath. Render nothing (or
     *  `visibility: hidden`) while this is false.
     *
     *  NESTED CONTENT IS HIDDEN BY ITS ANCESTORS TOO. A group inside another
     *  group's slot goes on reporting `visible: true` when the card ABOVE it folds — it is
     *  still open, and nothing tells it. So a caller drawing more than one level deep must
     *  AND its own box's `visible` with every ancestor slot's. Watch `visibility` in
     *  particular: it is inherited but re-declarable, so writing `visible` on the inner
     *  content overrides the `hidden` on the wrapper you just hid, and the innermost nodes
     *  stay on screen inside a card that is no longer drawn. */
    visible: boolean
  }) => void
  /** OVERRIDE the counted nesting depth — **this prop is the canonical way to set depth**;
   *  `onBodySlot`'s `depth` field is only where the number comes from for a host that
   *  subscribes. A host that computes its own layout passes what it already knows.
   *  Only for `bodySlot` nesting: a card the board
   *  positions into another group's slot is that group's DOM sibling, so it counts 0 and
   *  its peek paints its parent's tint. Pass `onBodySlot`'s `depth` and the peek steps as
   *  it does in children mode. A `children` group needs this never — context already
   *  knows, and passing a wrong number here is worse than counting. */
  depth?: number
  /** the group's contents — one element per item; arrows are drawn between them.
   *  Ignored as a chain in `bodySlot` mode: a board that positions nodes itself
   *  owns their order and their arrows too */
  children?: React.ReactNode
}
export function VersionedGroup(props: VersionedGroupProps): JSX.Element

/* ── group geometry — how tall the card is BEFORE it renders ─────────────────
 *  A board that lays its cards out arithmetically cannot ask a rendered group how
 *  big it is. `AuthorRoad` guessed: `CHAR_W = 8`, `HEAD_LINE_H = 17.55`, and a
 *  `FOLD_CHROME = 44.85` read off screenshots of this component — numbers that are
 *  right exactly once, and that no padding change here reported breaking.
 *
 *  These are the same numbers exported from the file that draws them. Text is
 *  measured on an offscreen canvas at the label's own font shorthand, so it needs
 *  no layout and no paint and is legal in the same pass that computes positions;
 *  `measured: false` means it fell back to a 0.55em factor (no document). */
export interface GroupSpec {
  /** the width the card will be laid out at */
  width?: number
  title?: string
  /** measured in place of `title` when it's empty, so the predicted height matches whatever
   *  placeholder the component will actually draw instead of the fallback literal `'untitled'` */
  titlePlaceholder?: string
  /** the head's number. Measured as the head DRAWS it — dotted, and flattened to its last
   *  number unless the props carry `numberScope: 'path'` — so `"2"`, `"2."` and a path all
   *  predict the same column a rendered card gets. `groupSpec(props)` does this for you */
  index?: string
  description?: string
  descPlaceholder?: string
  /** whether the card's description line can be edited — the spec's half of `onDescribe`,
   *  and part of the prediction because it is part of the DRAWING: the row is dropped only
   *  when the card is both undescribed and read-only, so an editable card with an empty
   *  description still draws a one-line row (11.79px) around its invitation.
   *  **Defaults to `true`**, matching `descPlaceholder`'s own default. Pass `false` only for a
   *  card you render without `onDescribe`; leaving it out on an editable card was worth
   *  11.79px of overlap per undescribed card until 2026-08-19. */
  describable?: boolean
  versionName?: string
  /** measured in place of `versionName` when it's empty, same reason as `titlePlaceholder` */
  versionNamePlaceholder?: string
  versionLabel?: string
  /** the tally, which the head reserves room for unless the row is narrow. THE TALLY AND THE
   *  CONTROLS SHARE ONE SLOT (2026-09-18): the head reserves the WIDER of the two, once, so a
   *  spec that adds them up runs the title column ~40px short of what draws. */
  count?: number
  countLabel?: string
  /** whether the card gets the ungroup button — it is the third control, and the shared
   *  right-hand slot is 55px wide with it and 37px without. Pass it whenever the component
   *  gets `onClose`, or a closable card measures its name column too wide. */
  closable?: boolean
  /** pass to skip the width test, exactly as the component's `narrow` prop does */
  narrow?: boolean
  /** `openHeight` only: a TOLD body height, the `bodyHeight` prop. The well takes it as a
   *  `height` with `minHeight: 0`, so NO CEILING APPLIES — a `max-height` above a told height
   *  changes nothing on screen. This is what an arithmetic board passes. */
  bodyHeight?: number
  /** `openHeight` only: how much room the CONTENTS ask for, the `slotHeight` prop. This sits
   *  INSIDE the well, under the slot's `bodyPadTop` lead, so the well caps the pair at
   *  `bodyMaxHeight` and scrolls: the drawn body is `min(bodyPadTop + slotHeight, bodyMaxHeight)`.
   *  PASS THIS RATHER THAN `bodyHeight` WHEN THE CONTENTS DECIDE THE HEIGHT — the two were one
   *  field until 2026-08-21h, which over-predicted every card whose contents hit the ceiling. */
  slotHeight?: number
  /** `openHeight` only: the well's ceiling. Defaults to the component's own default (260, read
   *  from `GROUP_METRICS.bodyMaxHeight` so the two cannot drift). **PASS IT WHENEVER THE CALLER
   *  RAISES THE PROP** — which a caller nesting a card inside a card must do at every level that
   *  holds one, since nothing in the component can know a child is a card rather than a node.
   *  `null` for a well with no ceiling. A string ceiling (`'40vh'`, which the prop accepts) cannot
   *  be resolved without a layout, so it is treated as no ceiling and `bodyScrolls` comes back
   *  false — honest rather than guessed. */
  bodyMaxHeight?: number | null
  /** `foldedSize` only */
  foldedMinWidth?: number
}
export interface GroupMeasure {
  height: number
  narrow: boolean
  titleLines: number
  versionLines?: number
  /** FALSE MEANS "DO NOT KEEP THIS NUMBER": no document to measure with, OR a face the text needed
   *  had not loaded and the canvas measured its fallback. Re-measure once
   *  `GroupGeometry.fontsReady()` resolves — see `ChipSize.measured` for the case that shipped. */
  measured: boolean
}
/* CALL THESE INSIDE YOUR LAYOUT PASS. NEVER HOIST ONE INTO A MODULE CONSTANT.
 * All four read `hairline()`, which asks the DISPLAY what a 1px border is laid out as, and
 * that answer changes while the page is alive — a window moved to a second monitor or a
 * browser zoom changes `devicePixelRatio` under you. A number computed once at module load
 * is therefore correct for whichever display happened to be attached when the file was
 * imported, and silently wrong afterwards. If you need the card's side edges for your own
 * arithmetic (a slot's left and right, say), compute them where you lay out and call
 * `hairline()` there; do not keep a `1`, and do not ask us to publish one.
 * Written 2026-08-19: the app kept `faceBorder: 1` in module scope for exactly this and
 * reported the asymmetry itself (`receipts/0ecc721.md`). */
/** everything above the body: the card's own top edge, the title row, the narrow
 *  tally line, the description, the picker.
 *  THE DESCRIPTION ROW IS COUNTED WHENEVER THE LINE IS EDITABLE, described or not — see
 *  `GroupSpec.describable`. A spec that names neither `description` nor `descPlaceholder`
 *  still gets the row, because the component still draws it. */
export function headHeight(spec: GroupSpec): GroupMeasure
/** the whole open card. `bodyTop` is where the slot starts, and it is the same box
 *  `onBodySlot` reports — position content at one and it agrees with the other.
 *
 *  **SAY WHICH KIND OF HEIGHT YOU HAVE.** `bodyHeight` is a height you are TELLING the card and
 *  takes no ceiling; `slotHeight` is a height the contents are ASKING for and is capped at
 *  `bodyMaxHeight`. Pass one, never both (`bodyHeight` wins, as it does in the component). The
 *  two were a single field until 2026-08-21h, and the cost of the conflation was one-directional:
 *  a card whose contents exceeded the ceiling was predicted as tall as its contents while the
 *  well drew 260 and scrolled, so a board stacking arithmetically left a hole under it.
 *
 *  `bodyBox` is the well's drawn height and `bodyScrolls` says the contents were capped — read
 *  the flag rather than inferring a clip from a height that looks wrong. */
export function openHeight(spec: GroupSpec): GroupMeasure & { bodyTop: number; bodyBox: number; bodyScrolls: boolean }
/** the folded card, stacked peek plate included — what `FOLD_CHROME` approximated */
export function foldedSize(spec: GroupSpec): { width: number; height: number; titleLines: number; narrow: boolean; measured: boolean }
/** THE SPEC, DERIVED FROM THE PROPS YOU ALREADY HAVE — pass the same object you spread onto
 *  `<VersionedGroup>`. It retires three caller rules rather than restating them:
 *    • `describable` comes from `onDescribe`, so an undescribed EDITABLE card still reserves its
 *      row (the omission that predicted every such card 11.79px short);
 *    • whichever of `bodyHeight` / `slotHeight` the caller is really passing is the one that goes
 *      in, so the two cannot be crossed — a crossing worth 6px a card;
 *    • a raised `bodyMaxHeight` reaches the prediction automatically, including the `'none'` the
 *      prop accepts and the spec expresses as `null`.
 *  `versions` + `activeId` become the live version's name and label. Build a spec by hand only for
 *  a box you are not drawing. */
export function groupSpec(props: VersionedGroupProps): GroupSpec
/** `openHeight(groupSpec(props))`, or `foldedSize(...)` when the props say folded — the box THIS
 *  card will be, given the props it is handed. Reads `folded`, else `defaultFolded`, exactly as
 *  the component does. */
export function groupSizeOf(props: VersionedGroupProps): (GroupMeasure & { bodyTop: number; bodyBox: number; bodyScrolls: boolean }) | { width: number; height: number; titleLines: number; narrow: boolean; measured: boolean }
/** the paddings both the drawing and the prediction read */
export const GROUP_METRICS: Record<string, number>
/** what a 1px border is actually laid out as on THIS display. The browser rounds
 *  borders to whole device pixels, so an authored 1px edge is USED as 0.667 CSS px at
 *  dpr 1.5 and 1 at dpr 2. Three of them sit inside this card's height — its own top
 *  and bottom edges and the picker row's two — so predicting with the authored 1 is
 *  out by 1.33px per card at dpr 1.5: invisible on one card, cumulative down a
 *  column of them. Predict with this, never with 1.
 *  **BOTH AXES.** It is two of these between the card's width and any column inside it
 *  (the title's, the description's, the version name's — four for the version name, since
 *  the picker row is border-box and carries its own 1px edge in every state), and two
 *  between its height and its content. The horizontal half was missing entirely until
 *  2026-08-19, which under-predicted `openHeight()` by a whole `bodyLine` whenever a title
 *  sat within ~2px of its wrap point. */
export function hairline(): number
/** what a scrollbar takes out of a scrolling box — MEASURED once from an offscreen box, because it
 *  is 12px on one machine, 0 where the platform draws overlay scrollbars, and something else again
 *  under a custom scrollbar stylesheet. Not ours to declare, and not a token. */
export function scrollbarWidth(): number
/** WHERE THE SLOT SITS SIDEWAYS — `{ left, right, axisOffset }`, relative to the width you PASS
 *  the card. The card's RENDERED width depends on the host's `box-sizing`, which this system does
 *  not set. `tokens/base.css` now declares `box-sizing: border-box` globally (OB-057, closed
 *  2026-08-21i), matching the app's Tailwind preflight — so a `width: 300` renders 300 in both
 *  hosts, and the drawn slot is 244 everywhere.
 *  Measured 2026-08-21i, `guidelines/box-sizing-portability-probe.html`.
 *
 *  Published because the one host that needs it was computing it from our internals: `AuthorRoad`
 *  carries its own `slotLeft()` / `slotRight()` built from four `GROUP_METRICS` plus `hairline()`
 *  — and a `railStroke` this system did not publish until 2026-08-21h, so that term was theirs,
 *  measured off ours. Its own comment says the quiet part: *"all GROUP_METRICS, so a change there
 *  lands here"* — which it does only if someone notices.
 *
 *  `axisOffset` is how far the card's own centre sits LEFT of the slot's: 8.25px at dpr 1, the same
 *  at every width, which is what lets two cards of one width share their edges. It is the number
 *  behind "align the arrows to the BODY's axis, not the card's".
 *
 *  **PASS `scrolls` WHEN THE WELL SCROLLS.** A scrolling well gives up its scrollbar's width from
 *  the right inset — measured, the same slot reports 244 unscrolled and 232 scrolled at one card
 *  width, and a board that reserved the unscrolled number floats content 12px wider than the room
 *  it has. `openHeight().bodyScrolls` answers it for a slot whose contents you ASK for; when you
 *  TELL a height smaller than the content you will put in it, only you know, because no prediction
 *  can see your content.
 *
 *  A FUNCTION, NEVER A CONSTANT: `hairline()` is a term in it. Call it inside the layout pass. */
export function slotInsets(scrolls?: boolean): { left: number; right: number; axisOffset: number }
/** the five above, as one object — reachable from the DS window namespace, where a
 *  bare lowercase export is not */
export const GroupGeometry: {
  GROUP_METRICS: Record<string, number>
  headHeight: typeof headHeight
  openHeight: typeof openHeight
  foldedSize: typeof foldedSize
  hairline: typeof hairline
  scrollbarWidth: typeof scrollbarWidth
  slotInsets: typeof slotInsets
  groupSpec: typeof groupSpec
  groupSizeOf: typeof groupSizeOf
  /** resolves once every face a prediction asked for has loaded — the same function as
   *  `ChipGeometry.fontsReady`. Re-measure anything that came back `measured: false`. */
  fontsReady: () => Promise<void>
}

/** WHAT AN OPEN LINE DIFFERS BY — moved to `chrome/InlineText.jsx`/`.d.ts` 2026-08-28, since
 *  it is `InlineText`'s own recipe, not something specific to this card; every editable string
 *  here (the title, a version name, the description) is an `InlineText` and wears this
 *  unchanged. Re-exported from this file so nothing reading `VersionedGroup`'s contract sees a
 *  moved export as a removed one. Read `InlineText.d.ts` for the values and the reasoning
 *  behind each one — do not read them here twice. */
export const INLINE_EDIT_STYLE: Record<string, string | number>


/* ── the two drawn marks this file owns ──────────────────────────────────────
 * The system's drawn vocabulary is a CLOSED SET OF FOUR: the disclosure caret
 * (`Caret`), the bin (`BinMark`), and these two. Everything else is a Unicode glyph
 * from the house set. A fifth drawn mark is how an icon set starts — find a glyph that
 * measures right instead, and measure it: at 15px the house glyphs advance 12–15px.
 *
 * Both are drawn rather than typed for the same reason, and both are exported for the
 * same reason: the app currently types a literal ✔ where the check goes.
 * ─────────────────────────────────────────────────────────────────────────── */
/** The live-version mark: two 1.75px strokes, the same construction as `caretStyle`.
 *  A moss DISC was tried first and collides with the data channel — `--domain-sys`
 *  (#4a8a3c) and `--domain-se` (#4aa583) are greens within a step of
 *  `--accent-primary` (#558148), and `NodeChip`'s domain dot is the same 7–8px disc a
 *  few pixels below. Nothing else in the system is a check, so a stroke mark can never
 *  be read as a swatch. Colour it on a WRAPPER; the mark is `currentColor`. */
export function Check(props?: { style?: Record<string, string | number> }): JSX.Element
/** The restore mark: two drawn squares, the back one offset up and right, as a window's
 *  maximize control reads. ❑ and 🗗 both fall through to a symbol or emoji face at this
 *  size and come back the wrong weight and the wrong advance beside – and ✕. */
export function RestoreMark(): JSX.Element
/** Maximize, as Windows draws it: one square, the same stroke and 10px box as `RestoreMark`.
 *  The pair: one square makes it bigger, two squares put it back (owner 2026-10-04). */
export function MaximizeMark(): JSX.Element
/** Minimize, as Windows draws it: one flat line, the square's width and 1.25px stroke, centred in
 *  the same 10px box. Goes FIRST, before `MaximizeMark` (owner 2026-10-06). */
export function MinimizeMark(): JSX.Element
/** the check as a style object. **If you must spread it, spread the LONGHANDS** —
 *  `borderLeft` and `borderBottom` and nothing else. Written as `border` plus
 *  `borderTop: 'none'` it looks equivalent and is not: React diffs style objects key by
 *  key, so a re-render changing only the colour re-sets the shorthand and never re-sets
 *  the sides that were switched off, and the mark fills in to a solid box. `Check`
 *  exists so there is nothing to spread. */
export function checkStyle(): Record<string, string | number>

export namespace VersionedGroup {
/**
 * WHAT A LINE MEETING THIS CARD MUST MATCH — the card's own edge, 1px (`--border-rule` folded,
 * transparent when open, since an open card's edge is a surface change rather than a stroke).
 * A connector is drawn at the border weight of what it connects and never above it, so an
 * arrow into or out of a group resolves to a 1.25 shaft, NOT the full-rank 1.5: a 1.5 line
 * against a borderless card is the arrow being the heaviest mark in the column.
 *
 * Declared as a static so a container can read it without knowing what a group is —
 * `NodeChain` reads `props.mark` first and this second, and a board drawing its own arrows
 * passes `NodeArrow joins={VersionedGroup.joinBorder}` rather than a literal. Keep in step
 * with the card shell's own `border:`.
 */
  const joinBorder: number
}
