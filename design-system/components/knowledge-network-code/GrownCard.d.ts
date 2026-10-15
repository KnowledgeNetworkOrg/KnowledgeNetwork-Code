import type { ReactNode } from 'react'
import type { PipelineStep } from './Pipeline'
import type { IssueCardRun } from './IssueCard'

/**
 * A card, clicked: it grows where it sits, taller and never wider (owner, 2026-10-03). One of
 * three bodies, chosen by the props: a RUN (mini pipeline and what the current step is doing,
 * Stop), BLOCKED (what it waits on and blocks, Run locked with its reason), or NEITHER
 * (who will run it, Change…, ▶ Run). MINIMIZE sits alone at the top right (one line, `MinimizeMark`,
 * calls `onShrink`). OPEN is a quiet "open" pill in the BOTTOM RIGHT corner, after stop run or ▶ run,
 * on every body (owner 2026-10-09, replacing the maximize square of 2026-10-06). There is no ✕.
 * A CLICK on the card itself (not on a button, link or field) shrinks it, as minimize does; a
 * DOUBLE-CLICK opens it, here or on the face (owner 2026-10-09). A run that NEEDS YOUR ANSWER
 * (`run.state` asks) keeps the board card's amber face (`CARD_ASKS`) when grown (owner 2026-10-09).
 *
 * WHAT THE HOST MUST DO
 * - Render it IN PLACE of the card's `IssueCard`, in the same column slot; the cards below move
 *   down.
 * - ONLY ONE CARD IS GROWN AT A TIME (owner 2026-10-04). Clicking another card's face grows that
 *   one AND shrinks this one back to its face, in the same click: hold one `grownNumber`, never a
 *   set. Minimize (`onShrink`), a click on the grown card itself, and Esc shrink it too. Opening the popup keeps it grown underneath, so the
 *   popup's restore returns to it.
 * - DOUBLE-CLICK TO OPEN (owner 2026-10-09): pass the SAME open to this card's `onOpen` and to every
 *   face's `IssueCard onOpen`, and make it leave the card GROWN: set the grown number to this card,
 *   then open the popup. A double-click's first click has already grown the face or shrunk the grown
 *   card; the second calls `onOpen` once, on whichever element it lands on. A plain `() => open(n)`
 *   that does not grow would leave the popup over a shrunk card, and its restore would land on the face.
 * - Pass `waitsOn` with every blocker, done ones included (`state: 'done'`). The card decides
 *   from it whether Run is locked — never pass a separate "blocked" flag.
 * - After `onRun`, show an `UndoNotice` and leave the card where it is; start the agent only
 *   when it ends (its `onExpire`), so undo costs nothing. No column write: the run moves its card. Its .d.ts has the rest.
 * - `onChange` opens the popup's agent sheet; the grown card has no picker of its own.
 * - NO HANDLER, NO BUTTON (owner 2026-10-05): minimize, open, stop run, merge, ▶ run and Change… are drawn ONLY
 *   when their handler is passed; leave one out and its button goes. The locked ▶ run of a blocked
 *   card is drawn disabled on purpose. Run again, retry and discard are NOT the grown card's: they
 *   are the popup footer's, by state (`CardPopup.d.ts`). Draw no pills of your own under the grown
 *   card for them.
 * - WHERE IT LIVES: pass `issueUrl` (every card with an issue) and `repository` only when the board
 *   spans more than one repository; the card draws the link. Draw no "on GitHub ↗" pill of your own
 *   under it. Pass `assignees` on every grown card (owner 2026-10-05, superseding "no assignees
 *   anywhere": the board filters by assignee). The board face draws none.
 */
