import React from 'react'
import { TextInput, matchParts } from '../chrome/TextInput.jsx'
import { FindMark } from '../chrome/FindMark.jsx'
import { PillButton } from '../chrome/PillButton.jsx'
import { Check } from '../group/VersionedGroup.jsx'
import { NEEDS_YOU_STATES, NeedsYouEntry } from './NeedsYou.jsx'
import { CardRunState } from './IssueCard.jsx'
import { LabelName } from '../graph/DomainDot.jsx'

/** THE CARD AS THE FILTER READS IT, from the app's own card (`BoardCard`) and its run (`CardRunOf`).
 *  Every field the filter needs is already in the app's board read; nothing new is fetched. */
export function FilterCard(card, run) {
  if (!card) return {}
  /* `needsMe` is the bell's own answer, so "needs me" and the bell list the same cards (a merged
     card whose run still reads Finished is in neither) */
  return { title: card.title, labels: (card.labels || []).map(LabelName), assignees: card.assignees || [], priority: card.priority == null ? null : card.priority, runState: CardRunState(run || null), needsMe: !!NeedsYouEntry(card, run || null) }
}

/** no filter on */
export const EMPTY_FILTER = { query: '', hasRun: false, needsMe: false, labels: [], assignees: [], priorities: [] }

/** is any part of the filter on? */
export function FilterIsOn(f) {
  if (!f) return false
  return !!((f.query && f.query.trim()) || f.hasRun || f.needsMe || (f.labels && f.labels.length) || (f.assignees && f.assignees.length) || (f.priorities && f.priorities.length))
}

/**
 * DOES THIS CARD MATCH? (owner 2026-10-05). `card` is `{ title, labels, assignees, priority,
 * runState }`, `runState` being `CardRunState(run)` or null. The search box looks in the title and
 * the labels, the words `NoMatchNote` says. Within one menu any picked value matches (bug OR
 * docs); across parts every part must match (bug AND has a run).
 */
export function BoardFilterHit(card, f) {
  if (!FilterIsOn(f)) return true
  const q = (f.query || '').trim()
  /* names only, whichever shape arrived: a host that skips `FilterCard` may hand GitHub's `{ name, color }` */
  const labels = (card.labels || []).map(LabelName)
  if (q && !matchParts(card.title || '', q) && !labels.some((l) => matchParts(l, q))) return false
  if (f.hasRun && !card.runState) return false
  if (f.needsMe && !(card.needsMe != null ? card.needsMe : NEEDS_YOU_STATES.indexOf(card.runState) >= 0)) return false
  if (f.labels && f.labels.length && !labels.some((l) => f.labels.indexOf(l) >= 0)) return false
  if (f.assignees && f.assignees.length && !(card.assignees || []).some((a) => f.assignees.indexOf(a) >= 0)) return false
  if (f.priorities && f.priorities.length && f.priorities.indexOf(card.priority) < 0) return false
  return true
}

/** WHAT TO PASS AS `IssueCard`'s `filter`: undefined while no filter is on (nothing fades), else
 *  the query (for the title's highlight) and this card's hit. Pass it to every card. */
export function CardFilterProp(card, f) {
  if (!FilterIsOn(f)) return undefined
  return { query: (f.query || '').trim(), hit: BoardFilterHit(card, f) }
}

/** the filter in words, for `NoMatchNote`'s quotes: the search text, else the parts that are on,
 *  "needs me, P1, bug" */
export function FilterWords(f) {
  if (!FilterIsOn(f)) return ''
  const q = (f.query || '').trim()
  const parts = [q, f.hasRun ? 'has a run' : '', f.needsMe ? 'needs me' : ''].concat(f.priorities || [], f.labels || [], f.assignees || [])
  return parts.filter(Boolean).join(', ')
}

const natural = (a, b) => String(a).localeCompare(String(b), undefined, { numeric: true, sensitivity: 'base' })

/** what each menu offers: every label, assignee and priority on the board's cards, once each,
 *  in natural order (P0 before P1, bug before docs). A menu with nothing to offer is not drawn. */
export function FilterOptions(cards = []) {
  const l = new Set(), a = new Set(), p = new Set()
  for (const c of cards) {
    for (const x of c.labels || []) { const n = LabelName(x); if (n) l.add(n) }
    for (const x of c.assignees || []) a.add(x)
    if (c.priority) p.add(c.priority)
  }
  return { labels: [...l].sort(natural), assignees: [...a].sort(natural), priorities: [...p].sort(natural) }
}

/** the menus' numbers. CHOSEN: `search` 210 is the sketch's box; `menu` 220 holds a long label;
 *  `menuMaxH` 280 is about nine rows. */
export const FILTER_METRICS = { search: 210, menu: 220, menuMaxH: 280 }

