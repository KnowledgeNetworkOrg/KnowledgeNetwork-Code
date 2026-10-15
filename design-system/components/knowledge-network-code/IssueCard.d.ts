import type { ReactNode } from 'react'
import type { StepState } from './StepStrip'

/**
 * A card on the board, at the balanced level (C2, owner 2026-10-03): number and status (the run's
 * chip, or "blocked" with a stop sign — no count, owner 2026-10-04), title, then (owner 2026-10-04) priority / size chips as the card's last row, its footer; a card with a run adds its `StepStrip` and
 * one line. Everything else is a click away (`GrownCard`, then `CardPopup`).
 *
 * WHAT THE HOST MUST DO
 * - Keep GitHub's order inside a column (owner, 2026-10-03), unless the person has sorted that
 *   column (owner 2026-10-12): then draw it through `SortColumnCards` (BoardFrame.d.ts), as a view
 *   only. The card does not sort itself.
 * - While a card is selected, pass every OTHER card its `relation` to it: `blocks`, `waits` or
 *   `unrelated`. A blocker that is DONE is `unrelated` (owner 2026-10-04): it fades with the rest
 *   and gets no line and no arrow. The card writes no words about the relation (owner
 *   2026-10-04): the arrows say who blocks whom. A card that `waits` is drawn greyed and
 *   wears the blocked pill — that IS the blocked look, there is no separate prop.
 * - Draw the arrows between cards yourself, one style, solid `--text-2`, pointing at the card that
 *   waits; none for a done blocker. On each side of the selected card, spread the arrow
 *   ends down its edge in the order of the cards they lead to, so none cross.
 * - When a related card is scrolled out of its column, stand a tab in for it at the column's foot
 *   ("↓ #81 below · waits on #78") and point the arrow there.
 * - `run.line` is where the run is or why it stopped, in words — never a raw status code, and
 *   never a list joined by middle dots (owner 2026-10-04). A running run says who, then what:
 *   `agent + ': ' + (STEP_VERB[step] ?? step)` — "claude: implementing". Do not put the elapsed time in it: pass `startedAt` and the card
 *   ticks it at the line's right end.
 * - Pass `lastActivityAt` ONLY IF THE RUN CARRIES IT. The card stops the sweep and the clock and
 *   says "quiet for Nm" once nothing has happened for `QUIET_AFTER_MS`. Today the app's `Run` has no
 *   such field, and the board opens no event stream per card (one per open transcript only), so
 *   leave it out: no card is ever called quiet, which is safe. (Checked 2026-10-05 against
 *   `api/runs.ts` at `7ea2eda`; turning it on needs a server field; the owner chose to leave it out for now, 2026-10-05.)
 */
