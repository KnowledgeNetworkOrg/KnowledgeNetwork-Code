/* eslint-disable react-refresh/only-export-components -- the port exports the design system's parser, metrics and helpers beside the components, as its module does. */
import { createContext, memo, useContext, useMemo, useRef, useState } from 'react'
import type { CSSProperties, Dispatch, ReactNode, SetStateAction } from 'react'
import { Caret } from './TreeRow'
import { CardAssignees, CardLink } from './IssueCard'
import { OpenedAt } from './CardPopup'
import { PillButton } from './PillButton'

export interface CardBodyProps {
  /** the issue body as GitHub stores it, unrendered markdown. Do not strip the headings: they ARE the folds */
  markdown: string
  /** the small label above it; default "the card, as written on GitHub" */
  label?: string
  /** the card's repository, "owner/name": a bare #123 in the text links to that issue, as GitHub does */
  repository?: string
  /** @deprecated ignored since 2026-10-06 (owner): the text is drawn exactly as written. Stop passing it, and take `CardChecklist` out of the popup's aside */
  omitDoneWhen?: boolean
}

interface CheckItem { done: boolean; text: string }
export type CardBodyBlock =
  | { t: 'p'; text: string }
  | { t: 'ul' | 'ol'; items: string[]; depths: number[]; start?: number }
  | { t: 'check'; items: CheckItem[] }
  | { t: 'code'; lines: string[] }
  | { t: 'quote'; alert?: string; blocks: CardBodyBlock[] }
  | { t: 'table'; head: string[]; rows: string[][] }
  | { t: 'hr' }
export interface CardBodySection { heading: string; blocks: CardBodyBlock[]; subs: CardBodySection[] }

/** `indent` 24 is derived: the 14px caret column plus the row's 10px gap, so a section's text
 *  starts under its heading's first letter. `rowPad` 11 is chosen. `marker` 20 is chosen: wide
 *  enough for "10." and one sub-point level's indent. */
export const CARD_BODY = { indent: 24, rowPad: 11, caretCol: 14, marker: 20 }

