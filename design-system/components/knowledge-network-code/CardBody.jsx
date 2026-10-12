import React from 'react'
import { Caret } from '../nav/TreeRow.jsx'
import { CardLink, CardAssignees } from './IssueCard.jsx'
import { OpenedAt } from './CardPopup.jsx'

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
 *  section's text starts under its heading's first letter. `rowPad` 11 is CHOSEN. `marker` 20 is
 *  CHOSEN: a list's marker column, wide enough for "10." at 13.5px, and one sub-point level's indent. */
export const CARD_BODY = { indent: 24, rowPad: 11, caretCol: 14, marker: 20 }

/** GitHub issue markdown → { intro, sections }. Handles what cards use: headings ("#" to "####";
 *  the highest level used is the folds, and every deeper heading is a fold INSIDE the section above
 *  it, in `subs`: owner 2026-10-06, a "## What to build" holding ten "###" parts showed empty),
 *  paragraphs, "-" and "1." lists, "- [ ]"/"- [x]" checkboxes, "|" tables, ``` code fences, "> " quotes
 *  (owner 2026-10-06: the app's cards open with one, a note to the agent; GitHub's "[!NOTE]" alerts
 *  name themselves), "---" rules, and inline `code`, **bold** (which may hold `code`), *italic*,
 *  ~~struck~~, [links](url), images, bare URLs, #123 and @name. HTML comments are dropped and the
 *  few tags issues use (<details>, <summary>, <br>) are read as text, outside code only (owner
 *  2026-10-06: GitHub renders all of this, so a card printing it raw looked broken). Anything
 *  else is kept as a paragraph.
 *  Capitalised, so it reaches the namespace. */
export function ParseCardBody(md) {
  const intro = { blocks: [] }
  const sections = []
  let cur = intro
  let code = null
  let quote = null
  const flat = (x) => [{ t: 'p', text: '**' + x.heading + '**' }].concat(x.blocks, ...(x.subs || []).map(flat))
  const endQuote = () => {
    if (!quote) return
    const al = quote.length && quote[0].match(/^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$/i)
    const q = ParseCardBody((al ? quote.slice(1) : quote).join('\n'))
    cur.blocks.push({ t: 'quote', alert: al ? al[1][0] + al[1].slice(1).toLowerCase() : undefined, blocks: q.intro.concat(...q.sections.map(flat)) })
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
      l = l.split(/(`[^`]*`)/).map((x, j) => j % 2 ? x : x.replace(/<!--.*?-->/g, '')).join('')
      const open = l.split(/(`[^`]*`)/).reduce((at, x, j, all) => at >= 0 || j % 2 || x.indexOf('<!--') < 0 ? at : all.slice(0, j).join('').length + x.indexOf('<!--'), -1)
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
    if (h) { cur = { heading: h[2].trim(), level: h[1].length, blocks: [] }; sections.push(cur); continue }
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
      // an indented item belongs to the list above it, one level in, whatever its marker (owner 2026-10-06: sub-points had flattened into their parents' level)
      const depth = Math.min(2, Math.floor(m[1].replace(/\t/g, '  ').length / 2))
      const t = /\d/.test(m[2]) ? 'ol' : 'ul'
      if (last && (last.t === t || (depth > 0 && (last.t === 'ul' || last.t === 'ol')))) { last.items.push(m[3]); last.depths.push(depth) } else cur.blocks.push({ t, items: [m[3]], depths: [depth], start: t === 'ol' ? parseInt(m[2], 10) || 1 : undefined })
      continue
    }
    // an indented line under a point, with no marker, carries that point on (GitHub reads it as the same point)
    if (last && (last.t === 'ul' || last.t === 'ol') && !brk && /^\s/.test(l)) { last.items[last.items.length - 1] += ' ' + l.trim(); continue }
    if (last && last.t === 'p' && !brk) last.text += ' ' + l.trim(); else cur.blocks.push({ t: 'p', text: l.trim() })
  }
  endQuote()
  if (code) cur.blocks.push({ t: 'code', lines: code })
  const top = sections.length ? Math.min(...sections.map((x) => x.level)) : 1
  const out = []
  for (const x of sections) {
    const sec = { heading: x.heading, blocks: x.blocks, subs: [] }
    if (x.level <= top || !out.length) out.push(sec); else out[out.length - 1].subs.push(sec)
  }
  return { intro: intro.blocks, sections: out }
}

