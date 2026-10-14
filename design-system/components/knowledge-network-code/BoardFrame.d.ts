import type { ReactNode, RefObject } from 'react'

/**
 * The board's frame (owner 2026-10-05, `ideas/kn-code-redesign.html` section 5, scrolling revised
 * to option B the same day): the title row, then the columns side by side, EACH SCROLLING ON ITS
 * OWN under its own title. A short column stays short; a long one fills the height and scrolls.
 * The board scrolls only sideways.
 *
 * WHAT THE HOST MUST DO
 * - GIVE IT A HEIGHT. The frame fills its parent (`height: 100%`). The shell must be a
 *   full-height column (`height: 100vh; display: flex; flex-direction: column`), the app header
 *   `flex: none`, and the board's parent `flex: 1; min-height: 0`. If the page itself scrolls,
 *   a long column grows the page instead of scrolling inside itself. No padding around it: the
 *   frame has its own (`BOARD_METRICS.pad`), and NONE at the bottom: a long column runs to the
 *   frame's bottom edge (owner 2026-10-09). Put nothing under the frame that would read as a gap.
 * - LOAD `tokens/base.css` AT THIS BUILD: its `data-sb-none` rule hides the browser's bar on every
 *   column and on the row, in every engine. The frame DRAWS both bars itself (`COLUMN_BAR`,
 *   `SIDEWAYS_BAR`; owner 2026-10-14: Firefox could never widen a browser bar or show its arrows).
 *   With an older `base.css` a column shows two bars, the browser's and ours. Never style a
 *   column's scrollbar yourself, and never give a column or the row a bar back. A column's bar is
 *   ALWAYS SHOWN: 4px while the pointer is elsewhere; 7px, a wash and both arrows while it is
 *   anywhere in the column. `assets/scrollbars.js` still draws every other pane's bar.
 * - DRAW NOTHING OVER A COLUMN'S TOP. Its title floats there as frosted glass over the cards
 *   (`COLUMN_GLASS`, owner 2026-10-12); a card scrolls visibly under it. Do not add a shadow, a
 *   rule or a solid background under the title.
 * - DRAW COLUMNS ONLY THROUGH `columns`. Each title and its well are one element here; do not
 *   draw a column header or a well of your own, and do not give a well a height.
 * - PUT `FilterRow` IN `filters` (its own line, left-aligned) and `RefreshButton` IN `tools` (the
 *   title row's right end). Never the two together: beside the filters, refresh read as one
 *   (owner 2026-10-05). `NoMatchNote`, a red `Notice` or `GitHubUnreachable` go in `notice`. All
 *   stay put above the columns.
 * - FIRST READ: pass the real columns with `CardPlaceholder`s as children and `BoardLoading` as
 *   `notice` (`BoardStates.d.ts`).
 * - TO BRING A CARD INTO VIEW (after a bell pick, owner 2026-10-05), call `CardIntoView(cardEl)`
 *   with the card's own element, AFTER the render that grows it. Never scroll a column or the
 *   board yourself, and never `scrollIntoView`.
 * - SORT A COLUMN ONLY AS A VIEW (owner 2026-10-12). Pass `sort` and `onSort` on every column; draw
 *   its cards through `SortColumnCards(cardsInGitHubOrder, sort)`; keep each column's sort with
 *   `ColumnSortStore.read(boardId)` on load and `.write(boardId, map)` on every pick. NEVER write a
 *   sorted order to GitHub. While a column is sorted, a reorder inside it is refused: pass
 *   `{ sortedReorder: true }` to `CardDropVerdict` for gaps in the card's own column
 *   (`BoardDrag.d.ts`). A filter still fades what misses in a sorted column; nothing else changes.
 * - DONE IS NOT NARROWED (owner 2026-10-05): every column is `BOARD_METRICS.column` wide, because a
 *   board can have any number of columns; one that does not fit scrolls sideways.
 */