const HTML_TAG = '</?(?:details|summary|p|div|span|sub|sup|kbd|b|i|em|strong|br)\\b[^>]*>'
const HTML_TAG_G = new RegExp(HTML_TAG, 'gi')
const TAG_ONLY = new RegExp('^' + HTML_TAG + '$', 'i')
const INLINE = /(`[^`]+`|<https?:\/\/[^>\s]+>|!\[[^\]]*\]\([^)\s]+\)|\[[^\]]+\]\([^)\s]+\)|\*\*.+?\*\*|~~.+?~~|\*[^*\s](?:[^*]*[^*\s])?\*|https?:\/\/[^\s<>()]*[^\s<>().,;:!?'"]|(?<![\w/#&])(?:[\w.-]+\/[\w.-]+)?#\d+\b|(?<![\w`])@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?|<\/?(?:details|summary|p|div|span|sub|sup|kbd|b|i|em|strong|br)\b[^>]*>|\\[\\`*_{}[\]()#+.!>|~-])/i

/** GitHub issue markdown → { intro, sections }. Handles what cards use: headings ("#" to "######";
 *  the highest level used is the folds, and every deeper heading is a fold INSIDE the section above
 *  it), paragraphs, lists, checkboxes, "|" tables, code fences, "> " quotes, "---" rules, and the
 *  inline forms GitHub renders. HTML comments are dropped; the few tags issues use read as text. */
export function ParseCardBody(md: string): { intro: CardBodyBlock[]; sections: CardBodySection[] } {
  const intro: { blocks: CardBodyBlock[]; gap?: boolean } = { blocks: [] }
  const sections: Array<{ heading: string; level: number; blocks: CardBodyBlock[]; gap?: boolean }> = []
  let cur: { blocks: CardBodyBlock[]; gap?: boolean; heading?: string; level?: number } = intro
  let code: string[] | null = null
  let quote: string[] | null = null
  const flat = (x: CardBodySection): CardBodyBlock[] => [
    { t: 'p', text: '**' + x.heading + '**' },
    ...x.blocks,
    ...(x.subs || []).flatMap(flat),
  ]
  const endQuote = () => {
    const lines = quote
    if (!lines) return
    const al = lines[0]?.match(/^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$/i) ?? null
    const q = ParseCardBody((al ? lines.slice(1) : lines).join('\n'))
    cur.blocks.push({
      t: 'quote',
      alert: al ? al[1][0] + al[1].slice(1).toLowerCase() : undefined,
      blocks: q.intro.concat(...q.sections.map(flat)),
    })
    quote = null
  }
  let comment = false
  for (const raw of String(md || '').replace(/\r/g, '').split('\n')) {
    let l = raw.replace(/\s+$/, '')
    if (code) { if (/^\s*```/.test(l)) { cur.blocks.push({ t: 'code', lines: code }); code = null } else code.push(raw); continue }
    // an HTML comment, one line or many, is never shown (GitHub hides it; issue templates are full of them)
    if (comment) { const e = l.indexOf('-->'); if (e < 0) continue; l = l.slice(e + 3); comment = false }
    if (l.indexOf('<!--') >= 0) {
      // outside `code` only: a card that writes `<!--` in backticks is talking about a comment
      l = l.split(/(`[^`]*`)/).map((x, j) => (j % 2 ? x : x.replace(/<!--.*?-->/g, ''))).join('')
      const open = l.split(/(`[^`]*`)/).reduce((at, x, j, all) => (at >= 0 || j % 2 || x.indexOf('<!--') < 0 ? at : all.slice(0, j).join('').length + x.indexOf('<!--')), -1)
      if (open >= 0) { l = l.slice(0, open); comment = true }
      if (!l.trim()) { if (!comment) cur.gap = true; continue }
    }
    if (/^\s*<\/?details[^>]*>\s*$/i.test(l)) continue
    l = l.replace(/^\s*<summary>(.*?)<\/summary>\s*$/i, '**$1**')
    const qm = l.match(/^\s*>\s?(.*)/)
    if (qm) { (quote = quote || []).push(qm[1]); continue }
    endQuote()
    if (/^\s*```/.test(l)) { code = []; continue }
    const h = l.match(/^(#{1,6})\s+(.*)/)
    if (h) { const s = { heading: h[2].trim(), level: h[1].length, blocks: [] as CardBodyBlock[] }; cur = s; sections.push(s); continue }
    if (!l.trim()) { cur.gap = true; continue }
    const last = cur.blocks[cur.blocks.length - 1]
    const brk = cur.gap; cur.gap = false
    let m
    if (/^\s*([-*_])(\s*\1){2,}\s*$/.test(l)) { cur.blocks.push({ t: 'hr' }); continue }
    if (/^\s*\|.*\|$/.test(l)) {
      if (/-{3,}/.test(l) && /^[\s|:-]+$/.test(l)) continue
      const cells = l.trim().slice(1, -1).split(/(?<!\\)\|/).map((x) => x.trim().replace(/\\\|/g, '|'))
      if (last && last.t === 'table' && !brk) last.rows.push(cells); else cur.blocks.push({ t: 'table', head: cells, rows: [] })
      continue
    }
    if ((m = l.match(/^\s*[-*] \[( |x|X)\] (.*)/))) { const it = { done: m[1] !== ' ', text: m[2] }; if (last && last.t === 'check') last.items.push(it); else cur.blocks.push({ t: 'check', items: [it] }); continue }
    if ((m = l.match(/^(\s*)([-*]|\d+\.) (.*)/))) {
      // an indented item belongs to the list above it, one level in, whatever its marker
      const depth = Math.min(2, Math.floor(m[1].replace(/\t/g, '  ').length / 2))
      const t = /\d/.test(m[2]) ? 'ol' : 'ul'
      if (last && (last.t === 'ul' || last.t === 'ol') && (last.t === t || depth > 0)) { last.items.push(m[3]); last.depths.push(depth) } else cur.blocks.push({ t, items: [m[3]], depths: [depth], start: t === 'ol' ? parseInt(m[2], 10) || 1 : undefined })
      continue
    }
    // an indented line under a point, with no marker, carries that point on (GitHub reads it as the same point)
    if (last && (last.t === 'ul' || last.t === 'ol') && !brk && /^\s/.test(l)) { last.items[last.items.length - 1] += ' ' + l.trim(); continue }
    if (last && last.t === 'p' && !brk) last.text += ' ' + l.trim(); else cur.blocks.push({ t: 'p', text: l.trim() })
  }
  endQuote()
  if (code) cur.blocks.push({ t: 'code', lines: code })
  const top = sections.length ? Math.min(...sections.map((x) => x.level)) : 1
  const out: CardBodySection[] = []
  for (const x of sections) {
    const sec: CardBodySection = { heading: x.heading, blocks: x.blocks, subs: [] }
    if (x.level <= top || !out.length) out.push(sec); else out[out.length - 1].subs.push(sec)
  }
  return { intro: intro.blocks, sections: out }
}

/** A closed section's size, in words. Checkboxes win, then numbered steps, then a list (called
 *  "files" when every item starts with a `code` path), then a table, then "with code", then the
 *  parts folded inside it ("9 parts"). Empty when none fit. */
export function CardSectionSize(blocks: CardBodyBlock[], subs: CardBodySection[] = []): string {
  const c = blocks.find((b): b is { t: 'check'; items: CheckItem[] } => b.t === 'check'); if (c) return c.items.filter((x) => x.done).length + ' of ' + c.items.length + ' checked'
  const top = (b: { items: string[]; depths: number[] }) => b.items.filter((_, j) => !(b.depths && b.depths[j]))
  const o = blocks.find((b): b is { t: 'ol'; items: string[]; depths: number[] } => b.t === 'ol'); if (o) { const n = top(o).length; return n + (n === 1 ? ' step' : ' steps') }
  const u = blocks.find((b): b is { t: 'ul'; items: string[]; depths: number[] } => b.t === 'ul'); if (u) { const its = top(u); const files = its.every((x) => /^`[^`]*[/.][^`]*`/.test(x)); return its.length + (files ? (its.length === 1 ? ' file' : ' files') : (its.length === 1 ? ' item' : ' items')) }
  const tb = blocks.find((b): b is { t: 'table'; head: string[]; rows: string[][] } => b.t === 'table'); if (tb) return 'a table, ' + tb.rows.length + (tb.rows.length === 1 ? ' row' : ' rows')
  if (blocks.some((b) => b.t === 'code')) return 'with code'
  if (subs.length) return subs.length + (subs.length === 1 ? ' part' : ' parts')
  return ''
}

/** Inline markdown as plain words, for a closed row's one-line preview. */
const plain = (t: string | number | undefined) => String(t).replace(/!\[[^\]]*\]\([^)]*\)/g, '').replace(/\[([^\]]+)\]\([^)\s]+\)/g, '$1').replace(HTML_TAG_G, '').replace(/`|\*\*|~~/g, '').replace(/(^|\W)\*(\S(?:[^*]*\S)?)\*(?=\W|$)/g, '$1$2').replace(/\\([\\`*_{}[\]()#+.!>|~-])/g, '$1')
function firstLine(blocks: CardBodyBlock[], subs: CardBodySection[] = []): string {
  const b = blocks.find((x) => x.t !== 'hr'); if (!b) return plain(subs.map((x) => x.heading).join(', '))
  if (b.t === 'quote') return firstLine(b.blocks)
  switch (b.t) {
    case 'p': return plain(b.text)
    case 'code': return plain(b.lines[0] || '')
    case 'table': return plain(b.head.filter(Boolean).join(', '))
    case 'check': return plain(b.items[0]?.text ?? '')
    case 'ul':
    case 'ol': return plain(b.items[0] ?? '')
    default: return ''
  }
}

function CheckBox({ done }: { done: boolean }) {
  return <span aria-hidden="true" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', width: 13, height: 13, marginTop: 3.5, boxSizing: 'border-box', border: '1.5px solid ' + (done ? 'var(--accent-primary)' : 'var(--border-strong)'), background: done ? 'var(--accent-primary)' : 'transparent', borderRadius: 3 }}>{done ? <svg width="9" height="9" viewBox="0 0 9 9"><path d="M1.6 4.6l2 2 3.8-4.2" fill="none" stroke="var(--surface-raised)" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg> : null}</span>
}

const CODE: CSSProperties = { fontFamily: 'var(--font-mono)', fontSize: '0.88em', background: 'var(--surface-sunken)', padding: '1px 4px', borderRadius: 4 }
/** the card's repository ("owner/name"), so a bare #123 can link to its issue. Set by CardBody. */
const CardRepo = createContext<string | null>(null)
const LINK: CSSProperties = { color: 'var(--text-accent)', textDecoration: 'none', fontWeight: 500 }

/** a link, or, with `nolink` (a section row's heading, which is itself a button), the same words unlinked */
function Ln({ href, nolink, style, children }: { href: string; nolink?: boolean; style?: CSSProperties; children: ReactNode }) {
  return nolink ? <span>{children}</span> : <a href={href} target="_blank" rel="noopener noreferrer" style={style || LINK}>{children}</a>
}
/** an image, or, when it cannot load (a private repository's attachment needs a GitHub login), its alt text as a link */
function CardImage({ src, alt, nolink }: { src: string; alt: string; nolink?: boolean }) {
  const [bad, setBad] = useState(false)
  if (bad) return <Ln href={src} nolink={nolink}>{alt || 'image'} ↗</Ln>
  return <img src={src} alt={alt} loading="lazy" onError={() => setBad(true)} style={{ display: 'block', maxWidth: '100%', margin: '6px 0', borderRadius: 6, border: '1px solid var(--border-hair)' }} />
}
function Inline({ s, nolink }: { s: string; nolink?: boolean }) {
  const repo = useContext(CardRepo)
  return (
    <>
      {String(s).split(INLINE).map((p, i) => {
        if (!p) return null
        if (p[0] === '`' && p.length > 1) return <code key={i} style={CODE}>{p.slice(1, -1)}</code>
        if (p[0] === '\\' && p.length === 2) return p[1]
        if (p[0] === '<') {
          if (/^<https?:/i.test(p)) return <Ln key={i} href={p.slice(1, -1)} nolink={nolink} style={{ ...LINK, overflowWrap: 'anywhere' }}>{p.slice(1, -1)}</Ln>
          if (TAG_ONLY.test(p)) return /^<br/i.test(p) ? <br key={i} /> : null
        }
        let m
        if ((m = p.match(/^!\[([^\]]*)\]\(([^)\s]+)\)$/))) return <CardImage key={i} src={m[2]} alt={m[1]} nolink={nolink} />
        if ((m = p.match(/^\[([^\]]+)\]\(([^)\s]+)\)$/))) return <Ln key={i} href={m[2]} nolink={nolink}><Inline s={m[1]} nolink />{nolink ? null : ' ↗'}</Ln>
        if (p.startsWith('**') && p.length > 4) return <b key={i} style={{ fontWeight: 600 }}><Inline s={p.slice(2, -2)} nolink={nolink} /></b>
        if (p.startsWith('~~') && p.length > 4) return <s key={i} style={{ color: 'var(--text-2)' }}><Inline s={p.slice(2, -2)} nolink={nolink} /></s>
        // underscores are NOT emphasis here: snake_case and __init__ outside backticks would italicise
        if (p[0] === '*' && p[p.length - 1] === '*' && p.length > 2) return <i key={i}><Inline s={p.slice(1, -1)} nolink={nolink} /></i>
        if (/^https?:\/\//i.test(p)) return <Ln key={i} href={p} nolink={nolink} style={{ ...LINK, overflowWrap: 'anywhere' }}>{p}</Ln>
        if ((m = p.match(/^(?:([\w.-]+\/[\w.-]+))?#(\d+)$/))) { const r = m[1] || repo; return r ? <Ln key={i} href={'https://github.com/' + r + '/issues/' + m[2]} nolink={nolink}>{p}</Ln> : p }
        if (p[0] === '@' && p.length > 1) return <Ln key={i} href={'https://github.com/' + p.slice(1)} nolink={nolink}>{p}</Ln>
        return p
      })}
    </>
  )
}
const PROSE: CSSProperties = { margin: 0, fontSize: 13.5, lineHeight: 1.6, textWrap: 'pretty', overflowWrap: 'anywhere' }
// The screen-reader span carries "done:" / "not done:", since the drawn box says it to the eye only.
const SR_ONLY: CSSProperties = { position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)' }
function Blocks({ blocks }: { blocks: CardBodyBlock[] }) {
  return (
    <>
      {blocks.map((b, i) => {
        if (b.t === 'p') return <p key={i} style={PROSE}><Inline s={b.text} /></p>
        if (b.t === 'hr') return <div key={i} role="separator" style={{ height: 1, background: 'var(--border-hair)', margin: '6px 0' }} />
        if (b.t === 'quote') return <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6, padding: '2px 0 2px 12px', borderLeft: '2px solid var(--border-rule)', color: 'var(--text-2)' }}>{b.alert ? <span style={{ fontSize: 12, fontWeight: 600, color: 'var(--text-1)' }}>{b.alert}</span> : null}<Blocks blocks={b.blocks} /></div>
        if (b.t === 'table') return (
          <div key={i} style={{ overflowX: 'auto', maxWidth: '100%' }}><table style={{ borderCollapse: 'collapse', fontSize: 12.5, lineHeight: 1.45 }}>
            <thead><tr>{b.head.map((c, j) => <th key={j} style={{ textAlign: 'left', verticalAlign: 'bottom', padding: '5px 12px 5px 0', fontWeight: 600, color: 'var(--text-2)', borderBottom: '1px solid var(--border-rule)' }}><Inline s={c} /></th>)}</tr></thead>
            <tbody>{b.rows.map((r, j) => <tr key={j}>{r.map((c, k) => <td key={k} style={{ verticalAlign: 'top', padding: '6px 12px 6px 0', borderBottom: '1px solid var(--border-hair)', overflowWrap: 'anywhere', minWidth: k ? 110 : 0, fontWeight: k ? 400 : 500 }}><Inline s={c} /></td>)}</tr>)}</tbody>
          </table></div>
        )
        // Code wraps: a sideways scroll inside the card meant reading a line by dragging it.
        if (b.t === 'code') return <pre key={i} style={{ margin: 0, padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-raised)', fontFamily: 'var(--font-mono)', fontSize: 12, lineHeight: 1.55, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', maxWidth: '100%' }}>{b.lines.join('\n')}</pre>
        if (b.t === 'check') return (
          <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>{b.items.map((it, j) => (
            <div key={j} style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', gap: 9, fontSize: 13.5, lineHeight: 1.5, color: it.done ? 'var(--text-2)' : 'var(--text-1)' }}>
              <CheckBox done={it.done} />
              <span style={{ overflowWrap: 'anywhere' }}><span style={SR_ONLY}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
            </div>))}</div>
        )
        // Markers are drawn, not the browser's: a flex <ul> blockifies its <li>s and the bullets
        // vanished; and numbering must skip sub-points. A sub-point is indented one marker column
        // and takes a hollow bullet, under a numbered list too.
        let n = 0
        return <div key={i} role="list" style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>{b.items.map((it, j) => {
          const d = (b.depths && b.depths[j]) || 0
          const num = b.t === 'ol' && !d
          const mark = d ? '◦' : num ? ((b.start || 1) + n++) + '.' : '•'
          return <div key={j} role="listitem" style={{ ...PROSE, lineHeight: 1.55, display: 'grid', gridTemplateColumns: CARD_BODY.marker + 'px minmax(0,1fr)', gap: 4, marginLeft: d * CARD_BODY.marker }}><span aria-hidden="true" style={{ color: 'var(--text-3)', textAlign: num ? 'right' : 'center', fontVariantNumeric: 'tabular-nums' }}>{mark}</span><span><Inline s={it} /></span></div>
        })}</div>
      })}
    </>
  )
}

