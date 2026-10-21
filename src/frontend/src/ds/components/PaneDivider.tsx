/* eslint-disable react-refresh/only-export-components -- the port exports the design system's clamp arithmetic beside the component, as its module does. */
import { useState } from 'react'
import type { CSSProperties, PointerEvent as ReactPointerEvent, KeyboardEvent as ReactKeyboardEvent } from 'react'

/** The strip is 14px and the hairline 1px inside it: a 1px target is not a target. `lineHover` is the swell under a gesture; the key steps let a divider move without a mouse. */
export const PANE_DIVIDER_METRICS = { hit: 14, line: 1, lineHover: 2, inset: 6, keyStep: 16, keyStepBig: 64 }
const D = PANE_DIVIDER_METRICS

export interface PaneFit {
  narrowBelow?: number
  floor?: number
}

export function paneFit(fit?: PaneFit | null): { narrowBelow: number; floor: number } {
  const narrowBelow = fit && Number.isFinite(fit.narrowBelow) ? fit.narrowBelow : undefined
  const floor = fit && Number.isFinite(fit.floor) ? fit.floor : narrowBelow
  return { narrowBelow: narrowBelow === undefined ? (floor ?? 0) : narrowBelow, floor: floor === undefined ? 0 : floor }
}

/** A drag moves one boundary and never cascades: when the neighbour reaches its floor the handle stops. The total is preserved and every other pane is untouched. */
export function clampDesk({ sizes = [], index = 0, delta = 0, fits = [] }: { sizes?: number[]; index?: number; delta?: number; fits?: (PaneFit | null | undefined)[] } = {}): number[] {
  const out = sizes.slice()
  const a = index, b = index + 1
  if (!(a >= 0 && b < out.length)) return out
  const fa = paneFit(fits[a]), fb = paneFit(fits[b])
  const giveA = Math.max(0, out[a] - fa.floor)
  const giveB = Math.max(0, out[b] - fb.floor)
  const d = Math.max(-giveA, Math.min(giveB, delta))
  out[a] = out[a] + d
  out[b] = out[b] - d
  return out
}

/** How far this boundary can travel, in the left pane's coordinate: the same numbers `clampDesk` clamps with. */
export function deskBounds({ sizes = [], index = 0, fits = [] }: { sizes?: number[]; index?: number; fits?: (PaneFit | null | undefined)[] } = {}): { now: number; min: number; max: number } {
  const a = index, b = index + 1
  if (!(a >= 0 && b < sizes.length)) return { min: 0, max: 0, now: 0 }
  const fa = paneFit(fits[a]), fb = paneFit(fits[b])
  return {
    now: sizes[a],
    min: Math.min(sizes[a], fa.floor),
    max: Math.max(sizes[a], sizes[a] + Math.max(0, sizes[b] - fb.floor)),
  }
}

export interface PaneDividerProps {
  orientation?: 'vertical' | 'horizontal'
  onDrag?: (delta: number) => void
  onDragEnd?: (delta: number) => void
  onReset?: () => void
  now?: number
  value?: number
  min?: number
  max?: number
  label?: string
  disabled?: boolean
  style?: CSSProperties
}

/**
 * The drag handle between two panes: a 14px hit strip reporting px travel, never its own width.
 * It sits where the host's flex layout puts it, so a stored width can never push it out of reach.
 * Arrows nudge, Home/End run to the bounds and Enter/Space resets; every key goes through the same
 * `onDrag`/`onDragEnd` pair as the pointer, and `onDragEnd` hands back the gesture's total travel so
 * the host re-runs its clamp rather than reading stale state.
 */
