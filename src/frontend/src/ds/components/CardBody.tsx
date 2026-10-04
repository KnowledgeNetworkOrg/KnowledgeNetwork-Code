/* eslint-disable react-refresh/only-export-components -- the port exports the design system's parser, metrics and helpers beside the components, as its module does. */
import { useMemo, useState } from 'react'
import type { CSSProperties } from 'react'
import { Caret } from './TreeRow'
import { CardLink } from './IssueCard'

export interface CardBodyProps {
  /** the issue body as GitHub stores it, unrendered markdown. Do not strip the headings: they ARE the folds */
  markdown: string
  /** the small label above it; default "the card, as written on GitHub" */
  label?: string
  /** skip the "Done when" section: `CardChecklist` draws it in the side column instead */
  omitDoneWhen?: boolean
}

interface CheckItem { done: boolean; text: string }
type CheckBlock = { t: 'check'; items: CheckItem[] }
type ListBlock = { t: 'ul' | 'ol'; items: string[] }
export type CardBodyBlock = { t: 'p'; text: string } | ListBlock | CheckBlock | { t: 'code'; lines: string[] }
interface CardBodySection { heading: string; blocks: CardBodyBlock[]; gap?: boolean }

/** `indent` 24 is derived: the 14px caret column plus the row's 10px gap, so a section's text
 *  starts under its heading's first letter. `rowPad` 11 is chosen. */
export const CARD_BODY = { indent: 24, rowPad: 11, caretCol: 14 }

/** GitHub issue markdown → { intro, sections }. Handles what cards use: "##"/"###" headings,
 *  paragraphs, "-" and "1." lists, "- [ ]"/"- [x]" checkboxes, ``` code fences, `code` and
 *  **bold** inline. Anything else is kept as a paragraph. */