function SectionRow({ s, path, open, setOpen, first, depth = 0 }: { s: CardBodySection; path: string; open: Record<string, boolean>; setOpen: Dispatch<SetStateAction<Record<string, boolean>>>; first: boolean; depth?: number }) {
  const [hot, setHot] = useState(false)
  const subs = s.subs || []
  const isOpen = !!open[path]
  const size = CardSectionSize(s.blocks, subs)
  return (
    <div style={{ borderTop: first ? 0 : '1px solid var(--border-hair)' }}>
      <button type="button" aria-expanded={isOpen} onClick={() => setOpen((o) => ({ ...o, [path]: !o[path] }))} onMouseEnter={() => setHot(true)} onMouseLeave={() => setHot(false)}
        style={{ display: 'grid', gridTemplateColumns: CARD_BODY.caretCol + 'px auto minmax(0,1fr) auto', gap: 10, alignItems: 'baseline', width: 'calc(100% + 16px)', margin: '0 -8px', padding: (depth ? CARD_BODY.rowPad - 3 : CARD_BODY.rowPad) + 'px 8px', border: 0, borderRadius: 6, background: hot ? 'var(--surface-hover)' : 'transparent', font: 'inherit', textAlign: 'left', cursor: 'pointer', color: 'var(--text-1)' }}>
        <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', alignSelf: 'center', color: 'var(--text-3)' }}><Caret open={isOpen} /></span>
        <span style={{ fontSize: depth ? 13.5 : 14.5, fontWeight: 600 }}><Inline s={s.heading} nolink /></span>
        <span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', fontSize: 13, color: 'var(--text-3)' }}>{isOpen ? '' : firstLine(s.blocks, subs)}</span>
        <span style={{ fontSize: 12, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>{size}</span>
      </button>
      {isOpen && (s.blocks.length || subs.length) ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '0 0 ' + (subs.length ? 8 : 16) + 'px ' + CARD_BODY.indent + 'px' }}>
        {s.blocks.length ? <Blocks blocks={s.blocks} /> : null}
        {subs.length ? <div style={{ display: 'flex', flexDirection: 'column' }}>{subs.map((x, j) => <SectionRow key={j} s={x} path={path + '.' + j} open={open} setOpen={setOpen} first={!j && !s.blocks.length} depth={depth + 1} />)}</div> : null}
      </div> : null}
    </div>
  )
}

