/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics beside the component, as its module does. */
import { useId, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'

/** the drawn mark's geometry. 14 is CHOSEN to sit on a 12px line's cap height with the label;
 *  the dot is derived from it (14 − 2 × 1.5 border − 2 × 2.5 gap = 6). */
export const RADIO_METRICS = { mark: 14, border: 1.5, dot: 6 }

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

/**
 * ONE CHOICE OUT OF A FEW, all visible at once — a fieldset of radios. For a choice where seeing
 * every option matters (which agent writes the change, and why one cannot), not for a long list
 * (that is `Select`).
 *
 * The native radio stays in the page, invisible, so arrow keys, form semantics and the screen
 * reader are the browser's; the mark beside it is drawn. Chosen = the primary ring with a dot
 * (`--accent-primary`, the system's "yes"). Keyboard focus = `--ring-focus` on the mark, and only
 * when the focus came from the keyboard (`:focus-visible`).
 *
 * AN OPTION THAT CANNOT BE CHOSEN IS STILL SHOWN, faint, with its reason under it (`detail`) —
 * the reader learns why it is missing instead of wondering. `detail` on an available option is
 * a plain second line.
 */
export function RadioGroup({ legend, hint, options = [], value, onChange, size = 'sm', name, style }: RadioGroupProps) {
  const auto = useId()
  const group = name || auto
  const [ring, setRing] = useState<string | null>(null)
  const M = RADIO_METRICS
  const font = size === 'md' ? 'var(--fs-body)' : 'var(--fs-caption)'
  return (
    <fieldset style={{ margin: 0, padding: 0, border: 0, minWidth: 0, fontFamily: 'var(--font-ui)', fontSize: font, lineHeight: 'var(--lh-snug)', ...(style as CSSProperties) }}>
      {legend ? (
        <legend style={{ padding: 0, marginBottom: 4, color: 'var(--text-2)' }}>
          {legend}{hint ? <span style={{ color: 'var(--text-3)' }}>{' — ' + hint}</span> : null}
        </legend>
      ) : null}
      <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
        {options.map((o) => {
          const on = o.value === value
          const off = !!o.disabled
          return (
            <label key={o.value} style={{ position: 'relative', display: 'flex', alignItems: 'flex-start', gap: 7, padding: '2px 0', cursor: off ? 'not-allowed' : 'pointer', color: off ? 'var(--text-3)' : 'var(--text-1)' }}>
              <input type="radio" name={group} value={o.value} checked={on} disabled={off}
                onChange={() => onChange(o.value)}
                onFocus={(e) => setRing(e.target.matches(':focus-visible') ? o.value : null)} onBlur={() => setRing(null)}
                style={{ position: 'absolute', opacity: 0, width: M.mark, height: M.mark, margin: 0, left: 0, top: 2 }} />
              <span aria-hidden="true" style={{
                flex: 'none', boxSizing: 'border-box', width: M.mark, height: M.mark, marginTop: 1, borderRadius: '50%',
                display: 'flex', alignItems: 'center', justifyContent: 'center',
                border: M.border + 'px solid ' + (off ? 'var(--border-hair)' : on ? 'var(--accent-primary)' : 'var(--border-frame)'),
                background: off ? 'var(--surface-sunken)' : 'var(--surface-raised)',
                boxShadow: ring === o.value ? 'var(--ring-focus)' : 'none',
              }}>
                {on ? <span style={{ width: M.dot, height: M.dot, borderRadius: '50%', background: off ? 'var(--text-3)' : 'var(--accent-primary)' }} /> : null}
              </span>
              <span style={{ minWidth: 0 }}>
                {o.label}
                {o.detail ? <span style={{ display: 'block', color: 'var(--text-3)', lineHeight: 'var(--lh-normal)', overflowWrap: 'anywhere' }}>{o.detail}</span> : null}
              </span>
            </label>
          )
        })}
      </div>
    </fieldset>
  )
}
