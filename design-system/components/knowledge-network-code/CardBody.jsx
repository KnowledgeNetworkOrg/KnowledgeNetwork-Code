import React from 'react'
import { Caret } from '../nav/TreeRow.jsx'
import { CardLink } from './IssueCard.jsx'

/**
 * THE CARD'S OWN TEXT, in sections that fold (owner 2026-10-04, option C of
 * `ideas/card-body-rig.html`). The popup's body when the card stop is selected. A Knowledge Network
 * Code card must be self-contained (the agent reads only the issue and the repo), so cards run long;
 * this keeps the whole card on one screen, closed.
 *
 *   text before the first heading   always shown, open, no row
 *   each "## heading"               a row: caret, the heading, its first line while closed, its
 *                                   size on the right ("4 steps", "3 files", "0 of 5 checked")
 *   the first section               starts open; the rest start closed
 *   "Open all" / "Close all"        top right, once there are two sections or more
 *
 * A card with no headings is one open block of text: nothing to fold.
 */

/** the numbers. `indent` 24 is DERIVED: the 14px caret column plus the row's 10px gap, so a
 *  section's text starts under its heading's first letter. `rowPad` 11 is CHOSEN. */
export const CARD_BODY = { indent: 24, rowPad: 11, caretCol: 14 }

/** GitHub issue markdown → { intro, sections }. Handles what cards use: "##"/"###" headings,
 *  paragraphs, "-" and "1." lists, "- [ ]"/"- [x]" checkboxes, ``` code fences, `code` and
 *  **bold** inline. Anything else is kept as a paragraph. Capitalised, so it reaches the namespace. */