/** the heading the checklist lives under. Matched case-insensitively, ignoring a trailing colon. */
export const DONE_WHEN_HEADING = 'done when'
const isDoneWhen = (h: string) => String(h).trim().replace(/:$/, '').toLowerCase() === DONE_WHEN_HEADING

/** @deprecated (owner 2026-10-06): nothing should read a section out of the card's text. The
 *  checkboxes under a "Done when" heading, or []. Kept so a port that still imports it compiles. */
export function CardDoneWhen(markdown: string) {
  const s = ParseCardBody(markdown).sections.find((x) => isDoneWhen(x.heading) && x.blocks.some((b) => b.t === 'check'))
  const c = s && s.blocks.find((b): b is { t: 'check'; items: CheckItem[] } => b.t === 'check')
  return c ? c.items : []
}

/** @deprecated (owner 2026-10-06): the card's text stays whole; do not put it in the popup's side
 *  column. A read-only checklist with "1 of 3" beside its label. Kept so an old import compiles. */
export function CardChecklist({ items = [], label = 'done when' }: { items?: CheckItem[]; label?: string }) {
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
 * The card's own text, in sections that fold. Text before the first heading is always open with no
 * row; each heading is a row with a caret, its first line while closed and its size on the right.
 * The first section starts open and the rest closed; "Open all" appears from two sections up. A
 * deeper heading folds inside the section above it. IT FILLS ITS COLUMN: no measure of its own.
 */
export function CardBody({ markdown, label = 'the card, as written on GitHub', repository }: CardBodyProps) {
  const body = useMemo(() => ParseCardBody(markdown), [markdown])
  const [open, setOpen] = useState<Record<string, boolean>>(() => ({ 0: true }))
  const n = body.sections.length
  const paths = body.sections.flatMap((s, i) => [String(i), ...(s.subs || []).map((_, j) => i + '.' + j)])
  const all = n > 0 && paths.every((p) => open[p])
  const sl: CSSProperties = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
  return (
    <CardRepo.Provider value={repository || null}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 10, fontFamily: 'var(--font-ui)', color: 'var(--text-1)', minWidth: 0 }}>
        {label || n > 1 ? <div style={{ display: 'flex', alignItems: 'baseline', gap: 12 }}>
          <span style={{ ...sl, marginRight: 'auto' }}>{label}</span>
          {n > 1 ? <CardLink onClick={() => setOpen(all ? {} : Object.fromEntries(paths.map((p) => [p, true])))} style={{ fontSize: 12.5 }}>{all ? 'Close all' : 'Open all'}</CardLink> : null}
        </div> : null}
        {body.intro.length ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: n ? 6 : 0 }}><Blocks blocks={body.intro} /></div> : null}
        {n ? <div style={{ display: 'flex', flexDirection: 'column' }}>{body.sections.map((s, i) => <SectionRow key={i} s={s} path={String(i)} first={!i} open={open} setOpen={setOpen} />)}</div> : null}
      </div>
    </CardRepo.Provider>
  )
}

