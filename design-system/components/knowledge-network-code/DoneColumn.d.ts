import type { ReactNode } from 'react'

/**
 * The Done column (owner 2026-10-12, `ideas/kn-code-redesign.html` section 5): done cards grouped
 * by when the issue was closed, newest first. "Not closed yet" and "This week" are open; "This week"
 * at the top draws no head, so its first card lines up with the other columns' first cards; older
 * groups are folded to a name and a count. At the foot, "Search all N done cards" searches the
 * column's cards and GitHub's archive.
 *
 * A GITHUB PROJECT MAY RENAME ITS DONE COLUMN, OR NOT HAVE ONE. So nothing here reads a column's
 * name. `ColumnRoles` says which column plays Done; this component only draws it.
 *
 * WHAT THE HOST MUST DO
 * - FIND THE DONE COLUMN BY ROLE. `roles = ColumnRoles(columns)`, from the columns as GitHub gives
 *   them. Pass `DoneColumn` as the `children` of the column whose role is 'done', even when it has
 *   no cards (it draws its own empty state). Every other column is unchanged.
 * - NO DONE-ROLE COLUMN: ADD OUR OWN (owner 2026-10-12, option A). When `NeedsOwnDone(roles)`,
 *   append a column at the END of the board with key `OWN_DONE_COLUMN.key`, `name={<OwnDoneName />}`
 *   ("Done" and a ? whose tooltip says it is not a column on GitHub) and `<DoneColumn …/>`. Its cards are the board's CLOSED issues and pull requests, taken OUT of
 *   the GitHub columns they sit in (and out of those columns' counts), so no card shows twice. Its
 *   role is 'done' for `CardDropVerdict`. Drop a card into it: close the issue, leave its Status
 *   field alone. Drag one out to column X: reopen it and set its Status to X. Compute `roles`
 *   BEFORE taking the closed cards out, or a column of closed cards loses its role.
 * - PASS `closedAt` on every card: GitHub's own (the issue's or pull request's), unchanged. An open
 *   card in the Done column has none and goes under "Not closed yet".
 * - NO SORT ON THE DONE COLUMN. Omit `sort` and `onSort` on the done-role column: its order is the
 *   close date, inside each group. Every other column keeps its sort.
 * - THE KEYBOARD: build the Done column's `CardFocusMove` column from
 *   `DoneVisibleCards(DoneGroups(cards, now), open)`, so arrows skip folded groups. To know `open`,
 *   pass `open` and `onOpenChange` and keep the map yourself (in memory; not remembered).
 * - A DRAG OVER IT: pass the `CardDropLine` as `dropLine`; it shows in "This week", where a card
 *   closed now will land.
 * - SEARCH AND THE ARCHIVE (owner 2026-10-12): `onSearchOpen` fires when the search opens. Read the
 *   project's ARCHIVED items then (not before), and pass the closed ones as `archived`, with
 *   `archivedState` 'loading' while reading and 'failed' if it fails. `archivedCount` (the number
 *   the board header already shows) goes into the foot's "Search all N done cards".
 */