export function PaneDivider({ orientation = 'vertical', onDrag, onDragEnd, onReset, now, value, min, max, label = 'resize the panes', disabled, style }: PaneDividerProps) {
  const [hot, setHot] = useState(false)
  const [dragging, setDragging] = useState(false)
  const vertical = orientation !== 'horizontal'

  const nudge = (px: number) => { if (onDrag) onDrag(px); if (onDragEnd) onDragEnd(px) }

  const onPointerDown = (e: ReactPointerEvent<HTMLDivElement>) => {
    if (disabled || e.button !== 0) return
    e.preventDefault()
    setDragging(true)
    const start = vertical ? e.clientX : e.clientY
    let travel = 0
    // Listeners go on `window`: a 14px target is left behind by the first fast flick.
    const mv = (ev: PointerEvent) => {
      travel = (vertical ? ev.clientX : ev.clientY) - start
      if (onDrag) onDrag(travel)
    }
    const end = (cancelled: boolean) => {
      setDragging(false)
      if (cancelled) { travel = 0; if (onDrag) onDrag(0) }
      if (onDragEnd) onDragEnd(travel)
      window.removeEventListener('pointermove', mv); window.removeEventListener('pointerup', up); window.removeEventListener('pointercancel', cancel)
    }
    const up = () => end(false)
    const cancel = () => end(true)
    window.addEventListener('pointermove', mv); window.addEventListener('pointerup', up); window.addEventListener('pointercancel', cancel)
  }

  const onKeyDown = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (disabled) return
    const big = e.shiftKey ? D.keyStepBig : D.keyStep
    const k = e.key
    const back = vertical ? 'ArrowLeft' : 'ArrowUp'
    const fwd = vertical ? 'ArrowRight' : 'ArrowDown'
    if (k === back) { e.preventDefault(); nudge(-big) }
    else if (k === fwd) { e.preventDefault(); nudge(big) }
    // Home/End ask for more than the bounds and let the host's clamp answer.
    else if (k === 'Home') { e.preventDefault(); nudge(-1e6) }
    else if (k === 'End') { e.preventDefault(); nudge(1e6) }
    else if ((k === 'Enter' || k === ' ') && onReset) { e.preventDefault(); onReset() }
  }

  const lit = dragging || hot
  const lineW = lit ? D.lineHover : D.line
  return (
    <div role="separator" aria-orientation={vertical ? 'vertical' : 'horizontal'} tabIndex={disabled ? undefined : 0}
      aria-label={label} aria-disabled={disabled ? 'true' : undefined}
      aria-valuenow={Number.isFinite(now) ? Math.round(now as number) : Number.isFinite(value) ? Math.round(value as number) : undefined}
      aria-valuemin={Number.isFinite(min) ? Math.round(min as number) : undefined}
      aria-valuemax={Number.isFinite(max) ? Math.round(max as number) : undefined}
      title={disabled ? undefined : 'drag to resize \u00b7 double-click to reset'}
      onPointerDown={onPointerDown} onDoubleClick={disabled ? undefined : onReset} onKeyDown={onKeyDown}
      onMouseEnter={() => setHot(true)} onMouseLeave={() => setHot(false)}
      onFocus={() => setHot(true)} onBlur={() => setHot(false)}
      style={{
        flex: 'none', position: 'relative', outline: 'none', touchAction: 'none',
        ...(vertical ? { width: D.hit, alignSelf: 'stretch' } : { height: D.hit, width: '100%' }),
        // The system's own arrows: Chrome on Windows draws its split cursors as a grey bitmap.
        cursor: disabled ? 'default' : (vertical ? 'ew-resize' : 'ns-resize'),
        ...style,
      }}>
      <div aria-hidden="true" style={{
        position: 'absolute',
        ...(vertical
          ? { top: 0, bottom: 0, left: D.inset - lineW / 2, width: lineW }
          : { left: 0, right: 0, top: D.inset - lineW / 2, height: lineW }),
        // Nothing at rest: the panes' own frames already draw the boundary; the mark answers a gesture.
        background: dragging ? 'var(--accent-primary)' : lit ? 'var(--border-frame)' : 'transparent',
        transition: 'background var(--dur-hover) var(--ease-soft), width .12s var(--ease-soft), height .12s var(--ease-soft)',
      }} />
    </div>
  )
}

/** The same arithmetic under a reachable name. FOR THIS SIDE ONLY: a port imports the functions. */
export const DeskMath = { fit: paneFit, clamp: clampDesk, bounds: deskBounds, METRICS: PANE_DIVIDER_METRICS }