/** One comment as the host passes it: `by` the author's login, `at` GitHub's raw `createdAt`,
 *  `body` the unrendered markdown. `agent` and `note` are the host's own. */
export interface CardCommentItem {
  id?: string | number
  /** the author's login, or null for a deleted account ("ghost") */
  by?: string | null
  at?: number | string
  body?: string
  agent?: boolean
  note?: string
}

export interface CardCommentsProps {
  comments: CardCommentItem[]
  /** GitHub's totalCount, when it may exceed `comments.length`; default `comments.length` */
  total?: number
  repository?: string
  issueUrl?: string
  /** how many show while the thread is folded (the first, then the newest); default `CARD_COMMENTS_SHOWN` */
  shown?: number
}

/** 3, chosen (owner 2026-10-12): the latest exchange without burying the issue's own text; since
 *  2026-10-15 the first and the newest two (`CARD_COMMENTS_FIRST`). */
export const CARD_COMMENTS_SHOWN = 3

/** Of those, how many come from the start of the thread: 1, chosen (owner 2026-10-15, GitHub's own
 *  way, `ideas/kn-code-comments-middle.html`): the first comment usually says what the thread is
 *  about, so it stays; the hidden ones are the middle, behind a bar that opens them in its place.
 *  The rest of `CARD_COMMENTS_SHOWN` (2) are the newest. */