export interface IssueCardRun {
  /** decides the chip: running pond, asks ("needs answer") acorn, failed berry, ready moss */
  state: 'running' | 'asks' | 'failed' | 'ready' | 'none'
  /** the chip's word when it should not be the state's ("PR #239") */
  label?: string
  /** every step, in order, for the strip */
  steps?: Array<StepState | { name?: string; state: StepState }>
  /** one line, in words: "claude: implementing", "failed at plan: git could not ask for a password". No middle dots.
   *  On a board card, cut to `RUN_LINE_MAX` (2) lines with …; the whole line is its tooltip when a string */
  line?: ReactNode
  /** epoch ms the run started. A running run with it shows a ticking clock at the right end of `line` */
  startedAt?: number
  /** epoch ms of the run's last activity (a tool call, a line of output). Without it the run is
   *  never called quiet — pass it, or a hung run will keep moving */
  lastActivityAt?: number
  /** override `QUIET_AFTER_MS` for this run */
  quietAfterMs?: number
}
export interface IssueCardProps {
  /** leave out (or null) for a DRAFT: the card prints "draft" where the number goes (`CardNumber`).
   *  Never pass 0 or '' to mean "no number" yourself */
  number?: number | null
  /** the card's repository, PASSED EXACTLY WHEN AND AS the grown card's `repository` is (owner
   *  2026-10-12): `RepoLabels(everyRepoOnTheBoard)[thisRepo]` on a board of several repositories,
   *  left out on a board of one. Nothing is drawn from it here: it tells a double-click which card
   *  it began on, so two repositories' #12 never open each other. Two different values for one card
   *  make a double-click across its face and grown card open nothing */
  repository?: string
  title: ReactNode
  /** "P0".."P3", as GitHub has it. Acorn chip */
  priority?: string
  /** "S", "M", "L", as GitHub has it. Pond chip; the chip spells it out ("medium") */
  size?: string
  /** a card with no run passes nothing */
  run?: IssueCardRun
  /** true while any OPEN card blocks this one (done blockers do not count). Shows "blocked" with a
   *  stop sign as the card's status. No count, and the face says nothing about cards this one
   *  blocks: the grown card lists both. A card that `waits` on the selected card is blocked
   *  whether or not this is passed */
  blocked?: boolean
  /** how this card stands to the SELECTED card. Default `none` (nothing selected) */
  relation?: 'none' | 'selected' | 'blocks' | 'waits' | 'unrelated'
  /** WHILE A FILTER IS ON (owner 2026-10-04, option B): pass it to EVERY card on the board. A match
   *  keeps full strength and its title's matching words are highlighted (`MatchTitle`); a miss fades
   *  to `CARD_RELATION.unrelatedOpacity`. `hit` defaults to "the title contains `query`" (case-
   *  insensitive); pass `hit` yourself when the filter matches labels or the body too. A miss with a
   *  selection relation still draws that relation (a waiting card is greyed AND faded). Omit when no
   *  filter is on: then nothing fades */
  filter?: { query?: string; hit?: boolean }
  /** WAITING FOR GITHUB after a move (owner 2026-10-04): "saving…" at the footer's right until
   *  GitHub confirms. The card stays at full strength and stays clickable. On failure the host puts
   *  it back and shows `SaveFailedNotice` (`BoardStates.d.ts` has the sequence) */
  saving?: boolean
  /** THE ISSUE IS CLOSED (owner 2026-10-04, option B3): on the board the card is COMPACT, its dot
   *  (hollow), number and a `DONE_TITLE_LINES`-line title in the softer ink, with no chips, strip or
   *  run line. `run` is ignored.
   *  DONE MEANS THE ISSUE IS CLOSED, NOT WHICH COLUMN IT IS IN (owner 2026-10-04). Read GitHub's issue
   *  `state === 'closed'`; never a column's name, which a project can rename or not have. A closed
   *  issue is done wherever it sits; an open one is never done, even in a column called "Done". Which
   *  column gets the Done column's layout is the board's question (column roles), not this prop's. The grown card and the
   *  popup take the same quiet ink (`GrownCard`'s `done`, `CardPopup`'s `done`), never a tint */
  done?: boolean
  /** BLOCKERS THAT REOPENED WHILE THIS CARD RAN (owner 2026-10-04): their numbers. With a `run`, one
   *  acorn line, "#77 reopened while this ran." The run is not stopped. Without a run the card is
   *  simply blocked again (`blocked`) and this is not drawn */
  reopened?: number[]
  /** ROVING FOCUS on the board: 0 for the one card in the tab order, -1 for the rest. Default 0.
   *  See `CardFocusMove` in BoardDrag.d.ts */
  tabIndex?: number
  /** clicking a card grows it. A card with this LIGHTS on hover and keyboard focus (one face step,
   *  edge to --border-strong); without it the card is inert and does not light. A click that ends
   *  a text selection inside the card does NOT call it: the card's text can be selected and copied
   *  (owner 2026-10-05). Enter and Space always call it */
  onClick?: (e: unknown) => void
  /** A DOUBLE-CLICK OPENS THE CARD (owner 2026-10-09), on the face or the grown card alike. Pass the
   *  same open the grown card's `onOpen` calls, and make it leave the card GROWN (set the grown
   *  number, then open the popup): the first click of the double-click has already grown this card,
   *  or shrunk it if it was grown. It fires once, and only for the card the double-click began on:
   *  if the first click moved the cards and the second lands on another card, nothing opens. The
   *  second press selects no word. Clicks past the second do nothing */
  onOpen?: (e: unknown) => void
  style?: Record<string, string | number>
}
export function IssueCard(props: IssueCardProps): JSX.Element
/** 3 — a board card's title stops here with …; a cut title shows whole on hover (measured). The
 *  grown card shows it in full. CHOSEN (owner 2026-10-04) */
