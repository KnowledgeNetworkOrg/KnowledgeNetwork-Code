/**
 * The card's own text in the popup, in sections that fold (owner 2026-10-04, option C of
 * `ideas/card-body-rig.html`). Shown when the pipeline's card stop is selected. Text before the first
 * heading is always open with no row. Each heading is a row: caret, heading, its first line while
 * closed, its size on the right ("4 steps", "3 files", "0 of 5 checked"). The first section starts
 * open, the rest closed; "Open all" / "Close all" appears from two sections up. A card with no
 * headings is one open block. Which sections are open is NOT remembered: each opening of the
 * popup starts with the first open.
 *
 * WHAT THE HOST MUST DO
 * - Pass the issue body as GitHub stores it, unrendered markdown, in `markdown`. Do not render it
 *   to HTML first, and do not strip the headings: the headings ARE the folds.
 * - Mount one per card, keyed by the card's number, so opening a different card starts fresh.
 * - THE DONE-WHEN LIST LIVES IN THE SIDE COLUMN (owner 2026-10-04), not here: put
 *   `<CardChecklist items={CardDoneWhen(body)} />` in `CardPopup`'s `aside` and pass
 *   `omitDoneWhen` here, so the list shows once, from every stop. A card with no "Done when"
 *   heading keeps everything in the body and the side column shows no list.
 */
export interface CardBodyProps {
  /** the issue body, GitHub markdown */
  markdown: string
  /** the small label above it; default "the card, as written on GitHub" */
  label?: string
  /** skip the "Done when" section: it is drawn in the side column by `CardChecklist` instead */
  omitDoneWhen?: boolean
}
export function CardBody(props: CardBodyProps): JSX.Element

export interface CardBodyBlock {
  t: 'p' | 'ul' | 'ol' | 'check' | 'code'
  text?: string
  items?: Array<string | { done: boolean; text: string }>
  lines?: string[]
}
/** markdown → { intro, sections }. What `CardBody` draws; exported for a host that needs the same
 *  split, such as a count of unchecked boxes */
export function ParseCardBody(markdown: string): { intro: CardBodyBlock[]; sections: Array<{ heading: string; blocks: CardBodyBlock[] }> }
/** a section's size in words: "0 of 5 checked", "4 steps", "3 files", "2 items", "with code", or "" */
export function CardSectionSize(blocks: CardBodyBlock[]): string
/** `indent` 24, DERIVED: the 14px caret column (`caretCol`) plus the row's 10px gap, so text starts
 *  under the heading. `rowPad` 11, CHOSEN */
/** the side column's checklist: read-only, with "1 of 3" beside its label. Nothing when `items` is
 *  empty. It shows what GitHub has; ticking from the popup is not designed (owner 2026-10-04) */
export function CardChecklist(props: { items: Array<{ done: boolean; text: string }>; label?: string }): JSX.Element | null
/** the checkboxes under the card's "Done when" heading (case-insensitive, trailing colon allowed),
 *  or [] */
export function CardDoneWhen(markdown: string): Array<{ done: boolean; text: string }>
/** 'done when' — the heading `CardDoneWhen` and `omitDoneWhen` look for */
export const DONE_WHEN_HEADING: string
export const CARD_BODY: { indent: number; rowPad: number; caretCol: number }