export const CARD_COMMENTS_FIRST = 1

/** An automatic signature is not part of the comment (owner 2026-10-15): an agent signs its comments
 *  with a last line like "🤖 Generated with [Claude Code](https://…)". Taken off the end, with any
 *  blank lines or rule just above it, and its name handed back so the head can say who wrote it.
 *  Only a WHOLE last line of that shape counts, linked or plain; the same words inside a sentence
 *  are text. The linked form counts for any name, the plain form only for a known agent
 *  (`SIGNERS`), so a person's "Generated by hand." stays theirs. `{ body, by }`, `by` null when
 *  there is none. */
const SIGNERS = 'Claude Code|Claude|opencode|Codex|GitHub Copilot|Copilot'
const SIGNATURE = new RegExp('^\\s*(?:\\p{Extended_Pictographic}\\uFE0F?\\s*)?Generated (?:with|by) (?:\\[([^\\]\\n]+)\\]\\([^)\\n]*\\)|(' + SIGNERS + '))\\s*\\.?\\s*$', 'iu')
export function CommentSignature(md: string | null | undefined): { body: string; by: string | null } {
  const lines = String(md || '').replace(/\s+$/, '').split('\n')
  const m = lines.length ? lines[lines.length - 1].match(SIGNATURE) : null
  if (!m) return { body: lines.join('\n'), by: null }
  lines.pop()
  while (lines.length && /^\s*(?:(?:-{3,}|\*{3,}|_{3,})\s*)?$/.test(lines[lines.length - 1])) lines.pop()
  return { body: lines.join('\n'), by: (m[1] || m[2] || '').trim() }
}

