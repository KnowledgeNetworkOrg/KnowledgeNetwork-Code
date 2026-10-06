import type { ReactNode } from 'react'
import type { PipelineStep } from './Pipeline'
import type { IssueCardRun } from './IssueCard'

/**
 * A card, clicked: it grows where it sits, taller and never wider (owner, 2026-10-03). One of
 * three bodies, chosen by the props: a RUN (mini pipeline and what the current step is doing,
 * Stop), BLOCKED (what it waits on and blocks, Run locked with its reason), or NEITHER
 * (who will run it, Change…, ▶ Run). The top corner holds two buttons IN WINDOWS' ORDER (owner 2026-10-06, replacing open and ✕):
 * MINIMIZE first (one line, `MinimizeMark`, calls `onShrink`), then MAXIMIZE (one square,
 * `MaximizeMark`, calls `onOpen`). There is no ✕. Maximize is the ONLY way to open the popup (owner 2026-10-04: the second Open button at the foot was removed).
 *
 * WHAT THE HOST MUST DO
 * - Render it IN PLACE of the card's `IssueCard`, in the same column slot; the cards below move
 *   down.
 * - ONLY ONE CARD IS GROWN AT A TIME (owner 2026-10-04). Clicking another card's face grows that
 *   one AND shrinks this one back to its face, in the same click: hold one `grownNumber`, never a
 *   set. Minimize (`onShrink`) and Esc shrink it too. Opening the popup keeps it grown underneath, so the
 *   popup's restore returns to it.
 * - Pass `waitsOn` with every blocker, done ones included (`state: 'done'`). The card decides
 *   from it whether Run is locked — never pass a separate "blocked" flag.
 * - After `onRun`, show an `UndoNotice` and leave the card where it is; start the agent only
 *   when it ends (its `onExpire`), so undo costs nothing. No column write: the run moves its card. Its .d.ts has the rest.
 * - `onChange` opens the popup's agent sheet; the grown card has no picker of its own.
 * - NO HANDLER, NO BUTTON (owner 2026-10-05): minimize, maximize, stop run, ▶ run and Change… are drawn ONLY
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
  labels?: string[]
  /** the issue's assignees, GitHub logins (`BoardCard.assignees`). A row of avatars in the top row, before minimize and maximize, no text;
   *  pass every card's, an empty list draws nothing (owner 2026-10-05) */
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
  /** maximize, the second corner button: opens the popup */
  onOpen?: () => void
  /** minimize, the FIRST corner button: back to the `IssueCard` face. Esc should call it too */
  onShrink?: () => void
  onRun?: () => void
  onStop?: () => void
  onChange?: () => void
  /** the issue on GitHub. Draws a link at the foot's left (owner 2026-10-05, option B): beside ▶ run
   *  or stop run, or alone on a blocked or done card. Leave out for a draft (no issue yet) */
  issueUrl?: string
  /** the repository's label, PASSED ONLY WHEN THE BOARD SPANS MORE THAN ONE: take it from
   *  `RepoLabels(everyRepoOnTheBoard)[thisRepo]` — the name alone ("KnowledgeNetwork-Code"), or
   *  "owner/name" only where two names clash (owner 2026-10-05). Never build it yourself. The link then
   *  reads it instead of "GitHub". On a one-repository board `RepoLabels` returns {}: leave it out.
   *  A done card whose `done.prUrl` equals `issueUrl` draws no foot link (the done body links it).
   *  One line, never wrapped: a long name is cut with "…", the full name in the tooltip */
  repository?: string
  style?: Record<string, string | number>
  /** THE ISSUE IS CLOSED (owner 2026-10-04, option B3): the softer ink, quiet chips, a grey "done"
   *  chip and the hollow dot; in place of the run body one line and a link to the pull request. No
   *  buttons. `run` and `waitsOn` are ignored. DONE = THE ISSUE IS CLOSED on GitHub, never a column
   *  name. Word it by GitHub's `state_reason`: completed with a merged PR → line "Merged as PR #231,
   *  closed 3 days ago." and the PR link; completed without one → "Closed 3 days ago.";
   *  `not_planned` → `label: 'not planned'`, line "Closed as not planned, 3 days ago.", no PR link */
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
