import type { ReactNode } from 'react'
import type { PipelineStep } from './Pipeline'
import type { IssueCardRun } from './IssueCard'

/**
 * A card, clicked: it grows where it sits, taller and never wider (owner, 2026-10-03). One of
 * three bodies, chosen by the props: a RUN (mini pipeline and what the current step is doing,
 * Stop), BLOCKED (what it waits on and blocks, Run locked with its reason), or NEITHER
 * (who will run it, Change…, ▶ Run). The open square (one square, `MaximizeMark`, Windows' maximize; owner 2026-10-04, was ⤢) beside ✕ in the top corner is the ONLY way to
 * open the popup (owner 2026-10-04: the second Open button at the foot was removed).
 *
 * WHAT THE HOST MUST DO
 * - Render it IN PLACE of the card's `IssueCard`, in the same column slot; the cards below move
 *   down.
 * - ONLY ONE CARD IS GROWN AT A TIME (owner 2026-10-04). Clicking another card's face grows that
 *   one AND shrinks this one back to its face, in the same click: hold one `grownNumber`, never a
 *   set. ✕ (`onShrink`) and Esc shrink it too. Opening the popup keeps it grown underneath, so the
 *   popup's restore returns to it.
 * - Pass `waitsOn` with every blocker, done ones included (`state: 'done'`). The card decides
 *   from it whether Run is locked — never pass a separate "blocked" flag.
 * - After `onRun`, show an `UndoNotice` and leave the card where it is; start the agent only
 *   when it ends (its `onExpire`), so undo costs nothing. No column write: the run moves its card. Its .d.ts has the rest.
 * - `onChange` opens the popup's agent sheet; the grown card has no picker of its own.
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
  number: number
  title: ReactNode
  priority?: string
  size?: string
  labels?: string[]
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
  onOpen?: () => void
  onShrink?: () => void
  onRun?: () => void
  onStop?: () => void
  onChange?: () => void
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
