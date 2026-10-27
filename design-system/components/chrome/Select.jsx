import React from 'react'

/** the two sizes, matched to `TextInput`'s so a select and a text box beside it are one height.
 *  sm = 12px text / 5px padding (the run panel's model choice); md = body size / 6px (a settings
 *  row). CHOSEN, not derived — they are TextInput's numbers, repeated on purpose. */
export const SELECT_METRICS = { sm: { font: 12, padY: 5, padL: 8 }, md: { font: 'var(--fs-body)', padY: 6, padL: 10 }, chevron: 10, padR: 28 }

/**
 * THE SYSTEM'S DROPDOWN — the browser's own `<select>` underneath, so the list, the keyboard and
 * the screen reader are the platform's, with `TextInput`'s face on top: a raised surface on a
 * hairline, `--radius-md`, the primary edge (`--accent-primary`) while focused. The browser's
 * arrow is removed (`appearance: none`) and one drawn chevron replaces it — never both, which
 * is how a picker ends up with two arrows saying the same thing (`NodePicker`'s old `▾`).
 *
 * `options` take a bare string (value and label the same) or `{ value, label, disabled }`.
 * `onChange` hands back the VALUE, not the event — the same shape as `TextInput`.
 */
export function Select({ value, onChange, options = [], size = 'sm', disabled = false, ariaLabel, describedBy, selectRef, style }) {
  const [focused, setFocused] = React.useState(false)
  const m = SELECT_METRICS[size] || SELECT_METRICS.sm
  const list = options.map((o) => (typeof o === 'string' ? { value: o, label: o } : o))
  return (
    <div style={{ position: 'relative', ...style }}>
      <select ref={selectRef} value={value} disabled={disabled} aria-label={ariaLabel} aria-describedby={describedBy}
        onChange={(e) => onChange(e.target.value)} onFocus={() => setFocused(true)} onBlur={() => setFocused(false)}
        style={{
          width: '100%', boxSizing: 'border-box', appearance: 'none', WebkitAppearance: 'none', MozAppearance: 'none',
          fontFamily: 'var(--font-ui)', fontSize: m.font, lineHeight: 'var(--lh-snug)',
          padding: m.padY + 'px ' + SELECT_METRICS.padR + 'px ' + m.padY + 'px ' + m.padL + 'px',
          border: '1px solid ' + (focused && !disabled ? 'var(--accent-primary)' : 'var(--border-hair)'), borderRadius: 'var(--radius-md)',
          color: disabled ? 'var(--text-3)' : 'var(--text-1)', background: disabled ? 'var(--surface-sunken)' : 'var(--surface-raised)',
          outline: 'none', boxShadow: 'none', cursor: disabled ? 'not-allowed' : 'pointer',
          transition: 'border-color var(--dur-hover) var(--ease-soft)',
        }}>
        {list.map((o) => <option key={o.value} value={o.value} disabled={o.disabled}>{o.label}</option>)}
      </select>
      <svg viewBox="0 0 10 10" aria-hidden="true" style={{ position: 'absolute', right: 10, top: '50%', width: SELECT_METRICS.chevron, height: SELECT_METRICS.chevron, transform: 'translateY(-50%)', pointerEvents: 'none', color: 'var(--text-3)' }}>
        <path d="M2 3.8 5 6.8 8 3.8" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round" />
      </svg>
    </div>
  )
}