export interface BoardFrameColumn {
  /** stable key; defaults to `name` */
  key?: string
  name: ReactNode
  /** every card in the column */
  count: number
  /** while a filter is on: how many match. The count then reads "3 of 12". Omit with no filter */
  matches?: number
  /** the cards, or `EmptyColumn`, or placeholders */
  children?: ReactNode
  /** THIS COLUMN'S SORT (owner 2026-10-12): a sort value (`'created'`, `'created:asc'`, see
   *  `ParseColumnSort`), `'own'` (GitHub's order) when
   *  omitted. The frame does NOT reorder `children`: sort them yourself with
   *  `SortColumnCards(cards, sort)`, the same order the keyboard's `CardFocusMove` columns use */
  sort?: string
  /** pass it and the column's title draws `ColumnSortButton` before the count; omit it and there is
   *  no button. Called with the NEW value (direction included): store it as given, per column, and remember it (`ColumnSortStore`) */
  onSort?: (sort: string) => void
}
export interface BoardFrameProps {
  /** the board's name, from GitHub */
  title: ReactNode
  /** the line beside it: "69 cards · KnowledgeNetwork-Code · updated 18:59" as the host words it */
  meta?: ReactNode
  /** the title row's right end: `RefreshButton`, nothing else */
  tools?: ReactNode
  /** a line of its own under the title row, left-aligned: `FilterRow` */
  filters?: ReactNode
  /** between the title row and the columns, not scrolling */
  notice?: ReactNode
  columns: BoardFrameColumn[]
  /** the element that scrolls sideways (the row of columns) */
  scrollRef?: RefObject<HTMLDivElement>
  /** a click on the board's BACKGROUND (owner 2026-10-05): anywhere in the frame that is not a
   *  card, a button, a field, a menu or a list (`BOARD_INERT_SELECTOR`), and not the end of a text
   *  selection. Pass it to clear the selection: shrink the grown card, drop the selected blocker.
 *  ESC CALLS IT TOO, from anywhere on the page, unless something else took the Esc first (call
 *  `preventDefault` in your own Esc handlers, as `NeedsYou` does) or focus is in a field, menu,
 *  list or dialog (`KEEPS_ESCAPE`). So the handler receives a MouseEvent or a KeyboardEvent.
 *  THIS REPLACES BoardPage.tsx's own Esc listener (the effect on `grown` with `KEEPS_ESCAPE`):
 *  delete it, or Esc shrinks twice. Pass `() => grown && shrink(grown)`, so focus returns to the
 *  card as it does today.
   *  The frame covers only itself; a click in the app header is the host's to decide. */
  onBackgroundClick?: (e: MouseEvent | KeyboardEvent) => void
  /** THE CARD THE PERSON JUST DROPPED (owner 2026-10-05): `{ id, column }` with the item id and the
   *  column it was dropped in (that column's `key`, else its `name`). Every other card that changes
 *  column (a run moving it, a refresh
   *  reading someone else's move) glides there on its own; this one lands without flying, whenever
   *  the move reaches the board (at once if you move it optimistically, or after the write and the
   *  re-read). Set it on drop. It is spent when that card lands in that column; it re-arms only when
 *  the value changes, so leaving it set is harmless. Without `column`, the card's next column change
 *  spends it. Nothing else to do:
   *  the frame finds cards by the `data-face` / `data-open` wrapper you already draw round each one,
   *  holding its item id. Keep those wrappers the DIRECT children of a column's `children`. */
  placedByHand?: { id: string; column?: string } | null
  style?: Record<string, string | number>
}
export function BoardFrame(props: BoardFrameProps): JSX.Element
/** scrolls the card's column, then the board sideways, just enough to show the whole card with
 *  `CARD_INTO_VIEW_MARGIN` (10, CHOSEN) of air; smooth unless reduced motion. False when the element
 *  is not inside a `BoardFrame` */
export function CardIntoView(cardEl: Element | null): boolean
/** what a click may land on without counting as the board's background: buttons, links, fields,
 *  menus, lists, dialogs, and every card (`[data-board-card]`, `[data-grown]`) */
export const BOARD_INERT_SELECTOR: string
/** where Esc belongs to something else: a field being typed in (not a radio or checkbox), or
 *  anything open. The app's own rule, moved here */
export const KEEPS_ESCAPE: string
/** the travel of a card that changed column by itself: `--dur-flight` on `--ease-settle` (tokens, so
 *  reduced motion makes it instant). The cards it leaves and joins slide over the same time; a reorder
 *  within one column does not animate */
export const CARD_MOVE: { dur: string; ease: string }
export const CARD_INTO_VIEW_MARGIN: number
/** A DRAG ON THE BOARD'S AIR SCROLLS IT (owner 2026-10-06): press where there is no card or
 *  control, drag, and that column scrolls up and down; no text is selected. When the board scrolls
 *  sideways, a drag that starts mostly sideways scrolls the board sideways, and a press in the gap
 *  between columns or past the last one drags the board sideways only (owner 2026-10-12, reversing
 *  2026-10-06's "only up and down"). A drag picks ONE direction as it passes this slop and keeps it,
 *  so an up-and-down drag never drifts the board. When the board does not scroll sideways, a gap
 *  press does nothing, as before. A drag that starts inside a card still selects its text. Mouse
 *  only. The frame does this itself: the host passes nothing and must not add its own
 *  drag-to-scroll. A press that moves less than this many pixels is still a click (and reaches
 *  `onBackgroundClick`); a drag past it that scrolled is not.
 *  4, CHOSEN */