export function ParseCardBody(md: string) {
  const intro: { blocks: CardBodyBlock[]; gap?: boolean } = { blocks: [] }
  const sections: CardBodySection[] = []
  let cur: { blocks: CardBodyBlock[]; gap?: boolean } = intro
  let code: string[] | null = null
  for (const raw of String(md || '').replace(/\r/g, '').split('\n')) {
    const l = raw.replace(/\s+$/, '')
    if (code) { if (/^\s*```/.test(l)) { cur.blocks.push({ t: 'code', lines: code }); code = null } else code.push(raw); continue }
    if (/^\s*```/.test(l)) { code = []; continue }
    const h = l.match(/^#{1,3}\s+(.*)/)
    if (h) { const s: CardBodySection = { heading: h[1].trim(), blocks: [] }; cur = s; sections.push(s); continue }
    if (!l.trim()) { cur.gap = true; continue }
    const last = cur.blocks[cur.blocks.length - 1]
    const brk = cur.gap; cur.gap = false
    const box = l.match(/^\s*[-*] \[( |x|X)\] (.*)/)
    if (box) { const it = { done: box[1] !== ' ', text: box[2] }; if (last && last.t === 'check') last.items.push(it); else cur.blocks.push({ t: 'check', items: [it] }); continue }
    const li = l.match(/^\s*([-*]|\d+\.) (.*)/)
    if (li) { const t = /\d/.test(li[1]) ? 'ol' : 'ul'; if (last && (last.t === 'ul' || last.t === 'ol') && last.t === t) last.items.push(li[2]); else cur.blocks.push({ t, items: [li[2]] }); continue }
    if (last && last.t === 'p' && !brk) last.text += ' ' + l.trim(); else cur.blocks.push({ t: 'p', text: l.trim() })
  }
  if (code) cur.blocks.push({ t: 'code', lines: code })
  return { intro: intro.blocks, sections }
}

/** A closed section's size, in words. Checkboxes win, then numbered steps, then a list (called
 *  "files" when every item starts with a `code` path), then "with code". Empty when none fit. */
export function CardSectionSize(blocks: CardBodyBlock[]) {
  const c = blocks.find((b): b is CheckBlock => b.t === 'check'); if (c) return c.items.filter((x) => x.done).length + ' of ' + c.items.length + ' checked'
  const o = blocks.find((b): b is ListBlock => b.t === 'ol'); if (o) return o.items.length + (o.items.length === 1 ? ' step' : ' steps')
  const u = blocks.find((b): b is ListBlock => b.t === 'ul'); if (u) { const files = u.items.every((x) => /^`[^`]*[/.][^`]*`/.test(x)); return u.items.length + (files ? (u.items.length === 1 ? ' file' : ' files') : (u.items.length === 1 ? ' item' : ' items')) }
  if (blocks.some((b) => b.t === 'code')) return 'with code'
  return ''
}

function firstLine(blocks: CardBodyBlock[]) {
  const b = blocks[0]; if (!b) return ''
  const t = b.t === 'p' ? b.text : b.t === 'code' ? b.lines[0] || '' : b.t === 'check' ? b.items[0].text : b.items[0]
  return String(t).replace(/`|\*\*/g, '')
}

function CheckBox({ done }: { done: boolean }) {
  return <span aria-hidden="true" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', width: 13, height: 13, marginTop: 3.5, boxSizing: 'border-box', border: '1.5px solid ' + (done ? 'var(--accent-primary)' : 'var(--border-strong)'), background: done ? 'var(--accent-primary)' : 'transparent', borderRadius: 3 }}>{done ? <svg width="9" height="9" viewBox="0 0 9 9"><path d="M1.6 4.6l2 2 3.8-4.2" fill="none" stroke="var(--surface-raised)" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg> : null}</span>
}

const CODE: CSSProperties = { fontFamily: 'var(--font-mono)', fontSize: '0.88em', background: 'var(--surface-sunken)', padding: '1px 4px', borderRadius: 4 }
function Inline({ s }: { s: string }) {
  return String(s).split(/(`[^`]+`|\*\*[^*]+\*\*)/).map((p, i) => p.startsWith('`') && p.length > 1 ? <code key={i} style={CODE}>{p.slice(1, -1)}</code> : p.startsWith('**') && p.length > 3 ? <b key={i} style={{ fontWeight: 600 }}>{p.slice(2, -2)}</b> : p)
}
const PROSE: CSSProperties = { margin: 0, fontSize: 13.5, lineHeight: 1.6, maxWidth: '68ch', textWrap: 'pretty', overflowWrap: 'anywhere' }
// The screen-reader span carries "done:" / "not done:", since the drawn box says it to the eye only.
const SR_ONLY: CSSProperties = { position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)' }
function Blocks({ blocks }: { blocks: CardBodyBlock[] }) {
  return blocks.map((b, i) => {
    if (b.t === 'p') return <p key={i} style={PROSE}><Inline s={b.text} /></p>
    if (b.t === 'code') return <pre key={i} style={{ margin: 0, padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-raised)', fontFamily: 'var(--font-mono)', fontSize: 12, lineHeight: 1.55, overflow: 'auto', maxWidth: '100%' }}>{b.lines.join('\n')}</pre>
    if (b.t === 'check') return (
      <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>{b.items.map((it, j) => (
        <div key={j} style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', gap: 9, fontSize: 13.5, lineHeight: 1.5, maxWidth: '68ch', color: it.done ? 'var(--text-2)' : 'var(--text-1)' }}>
          <CheckBox done={it.done} />
          <span style={{ overflowWrap: 'anywhere' }}><span style={SR_ONLY}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
        </div>))}</div>
    )
    const Tag = b.t
    return <Tag key={i} style={{ ...PROSE, paddingLeft: 20, display: 'flex', flexDirection: 'column', gap: 4, lineHeight: 1.55 }}>{b.items.map((it, j) => <li key={j}><Inline s={it} /></li>)}</Tag>
  })
}

function SectionRow({ s, open, first, onToggle }: { s: CardBodySection; open: boolean; first: boolean; onToggle: () => void }) {
  const [hot, setHot] = useState(false)
  const size = CardSectionSize(s.blocks)
  return (
    <div style={{ borderTop: first ? 0 : '1px solid var(--border-hair)' }}>
      <button type="button" aria-expanded={open} onClick={onToggle} onMouseEnter={() => setHot(true)} onMouseLeave={() => setHot(false)}
        style={{ display: 'grid', gridTemplateColumns: CARD_BODY.caretCol + 'px auto minmax(0,1fr) auto', gap: 10, alignItems: 'baseline', width: 'calc(100% + 16px)', margin: '0 -8px', padding: CARD_BODY.rowPad + 'px 8px', border: 0, borderRadius: 6, background: hot ? 'var(--surface-hover)' : 'transparent', font: 'inherit', textAlign: 'left', cursor: 'pointer', color: 'var(--text-1)' }}>
        <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', alignSelf: 'center', color: 'var(--text-3)' }}><Caret open={open} /></span>
        <span style={{ fontSize: 14.5, fontWeight: 600 }}>{s.heading}</span>
        <span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', fontSize: 13, color: 'var(--text-3)' }}>{open ? '' : firstLine(s.blocks)}</span>
        <span style={{ fontSize: 12, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>{size}</span>
      </button>
      {open && s.blocks.length ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '0 0 16px ' + CARD_BODY.indent + 'px' }}><Blocks blocks={s.blocks} /></div> : null}
    </div>
  )
}

/** the heading the checklist lives under. Matched case-insensitively, ignoring a trailing colon. */
export const DONE_WHEN_HEADING = 'done when'
const isDoneWhen = (h: unknown) => String(h).trim().replace(/:$/, '').toLowerCase() === DONE_WHEN_HEADING

/** The checkboxes under the card's "Done when" heading, or []: the first checkbox list there. */
export function CardDoneWhen(markdown: string) {
  const s = ParseCardBody(markdown).sections.find((x) => isDoneWhen(x.heading))
  const c = s && s.blocks.find((b): b is CheckBlock => b.t === 'check')
  return c ? c.items : []
}

/** The done-when checklist for the popup's side column: visible from every stop, because it is
 *  what a step and a finished run are judged against. Read-only: it shows what GitHub has, and
 *  ticking from here would be writing back to the issue, which is a separate feature. */
export function CardChecklist({ items = [], label = 'done when' }: { items?: Array<{ done: boolean; text: string }>; label?: string }) {
  if (!items.length) return null
  const n = items.filter((x) => x.done).length
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 7, fontFamily: 'var(--font-ui)' }}>
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 8 }}>
        <span style={{ fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)', marginRight: 'auto' }}>{label}</span>
        <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{n} of {items.length}</span>
      </div>
      <div role="list" style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>{items.map((it, j) => (
        <div role="listitem" key={j} style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', gap: 8, fontSize: 12.5, lineHeight: 1.45, color: it.done ? 'var(--text-2)' : 'var(--text-1)' }}>
          <CheckBox done={it.done} />
          <span style={{ overflowWrap: 'anywhere' }}><span style={SR_ONLY}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
        </div>))}</div>
    </div>
  )
}

