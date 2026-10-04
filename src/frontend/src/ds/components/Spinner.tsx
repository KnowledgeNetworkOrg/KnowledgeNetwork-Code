/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics beside the components, as its module does. */
import { useEffect, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'

/** one turn every 0.8s. CHOSEN: the host's own spinner speed, so the swap is invisible. */
export const SPINNER_METRICS = { turnMs: 800, stroke: 2 }

export function useReducedMotion() {
  const [reduce, setReduce] = useState(
    () =>
      typeof window !== 'undefined' && window.matchMedia
        ? window.matchMedia('(prefers-reduced-motion: reduce)').matches
        : false,
  )
  useEffect(() => {
    const q = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null
    if (!q) return
    const on = () => setReduce(q.matches)
    if (q.addEventListener) q.addEventListener('change', on)
    else q.addListener(on)
    return () => {
      if (q.removeEventListener) q.removeEventListener('change', on)
      else q.removeListener(on)
    }
  }, [])
  return reduce
}

export interface SpinnerProps {
  /** px. Default 14 */
  size?: number
  /** only for a spinner standing alone; makes it `role="img"` with this name */
  label?: string
  style?: Record<string, string | number>
}

/**
 * SOMETHING IS HAPPENING AND HAS NO END WE CAN SHOW — a three-quarter arc turning on a faint
 * track. It draws in `currentColor`, so it takes the ink of whatever it sits in: a button's
 * label, a loading line's `--text-2`, a running step's own colour. It never picks a hue itself.
 *
 * The turn is SVG `<animateTransform>` — no stylesheet and no `@keyframes` to inject, the same
 * reason `WalkerMark` animates that way. SVG animation ignores the reduced-motion setting, so
 * this component reads it and draws the arc STILL when it is on; a still arc beside the words
 * "Loading…" still says loading.
 *
 * Decorative by default (`aria-hidden`) — the words beside it carry the meaning. Pass `label`
 * only when the spinner stands alone, as on an icon-only button that is busy.
 */
export function Spinner({ size = 14, label, style }: SpinnerProps) {
  const reduce = useReducedMotion()
  const a11y = label ? { role: 'img', 'aria-label': label } : { 'aria-hidden': true }
  return (
    <svg viewBox="0 0 16 16" width={size} height={size} {...a11y} style={{ flex: 'none', display: 'block', ...(style as CSSProperties) }}>
      <circle cx="8" cy="8" r="6" fill="none" stroke="currentColor" strokeOpacity="0.22" strokeWidth={SPINNER_METRICS.stroke} />
      <path d="M8 2a6 6 0 1 1-6 6" fill="none" stroke="currentColor" strokeWidth={SPINNER_METRICS.stroke} strokeLinecap="round">
        {reduce ? null : <animateTransform attributeName="transform" type="rotate" from="0 8 8" to="360 8 8" dur={SPINNER_METRICS.turnMs + 'ms'} repeatCount="indefinite" />}
      </path>
    </svg>
  )
}

export interface LoadingLineProps {
  /** Default "Loading…" */
  children?: ReactNode
  /** `md` a page (16px spinner, body text); `sm` inside a card (12px, caption). Default `md` */
  size?: 'md' | 'sm'
  style?: Record<string, string | number>
}

/**
 * A WHOLE AREA IS WAITING FOR ITS CONTENT — a spinner and a sentence in `--text-2`, standing
 * where the content will appear. md is a page ("Loading…" under the board's heading), sm sits in
 * a card ("Asking the agents which models they offer…"). `role="status"`, so the sentence is
 * read once, politely. Say WHAT is being waited for when you know it; "Loading…" is the fallback.
 */
export function LoadingLine({ children = 'Loading…', size = 'md', style }: LoadingLineProps) {
  const sm = size === 'sm'
  return (
    <div role="status" aria-live="polite" style={{ display: 'flex', alignItems: 'center', gap: sm ? 6 : 10, fontFamily: 'var(--font-ui)', fontSize: sm ? 'var(--fs-caption)' : 'var(--fs-body)', lineHeight: 'var(--lh-snug)', color: 'var(--text-2)', ...(style as CSSProperties) }}>
      <Spinner size={sm ? 12 : 16} />
      <span style={{ minWidth: 0 }}>{children}</span>
    </div>
  )
}
