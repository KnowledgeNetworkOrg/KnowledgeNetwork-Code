import type { ReactNode } from 'react'

/**
 * The undo notice after ▶ run (owner 2026-10-04): a small raised card floating over the board with
 * one line, an "undo" pill and a thin bar that empties over `UNDO_MS`. Pointer over it or keyboard
 * focus in it PAUSES the clock; leaving resumes it. Under reduced motion there is no bar, and a
 * seconds count stands in. Esc while focused in it dismisses it, and the run goes ahead. Not a
 * `Notice`: that one lives in the page and stays; this one floats and ends by itself.
 *
 * WHAT THE HOST MUST DO
 * - HOLD THE RUN UNTIL THE NOTICE ENDS. On ▶ run, show this and leave the card where it is (no
 *   column write: the run moves its own card once it starts, so a drag rule never has to undo one;
 *   corrected 2026-10-04, this used to say "move the card at once"); start the agent only in
 *   `onExpire`. Then `onUndo` costs nothing: nothing moved and no agent has spent anything. Starting first and stopping on undo is NOT the same
 *   (a working copy and a model call already exist); do not do it that way.
 * - Word `children` as what happened, naming the card and who runs it: "Started #41 with claude.
 *   It moved to In progress." Past tense, even though the agent starts at the end: to the reader
 *   the act is done, undo is the exception.
 * - One at a time. A second ▶ run while one shows ends the first (its run goes ahead) and shows
 *   the new one. Mount it fresh for each run (key it by card number) so the clock restarts.
 * - Place it bottom-centre over the board, 24px above the bottom edge, above everything but the
 *   popup. It sizes itself, up to 460px wide.
 */
export interface UndoNoticeProps {
  /** what happened, one line */
  children?: ReactNode
  /** undo was pressed before the time ran out. Called once */
  onUndo?: () => void
  /** the time ran out, or Esc dismissed it: start the run now. Called once */
  onExpire?: () => void
  /** default `UNDO_MS` */
  ms?: number
  style?: Record<string, string | number>
}
export function UndoNotice(props: UndoNoticeProps): JSX.Element
/** 5000 — how long the notice stays, in ms. CHOSEN */
export const UNDO_MS: number

/**
 * When a change did not reach GitHub (owner 2026-10-04): the same floating card, but it STAYS until
 * dealt with: a red dot, what did not save, why if known, "try again" and ✕.
 *
 * WHAT THE HOST MUST DO
 * - PUT THE THING BACK FIRST. The card snaps back to where it was; an answer stays in its box; a
 *   merge stays unmerged. This notice only says what did not happen. Never leave the screen
 *   showing a change GitHub does not have.
 * - Word `children` as the act, not the error: "Couldn't move #218 to Done." `reason` is the
 *   plain cause when known ("GitHub didn't answer. You may be offline."), never the raw message.
 *   ONE EXCEPTION (owner 2026-10-05): a REFUSED START ("Could not start #N.") may pass the server's
 *   own refusal sentence as `reason`, because the server writes those for people (the Runs page shows
 *   the same ones). A stack trace, a status code or JSON is still never a reason.
 * - `onRetry` repeats the same write; on success the notice goes and the change shows. Same place as
 *   the undo notice; one at a time, the newest replacing the last, EXCEPT A LIVE UNDO NOTICE (owner
 *   2026-10-07, KC-011's question 4): this notice, or a refusal, WAITS until the undo notice ends
 *   (expired, undone or dismissed), then shows. Another notice never cancels, hurries or hides a
 *   held start.
 */
/** GitHub can't be reached: ONE neutral band (sunken, a hollow ring) across the top of the board (never per card), "Runs keep
 *  going; changes to cards wait until it's back. Last reached <since>." + "try again".
 *
 *  WHAT THE HOST MUST DO while it shows: refuse every card change AT THE SOURCE, so nothing has to be
 *  put back: pass `{ offline: true }` to `CardDropVerdict`; disable buttons that write to GitHub
 *  (▶ run starts a run that pushes, merge, reopen, the answer box's send) with this sentence as their
 *  `title`. Runs already going keep going. Show it after TWO failed reads in a row, not one, and
 *  hide it on the first good one (owner 2026-10-04) */
export function GitHubUnreachable(props: { since?: ReactNode; onRetry?: () => void; style?: Record<string, string | number> }): JSX.Element
export function SaveFailedNotice(props: { children?: ReactNode; reason?: ReactNode; onRetry?: () => void; onDismiss?: () => void; style?: Record<string, string | number> }): JSX.Element
