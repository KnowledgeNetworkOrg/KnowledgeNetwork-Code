/**
 * The card's own text in the popup, in sections that fold (owner 2026-10-04, option C of
 * `ideas/card-body-rig.html`). Shown when the pipeline's card stop is selected. Text before the first
 * heading is always open with no row. Each heading is a row: caret, heading, its first line while
 * closed, its size on the right ("4 steps", "3 files", "0 of 5 checked"). The first section starts
 * open, the rest closed; "Open all" / "Close all" appears from two sections up. A card with no
 * headings is one open block. The highest heading level used is the folds; a deeper heading is a
 * fold INSIDE the section above it (owner 2026-10-06: "## What to build" over ten "###" parts had
 * shown empty, with its parts as its siblings). Tables draw as tables. Which sections are open is NOT remembered: each opening of the
 * popup starts with the first open.
 *
 * WHAT THE HOST MUST DO
 * - Pass the issue body as GitHub stores it, unrendered markdown, in `markdown`. Do not render it
 *   to HTML first, and do not strip the headings: the headings ARE the folds. Do not strip the
 *   opening "> " note either (owner 2026-10-06): it draws as a quiet quote, and links in it work.
 * - IT FILLS ITS COLUMN (owner 2026-10-06): no measure of its own. The popup's width
 *   (`CARD_POPUP_MAX_WIDTH`, 920) is the reading width. Do not wrap it in a max-width box.
 * - Mount one per card, keyed by the card's number, so opening a different card starts fresh.
 * - THE TEXT IS EXACTLY AS WRITTEN (owner 2026-10-06, reversing 2026-10-04): every section stays
 *   where its author put it, whatever it is called and however it is written, "Done when"
 *   included. Move nothing out of it into `CardPopup`'s `aside`: which section means what is each
 *   author's choice, and the popup cannot know it. `omitDoneWhen` is IGNORED (passing it changes
 *   nothing); `CardChecklist` and `CardDoneWhen` are deprecated, kept only so an old import compiles.
 */
export interface CardBodyProps {
  /** the issue body, GitHub markdown */
  markdown: string
  /** the small label above it; default "the card, as written on GitHub" */
  label?: string
  /** the card's repository, "owner/name" (owner 2026-10-06): a bare #123 in the text links to that
   *  repository's issue 123, as GitHub does. Pass it always; without it #123 stays plain text.
   *  "owner/name#123" links wherever it points, and @name links to the person, either way */
  repository?: string
  /** @deprecated IGNORED since 2026-10-06 (owner): the text is drawn exactly as written. Stop
   *  passing it, and take `CardChecklist` out of the popup's `aside` */
  omitDoneWhen?: boolean
}
export function CardBody(props: CardBodyProps): JSX.Element

export interface CardBodyBlock {
  /** 'quote' (owner 2026-10-06): a "> " block, drawn as a quiet indented note; its own `blocks`
   *  are parsed like the body's, and a heading inside a quote becomes a bold line, never a fold.
   *  'hr': a "---" rule */
  t: 'p' | 'ul' | 'ol' | 'check' | 'code' | 'quote' | 'table' | 'hr'
  /** 'quote': the name of a GitHub alert ("Note", "Warning"…), from a first line "[!NOTE]" */
  alert?: string
  /** 'ol': the number its first point carries in the markdown ("3." starts at 3) */
  start?: number
  blocks?: CardBodyBlock[]
  /** 'ul' / 'ol': each item's level, 0 for a point, 1 or 2 for an indented sub-point (owner
   *  2026-10-06). Sub-points are drawn indented with a hollow bullet and are not counted in a size */
  depths?: number[]
  /** 'table': the header cells and the body rows, each cell raw inline markdown */
  head?: string[]
  rows?: string[][]
  text?: string
  items?: Array<string | { done: boolean; text: string }>
  lines?: string[]
}
/** markdown → { intro, sections }. What `CardBody` draws; exported for a host that needs the same
 *  split, such as a count of unchecked boxes */
export interface CardBodySection { heading: string; blocks: CardBodyBlock[]; /** the deeper headings under this one, each a fold inside it */ subs: CardBodySection[] }
export function ParseCardBody(markdown: string): { intro: CardBodyBlock[]; sections: CardBodySection[] }
/** a section's size in words: "0 of 5 checked", "4 steps", "3 files", "2 items", "a table, 3 rows", "with code", "9 parts", or "" */
export function CardSectionSize(blocks: CardBodyBlock[], subs?: CardBodySection[]): string
/** `indent` 24, DERIVED: the 14px caret column (`caretCol`) plus the row's 10px gap, so text starts
 *  under the heading. `rowPad` 11, CHOSEN */
/** @deprecated (owner 2026-10-06): not for the popup's side column; the card's text stays whole.
 *  A read-only checklist with "1 of 3" beside its label; nothing when `items` is empty */
export function CardChecklist(props: { items: Array<{ done: boolean; text: string }>; label?: string }): JSX.Element | null
/** @deprecated (owner 2026-10-06): nothing should read a section out of the card's text. The
 *  checkboxes under a "Done when" heading, or [] */
export function CardDoneWhen(markdown: string): Array<{ done: boolean; text: string }>
/** @deprecated — 'done when', the heading `CardDoneWhen` looks for */
export const DONE_WHEN_HEADING: string
/** `marker` 20, CHOSEN: a list's marker column and one sub-point level's indent */
export const CARD_BODY: { indent: number; rowPad: number; caretCol: number; marker: number }
