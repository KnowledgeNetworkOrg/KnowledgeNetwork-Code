/* eslint-disable react-refresh/only-export-components -- the port exports the design system's hook and helper beside the component, as its module does. */
import { useCallback, useRef, useState } from 'react'
import type { CSSProperties, MouseEvent, ReactNode } from 'react'

export interface IconButtonProps {
  /** `chrome` for a neutral act; `danger` for a destructive one, inked berry at rest so the warning arrives before the hover */
  tone?: 'chrome' | 'danger'
  /** box in px. The mark steps with it (10 below 22, 13 from 22) unless `glyphSize` says otherwise */
  size?: number
  /** the mark's own size, where the derived one is optically wrong */
  glyphSize?: number
  /** false hides it without unmounting, so nothing reflows when it comes back; untabbable and inert while hidden */
  reveal?: boolean
  /** tab order only, appearance untouched, for a control inside a cluster whose fade the parent owns */
  reachable?: boolean
  /** the act still applies but has nothing to do right now: dimmed, in place, not clickable */
  disabled?: boolean
  /** a typed mark in place of the drawn ✕ */
  glyph?: string
  children?: ReactNode
  /** the tooltip, and the accessible name unless `label` overrides it */
  title?: string
  label?: string
  onClick?: (e: MouseEvent<HTMLButtonElement>) => void
  /** on by default: these sit inside rows and cards that answer to clicks of their own */
  stopPropagation?: boolean
  /** position, plus `color`, `background` and `borderColor` for a held face. Nothing else: the tones are the component's */
  style?: CSSProperties
}

/** A stand-in for the design system's `CloseMark`, whose file is not in this repo. A drawn ✕ is
 *  centred by construction, where the typed character sat high and differed per machine. 1.25 is
 *  the stroke the design system documents for a 10px mark; the viewBox scales it with the size. */
function CloseMark({ size }: { size: number }) {
  return (
    <svg viewBox="0 0 10 10" width={size} height={size} aria-hidden="true" style={{ display: 'block' }}>
      <path d="M1.5 1.5l7 7M8.5 1.5l-7 7" fill="none" stroke="currentColor" strokeWidth="1.25" strokeLinecap="round" />
    </svg>
  )
}

/**
 * The system's round icon control: one shape and one set of manners for every small glyph act.
 *
 * The 1px border is reserved at rest (transparent), so hovering paints it in rather than adding
 * it; a border that appears on hover moves the mark and the control twitches under the pointer.
 */
export function IconButton({
  tone = 'chrome', size = 18, glyphSize, reveal = true, reachable = true, glyph,
  title, label, onClick, stopPropagation = true, style, children, disabled = false,
}: IconButtonProps) {
  const [hot, setHot] = useState(false)
  const markSize = glyphSize || (size >= 22 ? 13 : 10)
  const danger = tone === 'danger'
  const shown = reveal !== false
  const restInk = danger ? 'var(--state-danger)' : 'var(--text-2)'
  const hotInk = danger ? 'var(--berry-600)' : 'var(--text-1)'
  const hotFace = danger ? 'var(--state-danger-wash)' : 'var(--surface-hover)'
  const hotEdge = danger ? 'var(--state-danger)' : 'var(--border-rule)'
  // A held edge is folded into the border shorthand: React wipes a separately set `borderColor` when it re-applies a changed shorthand.
  const { borderColor: heldEdge, ...restStyle }: CSSProperties = style || {}
  return (
    <button
      type="button" title={wrapTip(title)} aria-label={label || title}
      disabled={disabled}
      tabIndex={shown && reachable ? 0 : -1}
      onClick={(e) => { if (disabled) return; if (stopPropagation) e.stopPropagation(); onClick?.(e) }}
      onMouseEnter={() => !disabled && setHot(true)}
      onMouseLeave={() => setHot(false)}
      onFocus={() => !disabled && setHot(true)}
      onBlur={() => setHot(false)}
      style={{
        width: size, height: size, padding: 0, flexShrink: 0,
        display: 'grid', placeItems: 'center', boxSizing: 'border-box',
        borderRadius: 'var(--radius-pill)',
        border: '1px solid ' + (heldEdge || (hot && !disabled ? hotEdge : 'transparent')),
        background: hot && !disabled ? hotFace : 'transparent',
        color: hot && !disabled ? hotInk : restInk,
        fontFamily: 'var(--font-ui)', fontSize: markSize, lineHeight: 1,
        cursor: disabled ? 'default' : 'pointer',
        userSelect: 'none', WebkitUserSelect: 'none',
        opacity: !shown ? 0 : disabled ? 0.35 : 1, pointerEvents: !shown ? 'none' : disabled ? 'none' : 'auto',
        transition: 'opacity var(--dur-fade) var(--ease-soft), var(--transition-wash)',
        ...restStyle,
      }}>{children || (glyph == null ? <CloseMark size={markSize} /> : glyph)}</button>
  )
}

/**
 * A clipped string says what it says, on hover: spread the result on the element that clips
 * (the one with `overflow: hidden`, never an ancestor, which does not overflow).
 *
 * It is a hook rather than an unconditional `title` so the tooltip appears only when the text is
 * really cut, and it measures on pointer entry because clipping depends on the laid-out width.
 * Both axes are checked, with 1px of tolerance for sub-pixel text metrics.
 */
export function useClipped<T extends HTMLElement = HTMLElement>(text?: string | null) {
  const ref = useRef<T>(null)
  const [cut, setCut] = useState(false)
  const onPointerEnter = useCallback(() => {
    const el = ref.current
    if (!el) return
    setCut(el.scrollWidth > el.clientWidth + 1 || el.scrollHeight > el.clientHeight + 1)
  }, [])
  return { ref, onPointerEnter, title: cut && text != null && text !== '' ? wrapTip(text) : undefined }
}

/**
 * Folds a tooltip into lines of about 44 characters on word boundaries: a native `title` holding a
 * long name draws one line the width of the screen, and newlines are the only shaping it honours.
 * A run longer than the measure with no break in it is cut anyway, or it would draw that line.
 *
 * An absent or empty string comes back `undefined`, never `''`: an empty `title` attribute also
 * suppresses an ancestor's tooltip, so `title={wrapTip(x)}` is correct for every x.
 */
export function wrapTip(text?: string | null, at?: number): string | undefined {
  const s = String(text == null ? '' : text).trim()
  if (!s) return undefined
  const measure = at || 44
  if (s.length <= measure) return s
  const words: string[] = []
  for (const word of s.split(/\s+/)) {
    if (word.length <= measure) { words.push(word); continue }
    for (let i = 0; i < word.length; i += measure) words.push(word.slice(i, i + measure))
  }
  const out: string[] = []
  let line = ''
  for (const word of words) {
    if (!line) { line = word }
    else if ((line + ' ' + word).length > measure) { out.push(line); line = word }
    else { line += ' ' + word }
  }
  if (line) out.push(line)
  return out.join('\n')
}
