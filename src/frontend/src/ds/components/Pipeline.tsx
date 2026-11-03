/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics beside the component, as its module does. */
import { useCallback, useEffect, useRef, useState } from 'react'
import type { CSSProperties, ReactNode, SVGProps } from 'react'
import { STEP_PAINT } from './StepStrip'
import type { StepState } from './StepStrip'
import { useLit } from './IssueCard'
import { IconButton } from './IconButton'
import { Caret, CARET_INK } from './TreeRow'
import { useReducedMotion } from './Spinner'

export interface PipelinePart {
  /** this part's own identity in the stop */
  key: string
  /** what it is, in words: "reviewer", "second reviewer" */
  label: string
  state: StepState
}
export interface PipelineStep {
  /** handed back by `onSelect`. Default: `name` */
  key?: string
  /** "plan", "implementation" */
  name: string
  state: StepState
  /** the second line: who and how long, in words ("claude, 14m so far"). Wraps under the name */
  detail?: string
  /** a step that runs again gets its own stop: pass `round` 2, 3… on the repeats, each with a unique `key`, so the name says "×2". Never fold rounds into one stop: each has its own events, time and cost. The two reviewers of one round are the exception: they are one stop with a part each */
  round?: number
  /** two parts drawn as two marks inside one stop, each with its own state. A step without them is one mark */
  parts?: PipelinePart[]
}
export interface PipelineProps {
  steps: PipelineStep[]
  /** the selected stop's key; `CARD_STOP` for the card */
  selected?: string
  onSelect?: (key: string) => void
  /** `full` for the popup; `mini` for the grown card: dots only, no labels, no card stop, no clicks. The mini picture wraps onto a further row when its dots do not fit, a line staying with the dot after it */
  variant?: 'full' | 'mini'
  /** draw the card as the first stop. Default true; ignored by `mini` */
  cardStop?: boolean
  /** the card stop's second line. Default "what was asked" */
  cardLabel?: string
  /** a running stop pulses while true. Pass false once the run has gone quiet */
  active?: boolean
  style?: Record<string, string | number>
}

/** The full pipeline's stop is a 22px mark on ONE continuous 2px rail with its label centred
 *  beneath, because short links between boxed stops read as broken dashes. All chosen at the
 *  popup's width (1140px) and the grown card's (250px). `stopMin` is the narrowest a stop gets
 *  before the rail scrolls instead ("plan-review" at 12.5px and a two-line detail fit);
 *  `stopMax` the widest, so a short pipeline sits centred instead of one stop stretching across
 *  the band; `scrollStep` makes an arrow click move 70% of the visible width, so one stop stays in view.
 *  A stop with two parts draws two `partMark`s with `partGap` between them, and two `miniDot`s with
 *  `miniPartGap`: the pair stays inside one stop's width, 14px marks at 1140px and 12px dots at 250px.
 *  The mini picture wraps onto a further row when its dots do not fit, and a line stays with the dot
 *  after it. */
export const PIPELINE_METRICS = { mark: 22, rail: 2, miniDot: 12, pulse: 4, stopMin: 112, stopMax: 200, scrollStep: 0.7, partMark: 14, partGap: 3, miniPartGap: 2 }

/** The selected stop's held wash and the hovered stop's lighter one, translucent so the rail shows through. No rule under the selected stop. */
export const PIPELINE_WASH = { selected: 'var(--surface-press)', hover: 'var(--surface-hover)' }

/** the key the card stop carries in `selected` / `onSelect` */
export const CARD_STOP = 'card' as const

type StopState = StepState | typeof CARD_STOP
interface StopData {
  key?: string
  name: string
  state: StopState
  detail?: string
  round?: number
  parts?: PipelinePart[]
}

/** A stop's parts in words, or undefined for a stop without any. */
const partWords = (parts: PipelinePart[] | undefined) =>
  parts && parts.length
    ? parts.map((p) => p.label + ' ' + (STEP_PAINT[p.state] || STEP_PAINT.next).label).join(', ')
    : undefined

