import type { ReactNode } from 'react'

/**
 * Something is happening with no end we can show: a three-quarter arc turning on a faint track.
 * It draws in `currentColor` and never picks a hue — it takes the ink of where it sits.
 *
 * WHAT THE CALLER MUST DO
 * - Colour it by where it sits, not by passing a colour: inside a button it is the button's ink,
 *   in a running step it is that step's colour. Set `color` on the parent if needed.
 * - Put words beside it whenever there is room; then leave `label` out (the spinner is
 *   decorative). Pass `label` only for a spinner that stands alone.
 * - Do not add your own reduced-motion rule: the component already draws the arc still when the
 *   reader has asked for less motion.
 */
export interface SpinnerProps {
  /** px. Default 14 */
  size?: number
  /** only for a spinner standing alone; makes it `role="img"` with this name */
  label?: string
  style?: Record<string, string | number>
}
export function Spinner(props: SpinnerProps): JSX.Element

/**
 * A whole area waiting for its content: a spinner and a sentence in `--text-2`, standing where
 * the content will appear. `role="status"`. Say WHAT is being waited for when known ("Asking the
 * agents which models they offer…"); "Loading…" is the default.
 */
export interface LoadingLineProps {
  /** Default "Loading…" */
  children?: ReactNode
  /** `md` a page (16px spinner, body text); `sm` inside a card (12px, caption). Default `md` */
  size?: 'md' | 'sm'
  style?: Record<string, string | number>
}
export function LoadingLine(props: LoadingLineProps): JSX.Element

/** one turn per 800ms (CHOSEN: the host's own spinner speed) and a 2px stroke */
export const SPINNER_METRICS: { turnMs: number; stroke: number }