/** A comment's markdown, drawn by the card's reader but never folded: a heading in a comment is a
 *  bold line. A heading's own ** are dropped first, so "## **Note**" cannot close the bold early. */
function commentBlocks(md: string): CardBodyBlock[] {
  const b = ParseCardBody(md)
  const flat = (secs: CardBodySection[]): CardBodyBlock[] =>
    secs.flatMap((s): CardBodyBlock[] => [
      { t: 'p', text: '**' + s.heading.replace(/\*\*/g, '') + '**' },
      ...s.blocks,
      ...flat(s.subs || []),
    ])
  return b.intro.concat(flat(b.sections))
}
const COMMENT_HEAD: CSSProperties = { display: 'flex', flexWrap: 'wrap', alignItems: 'baseline', gap: '0 6px', fontSize: 12.5, lineHeight: 1.5 }
const COMMENT_TAG: CSSProperties = { fontSize: 11, color: 'var(--text-2)', border: '1px solid var(--border-hair)', borderRadius: 4, padding: '0 4px' }
const COMMENTS_LABEL: CSSProperties = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
const COMMENTS_LINK: CSSProperties = { fontSize: 12.5, fontWeight: 500, color: 'var(--text-accent)', textDecorationThickness: 1, textUnderlineOffset: 2, alignSelf: 'flex-start' }
function GitHubLink({ href, children }: { href: string; children: ReactNode }) {
  const [lit, setLit] = useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ ...COMMENTS_LINK, textDecoration: lit ? 'underline' : 'none' }}>{children}</a>
}
/** The hidden middle: a dashed line across the thread with a quiet pill in it. Dashed is the
 *  system's mark for "conditional", so it reads as a gap, not a divider. */
const GAP_LINE: CSSProperties = { flex: 1, height: 0, borderTop: '1px dashed var(--border-dashed)' }
function CommentsGap({ n, onOpen }: { n: number; onOpen: () => void }) {
  return (
    <div data-comments-gap="" style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
      <span aria-hidden="true" style={GAP_LINE} />
      <PillButton size="sm" tone="quiet" onClick={onOpen}>{n} more {n === 1 ? 'comment' : 'comments'}</PillButton>
      <span aria-hidden="true" style={GAP_LINE} />
    </div>
  )
}
/** One comment. `by` missing (a deleted account) reads "ghost", as GitHub shows it, so the avatar
 *  column never collapses. Memoised, so a thread re-render leaves its comments alone; opening the
 *  middle is the exception, since the folded thread's shape differs and every comment mounts again. */