/** A step's state in words, for a screen reader: a stop with parts says each one's. */
const said = (s: PipelineStep) =>
  s.name + ' ' + (partWords(s.parts) ?? (STEP_PAINT[s.state] || STEP_PAINT.next).label)

function glyph(state: StopState, size: number) {
  const p: SVGProps<SVGPathElement> = { fill: 'none', stroke: 'var(--text-inverse)', strokeWidth: 1.8, strokeLinecap: 'round', strokeLinejoin: 'round' }
  const c = size / 2
  if (state === 'done') return <path d={`M${c - 4.5} ${c + 0.3}l3 3 6-6.3`} {...p} />
  if (state === 'failed') return <path d={`M${c - 3.5} ${c - 3.5}l7 7M${c + 3.5} ${c - 3.5}l-7 7`} {...p} />
  if (state === 'asks' || state === 'fix') return <path d={`M${c - 2.6} ${c - 2.4}a2.6 2.6 0 1 1 3.6 2.4c-.7.3-1 .8-1 1.5M${c} ${c + 4.4}v.1`} {...p} />
  if (state === CARD_STOP) return <path d={`M${c - 4} ${c - 3}h8M${c - 4} ${c}h8M${c - 4} ${c + 3}h5`} {...p} stroke="var(--text-2)" />
  return null
}

// The pulse is an SVG ring, so there is no stylesheet to inject; it stays still when the reader has asked for reduced motion.
function Mark({ state, size, reduce, active = true }: { state: StopState; size: number; reduce: boolean; active?: boolean }) {
  const paint = state === CARD_STOP ? undefined : STEP_PAINT[state]
  const hollow = state === 'next' || !paint
  const isCard = state === CARD_STOP
  const live = (state === 'running' && active) || state === 'asks'
  const r = size / 2
  const P = PIPELINE_METRICS.pulse
  return (
    <svg width={size + P * 2} height={size + P * 2} viewBox={`${-P} ${-P} ${size + P * 2} ${size + P * 2}`} aria-hidden="true" style={{ flex: 'none', display: 'block', margin: -P, overflow: 'visible' }}>
      {live && !reduce ? (
        <circle cx={r} cy={r} r={r} fill="none" stroke={paint?.fill} strokeWidth="2">
          <animate attributeName="r" values={`${r};${r + P};${r}`} dur="1.6s" repeatCount="indefinite" />
          <animate attributeName="opacity" values="0.55;0;0.55" dur="1.6s" repeatCount="indefinite" />
        </circle>
      ) : null}
      <circle cx={r} cy={r} r={isCard || hollow ? r - 0.75 : r}
        fill={isCard || hollow ? 'var(--surface-raised)' : paint?.fill}
        stroke={isCard ? 'var(--text-2)' : hollow ? 'var(--border-frame)' : 'none'} strokeWidth={isCard || hollow ? 1.5 : 0} />
      {glyph(state, size)}
    </svg>
  )
}

/**
 * A run as a pipeline: one stop per step, the two reviewers of one round sharing one stop with a
 * mark each, joined left to right, the popup's spine. The card itself
 * is the first stop, so a long issue is read at full width instead of in a side column. Clicking a
 * stop hands its key to `onSelect` and the host shows that stop's detail. The selected stop holds
 * a soft wash and a bold name; hovering another washes it a step lighter and nothing moves.
 *
 * A running or asking stop pulses, and stops pulsing when `active` is false (the run has gone
 * quiet, and stillness says so). The rail is moss up to the last step that has started.
 * `variant="mini"` is the grown card's picture of the same run.
 *
 * A stop that has not started cannot be picked, since there is nothing in it to read. It is locked
 * with `aria-disabled`, not `disabled`: a disabled button fires no mouse events, so its tooltip
 * never shows in some browsers and a hover held when it locks is never released. A `'next'` stop
 * the host has already selected stays unlocked, so the band never shows a selection you cannot see.
 */
