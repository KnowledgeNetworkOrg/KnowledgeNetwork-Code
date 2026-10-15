import type { ReactNode } from 'react'

/**
 * The board's waiting and empty states (owner 2026-10-04): an empty column's line, the board while
 * GitHub is first read, and a card waiting for GitHub to confirm a move.
 *
 * WHAT THE HOST MUST DO
 * - FIRST READ: show `BoardLoading` above the columns and two or three `CardPlaceholder`s in each
 *   column, under the real column headers. Swap all of them for cards in one go when the read
 *   ends; never stream cards in one by one (the columns would jump). A read that fails is a
 *   `Notice` tone `danger` in their place, not an endless placeholder.
 * - EMPTY COLUMN: render `EmptyColumn` instead of nothing. While a card is dragged over it,
 *   pass the `CardDropLine` as its child so the drop lands like any other gap. IT PICKS ITS OWN LINE
 *   (owner 2026-10-15) from `EMPTY_COLUMN_LINES`, none naming a column, since the user names the
 *   columns: never pass words of your own, and never word a line from the column's name or role.
 *   The line is picked when it mounts and kept while the column stays empty; adjacent empty columns
 *   get different lines. `role` is accepted and no longer read; you may stop passing it.
 * - AFTER A DROP: move the card at once, and put `SavingLine` in its footer until GitHub confirms.
 *   On failure put the card back, then show `SaveFailedNotice`. Do not fade or disable the card
 *   while it saves.
 */
export function EmptyColumn(props: { /** @deprecated (owner 2026-10-15): no longer read */ role?: string; children?: ReactNode }): JSX.Element
/** the lines an empty column says, one picked per empty column (owner 2026-10-15). None names a
 *  column or a role. CHOSEN wording. FIVE, AND THE COUNT MUST STAY ODD: under StrictMode the pick runs
 *  twice, stepping by 2, and only an odd count still reaches every line with neighbours differing */
export const EMPTY_COLUMN_LINES: string[]
/** @deprecated (owner 2026-10-15): no longer drawn; the role words named columns the user may have
 *  renamed. Use nothing: `EmptyColumn` picks from `EMPTY_COLUMN_LINES` */
export const EMPTY_COLUMN_WORDS: Record<string, string>
/** 96 — an empty column's minimum height, about one card, so a drag can land. CHOSEN */
export const EMPTY_COLUMN_MIN: number
/** a still card-shaped placeholder: number bar plus `lines` title bars (default 2) */
export function CardPlaceholder(props: { lines?: number }): JSX.Element
/** "Reading the board from GitHub…" with the system's spinner, above the columns */
export function BoardLoading(props: { children?: ReactNode }): JSX.Element
/** "saving…" with a small spinner, in a card's footer while GitHub confirms a move */
export function SavingLine(props: { children?: ReactNode }): JSX.Element
/** the pieces as one object, under the file's name: the same function objects */
export interface BoardStatesApi {
  EmptyColumn: typeof EmptyColumn
  CardPlaceholder: typeof CardPlaceholder
  BoardLoading: typeof BoardLoading
  SavingLine: typeof SavingLine
  LINES: typeof EMPTY_COLUMN_LINES
  WORDS: typeof EMPTY_COLUMN_WORDS
  MIN: typeof EMPTY_COLUMN_MIN
}
export const BoardStates: BoardStatesApi