const CardComment = memo(function CardComment({ c }: { c: CardCommentItem }) {
  const sig = useMemo(() => CommentSignature(c.body), [c.body])
  const blocks = useMemo(() => commentBlocks(sig.body), [sig.body])
  const by = c.by || 'ghost'
  const when = OpenedAt(c.at)
  const iso = when ? new Date(c.at as string | number).toISOString() : undefined
  return (
    <article data-comment="" tabIndex={-1} aria-label={'comment by ' + by} style={{ display: 'flex', gap: 10, minWidth: 0, outline: 'none' }}>
      <span aria-hidden="true" style={{ flex: 'none', paddingTop: 1 }}><CardAssignees names={[by]} /></span>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 6, minWidth: 0, flex: 1 }}>
        <div style={COMMENT_HEAD}>
          <b style={{ fontWeight: 600, color: 'var(--text-1)' }}>{by}</b>
          {sig.by ? <span style={COMMENT_TAG} title={'signed by ' + sig.by}>{sig.by}</span> : c.agent ? <span style={COMMENT_TAG}>agent</span> : null}
          {c.note || when ? <span style={{ color: 'var(--text-3)' }}>{c.note}{c.note && when ? ', ' : ''}{when ? <time dateTime={iso}>{when}</time> : null}</span> : null}
        </div>
        {blocks.length ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, minWidth: 0 }}><Blocks blocks={blocks} /></div> : null}
      </div>
    </article>
  )
})

/**
 * The issue's comments, under its text in the card stop: a hairline, "comments on GitHub" and the
 * count, then the thread oldest first as GitHub orders it. A long thread shows its first comment and
 * its newest two, with the middle behind a bar, "N more comments" (`CARD_COMMENTS_FIRST`); the bar
 * opens them in its place and focus moves to the first one revealed. Four comments or fewer all
 * show. `total` (GitHub's count) is the count when the host fetched fewer than exist: the header
 * says it, the fetched first is not the thread's first so the newest three show under the bar, and
 * once it is open a link at the top says how many older ones are only on GitHub. Each comment
 * draws the author, an "agent" tag, the host's `note`, the moment worded by
 * `OpenedAt`, then its markdown through the card's own reader, never folded; an agent's signature
 * line comes off the end and becomes its tag (`CommentSignature`). Reading only, and no reply link:
 * the popup's footer "GitHub ↗" opens the same issue. Zero comments says "No comments yet." It draws
 * its own rule and space above.
 */
export function CardComments({ comments, total, repository, issueUrl, shown = CARD_COMMENTS_SHOWN }: CardCommentsProps) {
  const list = comments || []
  const count = Math.max(total || 0, list.length)
  const older = count - list.length
  const [all, setAll] = useState(false)
  const box = useRef<HTMLElement>(null)
  // the thread's real first comment only when it was fetched; otherwise the bar heads the thread
  const head = older > 0 ? 0 : Math.max(0, Math.min(CARD_COMMENTS_FIRST, shown - 1))
  const tail = Math.max(1, shown - head)
  // folding ONE comment behind a bar the same height as the comment saves nothing: fold two or more
  const fold = !all && list.length - head - tail >= 2
  const hidden = fold ? list.length - head - tail : 0
  const showAll = () => {
    setAll(true)
    setTimeout(() => { const el = box.current && box.current.querySelectorAll<HTMLElement>('[data-comment]')[head]; if (el) el.focus({ preventScroll: true }) }, 0)
  }
  const item = (c: CardCommentItem, i: number) => <CardComment key={c.id != null ? c.id : 'i' + i} c={c} />
  return (
    <CardRepo.Provider value={repository || null}>
      <section ref={box} aria-label="comments on GitHub" style={{ display: 'flex', flexDirection: 'column', gap: 16, marginTop: 22, paddingTop: 20, borderTop: '1px solid var(--border-hair)', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', minWidth: 0 }}>
        <div style={{ display: 'flex', alignItems: 'baseline', gap: 10 }}>
          <span style={COMMENTS_LABEL}>comments on GitHub</span>
          {count ? <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{count}</span> : null}
        </div>
        {count ? null : <span style={{ fontSize: 13, color: 'var(--text-2)' }}>No comments yet.</span>}
        {!fold && older > 0 && issueUrl ? <GitHubLink href={issueUrl}>{older} older {older === 1 ? 'comment' : 'comments'} on GitHub ↗</GitHubLink> : null}
        {fold ? <>
          {list.slice(0, head).map(item)}
          <CommentsGap n={hidden} onOpen={showAll} />
          {list.slice(list.length - tail).map((c, i) => item(c, list.length - tail + i))}
        </> : list.map(item)}
      </section>
    </CardRepo.Provider>
  )
}