export interface DoneCard {
  itemId?: string
  number: number
  title?: string
  /** GitHub's: OPEN / CLOSED / MERGED */
  state?: string | null
  /** GitHub's ISO time (or ms) the issue or pull request closed */
  closedAt?: string | number | null
  labels?: (string | { name: string; color?: string })[]
}
export interface DoneGroup<T = DoneCard> {
  /** 'notClosed', 'week', 'lastWeek', 'm-YYYY-MM' or 'earlier' */
  key: string
  /** "Not closed yet", "This week", "Last week", "September" ("December 2025" in another year), "Earlier" */
  label: string
  /** open by default: "Not closed yet" and "This week"; if neither exists, the first group */
  open: boolean
  /** newest closed first; "Not closed yet" keeps the order given */
  cards: T[]
}
export interface DoneColumnProps<T extends DoneCard = DoneCard> {
  /** the column's cards, any order */
  cards: T[]
  /** draws one card: the host's `IssueCard done={…}`, with its key, click, double-click and drag */
  renderCard: (card: T) => ReactNode
  /** now, ms; defaults to the clock. Pass it where the groups must not change under a test */
  now?: number
  /** group key → open; omitted keys take the group's default. Pass it to keep the map yourself;
   *  `onOpenChange` alone just reports changes (the column still folds on its own) */
  open?: Record<string, boolean>
  onOpenChange?: (open: Record<string, boolean>) => void
  /** `CardDropLine` while a card is dragged over the column */
  dropLine?: ReactNode
  /** the project's archived done items, read when the search opens. An item also on the board
   *  (same `repository` and `number`) is shown once, as the board's card */
  archived?: { number: number; title: string; url: string; repository?: string; labels?: DoneCard['labels'] }[]
  /** how many archived items the project has (the board header's count) */
  archivedCount?: number
  archivedState?: 'loading' | 'failed'
  /** the search opened: read the archive now */
  onSearchOpen?: () => void
}
export function DoneColumn<T extends DoneCard>(props: DoneColumnProps<T>): JSX.Element
/** the groups, newest first, empty ones left out (see `DoneGroup`) */
export function DoneGroups<T extends DoneCard>(cards: T[], now?: number): DoneGroup<T>[]
/** the cards of every open group, in order: the Done column's `CardFocusMove` column */
export function DoneVisibleCards<T extends DoneCard>(groups: DoneGroup<T>[], open?: Record<string, boolean>): T[]
/** the search's rule: "218" or "#218" matches numbers that start with it; words must all appear in
 *  the title or a label, any case; an empty query matches all */
export function DoneSearchHit(card: { number?: number; title?: string; labels?: DoneCard['labels'] }, query: string): boolean
/** our own Done column's title: "Done" and a ? (a drawn mark in a ring, quiet ink) whose tooltip is `OWN_DONE_WORDS`.
 *  Pass it as that column's `name` (owner 2026-10-12: a mark in the title, not a note in the column) */
export function OwnDoneName(): JSX.Element
/** does group `i` draw without its head? Only "This week", open, at index 0 (owner 2026-10-12:
 *  its cards then start level with the other columns'). `open` defaults to the group's own */
export function DoneGroupBare(group: DoneGroup<any>, i: number, open?: boolean): boolean
/** true when no column has the done role: add `OWN_DONE_COLUMN` */
export function NeedsOwnDone(roles: string[]): boolean
/** an archived done item in the search results: the done face, "archived", a link to GitHub */
export function ArchivedDoneCard(props: { number: number; title: string; url: string }): JSX.Element
/** our own Done column's key ('kn:own-done', never a GitHub name) and title ("Done") */
export const OWN_DONE_COLUMN: { key: string; name: string }
/** the ?'s tooltip: "Not a column on GitHub: this board's closed issues. Dropping a card here closes it." */
export const OWN_DONE_WORDS: string
/** 1: a week starts on Monday, local time. CHOSEN */
export const DONE_WEEK_START: number
/** 12: months (this one included) with a group of their own before "Earlier". CHOSEN */
export const DONE_MONTHS: number
/** the pieces as one object: the same function objects */
export const DoneColumnParts: {
  DoneColumn: typeof DoneColumn
  groups: typeof DoneGroups
  visible: typeof DoneVisibleCards
  hit: typeof DoneSearchHit
  bare: typeof DoneGroupBare
  needsOwn: typeof NeedsOwnDone
  ArchivedDoneCard: typeof ArchivedDoneCard
  OwnDoneName: typeof OwnDoneName
  OWN: typeof OWN_DONE_COLUMN
  OWN_WORDS: typeof OWN_DONE_WORDS
  WEEK_START: typeof DONE_WEEK_START
  MONTHS: typeof DONE_MONTHS
}
