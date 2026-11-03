import React from 'react'
import { STEP_PAINT } from './StepStrip.jsx'
import { useLit } from './IssueCard.jsx'
import { IconButton } from '../chrome/IconButton.jsx'
import { Caret, CARET_INK } from '../nav/TreeRow.jsx'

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

/** the full pipeline's stop: a 22px mark on ONE continuous 2px rail, its label centred beneath
 *  (owner 2026-10-04: short links between boxed stops read as broken dashes). The mini pipeline's
 *  dots are 12px. All CHOSEN at the popup's width (1140px) and the grown card's (250px); the pulse
 *  ring grows from the mark's edge to 4px beyond it. `stopMin` 112, CHOSEN: the narrowest a stop
 *  gets before the rail scrolls instead ("plan-review" at 12.5px and a two-line detail fit).
 *  `scrollStep` 0.7, CHOSEN: an arrow click moves 70% of the visible width, so one stop stays in
 *  view from before. `stopMax` 200, CHOSEN (owner 2026-10-06): the widest a stop gets, so a short
 *  pipeline (the card alone, or the card and a few steps) sits at its natural size in the middle
 *  of the band instead of one stop stretching across it; six steps plus the card still fill a
 *  1200px popup's band edge to edge at ~165px each. The mini picture wraps onto a further row when
 *  its dots do not fit, a line staying with the dot after it. */
export const PIPELINE_METRICS = { mark: 22, rail: 2, miniDot: 12, pulse: 4, stopMin: 112, stopMax: 200, scrollStep: 0.7 }

/** the selected stop's held wash, and the hovered stop's lighter one. Translucent, so the rail
 *  shows through. No rule under the selected stop (owner 2026-10-04). */
export const PIPELINE_WASH = { selected: 'var(--surface-press)', hover: 'var(--surface-hover)' }

/** the key the card stop carries in `selected` / `onSelect`. */
export const CARD_STOP = 'card'

function glyph(state, size) {
  const p = { fill: 'none', stroke: 'var(--text-inverse)', strokeWidth: 1.8, strokeLinecap: 'round', strokeLinejoin: 'round' }
  const c = size / 2
  if (state === 'done') return <path d={`M${c - 4.5} ${c + 0.3}l3 3 6-6.3`} {...p} />
  if (state === 'failed') return <path d={`M${c - 3.5} ${c - 3.5}l7 7M${c + 3.5} ${c - 3.5}l-7 7`} {...p} />
  if (state === 'asks' || state === 'fix') return <path d={`M${c - 2.6} ${c - 2.4}a2.6 2.6 0 1 1 3.6 2.4c-.7.3-1 .8-1 1.5M${c} ${c + 4.4}v.1`} {...p} />
  if (state === CARD_STOP) return <path d={`M${c - 4} ${c - 3}h8M${c - 4} ${c}h8M${c - 4} ${c + 3}h5`} {...p} stroke="var(--text-2)" />
  return null
}

function Mark({ state, size, reduce, active = true }) {
  const paint = STEP_PAINT[state]
  const hollow = state === 'next' || !paint
  const isCard = state === CARD_STOP
  const live = (state === 'running' && active) || state === 'asks'
  const r = size / 2
  const P = PIPELINE_METRICS.pulse
  return (
    <svg width={size + P * 2} height={size + P * 2} viewBox={`${-P} ${-P} ${size + P * 2} ${size + P * 2}`} aria-hidden="true" style={{ flex: 'none', display: 'block', margin: -P, overflow: 'visible' }}>
      {live && !reduce ? (
        <circle cx={r} cy={r} r={r} fill="none" stroke={paint.fill} strokeWidth="2">
          <animate attributeName="r" values={`${r};${r + P};${r}`} dur="1.6s" repeatCount="indefinite" />
          <animate attributeName="opacity" values="0.55;0;0.55" dur="1.6s" repeatCount="indefinite" />
        </circle>
      ) : null}
      <circle cx={r} cy={r} r={isCard || hollow ? r - 0.75 : r}
        fill={isCard || hollow ? 'var(--surface-raised)' : paint.fill}
        stroke={isCard ? 'var(--text-2)' : hollow ? 'var(--border-frame)' : 'none'} strokeWidth={isCard || hollow ? 1.5 : 0} />
      {glyph(state, size)}
    </svg>
  )
}