export function ParseCardBody(md) {
  const intro = { blocks: [] }
  const sections = []
  let cur = intro
  let code = null
  for (const raw of String(md || '').replace(/\r/g, '').split('\n')) {
    const l = raw.replace(/\s+$/, '')
    if (code) { if (/^\s*```/.test(l)) { cur.blocks.push({ t: 'code', lines: code }); code = null } else code.push(raw); continue }
    if (/^\s*```/.test(l)) { code = []; continue }
    const h = l.match(/^#{1,3}\s+(.*)/)
    if (h) { cur = { heading: h[1].trim(), blocks: [] }; sections.push(cur); continue }
    if (!l.trim()) { cur.gap = true; continue }
    const last = cur.blocks[cur.blocks.length - 1]
    const brk = cur.gap; cur.gap = false
    let m
    if ((m = l.match(/^\s*[-*] \[( |x|X)\] (.*)/))) { const it = { done: m[1] !== ' ', text: m[2] }; if (last && last.t === 'check') last.items.push(it); else cur.blocks.push({ t: 'check', items: [it] }); continue }
    if ((m = l.match(/^\s*([-*]|\d+\.) (.*)/))) { const t = /\d/.test(m[1]) ? 'ol' : 'ul'; if (last && last.t === t) last.items.push(m[2]); else cur.blocks.push({ t, items: [m[2]] }); continue }
    if (last && last.t === 'p' && !brk) last.text += ' ' + l.trim(); else cur.blocks.push({ t: 'p', text: l.trim() })
  }
  if (code) cur.blocks.push({ t: 'code', lines: code })
  return { intro: intro.blocks, sections }
}

/** a closed section's size, in words. Checkboxes win, then numbered steps, then a list (called
 *  "files" when every item starts with a `code` path), then "with code". Empty when none fit. */
export function CardSectionSize(blocks) {
  const c = blocks.find((b) => b.t === 'check'); if (c) return c.items.filter((x) => x.done).length + ' of ' + c.items.length + ' checked'
  const o = blocks.find((b) => b.t === 'ol'); if (o) return o.items.length + (o.items.length === 1 ? ' step' : ' steps')
  const u = blocks.find((b) => b.t === 'ul'); if (u) { const files = u.items.every((x) => /^`[^`]*[/.][^`]*`/.test(x)); return u.items.length + (files ? (u.items.length === 1 ? ' file' : ' files') : (u.items.length === 1 ? ' item' : ' items')) }
  if (blocks.some((b) => b.t === 'code')) return 'with code'
  return ''
}

function firstLine(blocks) {
  const b = blocks[0]; if (!b) return ''
  const t = b.t === 'p' ? b.text : b.t === 'code' ? b.lines[0] || '' : b.items ? (b.items[0].text || b.items[0]) : ''
  return String(t).replace(/`|\*\*/g, '')
}

function CheckBox({ done }) {
  return <span aria-hidden="true" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', width: 13, height: 13, marginTop: 3.5, boxSizing: 'border-box', border: '1.5px solid ' + (done ? 'var(--accent-primary)' : 'var(--border-strong)'), background: done ? 'var(--accent-primary)' : 'transparent', borderRadius: 3 }}>{done ? <svg width="9" height="9" viewBox="0 0 9 9"><path d="M1.6 4.6l2 2 3.8-4.2" fill="none" stroke="var(--surface-raised)" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg> : null}</span>
}

const CODE = { fontFamily: 'var(--font-mono)', fontSize: '0.88em', background: 'var(--surface-sunken)', padding: '1px 4px', borderRadius: 4 }
function Inline({ s }) {
  return String(s).split(/(`[^`]+`|\*\*[^*]+\*\*)/).map((p, i) => p.startsWith('`') && p.length > 1 ? <code key={i} style={CODE}>{p.slice(1, -1)}</code> : p.startsWith('**') && p.length > 3 ? <b key={i} style={{ fontWeight: 600 }}>{p.slice(2, -2)}</b> : p)
}
const PROSE = { margin: 0, fontSize: 13.5, lineHeight: 1.6, maxWidth: '68ch', textWrap: 'pretty', overflowWrap: 'anywhere' }
function Blocks({ blocks }) {
  return blocks.map((b, i) => {
    if (b.t === 'p') return <p key={i} style={PROSE}><Inline s={b.text} /></p>
    if (b.t === 'code') return <pre key={i} style={{ margin: 0, padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-raised)', fontFamily: 'var(--font-mono)', fontSize: 12, lineHeight: 1.55, overflow: 'auto', maxWidth: '100%' }}>{b.lines.join('\n')}</pre>
    if (b.t === 'check') return (
      <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>{b.items.map((it, j) => (
        <div key={j} style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', gap: 9, fontSize: 13.5, lineHeight: 1.5, maxWidth: '68ch', color: it.done ? 'var(--text-2)' : 'var(--text-1)' }}>
          <CheckBox done={it.done} />
          <span style={{ overflowWrap: 'anywhere' }}><span style={{ position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)' }}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
        </div>))}</div>
    )
    const Tag = b.t
    return <Tag key={i} style={{ ...PROSE, paddingLeft: 20, display: 'flex', flexDirection: 'column', gap: 4, lineHeight: 1.55 }}>{b.items.map((it, j) => <li key={j}><Inline s={it} /></li>)}</Tag>
  })
}

function SectionRow({ s, open, first, onToggle }) {
  const [hot, setHot] = React.useState(false)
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
const isDoneWhen = (h) => String(h).trim().replace(/:$/, '').toLowerCase() === DONE_WHEN_HEADING

/** the card's "Done when" checkboxes, from its markdown: `[{ done, text }]`, or [] when it has
 *  none. Reads the first checkbox list under a "Done when" heading. Capitalised: reaches the namespace. */
export function CardDoneWhen(markdown) {
  const s = ParseCardBody(markdown).sections.find((x) => isDoneWhen(x.heading))
  const c = s && s.blocks.find((b) => b.t === 'check')
  return c ? c.items : []
}

/** THE DONE-WHEN CHECKLIST, for the popup's side column (owner 2026-10-04): visible from every
 *  stop, because it is what you judge a step and a finished run against. READ-ONLY: it shows what
 *  GitHub has; ticking from here would be writing back to the issue, a separate feature. A count
 *  beside the label ("1 of 3"). */
export function CardChecklist({ items = [], label = 'done when' }) {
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
          <span style={{ overflowWrap: 'anywhere' }}><span style={{ position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)' }}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
        </div>))}</div>
    </div>
  )
}

export function CardBody({ markdown, label = 'the card, as written on GitHub', omitDoneWhen = false }) {
  const parsed = React.useMemo(() => ParseCardBody(markdown), [markdown])
  const body = omitDoneWhen ? { intro: parsed.intro, sections: parsed.sections.filter((s) => !isDoneWhen(s.heading)) } : parsed
  const [open, setOpen] = React.useState(() => ({ 0: true }))
  const n = body.sections.length
  const all = n > 0 && body.sections.every((_, i) => open[i])
  const sl = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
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