export const TITLE_LINE_MAX: number
/** THE APP'S RUN → THE CARD'S (2026-10-04), so the face, grown card and popup map it ONE way. For
 *  Knowledge Network Code's `Run` (api/runs.ts). Working/Queued → 'running'; current step a Person's
 *  → 'asks'; Failed/Interrupted → 'failed' (the run stopped short, whatever the cause); Finished → 'ready' (a finished run without a pull
 *  request is still the person's to judge); Cancelled or none → null (draw no run). A Queued run's
 *  line is "waiting to start": that wording is the host's */
export function CardRunState(run: { state: string; currentPosition?: number | null; steps?: { state: string; performer?: string }[] } | null): 'running' | 'asks' | 'failed' | 'ready' | null
/** one step, as the app itself means it: Succeeded → 'done'; FixRequested → 'fix' (acorn: it found
 *  a fault and the run moved on); Running → 'running' (a Person's → 'asks'); Failed → 'failed';
 *  Interrupted and Cancelled → 'cancelled' (neutral: neither says the work is wrong); Waiting →
 *  'skipped' once the run has ended unfinished, else 'next'. Keys of `STEP_PAINT` */
export function CardStepState(runState: string, step: { state: string; performer?: string }): 'done' | 'fix' | 'running' | 'asks' | 'failed' | 'cancelled' | 'skipped' | 'next'
/** the run a card draws: of the app's runs, the newest by `startedAt` with this card's `repository`
 *  and `cardNumber` that is not Cancelled; null for none, for a draft, and for a card whose
 *  `repository` is null (as `runsFor` gives it `[]`). It IS the app's
 *  `shownRun(runsFor(card, runs))`: replace those two with it. Pass its result to the card's `run`
 *  mapping, `FilterCard` and the bell; never choose a card's run yourself */
export function CardRunOf(card: { number?: number | null; repository?: string | null }, runs: unknown[]): any | null
/** the acorn line "#77 reopened while this ran.", drawn by `IssueCard` and `GrownCard` from `reopened` */
export function ReopenedLine(props: { numbers: number[] }): JSX.Element | null
/** 1 — a done card's title on the board stops at one line. CHOSEN (owner 2026-10-04, B3) */
export const DONE_TITLE_LINES: number
/** the line above the board when a filter matches NOTHING: "No cards match “xyz”." and a clear
 *  filter pill. Every card has faded under the filter, so without it the board looks broken.
 *
 *  WHAT THE HOST MUST DO: show it only while a filter is on AND no card matches; place it above
 *  the columns, under the filter box; `onClear` empties the filter. If your filter searches more
 *  than titles and labels, the second sentence is wrong: say so in an addendum before porting. */
export function NoMatchNote(props: { query: string; onClear?: () => void }): JSX.Element
/** WHO IT IS ASSIGNED TO, WITHOUT TEXT (owner 2026-10-05): one GitHub avatar per assignee, 20px
 *  circles, the login as tooltip and alt; the row reads "assigned to …" to assistive tech. A broken
 *  image shows the person mark. ONLY on the expanded card: `GrownCard` and the popup's `CardWhere`
 *  draw it from their `assignees` prop (logins). Never on the board face. `avatars` maps a login
 *  to an image URL when the host has one; otherwise `AssigneeAvatarUrl(login)` is used.
 *  `max` (owner 2026-10-10): draw at most that many avatars, then a "+N" pill whose tooltip lists the
 *  rest; the group label still names everyone. Absent = all, wrapping (the popup's side column).
 *  `GrownCard` passes `ASSIGNEE_MAX` itself; its host passes nothing extra */
