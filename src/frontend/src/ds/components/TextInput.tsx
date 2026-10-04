/* eslint-disable react-refresh/only-export-components -- the port exports the design system's match helper beside the component, as its module does. */
// Only the filter highlighter from the design system's text-input module is here; the box itself is not ported.
import { useLayoutEffect, useState } from 'react'
import type { CSSProperties, HTMLAttributes } from 'react'
import { useClipped } from './IconButton'

/** Where a filter's text first occurs in a title, case-insensitive: `{ i, n }`, or null. One mark per title. */
export function matchParts(text: string, q?: string | null) {
  if (!q || !text) return null
  const i = String(text).toLowerCase().indexOf(String(q).trim().toLowerCase())
  return i < 0 || !String(q).trim() ? null : { i, n: String(q).trim().length }
}

/** Where a front cut starts: the start of the word holding the hit, unless that word begins more than 10 characters before it (then 4 before), so the hit lands near the left of a narrow row. */
function leadStart(text: string, i: number) {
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
