import type { ReactNode } from 'react'

/**
 * One choice out of a few, all visible at once: a fieldset of radios with a legend. The native
 * radio stays in the page (invisible) for keys and semantics; the mark is drawn. Chosen is the
 * primary ring with a dot; keyboard focus is `--ring-focus` on the mark, keyboard only.
 *
 * WHAT THE CALLER MUST DO
 * - Show every option, including the ones that cannot be chosen: pass `disabled` and say why in
 *   `detail`. Filtering them out hides the reason from the reader.
 * - Keep it short — a handful of options. A long list is `Select`.
 * - Give each group on a page its own `name`, or leave `name` out and one is made per group.
 */
export interface RadioOption {
  value: string
  label: ReactNode
  /** a second line under the label in `--text-3` — on a disabled option, the reason it cannot be
   *  chosen. Wraps anywhere */
  detail?: ReactNode
  disabled?: boolean
}
export interface RadioGroupProps {
  /** the question ("Agent") in `--text-2` */
  legend?: ReactNode
  /** after the legend, in `--text-3`, joined by " — " ("writes and fixes") */
  hint?: ReactNode
  options: RadioOption[]
  value: string
  onChange: (value: string) => void
  /** `sm` 12px (a card's run panel), `md` body size. Default `sm` */
  size?: 'sm' | 'md'
  /** the radios' shared name. Default: a fresh id per group */
  name?: string
  style?: Record<string, string | number>
}
export function RadioGroup(props: RadioGroupProps): JSX.Element

/** the drawn mark: 14px CHOSEN, 1.5px border, and a 6px dot DERIVED from them */
export const RADIO_METRICS: { mark: number; border: number; dot: number }