/**
 * A RUN AS A PIPELINE — one stop per step, joined left to right, the popup's spine. The card
 * itself is the FIRST stop (≡ "the card · what was asked"), so the issue is read at full width
 * instead of in a side column (owner, 2026-10-03). Click a stop and `onSelect` hands back its key;
 * the host shows that stop's detail. Every stop sits on ONE continuous rail, its label centred
 * under its mark and free to wrap (owner 2026-10-04); the selected stop holds a soft wash (`--surface-press`, translucent so
 * the rail shows through) and a bold name; no rule under it (owner 2026-10-04). Hovering any other
 * stop washes it a step lighter (`--surface-hover`); nothing moves.
 *
 * A running or asking stop pulses (an SVG ring — no stylesheet; still when the reader has asked
 * for reduced motion). A running stop stops pulsing when `active` is false: the run has gone
 * quiet, and stillness says so. Links between stops are moss up to the last step that has started.
 *
 * `variant="mini"` draws dots only, no labels, no card stop and no clicks — the grown card's
 * picture of the same run. It wraps onto a further row when its dots do not fit the card, a line
 * staying with the dot after it.
 *
 * BEFORE A RUN (owner 2026-10-06, option A of `ideas/kn-code-norun-popup.html`): the host passes
 * the steps ▶ start WOULD run, read from the workflow as it stands now, every one `state: 'next'`.
 * Nothing new here draws them: a planned step is a step that has not started.
 *
 * A STEP THAT HAS NOT STARTED CANNOT BE CLICKED (owner 2026-10-06: there is nothing in it to read).
 * A `'next'` stop is locked: `aria-disabled`, out of the Tab order, no hover wash, the default
 * cursor, "not started yet" on hover, and `onSelect` never fires for it. NOT the `disabled`
 * attribute, deliberately: a disabled button fires no mouse events, so its tooltip never shows in
 * some browsers and a hover held when it locks is never released. It still draws in full, so the
 * run's shape is visible. The one exception is a `'next'` stop the host has already SELECTED: it
 * stays enabled and drawn as selected, so the band never shows a selection you cannot see.
 */
export function Pipeline({ steps = [], selected, onSelect, variant = 'full', cardStop = true, cardLabel = 'what was asked', active = true, style }) {
  const reduce = useReducedMotion()
  const M = PIPELINE_METRICS
  const started = (s) => s && s !== 'next'
  if (variant === 'mini') {
    return (
      <div role="img" aria-label={steps.map((s) => s.name + ' ' + (STEP_PAINT[s.state] || STEP_PAINT.next).label).join(', ')} style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', rowGap: 8, ...style }}>
        {steps.map((s, i) => (
          <span key={s.key || i} style={{ display: 'flex', alignItems: 'center', flex: i ? '1 0 auto' : 'none' }}>
            {i ? <span style={{ flex: 1, minWidth: 4, height: 2, background: started(s.state) ? 'var(--accent-primary)' : 'var(--border-hair)' }} /> : null}
            <Mark state={s.state} size={M.miniDot} reduce={reduce} active={active} />
          </span>
        ))}
      </div>
    )
  }
  const stops = (cardStop ? [{ key: CARD_STOP, name: 'the card', detail: cardLabel, state: CARD_STOP }] : []).concat(steps)
  // the rail INTO stop i is moss once stop i has started; the card stop never lights its own
  const lit = (i) => i > 0 && i < stops.length && started(stops[i].state) && stops[i].state !== CARD_STOP
  return <PipelineScroller selected={selected} style={style}>
      {stops.map((s, i) => { const k = s.key || s.name; return <Stop key={k} s={s} first={i === 0} last={i === stops.length - 1} railIn={lit(i)} railOut={lit(i + 1)} on={k === selected} locked={s.state === 'next' && k !== selected} onSelect={onSelect} reduce={reduce} active={active} /> })}
    </PipelineScroller>
}

/** THE RAIL SCROLLS SIDEWAYS when its stops do not fit (owner 2026-10-04): a run that loops
 *  (review ×2, implementation ×3) can outgrow the popup. Stops share the width down to
 *  `stopMin`; past that the row scrolls, with no scrollbar. A round arrow button appears at an
 *  edge only while there is more that way, and the selected stop is kept in view whenever it
 *  changes (by setting scrollLeft, never scrollIntoView). Trackpad, shift+wheel and Tab work as
 *  native scrolling does. */
