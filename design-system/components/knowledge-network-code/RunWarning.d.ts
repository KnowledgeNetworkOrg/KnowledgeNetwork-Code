import type { CSSProperties } from 'react'

/**
 * THE THREE RUN ACTS THAT ASK FIRST (owner 2026-10-15): cancel a run, discard it, merge its pull
 * request. A `WarningDialog` with the words worked out from plain facts about the run.
 *
 * WHAT THE HOST MUST DO:
 * - Never call `window.confirm` for these acts. Press → open this; the act is sent ONLY from
 *   `onConfirm`. Close it in `onConfirm` AND `onCancel`; it does not close itself.
 * - Hold the run it was opened for, and pass that run's facts. One warning at a time.
 * - Pass the facts, never words: the component words them, so every place asks alike.
 *   `state` for a cancel: 'queued' (not started), 'working' (an agent is going), 'waiting' (the run
 *   stands at a person's step), 'idle' (anything else not ended: paused, between steps).
 * - It may be rendered inside the card popup's tree: its keys and scrim clicks stop at the
 *   warning, so Esc or a click on its dimmed margin closes only the warning. If the popup has its
 *   own sheet open, close the sheet when the warning opens.
 *
 * Focus starts on the keep button ("keep the run", or "not yet" for a merge), so Enter and Esc
 * both change nothing. The act's button repeats the act: "cancel run" and "discard" in danger,
 * "merge PR #N" in primary.
 */
export type RunWarningAct = 'cancel' | 'discard' | 'merge'
export type RunWarningState = 'queued' | 'working' | 'waiting' | 'idle'
export interface RunWarningFacts {
  /** the run's pull request number, or null when it has none */
  pr?: number | null
  /** merge: the base branch the pull request merges into */
  into?: string | null
  /** discard: the run's branch, when it has one and no pull request */
  branch?: string | null
  /** discard: the column the card goes back to (the run's starting column), or null */
  backTo?: string | null
  /** discard: another run of the same card is still under way, so the card stays put */
  heldByOtherRun?: boolean
  /** cancel: where the run stands */
  state?: RunWarningState
}
export interface RunWarningWordsResult {
  title: string
  /** short sentences, drawn as one paragraph */
  body: string[]
  /** the act's button label */
  confirm: string
  tone: 'danger' | 'primary'
  /** the keep button's label */
  keep: string
}
export const RUN_WARNING_ACTS: RunWarningAct[]
export function RunWarningWords(act: RunWarningAct, facts?: RunWarningFacts): RunWarningWordsResult
export interface RunWarningProps extends RunWarningFacts {
  /** default `true` */
  open?: boolean
  /** default 'cancel' */
  act?: RunWarningAct
  /** send the act, then close */
  onConfirm: () => void
  /** keep, Esc, or a click on the scrim: close, nothing else */
  onCancel: () => void
  /** specimen only */
  inline?: boolean
  style?: CSSProperties
}
export function RunWarning(props: RunWarningProps): JSX.Element | null