export const DRAG_SCROLL_SLOP: number
/** the board's refresh: a raised, bordered button with `RefreshMark` and "Refresh". `busy` while
 *  the read is on its way: the mark becomes the spinner and the button is disabled; the label
 *  stays. Pass the host's own loading state; never spin it on a timer */
export function RefreshButton(props: { busy?: boolean; onClick?: () => void; title?: string }): JSX.Element
/** the drawn refresh mark, 14px */
export function RefreshMark(props?: { size?: number }): JSX.Element
/** what a column can be sorted by (owner 2026-10-12), in menu order. A sort is a TEMPORARY VIEW:
 *  remembered on this computer, never written to GitHub. No sort is the value `'own'` (GitHub's
 *  order, the default); it is NOT a choice row: while sorted, the menu's last row "clear sort" clears it.
 *  `created` "created" (by `createdAt`; owner 2026-10-12, replacing "issue number", which mixes up
 *  a board spanning several repositories and has nothing for a draft), `updated` "last updated" (by
 *  `updatedAt`). A card without the time goes last. BOTH WAYS: picking the sort already on flips it, and the
 *  first pick is newest first, CHOSEN. `down`/`up` are the two directions in words */
export const COLUMN_SORTS: { key: string; label: string; down: string; up: string }[]
/** a sort value read apart. A value is a key, newest first (`'created'`), or the key and `:asc`,
 *  oldest first (`'created:asc'`). A stored `'number'` from an earlier build reads as `own`. Unknown keys read as `own`. Never build or split the string yourself */
export function ParseColumnSort(sort?: string): { key: string; asc: boolean }
/** the value a pick of `key` gives while `sort` is on: the same key flips its direction, another key
 *  starts newest first, `own` is `own`. `ColumnSortButton` already calls it before `onSort` */
export function NextColumnSort(sort: string | undefined, key: string): string
/** a NEW array in `sort` order, stable, `cards` untouched. Pass the cards in GitHub's order every
 *  time. Reads `createdAt` and `updatedAt` (GitHub's ISO times of the issue, pull request or
 *  draft; ms also accepted). `sort` is a value as `ParseColumnSort` reads it (`'created'`, `'created:asc'`); `'own'` or an unknown key returns GitHub's order. A card with no value goes last in both directions */
export function SortColumnCards<T extends { createdAt?: string | number | null; updatedAt?: string | number | null }>(cards: T[], sort?: string): T[]
/** each column's sort, remembered on this computer per board: `read(board)` gives
 *  `{ [columnKey]: sortKey }` (unknown keys dropped), `write(board, map)` stores it (`own` dropped).
 *  `board`: any stable id, e.g. the project's node id. localStorage under `COLUMN_SORT_STORE_KEY` */
export const ColumnSortStore: { read(board: string): Record<string, string>; write(board: string, map: Record<string, string>): void }
export const COLUMN_SORT_STORE_KEY: string
/** the clear-sort mark, 12px: the sort mark's three lines with a small RED cross (`--berry-600`, owner 2026-10-12) in place of its arrow.
 *  Drawn by `ColumnSortButton`'s "clear sort" row; exported for anything that must name the same action */
export function SortClearMark(): JSX.Element
/** the sort button in a column's title. The frame draws it when a column has `onSort`; draw it
 *  yourself nowhere else. The bell list's `SortMark`, no words; ON state (moss ring and wash) while
 *  sorted, tooltip naming the sort and its direction; while sorted the menu ends with a "clear sort"
 *  row under a hairline (`SortClearMark` in the dot column, so its words line up with the sort names),
 *  calling `onSort('own')`; the title never changes width; the mark's arrow points down newest first, up
 *  oldest first; a menu of `COLUMN_SORTS` whose ticked row says what picking it again does.
 *  KEYBOARD (built in): focus moves into the menu on open, to the ticked row or the first; ↑ ↓ move,
 *  Enter picks, Tab closes it and moves on, Esc closes it; after a pick or Esc focus is on the button */
