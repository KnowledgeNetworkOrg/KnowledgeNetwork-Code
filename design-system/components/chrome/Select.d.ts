import type { RefObject } from 'react'

/**
 * The system's dropdown: the browser's own `<select>` (its list, keyboard and screen reader),
 * with `TextInput`'s face — raised surface, hairline, `--radius-md`, the primary edge while
 * focused — and ONE drawn chevron in place of the browser's arrow.
 *
 * WHAT THE CALLER MUST DO
 * - Use it for a choice from a list that can be long or whose options are not worth showing
 *   all at once (a model, a board column). When every option should be SEEN — including the
 *   ones that cannot be picked and why — use `RadioGroup` instead.
 * - Never add a second arrow (a `▾` in a label or placeholder). The chevron is the arrow.
 * - Size it by its row: `sm` beside 12px text, `md` beside body text. Both match `TextInput`
 *   of the same size, so a box and a select in one row are one height.
 */
export interface SelectOption {
  value: string
  label: string
  disabled?: boolean
}
export interface SelectProps {
  value: string
  /** receives the chosen VALUE, not the event — the same shape as `TextInput` */
  onChange: (value: string) => void
  /** a bare string is its own value and label */
  options: Array<string | SelectOption>
  /** `sm` 12px text, `md` body size. Default `sm` */
  size?: 'sm' | 'md'
  /** draws a sunken face and `--text-3`; the select cannot open */
  disabled?: boolean
  ariaLabel?: string
  /** The id of the hint that explains this selector, for screen readers. */
  describedBy?: string
  selectRef?: RefObject<HTMLSelectElement>
  /** on the wrapper (width, margin) — never on the select itself */
  style?: Record<string, string | number>
}
export function Select(props: SelectProps): JSX.Element

/** font and padding per size, the chevron's size, and the right padding that clears it. CHOSEN:
 *  `TextInput`'s numbers, repeated on purpose */
export const SELECT_METRICS: {
  sm: { font: number | string; padY: number; padL: number }
  md: { font: number | string; padY: number; padL: number }
  chevron: number
  padR: number
}
