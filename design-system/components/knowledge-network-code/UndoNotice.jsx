import React from 'react'
import { PillButton } from '../chrome/PillButton.jsx'
import { IconButton } from '../chrome/IconButton.jsx'

/** how long the notice stays, in ms. 5000, CHOSEN (owner's spec on GrownCard, 2026-10-03): long
 *  enough to read one line and reach the button, short enough not to be in the way. */
export const UNDO_MS = 5000

function useReducedMotion() {
  const q = typeof window !== 'undefined' && window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null
  const [r, setR] = React.useState(!!(q && q.matches))
  React.useEffect(() => { if (!q) return; const on = () => setR(q.matches); q.addEventListener ? q.addEventListener('change', on) : q.addListener(on); return () => (q.removeEventListener ? q.removeEventListener('change', on) : q.removeListener(on)) }, [])
  return r
}

/**
 * THE UNDO NOTICE after ▶ run (owner 2026-10-04). A small raised card that floats over the board:
 * one line saying what happened, an "undo" pill, and a thin bar that empties over `UNDO_MS`.
 *
 * IT WAITS WHILE YOU DO. Pointer over it, or keyboard focus in it, pauses the clock; leaving
 * resumes it from where it stopped. Under reduced motion the bar is not drawn and a quiet seconds
 * count says the same. Esc while focused in it dismisses it (the run goes ahead).
 *
 * Not a `Notice`: that one lives in the page and stays until its condition ends. This one floats,
 * and ends by itself.
 */
export function UndoNotice({ children, onUndo, onExpire, ms = UNDO_MS, style }) {
  const reduce = useReducedMotion()
  const [left, setLeft] = React.useState(ms)
  const [held, setHeld] = React.useState({ hover: false, focus: false })
  const done = React.useRef(false)
  const paused = held.hover || held.focus
  React.useEffect(() => {
    if (paused || done.current) return
    let last = Date.now()
    const id = setInterval(() => {
      const now = Date.now(); const d = now - last; last = now
      setLeft((l) => {
        const n = Math.max(0, l - d)
        if (n === 0 && !done.current) { done.current = true; setTimeout(() => onExpire && onExpire(), 0) }
        return n
      })
    }, 100)
    return () => clearInterval(id)
  }, [paused])
  const undo = () => { if (done.current) return; done.current = true; onUndo && onUndo() }
  const dismiss = () => { if (done.current) return; done.current = true; onExpire && onExpire() }
  return (
    <div role="status" aria-live="polite"
      onMouseEnter={() => setHeld((h) => ({ ...h, hover: true }))} onMouseLeave={() => setHeld((h) => ({ ...h, hover: false }))}
      onFocus={() => setHeld((h) => ({ ...h, focus: true }))} onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setHeld((h) => ({ ...h, focus: false })) }}
      onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); dismiss() } }}
      style={{ position: 'relative', boxSizing: 'border-box', display: 'flex', alignItems: 'center', gap: 14, maxWidth: 460, padding: '11px 12px 13px 16px', overflow: 'hidden', background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 12, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', fontSize: 13.5, lineHeight: 1.4, color: 'var(--text-1)', ...style }}>
      <span style={{ flex: '1 1 auto', minWidth: 0, overflowWrap: 'anywhere' }}>{children}</span>
      {reduce ? <span aria-hidden="true" style={{ flex: 'none', fontSize: 12, color: 'var(--text-3)', fontVariantNumeric: 'tabular-nums' }}>{Math.ceil(left / 1000)}s</span> : null}
      <span style={{ flex: 'none' }}><PillButton size="sm" onClick={undo}>undo</PillButton></span>
      {reduce ? null : <span aria-hidden="true" style={{ position: 'absolute', left: 0, bottom: 0, height: 2, width: (left / ms) * 100 + '%', background: 'var(--border-strong)', transition: paused ? 'none' : 'width 100ms linear' }} />}
    </div>
  )
}

/**
 * WHEN A CHANGE DID NOT REACH GITHUB (owner 2026-10-04): the same floating card as the undo
 * notice, but it STAYS until it is dealt with. A red dot, what did not save in plain words, why if
 * known, "try again" and ✕. The thing that failed has already gone back where it was (the card
 * snapped back, the answer box still holds its text), so this says only what did not happen.
 */
/** GITHUB CAN'T BE REACHED (owner 2026-10-04): ONE band across the top of the board, never a line on
 *  every card. Says what still works ("Runs keep going; changes wait until it's back") and when it
 *  was last reached. While it shows, every card change is refused at the source (drag:
 *  `CardDropVerdict`'s `offline`; buttons that write to GitHub: disabled, `title` = this sentence),
 *  so nothing has to be put back later. NEUTRAL, the hollow ring of "no run": acorn means "needs
 *  you" in this app and berry means failed, and neither is true; there is nothing to do but wait. */
export function GitHubUnreachable({ since, onRetry, style }) {
  return (
    <div role="status" style={{ boxSizing: 'border-box', display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap', padding: '7px 10px 7px 14px', borderRadius: 10, background: 'var(--surface-sunken)', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 13, lineHeight: 1.45, ...style }}>
      <span aria-hidden="true" style={{ flex: 'none', width: 7, height: 7, boxSizing: 'border-box', borderRadius: '50%', border: '1.5px solid var(--border-strong)' }} />
      <span style={{ flex: '1 1 260px', minWidth: 0 }}><b style={{ fontWeight: 600 }}>GitHub can’t be reached.</b> Runs keep going; changes to cards wait until it’s back.{since ? <span style={{ color: 'var(--text-2)' }}> Last reached {since}.</span> : null}</span>
      {onRetry ? <PillButton tone="quiet" onClick={onRetry}>try again</PillButton> : null}
    </div>
  )
}

export function SaveFailedNotice({ children, reason, onRetry, onDismiss, style }) {
  return (
    <div role="alert" style={{ boxSizing: 'border-box', display: 'flex', alignItems: 'center', gap: 12, maxWidth: 520, padding: '10px 10px 10px 16px', background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 12, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', fontSize: 13.5, lineHeight: 1.4, color: 'var(--text-1)', ...style }}>
      <span aria-hidden="true" style={{ flex: 'none', width: 8, height: 8, borderRadius: '50%', background: 'var(--state-danger)', alignSelf: 'center' }} />
      <span style={{ flex: '1 1 auto', minWidth: 0, display: 'flex', flexDirection: 'column', gap: 2, overflowWrap: 'anywhere' }}><span>{children}</span>{reason ? <span style={{ fontSize: 12.5, color: 'var(--text-2)' }}>{reason}</span> : null}</span>
      {onRetry ? <span style={{ flex: 'none' }}><PillButton size="sm" onClick={onRetry}>try again</PillButton></span> : null}
      {onDismiss ? <span style={{ flex: 'none', display: 'flex' }}><IconButton size={24} glyphSize={10} title="dismiss" onClick={onDismiss} /></span> : null}
    </div>
  )
}
