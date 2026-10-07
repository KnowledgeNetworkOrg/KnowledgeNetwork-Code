/* eslint-disable react-refresh/only-export-components -- the port exports the design system's match helpers beside the components, as its module does. */
import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { CSSProperties, HTMLAttributes, KeyboardEvent, ReactNode, RefObject } from 'react'
import { IconButton, useClipped } from './IconButton'

/** The leading mark sits 1px lower than centred. DERIVED: the text's x-height centres on the box (measured in Nunito at 12px), but `FindMark`'s ring is drawn 1px above its box's centre, because the handle takes the lower right. */
export const LEADING_DROP = 1

export interface TextInputProps {
  value: string
  onChange: (value: string) => void
  placeholder?: string
  /** a mark drawn inside the left end (e.g. `<FindMark size={12} />`); decorative, `--text-3` */
  leading?: ReactNode
  /** show the ✕ while there is a value. Default `true` */
  clearable?: boolean
  /** `sm` — 12px text, the filter's box; `md` — body size. Default `sm` */
  size?: 'sm' | 'md'
  autoFocus?: boolean
  inputRef?: RefObject<HTMLInputElement | null>
  onKeyDown?: (e: KeyboardEvent<HTMLInputElement>) => void
  /** defaults to `placeholder` */
  ariaLabel?: string
  /** on the wrapper (width, margin) — never on the input itself */
  style?: Record<string, string | number>
}

/** The system's text box, one recipe: a raised face on a hairline, the primary ring on focus, the house `✕` (`IconButton`'s own glyph and hover) to clear. `leading` is a mark drawn inside the box's left end; it is decorative and inherits `--text-3`. Selection is always allowed inside, but only while the box is focused. */
export function TextInput({ value, onChange, placeholder, leading, clearable = true, size = 'sm', autoFocus = false, inputRef, onKeyDown, ariaLabel, style }: TextInputProps) {
  const [focused, setFocused] = useState(false)
  const own = useRef<HTMLInputElement>(null)
  const ref = inputRef || own
  // eslint-disable-next-line react-hooks/exhaustive-deps -- focus only on mount, as the design system's box does
  useEffect(() => { if (autoFocus && ref.current) ref.current.focus() }, [])
  const padY = size === 'sm' ? 5 : 6
  const padL = leading ? 28 : 8
  const padR = clearable && value ? 26 : 8
  return (
    <div style={{ position: 'relative', ...(style as CSSProperties) }}>
      {leading ? <span data-leading="" style={{ position: 'absolute', left: 8, top: '50%', transform: 'translateY(calc(-50% + ' + LEADING_DROP + 'px))', display: 'flex', color: 'var(--text-3)', pointerEvents: 'none' }}>{leading}</span> : null}
      <input ref={ref} type="text" value={value} onChange={(e) => onChange(e.target.value)} onKeyDown={onKeyDown} placeholder={placeholder} aria-label={ariaLabel || placeholder}
        onFocus={() => setFocused(true)} onBlur={() => setFocused(false)}
        style={{
          width: '100%', boxSizing: 'border-box', fontFamily: 'var(--font-ui)', fontSize: size === 'sm' ? 12 : 'var(--fs-body)', lineHeight: 'var(--lh-snug)',
          padding: padY + 'px ' + padR + 'px ' + padY + 'px ' + padL + 'px',
          border: '1px solid ' + (focused ? 'var(--accent-primary)' : 'var(--border-hair)'), borderRadius: 'var(--radius-md)',
          color: 'var(--text-1)', background: 'var(--surface-raised)', outline: 'none', boxShadow: 'none',
          userSelect: focused ? 'text' : 'none', WebkitUserSelect: focused ? 'text' : 'none', transition: 'border-color var(--dur-hover) var(--ease-soft)',
        }} />
      {clearable && value ? (
        <span style={{ position: 'absolute', right: 4, top: '50%', transform: 'translateY(-50%)', display: 'flex' }}>
          <IconButton tone="chrome" size={18} glyphSize={11} title="clear" label="clear" onClick={() => { onChange(''); if (ref.current) ref.current.focus() }} />
        </span>
      ) : null}
    </div>
  )
}

/** Where a filter's text first occurs in a title, case-insensitive: `{ i, n }`, or null. One mark per title. */
export function matchParts(text: string, q?: string | null) {
  if (!q || !text) return null
  const i = String(text).toLowerCase().indexOf(String(q).trim().toLowerCase())
  return i < 0 || !String(q).trim() ? null : { i, n: String(q).trim().length }
}

/** Where a front cut starts: the start of the word holding the hit, unless that word begins more than 10 characters before it (then 4 before), so the hit lands near the left of a narrow row. */
export function leadStart(text: string, i: number) {
  const w = text.lastIndexOf(' ', i - 1) + 1
  return i - w > 10 ? Math.max(0, i - 4) : w
}

export interface MatchTitleProps {
  text: string
  /** the filter text; empty or absent draws the plain title */
  match?: string
  /** an END-truncating title: a hit that would fall past the ellipsis re-renders cut from the FRONT ("…Statistics"), measured after layout */
  cut?: boolean
  /** a clipped title carries the full text as its native tooltip */
  tip?: boolean
  /** pass the clipping styles here: this span is the box that overflows */
  style?: Record<string, string | number>
  [data: string]: unknown
}

/**
 * A title with a filter's hit marked: a `--bark-200` fill behind the first match and nothing else.
 * Weight, underline and ink stay the row's own: root and selected rows are already bold, so a bold
 * hit vanished on them, and every hue in this system already has a meaning, so bark spends none.
 */
export function MatchTitle({ text, match, cut = false, tip = false, style, ...rest }: MatchTitleProps) {
  const parts = matchParts(text, match)
  const clip = useClipped<HTMLSpanElement>(text)
  const key = text + '|' + (match || '')
  const [leadFor, setLeadFor] = useState<string | null>(null)
  const lead = !!parts && cut && leadFor === key
  // eslint-disable-next-line react-hooks/exhaustive-deps -- the box can narrow without the text changing, so it measures after every render; `lead` stops it looping
  useLayoutEffect(() => {
    if (!parts || !cut || lead) return
    const sp = clip.ref.current
    const mk = sp && sp.querySelector('[data-match]')
    if (sp && mk && mk.getBoundingClientRect().right > sp.getBoundingClientRect().right + 0.5) setLeadFor(key)
  })
  const from = lead && parts ? leadStart(text, parts.i) : 0
  const body = parts ? [
    lead ? '…' : null,
    text.slice(from, parts.i),
    <span key="m" data-match="1" style={{ background: 'var(--bark-200)', borderRadius: 3, boxShadow: '0 0 0 1px var(--bark-200)' }}>{text.slice(parts.i, parts.i + parts.n)}</span>,
    text.slice(parts.i + parts.n),
  ] : text
  return <span ref={clip.ref} onPointerEnter={tip ? clip.onPointerEnter : undefined} title={lead ? text : (tip ? clip.title : undefined)} style={style as CSSProperties} {...(rest as HTMLAttributes<HTMLSpanElement>)}>{body}</span>
}

/** The capitalised way in, for cards reading `window.<Namespace>`. Same function objects. */
export const MatchMath = { parts: matchParts, leadStart }