export function Pipeline({ steps = [], selected, onSelect, variant = 'full', cardStop = true, cardLabel = 'what was asked', active = true, style }: PipelineProps) {
  const reduce = useReducedMotion()
  const M = PIPELINE_METRICS
  const started = (s: StopState) => !!s && s !== 'next'
  if (variant === 'mini') {
    // Rows sit 8px apart because a running dot's pulse ring reaches 4px beyond it; a line's 4px
    // floor keeps the dots on a full row from touching.
    return (
      <div role="img" aria-label={steps.map(said).join(', ')} style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', rowGap: 8, ...(style as CSSProperties) }}>
        {steps.map((s, i) => (
          <span key={s.key || i} style={{ display: 'flex', alignItems: 'center', flex: i ? '1 0 auto' : 'none' }}>
            {i ? <span style={{ flex: 1, minWidth: 4, height: 2, background: started(s.state) ? 'var(--accent-primary)' : 'var(--border-hair)' }} /> : null}
            {s.parts && s.parts.length ? (
              <span style={{ display: 'flex', alignItems: 'center', gap: M.miniPartGap }}>
                {s.parts.map((p) => <Mark key={p.key} state={p.state} size={M.miniDot} reduce={reduce} active={active} />)}
              </span>
            ) : <Mark state={s.state} size={M.miniDot} reduce={reduce} active={active} />}
          </span>
        ))}
      </div>
    )
  }
  const stops: StopData[] = [...(cardStop ? [{ key: CARD_STOP, name: 'the card', detail: cardLabel, state: CARD_STOP }] : []), ...steps]
  // The rail INTO stop i is moss once stop i has started; the card stop never lights its own.
  const lit = (i: number) => i > 0 && i < stops.length && started(stops[i].state) && stops[i].state !== CARD_STOP
  return <PipelineScroller selected={selected} style={style}>
      {stops.map((s, i) => { const k = s.key || s.name; return <Stop key={k} s={s} first={i === 0} last={i === stops.length - 1} railIn={lit(i)} railOut={lit(i + 1)} on={k === selected} locked={s.state === 'next' && k !== selected} onSelect={onSelect} reduce={reduce} active={active} /> })}
    </PipelineScroller>
}

/** The rail scrolls sideways when its stops do not fit: a run that loops (review ×2, implementation ×3)
 *  can outgrow the popup. Stops share the width down to `stopMin`, then the row scrolls with no
 *  scrollbar. An arrow button appears at an edge only while there is more that way, and the
 *  selected stop is kept in view by setting `scrollLeft`, never `scrollIntoView`, which would
 *  scroll the page too. */
function PipelineScroller({ selected, style, children }: { selected?: string; style?: Record<string, string | number>; children?: ReactNode }) {
  const box = useRef<HTMLDivElement>(null)
  const [edge, setEdge] = useState({ l: false, r: false })
  const measure = useCallback(() => {
    const el = box.current; if (!el) return
    const l = el.scrollLeft > 1, r = el.scrollLeft + el.clientWidth < el.scrollWidth - 1
    setEdge((e) => (e.l === l && e.r === r ? e : { l, r }))
  }, [])
  useEffect(() => {
    const el = box.current; if (!el) return
    measure()
    const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(measure) : null
    if (ro) { ro.observe(el); if (el.firstElementChild) ro.observe(el.firstElementChild) }
    return () => ro?.disconnect()
  }, [measure])
  useEffect(() => {
    const el = box.current; if (!el) return
    const on = el.querySelector<HTMLElement>('[aria-selected="true"]'); if (!on) return
    const a = on.offsetLeft, b = a + on.offsetWidth, pad = 40
    if (a < el.scrollLeft + pad) el.scrollLeft = Math.max(0, a - pad)
    else if (b > el.scrollLeft + el.clientWidth - pad) el.scrollLeft = b - el.clientWidth + pad
    measure()
  }, [selected, measure])
  const by = (dir: number) => { const el = box.current; if (el) el.scrollBy({ left: dir * el.clientWidth * PIPELINE_METRICS.scrollStep, behavior: 'smooth' }) }
  const top = 8 + PIPELINE_METRICS.mark / 2 - 12
  const arrow = (side: 'left' | 'right') => (
    <span style={{ position: 'absolute', top, ...(side === 'left' ? { left: -4 } : { right: -4 }), zIndex: 1, display: 'flex', borderRadius: 'var(--radius-pill)', background: 'var(--surface-raised)', boxShadow: 'var(--lift-1)' }}>
      <IconButton size={24} title={side === 'left' ? 'earlier steps' : 'later steps'} onClick={() => by(side === 'left' ? -1 : 1)}>
        <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'center' }}>{side === 'left' ? <Caret style={{ transform: 'rotate(135deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)' }} /> : <Caret open={false} />}</span>
      </IconButton>
    </span>
  )
  return (
    <div style={{ position: 'relative', fontFamily: 'var(--font-ui)', ...(style as CSSProperties) }}>
      {edge.l ? arrow('left') : null}
      <div ref={box} onScroll={measure} style={{ overflowX: 'auto', overflowY: 'hidden', scrollbarWidth: 'none', msOverflowStyle: 'none' }}>
        <div role="tablist" aria-label="Run steps" style={{ display: 'flex', alignItems: 'stretch', justifyContent: 'center', minWidth: 'min-content' }}>{children}</div>
      </div>
      {edge.r ? arrow('right') : null}
    </div>
  )
}