export function CardAssignees(props: { names?: string[]; avatars?: Record<string, string>; max?: number }): JSX.Element | null
/** 3, CHOSEN (owner 2026-10-10): the most avatars a grown card's top row draws before "+N". With
 *  4 or more uncapped, the row was wider than a narrow card and minimize spilled out (KC-019's report) */
export const ASSIGNEE_MAX: number
/** GitHub's avatar for a login, at twice `ASSIGNEE_AVATAR` for sharp circles */
export function AssigneeAvatarUrl(login: string): string
/** 20 — an avatar's diameter. CHOSEN: one line of the card's 12px meta text with its air */
export const ASSIGNEE_AVATAR: number
/** the drawn person mark, 12px, `currentColor` */
export function PersonMark(props?: { size?: number }): JSX.Element
/** does this card match the filter? `filter.hit` if given, else the title contains `filter.query`.
 *  True when there is no filter. What `IssueCard` itself uses to decide the fade */
export function CardFilterHit(title: unknown, filter?: { query?: string; hit?: boolean }): boolean

/** @deprecated (owner 2026-10-04: the card uses the system's buttons). Use `PillButton`: a card's
 *  text actions are pills, lower case — `quiet` for plain ("change…", "run again"), `primary` for
 *  the one move forward ("▶ run", "merge PR #239", "send answer"), `danger` for "cancel run" and
 *  "discard". This name forwards `kind` plain → quiet, primary → primary, stop → danger. */
export function CardButton(props: { kind?: 'plain' | 'primary' | 'stop'; onClick?: () => void; disabled?: boolean; title?: string; glyph?: string; children?: ReactNode }): JSX.Element
/** @deprecated use `IconButton` at `size={24}`: the card's corner mark (`MinimizeMark`; owner
 *  2026-10-09, open went back to the foot as a pill) is an icon button. This name forwards; a ✕ child becomes the drawn `CloseMark`. */
export function CardSquare(props: { title: string; onClick?: () => void; children?: ReactNode }): JSX.Element
/** the card's number as printed: "#262", or "draft" (italic, UI font) when `number` is absent or
 *  null (owner 2026-10-05). Drawn by `IssueCard`, `GrownCard` and `CardPopup`; use it anywhere else
 *  a card's number is printed, never `'#' + number` */
export function CardNumber(props: { number?: number | null }): JSX.Element
/** a text link inside a card (Change…); underlined when lit, colour unchanged */
export function CardLink(props: { onClick?: () => void; children?: ReactNode; style?: Record<string, string | number> }): JSX.Element
/** the dot before the number: the card's GROUP as a traffic light, three colours. Green = going
 *  (running); amber = your turn (asks, ready); red = stopped (failed, blocked); hollow ring = not
 *  started. Pass the STATE; the dot maps it through `STATUS_GROUP`. Drawn by `IssueCard` and
 *  `GrownCard` themselves; export for other places that name a card */
export function StatusDot(props: { state?: IssueCardRun['state'] | 'blocked'; title?: string }): JSX.Element
/** the selected card: a bark ring (`ring`, `--border-frame`) plus a soft halo and `--lift-2`
 *  (`shadow`, the whole box-shadow; owner 2026-10-05: raised off the board, so a card picked from
 *  the bell is easy to find). NOT pond: pond means running in this app. Use `shadow` as is. Used by
 *  `IssueCard`'s `selected` relation and `GrownCard` */
export const CARD_SELECTED: { ring: string; shadow: string }
/** NEEDS YOUR ANSWER, TINTED AMBER (owner 2026-10-09): a card whose `run.state` is `asks` draws
 *  its whole face `face` (acorn-50) with an `edge` (acorn-200), `faceLit`/`edgeLit` when lit, and
 *  every chip on it whose own wash is acorn-50 (needs answer, priority, blocked) turns white (`chip`)
 *  by itself (`CardTint`). ONLY asks: ready to judge and failed stay white. It lasts while the run
 *  is in that state; nothing remembers "seen". `IssueCard` and `GrownCard` draw it themselves from
 *  `run`: pass nothing new, and never tint a card yourself. CHOSEN. Replaces the 2026-10-04 rule
 *  "no coloured edge for needs you" */
