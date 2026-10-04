import React from 'react'

/** THE PAINT PER STEP STATE, by meaning. Done is moss (the system's "yes"); running is pond
 *  (progress stays pond in Knowledge Network Code, owner 2026-10-03); needs-answer (state key `asks`) and fix-requested
 *  are acorn, which means CAUTION in this app; failed is berry; a step not started yet is a
 *  sunken track; skipped and cancelled are neutral. A caller names the STATE, never the colour. */
export const STEP_PAINT = {
  done: { fill: 'var(--accent-primary)', ink: 'var(--accent-primary-ink)', label: 'done' },
  running: { fill: 'var(--state-selected)', ink: 'var(--pond-600)', label: 'running' },
  asks: { fill: 'var(--accent-walk)', ink: 'var(--text-walk)', label: 'needs answer' },
  fix: { fill: 'var(--accent-walk)', ink: 'var(--text-walk)', label: 'fix requested' },
  failed: { fill: 'var(--state-danger)', ink: 'var(--state-danger)', label: 'failed' },
  next: { fill: 'var(--surface-sunken-2)', ink: 'var(--text-3)', label: 'not started' },
  skipped: { fill: 'var(--surface-sunken)', ink: 'var(--text-3)', label: 'skipped' },
  cancelled: { fill: 'var(--border-frame)', ink: 'var(--text-3)', label: 'cancelled' },
}

/** 5px tall, 3px apart, 3px round. CHOSEN at the board's card width (250px), where six
 *  segments read as six without labels. */
export const STRIP_METRICS = { height: 5, gap: 3, radius: 3 }

/** the sweep: a soft light band crossing the running segment once every 2.2s, 40% of the
 *  segment wide, at 55% white. CHOSEN to be seen across the board without five running cards
 *  turning it into noise. Off when the run has gone quiet and under reduced motion. */
export const SWEEP = { ms: 2200, band: 0.4, light: 0.55 }

function useReducedMotion() {
  const q = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null
  const [reduce, setReduce] = React.useState(!!(q && q.matches))
  React.useEffect(() => {
    if (!q) return
    const on = () => setReduce(q.matches)
    q.addEventListener ? q.addEventListener('change', on) : q.addListener(on)
    return () => (q.removeEventListener ? q.removeEventListener('change', on) : q.removeListener(on))
  }, [])
  return reduce
}

function Sweep() {
  const ref = React.useRef(null)
  React.useEffect(() => {
    const el = ref.current
    if (!el || !el.animate) return
    const anim = el.animate([{ transform: 'translateX(-100%)' }, { transform: 'translateX(' + (100 / SWEEP.band) + '%)' }], { duration: SWEEP.ms, iterations: Infinity, easing: 'ease-in-out' })
    return () => anim.cancel()
  }, [])
  return <span ref={ref} aria-hidden="true" style={{ position: 'absolute', top: 0, bottom: 0, left: 0, width: SWEEP.band * 100 + '%', background: 'linear-gradient(90deg, transparent, rgba(255,255,255,' + SWEEP.light + '), transparent)' }} />
}

/**
 * A RUN'S STEPS AS A ROW OF SEGMENTS — one per step, in order, painted by state. The compact
 * picture of a run that sits on a card face; the full, clickable picture is `Pipeline`.
 *
 * THE RUNNING SEGMENT SWEEPS while the run is `active` — a light band crosses it, so a glance
 * at the board says "working right now". Pass `active={false}` when the run has gone quiet: the
 * segment stands still, and stillness then means "maybe stuck". Motion follows ACTIVITY, not the
 * state name (owner, 2026-10-04). The sweep is the Web Animations API on one span — no
 * stylesheet — and does not run under reduced motion.
 *
 * `steps` takes bare state names (`['done','done','running','next']`) or
 * `{ name, state }` objects. With names given, the strip carries a spoken summary
 * ("plan done, implementation running, …") for a screen reader.
 */
export function StepStrip({ steps = [], active = true, style }) {
  const reduce = useReducedMotion()
  const list = steps.map((s) => (typeof s === 'string' ? { state: s } : s))
  const said = list.map((s) => (s.name ? s.name + ' ' : '') + (STEP_PAINT[s.state] || STEP_PAINT.next).label).join(', ')
  const M = STRIP_METRICS
  return (
    <div role="img" aria-label={said} style={{ display: 'flex', gap: M.gap, ...style }}>
      {list.map((s, i) => (
        <span key={i} style={{ position: 'relative', overflow: 'hidden', flex: 1, height: M.height, borderRadius: M.radius, background: (STEP_PAINT[s.state] || STEP_PAINT.next).fill }}>
          {s.state === 'running' && active && !reduce ? <Sweep /> : null}
        </span>
      ))}
    </div>
  )
}