/**
 * The card's own text, in sections that fold. A card must be self-contained (the agent reads only
 * the issue and the repo), so cards run long; folding keeps the whole card on one screen, closed.
 * Text before the first heading is always open with no row; each "## heading" is a row with a
 * caret, its first line while closed and its size on the right; the first section starts open and
 * the rest closed; "Open all" / "Close all" appears from two sections up. A card with no
 * headings is one open block. Which sections are open is not remembered, so key it by card number.
 */
export function CardBody({ markdown, label = 'the card, as written on GitHub', omitDoneWhen = false }: CardBodyProps) {
  const parsed = useMemo(() => ParseCardBody(markdown), [markdown])
  const body = omitDoneWhen ? { intro: parsed.intro, sections: parsed.sections.filter((s) => !isDoneWhen(s.heading)) } : parsed
  const [open, setOpen] = useState<Record<number, boolean>>(() => ({ 0: true }))
  const n = body.sections.length
  const all = n > 0 && body.sections.every((_, i) => open[i])
  const sl: CSSProperties = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 10, fontFamily: 'var(--font-ui)', color: 'var(--text-1)', maxWidth: 820 }}>
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 12 }}>
        <span style={{ ...sl, marginRight: 'auto' }}>{label}</span>
        {n > 1 ? <CardLink onClick={() => setOpen(all ? {} : Object.fromEntries(body.sections.map((_, i) => [i, true])))} style={{ fontSize: 12.5 }}>{all ? 'Close all' : 'Open all'}</CardLink> : null}
      </div>
      {body.intro.length ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: n ? 6 : 0 }}><Blocks blocks={body.intro} /></div> : null}
      {n ? <div style={{ display: 'flex', flexDirection: 'column' }}>{body.sections.map((s, i) => <SectionRow key={i} s={s} first={!i} open={!!open[i]} onToggle={() => setOpen({ ...open, [i]: !open[i] })} />)}</div> : null}
    </div>
  )
}