export interface GrownCardLink {
  number: number
  title: ReactNode
  /** the blocker's column, shown at the right ("Backlog") */
  where?: string
  /** `done` is struck through and does not lock Run; `review` is drawn acorn */
  state?: 'open' | 'review' | 'done'
}
export interface GrownCardProps {
  /** leave out (or null) for a DRAFT: the card prints "draft" where the number goes (`CardNumber`) */
  number?: number | null
  title: ReactNode
  priority?: string
  size?: string
  /** the issue's labels, each in its GitHub colour snapped to the ring (`LabelChip`, owner 2026-10-12).
   *  Pass GitHub's `{ name, color }`; a bare name still draws, its hue then taken from the name. A done
   *  card draws them neutral */
  labels?: Array<string | { name: string; color?: string | null }>
  /** the issue's assignees, GitHub logins (`BoardCard.assignees`). A row of avatars in the top row, before minimize, no text;
   *  pass every card's, an empty list draws nothing (owner 2026-10-05). Pass the WHOLE list: the card draws
   *  three and a "+N" pill for the rest (`ASSIGNEE_MAX`, owner 2026-10-10); never trim it yourself */
  assignees?: string[]
  /** one or two sentences: what the card is about */
  summary?: ReactNode
  /** a run in progress or finished. Its body wins over the other two */
  run?: IssueCardRun & { steps: PipelineStep[]; now?: { title: ReactNode; lines?: ReactNode[] } }
  waitsOn?: GrownCardLink[]
  /** the cards waiting on this one. Listed under "blocks" in EVERY body, run or not (owner
   *  2026-10-04); with none, nothing is said (no "blocks nothing") */
  blocks?: GrownCardLink[]
  /** who a new run would use — remembered per board */
  startWith?: { agent: string; reviewer: string }
  /** opens the popup: the "open" pill in the bottom right corner, and a double-click on the card.
   *  Must leave this card grown (see WHAT THE HOST MUST DO) */
  onOpen?: () => void
  /** minimize, the top right corner button, and a click on the card itself: back to the `IssueCard` face. Esc should call it too */
  onShrink?: () => void
  onRun?: () => void
  onStop?: () => void
  /** MERGE THE PULL REQUEST (owner 2026-10-09): a primary "merge PR #239" pill in the foot, before
   *  open, drawn ONLY when `run.state` is `ready` (the run finished and its pull request is open) and
   *  this is passed. The words come from `run.label` ("PR #239"). Pass the SAME merge the popup's
   *  footer calls, confirm included (the app's `window.confirm`, then `mergeRun`, then `onMerged`), so
   *  the two buttons can never behave differently. Leave it out when the run cannot be merged.
   *  RETURN THE MERGE'S PROMISE: while it is pending the pill is disabled and reads "merging…", so a
   *  second press never asks twice (a cancelled confirm should resolve at once).
   *  Stop run is drawn only while the run is going (running or needs answer): never on a ready or failed run */
  onMerge?: () => void | Promise<unknown>
  onChange?: () => void
  /** the issue on GitHub. Draws a link at the foot's left (owner 2026-10-05, option B): beside ▶ run
   *  or stop run, or alone on a blocked or done card. Leave out for a draft (no issue yet) */
  issueUrl?: string
  /** the repository's label, PASSED ONLY WHEN THE BOARD SPANS MORE THAN ONE: take it from
   *  `RepoLabels(everyRepoOnTheBoard)[thisRepo]` — the name alone ("KnowledgeNetwork-Code"), or
   *  "owner/name" only where two names clash (owner 2026-10-05). Never build it yourself. The link then
   *  reads it instead of "GitHub". On a one-repository board `RepoLabels` returns {}: leave it out.
   *  A done card whose `done.prUrl` equals `issueUrl` draws no foot link (the done body links it).
   *  One line, never wrapped: a long name is cut with "…", the full name in the tooltip. It also
   *  tells a double-click which card it began on (owner 2026-10-12): pass the SAME value to this
   *  card's `IssueCard repository` */
  repository?: string
  style?: Record<string, string | number>
  /** THE ISSUE IS CLOSED (owner 2026-10-04, option B3): the softer ink, quiet priority and size chips,
   *  LABELS STILL IN THEIR COLOURS (owner 2026-10-15), a grey "done"
   *  chip and the hollow dot; in place of the run body one line and a link to the pull request. No
   *  buttons but open. `run` and `waitsOn` are ignored. DONE = THE ISSUE IS CLOSED on GitHub, never a column
   *  name. THE LINE SAYS ONLY WHAT THE CHIP CANNOT (owner 2026-10-15): a merged PR → line "Merged as
   *  PR #231." and the PR link; `not_planned` → `label: 'not planned'`, no line; a plain close →
   *  pass `done={{}}` and NO line: the card draws nothing there, not "Closed.". Never put the close
   *  date in the line: it would repeat on every grown card (the Done column already groups by it) */
  done?: { line?: ReactNode; label?: string; prUrl?: string; prLabel?: string; /** what the card cost to finish, ALL runs (owner 2026-10-04): "2 runs, $0.43 in total." — one run: "1 run, $0.31." Its own line under `line` */ total?: ReactNode }
  /** blockers that reopened while this card ran: the acorn line under the run's "now", above Stop.
   *  The run is not stopped (owner 2026-10-04) */
  reopened?: number[]
}
export function GrownCard(props: GrownCardProps): JSX.Element
/** the grown card's foot link, "GitHub ↗" or the repository's name: one line, cut with "…" before the
 *  ↗ when too long, full name in the tooltip. Drawn by `GrownCard` from `issueUrl`/`repository`;
 *  exported so other places that link a card to GitHub draw the same thing */
export function CardGitHubLink(props: { href: string; repository?: string }): JSX.Element
/** the foot link's labels for a board of several repositories (owner 2026-10-05): pass every
 *  repository as "owner/name"; returns { "owner/name": label } — the name alone, or "owner/name"
 *  where two names clash (alice/foo, bob/foo). One repository (or none) → {} */
export function RepoLabels(fullNames: string[]): Record<string, string>
