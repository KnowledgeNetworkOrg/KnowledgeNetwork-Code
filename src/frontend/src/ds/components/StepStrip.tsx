/* eslint-disable react-refresh/only-export-components -- the port exports the design system's paint and metrics beside the component, as its module does. */
import { useEffect, useRef } from 'react'
import type { CSSProperties } from 'react'
import { useReducedMotion } from './Spinner'

export type StepState = 'done' | 'running' | 'asks' | 'paused' | 'fix' | 'failed' | 'next' | 'skipped' | 'cancelled'
export interface StepStripPart {
  /** what the part is, in words: "reviewer" */
  label?: string
  state: StepState
}
export interface StepStripStep {
  name?: string
  state: StepState
  /** the parts of one stop, painted inside its one segment and split by a hairline gap */
  parts?: StepStripPart[]
}
export interface StepStripProps {
  /** bare state names, or `{ name, state }` */
  steps: Array<StepState | StepStripStep>
  /** the running segment sweeps while true. Pass false once a run has gone quiet: motion must mean "working right now" */
  active?: boolean
  style?: Record<string, string | number>
}

/** The paint per step state, by meaning, so a caller names the state and never a colour. Running
 *  is pond and needs-answer / fix-requested are acorn, which is caution in this app. */
export const STEP_PAINT: Record<StepState, { fill: string; ink: string; label: string }> = {
  done: { fill: 'var(--accent-primary)', ink: 'var(--accent-primary-ink)', label: 'done' },
  running: { fill: 'var(--state-selected)', ink: 'var(--pond-600)', label: 'running' },
  asks: { fill: 'var(--accent-walk)', ink: 'var(--text-walk)', label: 'needs answer' },
  paused: { fill: 'var(--accent-walk)', ink: 'var(--text-walk)', label: 'paused' },
  fix: { fill: 'var(--accent-walk)', ink: 'var(--text-walk)', label: 'fix requested' },
  failed: { fill: 'var(--state-danger)', ink: 'var(--state-danger)', label: 'failed' },
  next: { fill: 'var(--surface-sunken-2)', ink: 'var(--text-3)', label: 'not started' },
  skipped: { fill: 'var(--surface-sunken)', ink: 'var(--text-3)', label: 'skipped' },
  cancelled: { fill: 'var(--border-frame)', ink: 'var(--text-3)', label: 'cancelled' },
}

/** Chosen at the board's 250px card width, where six segments read as six without labels; `partGap`
 *  is the hairline that keeps a stop's two parts apart at that width. */
export const STRIP_METRICS = { height: 5, gap: 3, radius: 3, partGap: 2 }

/** A soft light band crossing the running segment once every 2.2s. Chosen to be seen across the board without five running cards turning it into noise. */
export const SWEEP = { ms: 2200, band: 0.4, light: 0.55 }

// Web Animations on one span, so there is no stylesheet or `@keyframes` to inject.
function Sweep() {
  const ref = useRef<HTMLSpanElement>(null)
  useEffect(() => {
    const el = ref.current
    if (!el || typeof el.animate !== 'function') return
    const anim = el.animate([{ transform: 'translateX(-100%)' }, { transform: 'translateX(' + (100 / SWEEP.band) + '%)' }], { duration: SWEEP.ms, iterations: Infinity, easing: 'ease-in-out' })
    return () => anim.cancel()
  }, [])
  return <span ref={ref} aria-hidden="true" style={{ position: 'absolute', top: 0, bottom: 0, left: 0, width: SWEEP.band * 100 + '%', background: 'linear-gradient(90deg, transparent, rgba(255,255,255,' + SWEEP.light + '), transparent)' }} />
}

/**
 * A run's steps as a row of segments, one per stop in order, painted by state: the compact
 * picture on a card face (`Pipeline` is the full, clickable one). A stop with parts paints them
 * inside its one segment, so the two reviewers of a round stay one stop here too. With names
 * given, it carries a spoken summary for a screen reader, each part's state named. The sweep
 * follows activity, not the state name, and does not run under reduced motion.
 */
export function StepStrip({ steps = [], active = true, style }: StepStripProps) {
  const reduce = useReducedMotion()
  const list: StepStripStep[] = steps.map((s) => (typeof s === 'string' ? { state: s } : s))
  const paint = (state: StepState) => STEP_PAINT[state] || STEP_PAINT.next
  const said = (s: StepStripStep) =>
    (s.name ? s.name + ' ' : '') +
    (s.parts && s.parts.length
      ? s.parts.map((p) => (p.label ? p.label + ' ' : '') + paint(p.state).label).join(', ')
      : paint(s.state).label)
  const M = STRIP_METRICS
  const sweeps = (state: StepState) => state === 'running' && active && !reduce
  return (
    <div role="img" aria-label={list.map(said).join(', ')} style={{ display: 'flex', gap: M.gap, ...(style as CSSProperties) }}>
      {list.map((s, i) => (
        <span key={i} style={{ position: 'relative', overflow: 'hidden', flex: 1, display: s.parts && s.parts.length ? 'flex' : undefined, gap: s.parts && s.parts.length ? M.partGap : undefined, height: M.height, borderRadius: M.radius, background: s.parts && s.parts.length ? undefined : paint(s.state).fill }}>
          {s.parts && s.parts.length ? (
            s.parts.map((part, at) => (
              <span key={at} style={{ position: 'relative', overflow: 'hidden', flex: 1, background: paint(part.state).fill }}>
                {sweeps(part.state) ? <Sweep /> : null}
              </span>
            ))
          ) : sweeps(s.state) ? <Sweep /> : null}
        </span>
      ))}
    </div>
  )
}
