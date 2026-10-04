/**
 * A run's steps as a row of segments, one per step, painted by state. The compact picture that
 * sits on a card face (`IssueCard`); the full, clickable one is `Pipeline`.
 *
 * WHAT THE CALLER MUST DO
 * - Pass every step of the run, in order, including the ones not started (`next`). Leaving them
 *   out makes a run look further along than it is.
 * - Name the STATE, never a colour. The paint is `STEP_PAINT`, by meaning.
 * - Pass `name` on each step when you have it: the strip then reads "plan done, implementation
 *   running…" to a screen reader.
 * - Pass `active={false}` when a running run has gone quiet (no activity for `QUIET_AFTER_MS`).
 *   The running segment then stops sweeping. Motion must mean "working right now"; never leave
 *   a hung run sweeping.
 */
export type StepState = 'done' | 'running' | 'asks' | 'fix' | 'failed' | 'next' | 'skipped' | 'cancelled'
export interface StepStripStep {
  name?: string
  state: StepState
}
export interface StepStripProps {
  /** bare state names, or `{ name, state }` */
  steps: Array<StepState | StepStripStep>
  /** the running segment sweeps while true. Default true. `IssueCard` sets it from the run's activity */
  active?: boolean
  style?: Record<string, string | number>
}
export function StepStrip(props: StepStripProps): JSX.Element

/** fill, ink and spoken label per state, as `var(--…)` strings. Running is pond and asks / fix
 *  are acorn (caution) in Knowledge Network Code (owner, 2026-10-03) */
export const STEP_PAINT: Record<StepState, { fill: string; ink: string; label: string }>
/** 5px tall, 3px gap, 3px radius. CHOSEN at the board's 250px card width */
export const STRIP_METRICS: { height: number; gap: number; radius: number }
/** the sweep: one crossing per 2200ms, a band 0.4 of the segment wide, 0.55 white. CHOSEN */
export const SWEEP: { ms: number; band: number; light: number }