export const CARD_ASKS: { face: string; faceLit: string; edge: string; edgeLit: string; chip: string }
/** true inside a card drawn on `CARD_ASKS`' face; `RunChip` and `CardChip` read it and turn an
 *  acorn-50 wash white. `IssueCard` and `GrownCard` provide it; wrap your own card-like surface in
 *  it only if you draw chips on the same amber face */
export const CardTint: import('react').Context<boolean>
/** state → group: running go; asks, ready you; failed, blocked stop; none none */
export const STATUS_GROUP: Record<string, 'go' | 'you' | 'stop' | 'none'>
/** fill (or ring, for `none`) per GROUP */
export const STATUS_DOT: Record<'go' | 'you' | 'stop' | 'none', { fill?: string; ring?: string }>
/** the stop sign and its words. Default "blocked" */
export function BlockedMark(props: { children?: ReactNode }): JSX.Element
/** a run's state chip. Inside a card on `CARD_ASKS`' amber face (`CardTint`) an acorn wash turns white by itself */
export function RunChip(props: { state?: IssueCardRun['state']; label?: ReactNode }): JSX.Element
/** a card chip: `priority` acorn, `size` pond, `blocked` acorn, `plain` neutral. On `CARD_ASKS`' amber face (`CardTint`) an acorn wash turns white by itself. A `size` chip given
 *  "S" / "M" / "L" says "small" / "medium" / "large" (`SIZE_WORD`); pass GitHub's value, not the word */
export function CardChip(props: { tone?: 'priority' | 'size' | 'blocked' | 'plain'; /** a closed card's chips: neutral sunken wash, `--text-2` ink, whatever the tone. Pass it on a done card's grown and popup chips */ quiet?: boolean; children?: ReactNode }): JSX.Element
/** A GITHUB LABEL AS A CHIP, IN ITS OWN COLOUR (owner 2026-10-12): the GitHub colour snapped to the
 *  ring, a light wash with ink in the hue; a grey GitHub colour stays neutral; a label with no colour
 *  gets a hue from its name (`LabelPaint`). Same box as `CardChip`. `GrownCard` and `CardWhere` draw
 *  it themselves from `labels`; use it directly only to draw a label somewhere else.
 *  WHAT THE HOST MUST DO: pass GitHub's `{ name, color }` (read `color` in the labels query). Bare
 *  names still work, but then every hue comes from the name and the repo owner's colours are lost. */
/** a label chip's side padding (5, CHOSEN): hang a row of chips left by it to put their text on the edge of the text above */
export const LABEL_CHIP_PAD: number
export function LabelChip(props: { label: string | { name: string; color?: string | null }; /** neutral wash and ink. NOT for a done card (owner 2026-10-15): a closed card keeps its labels in their colours; `GrownCard` and `CardPopup` never pass it */ quiet?: boolean }): JSX.Element
/** 2 — a board card's run line stops at this many lines and ends in …. CHOSEN */
export const RUN_LINE_MAX: number
/** step key → what the running line says it is doing ("implementation" → "implementing"). Unlisted keys show as given */
export const STEP_VERB: Record<string, string>
/** GitHub's Size value → the word the chip says. Unlisted values show as given */
export const SIZE_WORD: Record<string, string>
/** wash, ink and default word per run state */
export const RUN_CHIP: Record<'running' | 'asks' | 'failed' | 'ready' | 'none', { wash: string; ink: string; label: string }>
/** `unrelatedOpacity` 0.22 — CHOSEN below `--opacity-disabled` so greyed never reads as faded */
export const CARD_RELATION: { unrelatedOpacity: number }
/** 180000 ms (3 minutes). CHOSEN: longer than an ordinary pause between tool calls, short enough to notice a hung run */
export const QUIET_AFTER_MS: number
/** the elapsed clock, m:ss or h:mm:ss, ticking each second; "quiet for Nm" in acorn once quiet */
export function RunClock(props: { run?: IssueCardRun }): JSX.Element | null
/** true when a running run has had no activity for its quiet threshold */
export function runIsQuiet(run: IssueCardRun | undefined, now: number): boolean
