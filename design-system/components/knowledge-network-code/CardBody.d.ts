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
/**
 * THE ISSUE'S COMMENTS, read in the popup (owner 2026-10-12, option A of
 * `ideas/kn-code-comments-rig.html`). It sits under `CardBody` in the card stop: a hairline,
 * "comments on GitHub" and the count, then the thread OLDEST FIRST, as GitHub orders it. Five or
 * more fold their MIDDLE (owner 2026-10-15): the first, a dashed bar "N more comments", the newest two
 * (`CARD_COMMENTS_SHOWN` 3, `CARD_COMMENTS_FIRST` 1); the bar opens the middle in its place. Each comment draws
 * the author's avatar and login, an "agent" tag when `agent`, the host's `note`, the moment worded by
 * `OpenedAt` ("5 Oct, 14:20"), then its markdown through the same reader as the card (code, links,
 * #123), never folded: a heading in a comment is a bold line. A comment with no author (a deleted
 * account) reads "ghost", as GitHub shows it. Reading only: "Reply on GitHub ↗". Zero comments says
 * "No comments yet." Whether the middle is open is NOT remembered. After the bar is pressed, focus
 * moves to the first comment it revealed (the bar it replaced is gone).
 *
 * WHAT THE HOST MUST DO
 * - Render it directly after `CardBody` in the card stop's body, in the same scroller, and nowhere
 *   else: NOT in the side column (owner 2026-10-12: the side column keeps the count only, in
 *   `CardWhere`). It draws its own rule and space above; add no divider or margin.
 * - Fetch the NEWEST comments, not the oldest: GraphQL `comments(last: 100) { totalCount nodes … }`,
 *   and pass `totalCount` as `total`. When there are more than you fetched, the header counts them
 *   all and the thread ends upward in "N older comments on GitHub ↗". With `first:` a long thread
 *   would show its OLDEST comments as "the latest three", which is wrong silently.
 * - Pass the issue's comments as GitHub returns them, oldest first, each `{ id, by, at, body }`:
 *   `by` the author's login, `at` GitHub's raw `createdAt` (the component words it; never pass your
 *   own wording), `body` the UNRENDERED markdown. Do not sort, trim or render them yourself.
 * - Leave the component out while the comments are loading; an empty array means "none", and says so.
 * - `agent: true` only for a comment an agent wrote (the app knows its own bot login or its signature);
 *   `note` only when the app knows something a reader needs ("answered review, from the app" for an
 *   answer sent from `StepDetail`'s box). Leave both out otherwise.
 * - An agent's signature line ("🤖 Generated with [Claude Code](…)", the comment's whole last line)
 *   is taken off and shown as a tag after the login (`CommentSignature`). Pass the body as GitHub
 *   has it; do not strip it yourself. It also stands in for `agent` when the app cannot tell.
 * - No reply link (owner 2026-10-15): the popup footer's "GitHub ↗" opens the issue.
 * - Pass `repository` (so #123 links, as `CardBody`) and `issueUrl` (for "N older comments on GitHub ↗"). Mount it keyed
 *   by the card's number, with `CardBody`, so a different card starts with its middle folded.
 * - After posting an answer from `StepDetail`, refetch the comments so the new one appears.
 */
/** a comment's trailing signature line, taken off: `{ body, by }`, `by` the signer ("Claude Code") or null.
 *  Only a WHOLE last line: "Generated with|by [Name](url)" for any name, or plain only for a known agent
 *  (Claude Code, opencode, Codex, Copilot), so a person's "Generated by hand." stays theirs */
/** of the `CARD_COMMENTS_SHOWN` (3) a folded thread shows, how many are its FIRST comments: 1, CHOSEN
 *  (owner 2026-10-15). The rest are the newest; the middle hides behind "N more comments", which opens
 *  them in place. Four comments or fewer all show. Not when older ones were left unfetched: then the
 *  newest three show and the bar heads the thread. */
export const CARD_COMMENTS_FIRST: number
export function CommentSignature(markdown: string): { body: string; by: string | null }
export function CardComments(props: {
  comments: Array<{ id?: string | number; by?: string; at?: number | string; body?: string; agent?: boolean; note?: string }>
  /** GitHub's totalCount, when it may exceed `comments.length`; default `comments.length` */
  total?: number
  repository?: string
  issueUrl?: string
  /** how many show while the thread is folded (the first, then the newest); default `CARD_COMMENTS_SHOWN` */
  shown?: number
}): JSX.Element
/** 3, CHOSEN (owner 2026-10-12): the latest exchange without burying the issue's own text */
export const CARD_COMMENTS_SHOWN: number
/** `marker` 20, CHOSEN: a list's marker column and one sub-point level's indent */
export const CARD_BODY: { indent: number; rowPad: number; caretCol: number; marker: number }
