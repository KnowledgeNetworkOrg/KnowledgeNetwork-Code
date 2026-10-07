import { useState } from 'react'
import type { MouseEvent, ReactNode } from 'react'
import { wrapTip } from './IconButton'

export interface PillButtonProps {
  /** `quiet` the bordered default; `primary` moss, the one move forward; `walk` acorn, for something that starts or holds a traversal; `danger` berry; `neutral` a grey wash for a way out */
  tone?: 'quiet' | 'primary' | 'walk' | 'danger' | 'ghost' | 'neutral'
  size?: 'sm' | 'md'
  /** a full-width row with the label centred, for a pill stacked in a column */
  block?: boolean
  /** a Unicode glyph, the real character: a `\uNNNN` in a JSX string attribute is not processed */
  glyph?: string
  disabled?: boolean
  /** on / toggled, in three rungs: `false` off, `'mixed'` ring and ink with no wash, `true` ring, ink and wash. Passing it at all makes the pill a toggle to assistive tech */
  selected?: boolean | 'mixed'
  /** the hover tooltip, folded to short lines by `wrapTip` */
  title?: string
  onClick?: () => void
  /** pressed before focus moves: a cancel beside a field that commits on blur calls `preventDefault()` here to stop that commit */
  onMouseDown?: (e: MouseEvent) => void
  children?: ReactNode
}

const TONES: Record<NonNullable<PillButtonProps['tone']>, { bg: string; bd: string; ink: string; hoverBg: string }> = {
  quiet: { bg: 'transparent', bd: 'var(--border-rule)', ink: 'var(--text-2)', hoverBg: 'var(--surface-hover)' },
  primary: { bg: 'var(--accent-primary-wash)', bd: 'var(--moss-300)', ink: 'var(--accent-primary-ink)', hoverBg: 'var(--moss-100)' },
  walk: { bg: 'var(--accent-walk-wash)', bd: 'var(--border-walk)', ink: 'var(--text-walk)', hoverBg: 'var(--acorn-100)' },
  danger: { bg: 'var(--state-danger-wash)', bd: 'var(--berry-100)', ink: 'var(--state-danger)', hoverBg: 'var(--berry-100)' },
  ghost: { bg: 'transparent', bd: 'transparent', ink: 'var(--text-2)', hoverBg: 'var(--surface-hover)' },
  neutral: { bg: 'var(--bark-50)', bd: 'var(--border-rule)', ink: 'var(--text-2)', hoverBg: 'var(--bark-100)' },
}

/**
 * A small round-cornered action. Labels name a state or an act in lower case.
 *
 * The row aligns on `baseline`, not `center`, so a drawn glyph lands on the label's own baseline;
 * the glyph then takes the same 1px optical lift, because every mark read a hair low beside the label.
 */
export function PillButton({ tone = 'quiet', size = 'md', glyph, disabled, selected, onClick, onMouseDown, title, block = false, children }: PillButtonProps) {
  const t = TONES[tone] || TONES.quiet
  const [hot, setHot] = useState(false)
  const pad = size === 'sm' ? '3px 9px' : '6px 13px'
  const isOn = selected === true
  const engaged = isOn || selected === 'mixed'
  // The wash is checked before hover: a hovered ON pill keeps its wash, and a hovered MIXED one takes the neutral hover, so pointing never looks like a state change.
  const bg = isOn ? 'var(--accent-primary-wash)' : hot && !disabled ? t.hoverBg : t.bg
  return (
    <button
      type="button"
      title={wrapTip(title)}
      disabled={disabled}
      onClick={onClick}
      onMouseDown={onMouseDown}
      onMouseEnter={() => setHot(true)}
      onMouseLeave={() => setHot(false)}
      aria-pressed={selected === undefined ? undefined : selected === 'mixed' ? 'mixed' : isOn}
      style={{
        display: block ? 'flex' : 'inline-flex', alignItems: 'baseline', gap: 'var(--space-1)',
        justifyContent: block ? 'center' : undefined, width: block ? '100%' : undefined,
        minHeight: size === 'sm' ? 24 : 'var(--hit-min)', padding: pad,
        borderRadius: 'var(--radius-pill)',
        border: '1px solid ' + (engaged ? 'var(--moss-400)' : t.bd),
        background: bg,
        color: engaged ? 'var(--accent-primary-ink)' : t.ink,
        fontFamily: 'var(--font-ui)', fontSize: size === 'sm' ? 'var(--fs-caption)' : 'var(--fs-body)',
        fontWeight: 'var(--fw-semibold)', lineHeight: 'var(--lh-snug)',
        cursor: disabled ? 'not-allowed' : 'pointer',
        // A button's label is never caught in a drag-selection.
        userSelect: 'none', WebkitUserSelect: 'none',
        opacity: disabled ? 'var(--opacity-disabled)' : 1,
        transition: 'var(--transition-wash)', whiteSpace: 'nowrap',
      }}
    >
      {glyph ? <span style={{ lineHeight: 1, opacity: 0.85, position: 'relative', top: '-1px' }}>{glyph}</span> : null}
      {children}
    </button>
  )
}