function Stop({ s, first, last, railIn, railOut, on, locked, onSelect, reduce, active }: { s: StopData; first: boolean; last: boolean; railIn: boolean; railOut: boolean; on: boolean; locked: boolean; onSelect?: (key: string) => void; reduce: boolean; active: boolean }) {
  const M = PIPELINE_METRICS
  const key = s.key || s.name
  const later = s.state === 'next'
  const [hover, ev] = useLit(locked)
  const top = 8 + M.mark / 2 - M.rail / 2
  const rail = (side: 'left' | 'right', moss: boolean) => <span aria-hidden="true" style={{ position: 'absolute', top, height: M.rail, ...(side === 'left' ? { left: 0 } : { right: 0 }), width: '50%', background: moss ? 'var(--accent-primary)' : 'var(--border-rule)' }} />
  return (
    <button type="button" role="tab" aria-selected={on} aria-disabled={locked || undefined} tabIndex={locked ? -1 : undefined} title={locked ? 'not started yet' : undefined} onMouseDown={locked ? (e) => e.preventDefault() : undefined} onClick={() => !locked && onSelect?.(key)} {...ev} style={{
      flex: '1 0 ' + M.stopMin + 'px', minWidth: M.stopMin, maxWidth: M.stopMax, position: 'relative', display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 7, padding: '8px 4px 10px',
      font: 'inherit', textAlign: 'center', cursor: locked ? 'default' : 'pointer', border: 0, borderRadius: 10, color: 'inherit',
      background: on ? PIPELINE_WASH.selected : hover ? PIPELINE_WASH.hover : 'transparent', transition: 'var(--transition-wash)',
    }}>
      {first ? null : rail('left', railIn)}
      {last ? null : rail('right', railOut)}
      <span style={{ position: 'relative', display: 'flex', alignItems: 'center', height: M.mark, gap: M.partGap }}>
        {s.parts && s.parts.length ? s.parts.map((p) => <Mark key={p.key} state={p.state} size={M.partMark} reduce={reduce} active={active} />) : <Mark state={s.state} size={M.mark} reduce={reduce} active={active} />}
      </span>
      {partWords(s.parts) ? <span style={{ position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)', whiteSpace: 'nowrap' }}>{partWords(s.parts)}</span> : null}
      <span style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 1, maxWidth: '100%' }}>
        <span style={{ fontSize: 12.5, fontWeight: on ? 600 : 500, lineHeight: 1.3, overflowWrap: 'anywhere', color: later && !on ? 'var(--text-3)' : 'var(--text-1)' }}>{s.name}{s.round && s.round > 1 ? ' ×' + s.round : ''}</span>
        {s.detail ? <span style={{ fontSize: 11, lineHeight: 1.35, color: 'var(--text-3)', overflowWrap: 'anywhere', textWrap: 'balance' }}>{s.detail}</span> : null}
      </span>
    </button>
  )
}