export function ColumnSortButton(props: { sort?: string; onSort?: (sort: string) => void; column?: string }): JSX.Element
/** `button` 24, `menu` 216 (the width outside a column only), `drop` 4, all CHOSEN. Inside a column
 *  the open menu lies over the cards' own column, their left edge and width exactly, `drop` under the
 *  title, lifted (`--lift-3`) and edged (`--border-strong`) so it never reads as one more card */
export const COLUMN_SORT_METRICS: { button: number; menu: number; drop: number }
/** a column's count: "12", or "3 of 12" while a filter is on */
export function ColumnCount(props: { count: number; matches?: number }): JSX.Element
/** `column` 270 DERIVED (a 250px card plus the 10px well each side); `gap` 12, `pad` 18, `radius`
 *  16, `well` 10, `titleTop` 16, `titleBottom` 12, `bottom` 0 CHOSEN (`bottom`, owner 2026-10-09: a long column
 *  runs to the board's bottom edge, its bottom corners square, so its cut-off cards say it scrolls; when
 *  the board scrolls sideways, the columns STILL reach the edge and the frame's own sideways bar
 *  (`SIDEWAYS_BAR`) floats over their foot (owner 2026-10-12, reversing 2026-10-09's kept strip). The
 *  row hides the browser's bar (`data-sb-none`, `tokens/base.css`) and still scrolls natively. Never
 *  give the row a scrollbar back, and never pad under the frame for it). Every well keeps the drawn
 *  bar's 12px strip (`COLUMN_BAR.hit`) on its right whether it scrolls or not, so all cards share
 *  one width in every engine: 238 (270 less 16 each side). Do not drop the strip to win the width back: a
 *  column that starts scrolling would then narrow its cards and re-wrap their titles. THE CARDS ARE
 *  CENTRED (owner 2026-10-12): 16 either side, the strip inside the right 16. The column title
 *  follows: its name starts on the cards' left edge and its count ends on their right. Built in:
 *  never pad a column's cards or title yourself. `head` 40 CHOSEN: the column title's height; the
 *  title floats over the well's top `head` px, so the well's top padding is `head + well`. The bar
 *  starts BELOW the title, up arrow included: never under the glass */
export const BOARD_METRICS: { column: number; gap: number; pad: number; radius: number; well: number; titleTop: number; titleBottom: number; bottom: number; head: number }
/** @deprecated no longer drawn (owner 2026-10-12): the title is frosted glass now and needs no
 *  shadow. Kept so an import does not break; draw nothing with it */
export const BOARD_STUCK_SHADOW: string
/** the column title's frosted glass (owner 2026-10-12): `fill` the column's colour at 74%, `blur`
 *  10px; both CHOSEN. Over an empty column it is the column's colour exactly */
export const COLUMN_GLASS: { fill: string; blur: string }
/** the board's sideways bar, drawn by the frame over the columns' foot (owner 2026-10-12): a browser
 *  bar cannot overlap content. All CHOSEN to match the system bar: `hit` 12 (also each end arrow's
 *  square), `rest` 4, `near` 7, `inset` 2, `min` 32 (shortest thumb), `flash` 900ms, `step` 40px per
 *  arrow press, `hold` 350 and `repeat` 40ms while an arrow is held. Hidden at rest, shown while the
 *  pointer is over the columns; near the bottom or while dragged it widens and shows its two end
 *  arrows, as the vertical bars do. A press on the track beside the thumb does NOTHING (owner
 *  2026-10-12). Only the picture is drawn: scrolling stays the browser's. Built in: pass nothing */
export const SIDEWAYS_BAR: { hit: number; rest: number; near: number; inset: number; min: number; flash: number; step: number; hold: number; repeat: number }
/** a column's bar, drawn by the frame on each column's right edge (owner 2026-10-14,
 *  `ideas/kn-code-column-bar.html` option C): the same in every engine, Firefox included. Always
 *  shown: `rest` 4px while the pointer is elsewhere; while it is ANYWHERE in the column, `near` 7px
 *  with a wash and both end arrows (with the browser's bar the arrows waited for its strip and
 *  flashed as the pointer crossed it). `hit` 12 (the strip and each arrow's square), `inset` 2,
 *  `min` 32, `step` 40, `hold` 350, `repeat` 40: CHOSEN, the sideways bar's. `foot` 12 DERIVED:
 *  `SIDEWAYS_BAR.hit`, so the down arrow never lies under the sideways bar. A wheel on the strip
 *  scrolls the column. Only the picture is drawn: scrolling stays the browser's. Built in: pass nothing */
export const COLUMN_BAR: { hit: number; rest: number; near: number; inset: number; min: number; step: number; hold: number; repeat: number; foot: number }
