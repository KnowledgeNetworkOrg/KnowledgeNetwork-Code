/**
 * The filter row, on its own line under the board's title (owner 2026-10-05, `ideas/kn-code-redesign.html`
 * section 6): search, "has a run", "needs me", and menus for label, assignee and priority.
 *
 * WHAT THE HOST MUST DO
 * - PUT IT IN `BoardFrame`'s `filters`, never in `tools` beside Refresh.
 * - HOLD THE FILTER (`value`, starting at `EMPTY_FILTER`) and pass `onChange`. NEVER STORE IT
 *   (owner 2026-10-05): a reload starts with no filter, because a forgotten filter hides cards.
 * - PASS `IssueCard`'s `filter` AS `CardFilterProp(FilterCard(card, run), filter)` TO EVERY CARD,
 *   with the app's own `BoardCard` and `run = CardRunOf(card, runs)`. Never build the fields or
 *   compare them yourself: a miss fades, a hit keeps full strength (`IssueCard.d.ts`, option B). A grown card
 *   is never faded: it was picked.
 * - OFFER WHAT THE BOARD HAS: `options = FilterOptions(cards.map((c) => FilterCard(c, CardRunOf(c, runs))))`.
 * - THE DATA IS ALL THERE: search, label, assignee and priority read `BoardCard` (`fetchBoard()`);
 *   "has a run" and "needs me" read the runs the board already polls (`fetchRuns()`). A menu with nothing to offer
 *   is not drawn.
 * - WHEN NOTHING MATCHES, show `NoMatchNote query={FilterWords(filter)}` in `BoardFrame`'s
 *   `notice`, with `onClear` setting `EMPTY_FILTER`. Its sentence ("looks in titles and labels")
 *   is true of `BoardFilterHit`.
 * - WHILE A FILTER IS ON, pass each column's `matches` to `BoardFrame` (the count reads "3 of 12").
 */
export interface BoardFilter {
  query: string
  hasRun: boolean
  needsMe: boolean
  labels: string[]
  assignees: string[]
  priorities: string[]
}
/** the fields a match reads. `runState` is `CardRunState(run)`, null for no run */
export interface FilterableCard {
  title?: string
  labels?: string[]
  assignees?: string[]
  priority?: string | null
  runState?: string | null
  /** what "needs me" reads: the bell's own answer (`FilterCard` sets it). Without it, `runState`
   *  is checked against `NEEDS_YOU_STATES` */
  needsMe?: boolean
}
/** the app's `BoardCard` and its run (`CardRunOf`) → the fields a match reads */
export function FilterCard(card: { title?: string; /** GitHub's `{ name, color }` or bare names; the filter reads names only */ labels?: Array<string | { name: string; color?: string | null }>; assignees?: string[]; priority?: string | null }, run?: unknown): FilterableCard
export function FilterRow(props: {
  value?: BoardFilter
  onChange?: (next: BoardFilter) => void
  options?: { labels?: string[]; assignees?: string[]; priorities?: string[] }
}): JSX.Element
export const EMPTY_FILTER: BoardFilter
export function FilterIsOn(filter?: BoardFilter): boolean
/** the search looks in the title and labels; within a menu any picked value matches, across parts
 *  all must. True when no filter is on */
export function BoardFilterHit(card: FilterableCard, filter?: BoardFilter): boolean
/** `IssueCard`'s `filter` prop: undefined with no filter on, else `{ query, hit }` */
export function CardFilterProp(card: FilterableCard, filter?: BoardFilter): { query: string; hit: boolean } | undefined
/** the filter in words for `NoMatchNote`: the search text, else "has a run, needs me, P1, bug" */
export function FilterWords(filter?: BoardFilter): string
/** every label, assignee and priority on the cards, once each, in natural order */
export function FilterOptions(cards: FilterableCard[]): { labels: string[]; assignees: string[]; priorities: string[] }
/** `search` 210, `menu` 220, `menuMaxH` 280 — CHOSEN */
export const FILTER_METRICS: { search: number; menu: number; menuMaxH: number }
/** the pure parts as one object: the same function objects */
export interface BoardFiltersApi {
  hit: typeof BoardFilterHit
  isOn: typeof FilterIsOn
  prop: typeof CardFilterProp
  words: typeof FilterWords
  options: typeof FilterOptions
  EMPTY: typeof EMPTY_FILTER
}
export const BoardFilters: BoardFiltersApi