/** a closed section's size, in words. Checkboxes win, then numbered steps, then a list (called
 *  "files" when every item starts with a `code` path), then a table, then "with code", then the
 *  parts folded inside it ("9 parts"). Empty when none fit. */
export function CardSectionSize(blocks, subs = []) {
  const c = blocks.find((b) => b.t === 'check'); if (c) return c.items.filter((x) => x.done).length + ' of ' + c.items.length + ' checked'
  const top = (b) => b.items.filter((_, j) => !(b.depths && b.depths[j])) // sub-points are not counted: "in four lines" says 4
  const o = blocks.find((b) => b.t === 'ol'); if (o) { const n = top(o).length; return n + (n === 1 ? ' step' : ' steps') }
  const u = blocks.find((b) => b.t === 'ul'); if (u) { const its = top(u); const files = its.every((x) => /^`[^`]*[/.][^`]*`/.test(x)); return its.length + (files ? (its.length === 1 ? ' file' : ' files') : (its.length === 1 ? ' item' : ' items')) }
  const tb = blocks.find((b) => b.t === 'table'); if (tb) return 'a table, ' + tb.rows.length + (tb.rows.length === 1 ? ' row' : ' rows')
  if (blocks.some((b) => b.t === 'code')) return 'with code'
  if (subs.length) return subs.length + (subs.length === 1 ? ' part' : ' parts')
  return ''
}