function MenuRow({ on, label, onToggle }) {
  const [lit, setLit] = React.useState(false)
  return (
    <button type="button" role="menuitemcheckbox" aria-checked={on} onClick={onToggle}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'flex', alignItems: 'center', gap: 8, width: '100%', textAlign: 'left', border: 0, borderRadius: 7, padding: '6px 8px', background: lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', fontSize: 12.5, color: 'var(--text-1)', cursor: 'pointer' }}>
      <span style={{ flex: 'none', width: 14, height: 14, boxSizing: 'border-box', borderRadius: 3, border: '1.5px solid ' + (on ? 'var(--accent-primary)' : 'var(--border-frame)'), display: 'flex', alignItems: 'center', justifyContent: 'center', color: 'var(--accent-primary)' }}>{on ? <Check /> : null}</span>
      <span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{label}</span>
    </button>
  )
}

/** a pill with a menu of checkable values. ITS WORD NEVER CHANGES (owner 2026-10-05: the row moved
 *  when a pick lengthened it): a pick shows as the pill's on state, and the tooltip names what is
 *  picked. */
function FilterMenu({ noun, plural, options, picked = [], onChange }) {
  const [open, setOpen] = React.useState(false)
  const box = React.useRef(null)
  React.useEffect(() => {
    if (!open) return
    const down = (e) => { if (box.current && !box.current.contains(e.target)) setOpen(false) }
    // preventDefault: this Esc is the menu's, so the board's own Esc (BoardFrame, on window) must not also shrink the grown card
    const key = (e) => { if (e.key === 'Escape') { e.preventDefault(); setOpen(false); const b = box.current && box.current.querySelector('button'); b && b.focus() } }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  if (!options || !options.length) return null
  const toggle = (v) => onChange(picked.indexOf(v) >= 0 ? picked.filter((x) => x !== v) : picked.concat([v]))
  return (
    <div ref={box} style={{ position: 'relative', display: 'inline-flex' }}>
      <PillButton size="sm" selected={picked.length ? true : false} onClick={() => setOpen((o) => !o)} title={picked.length ? 'Showing cards with ' + picked.join(' or ') : 'Show only cards with a ' + noun + ' you pick'}>{noun} ▾</PillButton>
      {open ? (
        <div role="menu" aria-label={plural} style={{ position: 'absolute', top: 'calc(100% + 6px)', left: 0, zIndex: 6, width: FILTER_METRICS.menu, maxHeight: FILTER_METRICS.menuMaxH, overflow: 'auto', boxSizing: 'border-box', padding: 4, background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 10, boxShadow: 'var(--lift-2)', fontFamily: 'var(--font-ui)' }}>
          {options.map((v) => <MenuRow key={v} on={picked.indexOf(v) >= 0} label={v} onToggle={() => toggle(v)} />)}
          {picked.length ? <button type="button" onClick={() => onChange([])} style={{ display: 'block', width: '100%', textAlign: 'left', border: 0, borderTop: '1px solid var(--border-hair)', marginTop: 4, padding: '7px 8px 4px', background: 'none', font: 'inherit', fontSize: 12, color: 'var(--text-accent)', cursor: 'pointer' }}>clear {plural}</button> : null}
        </div>
      ) : null}
    </div>
  )
}

/**
 * THE FILTER ROW, on its own line under the board's title (owner 2026-10-05): a search box, two
 * toggles ("has a run", "needs me") and three menus (label, assignee, priority). A menu with
 * nothing to offer is not drawn. NOTHING IN IT CHANGES WIDTH: picks show as the on state, and
 * "clear" appears at the END while anything is on, so it moves nothing before it. The row only holds the filter; what it does to
 * the cards is `CardFilterProp`, and the line for no match is `NoMatchNote`.
 */
export function FilterRow({ value = EMPTY_FILTER, onChange, options = {} }) {
  const f = { ...EMPTY_FILTER, ...value }
  const set = (k, v) => onChange && onChange({ ...f, [k]: v })
  return (
    <div role="group" aria-label="Filter the board" style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 6 }}>
      <TextInput value={f.query} onChange={(v) => set('query', v)} placeholder="Filter cards" ariaLabel="Filter cards by title or label" leading={<FindMark size={12} />} style={{ width: FILTER_METRICS.search }} />
      <PillButton size="sm" selected={f.hasRun} onClick={() => set('hasRun', !f.hasRun)} title="Show only cards with a run">has a run</PillButton>
      <PillButton size="sm" selected={f.needsMe} onClick={() => set('needsMe', !f.needsMe)} title="Show only cards whose run asks you something, is ready for your verdict, or failed">needs me</PillButton>
      <FilterMenu noun="label" plural="labels" options={options.labels} picked={f.labels} onChange={(v) => set('labels', v)} />
      <FilterMenu noun="assignee" plural="assignees" options={options.assignees} picked={f.assignees} onChange={(v) => set('assignees', v)} />
      <FilterMenu noun="priority" plural="priorities" options={options.priorities} picked={f.priorities} onChange={(v) => set('priorities', v)} />
      {FilterIsOn(f) ? <PillButton size="sm" tone="ghost" onClick={() => onChange && onChange(EMPTY_FILTER)}>clear</PillButton> : null}
    </div>
  )
}

/** the pure parts as one object, under the file's name: the same function objects */
export const BoardFilters = { hit: BoardFilterHit, isOn: FilterIsOn, prop: CardFilterProp, words: FilterWords, options: FilterOptions, EMPTY: EMPTY_FILTER }