function PipelineScroller({ selected, style, children }) {
  const box = React.useRef(null)
  const [edge, setEdge] = React.useState({ l: false, r: false })
  const measure = React.useCallback(() => {
    const el = box.current; if (!el) return
    const l = el.scrollLeft > 1, r = el.scrollLeft + el.clientWidth < el.scrollWidth - 1
    setEdge((e) => (e.l === l && e.r === r ? e : { l, r }))
  }, [])
  React.useEffect(() => {
    const el = box.current; if (!el) return
    measure()
    const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(measure) : null
    if (ro) { ro.observe(el); if (el.firstChild) ro.observe(el.firstChild) }
    return () => ro && ro.disconnect()
  }, [measure])
  React.useEffect(() => {
    const el = box.current; if (!el) return
    const on = el.querySelector('[aria-selected="true"]'); if (!on) return
    const a = on.offsetLeft, b = a + on.offsetWidth, pad = 40
    if (a < el.scrollLeft + pad) el.scrollLeft = Math.max(0, a - pad)
    else if (b > el.scrollLeft + el.clientWidth - pad) el.scrollLeft = b - el.clientWidth + pad
    measure()
  }, [selected, measure])
  const by = (dir) => { const el = box.current; if (el) el.scrollBy({ left: dir * el.clientWidth * PIPELINE_METRICS.scrollStep, behavior: 'smooth' }) }
  const top = 8 + PIPELINE_METRICS.mark / 2 - 12
  const arrow = (side) => (
    <span style={{ position: 'absolute', top, [side]: -4, zIndex: 1, display: 'flex', borderRadius: 'var(--radius-pill)', background: 'var(--surface-raised)', boxShadow: 'var(--lift-1)' }}>
      <IconButton size={24} title={side === 'left' ? 'earlier steps' : 'later steps'} onClick={() => by(side === 'left' ? -1 : 1)}>
        <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'center' }}>{side === 'left' ? <Caret style={{ transform: 'rotate(135deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)' }} /> : <Caret open={false} />}</span>
      </IconButton>
    </span>
  )
  return (
    <div style={{ position: 'relative', fontFamily: 'var(--font-ui)', ...style }}>
      {edge.l ? arrow('left') : null}
      <div ref={box} onScroll={measure} style={{ overflowX: 'auto', overflowY: 'hidden', scrollbarWidth: 'none', msOverflowStyle: 'none' }}>
        <div role="tablist" aria-label="Run steps" style={{ display: 'flex', alignItems: 'stretch', justifyContent: 'center', minWidth: 'min-content' }}>{children}</div>
      </div>
      {edge.r ? arrow('right') : null}
    </div>
  )
}

function Stop({ s, first, last, railIn, railOut, on, locked, onSelect, reduce, active }) {
  const M = PIPELINE_METRICS
  const key = s.key || s.name
  const later = s.state === 'next'
  const [hover, ev] = useLit(locked)
  const top = 8 + M.mark / 2 - M.rail / 2
  const rail = (side, moss) => <span aria-hidden="true" style={{ position: 'absolute', top, height: M.rail, [side]: 0, width: '50%', background: moss ? 'var(--accent-primary)' : 'var(--border-rule)' }} />
  return (
    <button type="button" role="tab" aria-selected={on} aria-disabled={locked || undefined} tabIndex={locked ? -1 : undefined} title={locked ? 'not started yet' : undefined} onMouseDown={locked ? (e) => e.preventDefault() : undefined} onClick={() => !locked && onSelect && onSelect(key)} {...ev} style={{
      flex: '1 0 ' + M.stopMin + 'px', minWidth: M.stopMin, maxWidth: M.stopMax, position: 'relative', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 7, padding: '8px 4px 10px',
      font: 'inherit', textAlign: 'center', cursor: locked ? 'default' : 'pointer', border: 0, borderRadius: 10, color: 'inherit',
      background: on ? PIPELINE_WASH.selected : hover ? PIPELINE_WASH.hover : 'transparent', transition: 'var(--transition-wash)',
    }}>
      {first ? null : rail('left', railIn)}
      {last ? null : rail('right', railOut)}
      <span style={{ position: 'relative' }}><Mark state={s.state} size={M.mark} reduce={reduce} active={active} /></span>
      <span style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 1, maxWidth: '100%' }}>
        <span style={{ fontSize: 12.5, fontWeight: on ? 600 : 500, lineHeight: 1.3, overflowWrap: 'anywhere', color: later && !on ? 'var(--text-3)' : 'var(--text-1)' }}>{s.name}{s.round > 1 ? ' ×' + s.round : ''}</span>
        {s.detail ? <span style={{ fontSize: 11, lineHeight: 1.35, color: 'var(--text-3)', overflowWrap: 'anywhere', textWrap: 'balance' }}>{s.detail}</span> : null}
      </span>
    </button>
  )
}