/** inline markdown as plain words, for a closed row's one-line preview */
const plain = (t) => String(t).replace(/!\[[^\]]*\]\([^)]*\)/g, '').replace(/\[([^\]]+)\]\([^)\s]+\)/g, '$1').replace(HTML_TAG_G, '').replace(/`|\*\*|~~/g, '').replace(/(^|\W)\*(\S(?:[^*]*\S)?)\*(?=\W|$)/g, '$1$2').replace(/\\([\\`*_{}\[\]()#+\-.!>|~])/g, '$1')
function firstLine(blocks, subs = []) {
  const b = blocks.find((x) => x.t !== 'hr'); if (!b) return plain(subs.map((x) => x.heading).join(', '))
  if (b.t === 'quote') return firstLine(b.blocks)
  const t = b.t === 'p' ? b.text : b.t === 'code' ? b.lines[0] || '' : b.t === 'table' ? b.head.filter(Boolean).join(', ') : b.items ? (b.items[0].text || b.items[0]) : ''
  return plain(t)
}

function CheckBox({ done }) {
  return <span aria-hidden="true" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', width: 13, height: 13, marginTop: 3.5, boxSizing: 'border-box', border: '1.5px solid ' + (done ? 'var(--accent-primary)' : 'var(--border-strong)'), background: done ? 'var(--accent-primary)' : 'transparent', borderRadius: 3 }}>{done ? <svg width="9" height="9" viewBox="0 0 9 9"><path d="M1.6 4.6l2 2 3.8-4.2" fill="none" stroke="var(--surface-raised)" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" /></svg> : null}</span>
}

const CODE = { fontFamily: 'var(--font-mono)', fontSize: '0.88em', background: 'var(--surface-sunken)', padding: '1px 4px', borderRadius: 4 }
/** the card's repository ("owner/name"), so #123 can link to its issue. Set by CardBody */
const CardRepo = React.createContext(null)
const LINK = { color: 'var(--text-accent)', textDecoration: 'none', fontWeight: 500 }
const HTML_TAG = '<\\/?(?:details|summary|p|div|span|sub|sup|kbd|b|i|em|strong|br)\\b[^>]*>'
const HTML_TAG_G = new RegExp(HTML_TAG, 'gi')
const INLINE = /(`[^`]+`|<https?:\/\/[^>\s]+>|!\[[^\]]*\]\([^)\s]+\)|\[[^\]]+\]\([^)\s]+\)|\*\*.+?\*\*|~~.+?~~|\*[^*\s](?:[^*]*[^*\s])?\*|https?:\/\/[^\s<>()]*[^\s<>().,;:!?'"]|(?<![\w\/#&])(?:[\w.-]+\/[\w.-]+)?#\d+\b|(?<![\w`])@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?|<\/?(?:details|summary|p|div|span|sub|sup|kbd|b|i|em|strong|br)\b[^>]*>|\\[\\`*_{}\[\]()#+\-.!>|~])/i
const TAG_ONLY = new RegExp('^' + HTML_TAG + '$', 'i')
/** a link, or, with `nolink` (a section row's heading, which is itself a button), the same words unlinked */
function Ln({ href, nolink, style, children }) {
  return nolink ? <span>{children}</span> : <a href={href} target="_blank" rel="noopener noreferrer" style={style || LINK}>{children}</a>
}
/** an image, or, when it cannot load (a private repository's attachment needs a GitHub login), its alt text as a link */
function CardImage({ src, alt, nolink }) {
  const [bad, setBad] = React.useState(false)
  if (bad) return <Ln href={src} nolink={nolink}>{alt || 'image'} ↗</Ln>
  return <img src={src} alt={alt} loading="lazy" onError={() => setBad(true)} style={{ display: 'block', maxWidth: '100%', margin: '6px 0', borderRadius: 6, border: '1px solid var(--border-hair)' }} />
}
function Inline({ s, nolink }) {
  const repo = React.useContext(CardRepo)
  return String(s).split(INLINE).map((p, i) => {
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
  })
}
const PROSE = { margin: 0, fontSize: 13.5, lineHeight: 1.6, textWrap: 'pretty', overflowWrap: 'anywhere' }
function Blocks({ blocks }) {
  return blocks.map((b, i) => {
    if (b.t === 'p') return <p key={i} style={PROSE}><Inline s={b.text} /></p>
    if (b.t === 'hr') return <div key={i} role="separator" style={{ height: 1, background: 'var(--border-hair)', margin: '6px 0' }} />
    if (b.t === 'quote') return <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6, padding: '2px 0 2px 12px', borderLeft: '2px solid var(--border-rule)', color: 'var(--text-2)' }}>{b.alert ? <span style={{ fontSize: 12, fontWeight: 600, color: 'var(--text-1)' }}>{b.alert}</span> : null}<Blocks blocks={b.blocks} /></div>
    if (b.t === 'table') return (
      <div key={i} style={{ overflowX: 'auto', maxWidth: '100%' }}><table style={{ borderCollapse: 'collapse', fontSize: 12.5, lineHeight: 1.45 }}>
        <thead><tr>{b.head.map((c, j) => <th key={j} style={{ textAlign: 'left', verticalAlign: 'bottom', padding: '5px 12px 5px 0', fontWeight: 600, color: 'var(--text-2)', borderBottom: '1px solid var(--border-rule)' }}><Inline s={c} /></th>)}</tr></thead>
        <tbody>{b.rows.map((r, j) => <tr key={j}>{r.map((c, k) => <td key={k} style={{ verticalAlign: 'top', padding: '6px 12px 6px 0', borderBottom: '1px solid var(--border-hair)', overflowWrap: 'anywhere', minWidth: k ? 110 : 0, fontWeight: k ? 400 : 500 }}><Inline s={c} /></td>)}</tr>)}</tbody>
      </table></div>
    )
    // CODE WRAPS (owner 2026-10-06): a sideways scroll inside the card meant reading a line by dragging it
    if (b.t === 'code') return <pre key={i} style={{ margin: 0, padding: '10px 12px', border: '1px solid var(--border-rule)', borderRadius: 8, background: 'var(--surface-raised)', fontFamily: 'var(--font-mono)', fontSize: 12, lineHeight: 1.55, whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', maxWidth: '100%' }}>{b.lines.join('\n')}</pre>
    if (b.t === 'check') return (
      <div key={i} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>{b.items.map((it, j) => (
        <div key={j} style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', gap: 9, fontSize: 13.5, lineHeight: 1.5, color: it.done ? 'var(--text-2)' : 'var(--text-1)' }}>
          <CheckBox done={it.done} />
          <span style={{ overflowWrap: 'anywhere' }}><span style={{ position: 'absolute', width: 1, height: 1, overflow: 'hidden', clip: 'rect(0 0 0 0)' }}>{it.done ? 'done: ' : 'not done: '}</span><Inline s={it.text} /></span>
        </div>))}</div>
    )
    // MARKERS ARE DRAWN, not the browser's (owner 2026-10-06): a flex <ul> blockifies its <li>s and
    // the bullets vanished; and numbering must skip sub-points. A sub-point is indented one marker
    // column and takes a hollow bullet, under a numbered list too.
    let n = 0
    return <div key={i} role="list" style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>{b.items.map((it, j) => {
      const d = (b.depths && b.depths[j]) || 0
      const num = b.t === 'ol' && !d
      const mark = d ? '◦' : num ? ((b.start || 1) + n++) + '.' : '•'
      return <div key={j} role="listitem" style={{ ...PROSE, lineHeight: 1.55, display: 'grid', gridTemplateColumns: CARD_BODY.marker + 'px minmax(0,1fr)', gap: 4, marginLeft: d * CARD_BODY.marker }}><span aria-hidden="true" style={{ color: 'var(--text-3)', textAlign: num ? 'right' : 'center', fontVariantNumeric: 'tabular-nums' }}>{mark}</span><span><Inline s={it} /></span></div>
    })}</div>
  })
}

function SectionRow({ s, path, open, setOpen, first, depth = 0 }) {
  const [hot, setHot] = React.useState(false)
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
const isDoneWhen = (h) => String(h).trim().replace(/:$/, '').toLowerCase() === DONE_WHEN_HEADING

/** @deprecated (owner 2026-10-06): the popup draws the card's text exactly as written and moves
 *  nothing to the side column, so nothing should read a section out of it. Kept so a port that
 *  still imports it compiles. The card's "Done when" checkboxes: `[{ done, text }]`, or []. */
export function CardDoneWhen(markdown) {
  const s = ParseCardBody(markdown).sections.find((x) => isDoneWhen(x.heading) && x.blocks.some((b) => b.t === 'check'))
  const c = s && s.blocks.find((b) => b.t === 'check')
  return c ? c.items : []
}

/** @deprecated (owner 2026-10-06): do not put it in the popup's side column. Which section is
 *  "done when", and how it is written, is each issue author's choice; the popup cannot know it, so
 *  the text stays whole in the card stop. Kept so a port that still imports it compiles. A
 *  read-only checklist with "1 of 3" beside its label. */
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

export function CardBody({ markdown, label = 'the card, as written on GitHub', repository }) {
  const body = React.useMemo(() => ParseCardBody(markdown), [markdown])
  const [open, setOpen] = React.useState(() => ({ 0: true }))
  const n = body.sections.length
  const paths = body.sections.flatMap((s, i) => [String(i)].concat((s.subs || []).map((_, j) => i + '.' + j)))
  const all = n > 0 && paths.every((p) => open[p])
  const sl = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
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

/** the last 3 comments show, oldest of them first; "Show N earlier comments" opens the rest. 3,
 *  CHOSEN (owner 2026-10-12, option A of `ideas/kn-code-comments-rig.html`): enough to follow the
 *  latest exchange without burying the issue's own text. */
export const CARD_COMMENTS_SHOWN = 3

/** a comment's markdown, drawn by the card's reader but never folded: a heading in a comment is a
 *  bold line (a comment is a few lines; folds there were controls with nothing to hide). A heading's
 *  own ** are dropped first, so "## **Note**" cannot close the bold early */
function commentBlocks(md) {
  const b = ParseCardBody(md)
  const flat = (secs) => secs.flatMap((s) => [{ t: 'p', text: '**' + s.heading.replace(/\*\*/g, '') + '**' }].concat(s.blocks, flat(s.subs || [])))
  return b.intro.concat(flat(b.sections))
}
const COMMENT_HEAD = { display: 'flex', flexWrap: 'wrap', alignItems: 'baseline', gap: '0 6px', fontSize: 12.5, lineHeight: 1.5 }
const COMMENT_TAG = { fontSize: 11, color: 'var(--text-2)', border: '1px solid var(--border-hair)', borderRadius: 4, padding: '0 4px' }
const COMMENTS_LABEL = { fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }
const COMMENTS_LINK = { fontSize: 12.5, fontWeight: 500, color: 'var(--text-accent)', textDecorationThickness: 1, textUnderlineOffset: 2, alignSelf: 'flex-start' }
function GitHubLink({ href, children }) {
  const [lit, setLit] = React.useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ ...COMMENTS_LINK, textDecoration: lit ? 'underline' : 'none' }}>{children}</a>
}
/** one comment. `by` missing (a deleted account) reads "ghost", as GitHub shows it, so the avatar
 *  column never collapses. Memoised: the thread re-renders on "Show earlier", its comments do not */
const CardComment = React.memo(function CardComment({ c }) {
  const blocks = React.useMemo(() => commentBlocks(c.body || ''), [c.body])
  const by = c.by || 'ghost'
  const when = OpenedAt(c.at)
  const iso = when ? new Date(c.at).toISOString() : undefined
  return (
    <article data-comment="" tabIndex={-1} aria-label={'comment by ' + by} style={{ display: 'flex', gap: 10, minWidth: 0, outline: 'none' }}>
      <span aria-hidden="true" style={{ flex: 'none', paddingTop: 1 }}><CardAssignees names={[by]} /></span>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 6, minWidth: 0, flex: 1 }}>
        <div style={COMMENT_HEAD}>
          <b style={{ fontWeight: 600, color: 'var(--text-1)' }}>{by}</b>
          {c.agent ? <span style={COMMENT_TAG}>agent</span> : null}
          {c.note || when ? <span style={{ color: 'var(--text-3)' }}>{c.note}{c.note && when ? ', ' : ''}{when ? <time dateTime={iso}>{when}</time> : null}</span> : null}
        </div>
        {blocks.length ? <div style={{ display: 'flex', flexDirection: 'column', gap: 8, minWidth: 0 }}><Blocks blocks={blocks} /></div> : null}
      </div>
    </article>
  )
})

/** THE ISSUE'S COMMENTS, under its text in the card stop (owner 2026-10-12, option A of
 *  `ideas/kn-code-comments-rig.html`): a hairline, "comments on GitHub" and the count, then the
 *  thread oldest first as GitHub orders it. Only the last `CARD_COMMENTS_SHOWN` show until "Show N
 *  earlier comments" is pressed; focus then moves to the first comment it revealed, so a keyboard
 *  reader is not dropped when the link goes. `total` (GitHub's totalCount) is the count when the
 *  host fetched fewer than exist: the header says it, and once all fetched are open a last link says
 *  how many older ones are only on GitHub. Each comment: the author's avatar and login, an "agent"
 *  tag when `agent`, the host's `note` ("answered review, from the app"), the moment worded by
 *  `OpenedAt`, then its markdown through the card's own reader (code, links, #123), never folded.
 *  Reading only: "Reply on GitHub ↗" opens the issue. Zero comments: one quiet line and the reply link. */
export function CardComments({ comments, total, repository, issueUrl, shown = CARD_COMMENTS_SHOWN }) {
  const list = comments || []
  const count = Math.max(total || 0, list.length)
  const older = count - list.length
  const [all, setAll] = React.useState(false)
  const box = React.useRef(null)
  const hidden = all ? 0 : Math.max(0, list.length - shown)
  const showAll = () => {
    setAll(true)
    setTimeout(() => { const el = box.current && box.current.querySelector('[data-comment]'); if (el) el.focus({ preventScroll: true }) }, 0)
  }
  return (
    <CardRepo.Provider value={repository || null}>
    <section ref={box} aria-label="comments on GitHub" style={{ display: 'flex', flexDirection: 'column', gap: 16, marginTop: 22, paddingTop: 20, borderTop: '1px solid var(--border-hair)', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', minWidth: 0 }}>
      <div style={{ display: 'flex', alignItems: 'baseline', gap: 10 }}>
        <span style={COMMENTS_LABEL}>comments on GitHub</span>
        {count ? <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{count}</span> : null}
      </div>
      {count ? null : <span style={{ fontSize: 13, color: 'var(--text-2)' }}>No comments yet.</span>}
      {!hidden && older > 0 && issueUrl ? <GitHubLink href={issueUrl}>{older} older {older === 1 ? 'comment' : 'comments'} on GitHub ↗</GitHubLink> : null}
      {hidden ? <CardLink onClick={showAll} style={{ fontSize: 12.5, alignSelf: 'flex-start' }}>Show {hidden} earlier {hidden === 1 ? 'comment' : 'comments'}</CardLink> : null}
      {list.slice(hidden).map((c, i) => <CardComment key={c.id != null ? c.id : hidden + i} c={c} />)}
      {issueUrl ? <GitHubLink href={issueUrl}>Reply on GitHub ↗</GitHubLink> : null}
    </section>
    </CardRepo.Provider>
  )
}
