/* eslint-disable react-refresh/only-export-components -- the port exports the design system's states, metrics and helpers beside the components, as its module does. */
import { useEffect, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, ReactNode, RefObject } from 'react'
import { CardRunState, CardRunOf, CardNumber, RunChip, StatusDot } from './IssueCard'
import { IconButton } from './IconButton'

export type NeedsYouKindName = 'asks' | 'ready' | 'failed'

/** A step, as the bell reads it. */
export interface NeedsYouStep {
  name?: string
  state?: string
  startedAt?: string | null
  finishedAt?: string | null
  detail?: string | null
}
/** The app's run, as the bell reads it. */
export interface NeedsYouRun {
  state: string
  currentPosition?: number | null
  steps?: NeedsYouStep[]
  startedAt?: string | null
  finishedAt?: string | null
  pullRequestNumber?: number | null
  cardNumber?: number | null
  cardTitle?: string
  itemId?: string | null
  repository?: string | null
}
/** The app's card, as the bell reads it. */
export interface NeedsYouCard {
  itemId?: string | null
  number?: number | null
  title?: ReactNode
  state?: string | null
  repository?: string | null
}
export interface NeedsYouItem {
  key: string | number
  kind: NeedsYouKindName
  number?: number | null
  title: ReactNode
  /** one sentence, cut at two lines in the list */
  summary?: ReactNode
  /** epoch ms */
  at?: number
}

/** The run states that need a person: a run asking a question, a run ready to judge, a run that failed. One list, so the bell and the filter row's "needs me" cannot disagree. */
export const NEEDS_YOU_STATES = ['asks', 'ready', 'failed']

/** The bell's numbers. `panel` 460 and `maxH` 520 are chosen (about six entries tall). `z` 40 is chosen: above the board's sticky bands and the card popup, which must not cover the list opened from it. */
export const NEEDS_YOU_METRICS = { button: 34, panel: 460, maxH: 520, z: 40 }

/** A figure in a small flex-centred pill sits high: a line box centres the em box, and a figure's ink sits in its upper part. Top padding moves flex-centred content by half, so 3px moves the ink 1.5px onto the centre. DERIVED from a measurement of the font's ink box at 10–11px. */
export const DIGIT_DROP = 3

/** The sort mark, drawn: three lines shortening downwards and an arrow beside them, pointing down for newest first and up for oldest first. 12px, 1.4 stroke. */
export function SortMark({ newest = true }: { newest?: boolean }) {
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block', transform: newest ? undefined : 'scaleY(-1)' }}>
      <path d="M1.5 3h5M1.5 6h3.6M1.5 9h2.2" />
      <path d="M9.4 1.8v8.4M7.4 8.2l2 2 2-2" />
    </svg>
  )
}

/** Does this run need a person? The kind (`asks`, `ready`, `failed`) or null. Reads the app's run through `CardRunState`, so the bell, the card and the filter map states one way. */
export function NeedsYouKind(run?: NeedsYouRun | null): NeedsYouKindName | null {
  const s = CardRunState(run)
  return (NEEDS_YOU_STATES as string[]).indexOf(s ?? '') >= 0 ? (s as NeedsYouKindName) : null
}

/** When it started needing you, worked out from the run alone. Asks: when the person's step started. Ready or failed: when the run ended (`finishedAt`), else when its last step did. Falls back to `startedAt`. Epoch ms, or undefined. */
export function NeedsYouSince(run?: NeedsYouRun | null): number | undefined {
  if (!run) return undefined
  const steps = run.steps || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  const kind = NeedsYouKind(run)
  let t: string | null | undefined = null
  if (kind === 'asks') t = cur && cur.startedAt
  else if (kind) {
    const last = steps.slice().reverse().find((s) => s && s.finishedAt)
    t = run.finishedAt || (last && last.finishedAt)
  }
  t = t || run.startedAt
  const ms = t ? new Date(t).getTime() : NaN
  return isNaN(ms) ? undefined : ms
}

/** One entry in the list, from the app's card and run, or null when the run needs nobody. The sentence is worded here so every host says the same thing. A card that is closed or merged needs nobody, whatever its last run says. An Interrupted run is not called a failure: it was cut off, and retry carries on. */
export function NeedsYouEntry(card?: NeedsYouCard | null, run?: NeedsYouRun | null, at?: number): NeedsYouItem | null {
  const kind = NeedsYouKind(run)
  if (!kind || !run || !card) return null
  if (card.state === 'CLOSED' || card.state === 'MERGED') return null
  const steps = run.steps || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  let summary: string | undefined
  if (kind === 'asks') summary = (cur && cur.detail) || 'It is waiting for your answer.'
  else if (kind === 'ready') summary = run.pullRequestNumber != null ? 'Pull request #' + run.pullRequestNumber + ' is open and waiting for your verdict.' : 'It finished and is waiting for your verdict.'
  else if (run.state === 'Interrupted') {
    const cut = steps.find((s) => s && s.state === 'Interrupted') || cur
    summary = (cut && cut.detail) || (cut && cut.name ? 'It was cut off at ' + String(cut.name).toLowerCase() + '; retry carries on from there.' : 'It was cut off; retry carries on from there.')
  } else {
    const bad = steps.find((s) => s && s.state === 'Failed') || cur
    summary = (bad && bad.detail) || (bad && bad.name ? 'It stopped at ' + String(bad.name).toLowerCase() + '.' : 'It stopped.')
  }
  return { key: card.itemId == null ? (card.number == null ? 'draft' : card.number) : card.itemId, kind, number: card.number, title: card.title, summary, at: at == null ? NeedsYouSince(run) : at }
}

/** The whole list in one call, from the runs alone: one entry per card, from that card's run as `CardRunOf` picks it. `cards` is optional: pass every card the app has read and an entry also drops when its card is closed or merged. */
export function NeedsYouItems(runs: NeedsYouRun[], cards?: NeedsYouCard[]): NeedsYouItem[] {
  const seen = new Set<string>(), out: NeedsYouItem[] = []
  const board = new Map<string, NeedsYouCard>()
  for (const c of cards || []) if (c && c.number != null) board.set((c.repository || '') + '#' + c.number, c)
  for (const r of runs || []) {
    if (!r || r.cardNumber == null) continue
    const k = (r.repository || '') + '#' + r.cardNumber
    if (seen.has(k)) continue
    seen.add(k)
    const card = board.get(k) || { itemId: r.itemId, number: r.cardNumber, title: r.cardTitle, repository: r.repository }
    const e = NeedsYouEntry(card, CardRunOf(card, runs))
    if (e) out.push(e)
  }
  return out
}

/** "now", "4m", "2h", "3d": how long it has been waiting. */
export function WaitingFor(at: number | undefined, now: number) {
  if (at == null) return ''
  const s = Math.max(0, Math.round((now - at) / 1000))
  if (s < 60) return 'now'
  if (s < 3600) return Math.floor(s / 60) + 'm'
  if (s < 86400) return Math.floor(s / 3600) + 'h'
  return Math.floor(s / 86400) + 'd'
}

/** The bell, drawn: a dome on a flared rim and a clapper arc. 18px, 1.5 stroke. */
export function BellMark({ size = 18 }: { size?: number }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 18 18" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" style={{ display: 'block', flexShrink: 0 }}>
      <path d="M4.5 12.5V8a4.5 4.5 0 0 1 9 0v4.5l1.3 1.5H3.2Z" />
      <path d="M7.3 15.6a1.8 1.8 0 0 0 3.4 0" strokeLinecap="round" />
    </svg>
  )
}

/** The bell button: pressed while its list is open; the count in acorn only when something needs you. One digit is a 16px circle; two or more grow into a pill. The ring round it is a 2px box-shadow, not a border, so it adds no width. */
export function BellButton({ count = 0, open = false, onClick, buttonRef }: { count?: number; open?: boolean; onClick?: () => void; buttonRef?: RefObject<HTMLButtonElement | null> }) {
  const [lit, setLit] = useState(false)
  const n = NEEDS_YOU_METRICS.button
  const label = count ? count + (count === 1 ? ' card needs you' : ' cards need you') : 'Nothing needs you'
  return (
    <button ref={buttonRef} type="button" aria-label={label} title={label} aria-haspopup="dialog" aria-expanded={open} onMouseDown={(e) => { if (e.button === 0 && !e.shiftKey && window.getSelection) { const s = window.getSelection(); if (s && !s.isCollapsed) s.removeAllRanges() } }} onClick={onClick}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ position: 'relative', width: n, height: n, flex: 'none', display: 'flex', alignItems: 'center', justifyContent: 'center', border: 0, padding: 0, borderRadius: 10, cursor: 'pointer', background: open ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', color: open || lit ? 'var(--text-1)' : 'var(--text-2)' }}>
      <BellMark />
      {count ? <b aria-hidden="true" data-bell-count="" style={{ position: 'absolute', top: 3, right: 2, minWidth: 16, height: 16, padding: count > 9 ? '0 3px' : 0, boxSizing: 'border-box', borderRadius: 8, background: 'var(--accent-walk)', color: 'var(--text-inverse)', fontFamily: 'var(--font-ui)', fontSize: 10, fontWeight: 700, lineHeight: 1, paddingTop: DIGIT_DROP, fontVariantNumeric: 'tabular-nums', display: 'flex', alignItems: 'center', justifyContent: 'center', boxShadow: '0 0 0 2px var(--surface-paper)' }}>{count > 99 ? '99+' : count}</b> : null}
    </button>
  )
}

/** One entry: the card's status dot and the kind as the run chip, centred on one line with the wait at the right; the title as the headline; then the one sentence, cut at two lines. Every sentence is drawn alike. */
function Entry({ item, now, onPick }: { item: NeedsYouItem; now: number; onPick?: (item: NeedsYouItem) => void }) {
  const [lit, setLit] = useState(false)
  const sentence = item.summary ? <span title={typeof item.summary === 'string' ? item.summary : undefined} style={{ fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)', overflowWrap: 'anywhere', display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical', overflow: 'hidden' }}>{item.summary}</span> : null
  return (
    <button type="button" onClick={onPick ? () => onPick(item) : undefined} data-kind={item.kind}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'flex', flexDirection: 'column', gap: 6, width: '100%', textAlign: 'left', border: 0, borderBottom: '1px solid var(--border-hair)', padding: '12px 14px 13px', background: lit ? 'var(--surface-hover-raised)' : 'transparent', cursor: onPick ? 'pointer' : 'default', font: 'inherit', color: 'inherit' }}>
      <span data-entry-head="" style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
        {/* StatusDot carries the card face's inline nudge (top −1px, 5px right margin); undo both here */ }
        <span data-entry-dot="" style={{ display: 'flex', alignItems: 'center', lineHeight: 0, transform: 'translateY(1px)', marginRight: -5 }}><StatusDot state={item.kind} /></span>
        <RunChip state={item.kind} />
        <span style={{ marginLeft: 'auto', paddingLeft: 3, fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-3)' }}>{WaitingFor(item.at, now)}</span>
      </span>
      <span style={{ fontSize: 13.5, lineHeight: 1.35, fontWeight: 600, color: 'var(--text-1)', overflowWrap: 'anywhere' }}><span style={{ fontFamily: 'var(--font-mono)', fontSize: 12, fontWeight: 400, color: 'var(--text-3)', marginRight: 6 }}><CardNumber number={item.number} /></span>{item.title}</span>
      {sentence}
    </button>
  )
}

/** The list under the bell: "Needs you", its count, and a sort button. One entry per card; the list sorts itself by `at`, newest first, and the button flips it. The order is not remembered. Empty, it says so and says what would appear. */
export function NeedsYouList({ items = [], now, onPick, style }: { items: (NeedsYouItem | null)[]; now?: number; onPick?: (item: NeedsYouItem) => void; style?: Record<string, string | number> }) {
  const t = now == null ? Date.now() : now
  const [newest, setNewest] = useState(true)
  const [sortLit, setSortLit] = useState(false)
  const sorted = items.filter((it): it is NeedsYouItem => !!it).slice().sort((a, b) => newest ? (b.at || 0) - (a.at || 0) : (a.at || 0) - (b.at || 0))
  const order = newest ? 'newest first' : 'oldest first'
  // ↑ ↓ between entries, Home and End to the ends; Tab still leaves the list as usual.
  const onKeys = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (['ArrowDown', 'ArrowUp', 'Home', 'End'].indexOf(e.key) < 0) return
    const all = [...e.currentTarget.querySelectorAll<HTMLElement>('[data-kind]')]
    if (!all.length) return
    e.preventDefault()
    const at = all.indexOf(document.activeElement as HTMLElement)
    const next = e.key === 'Home' ? 0 : e.key === 'End' ? all.length - 1 : e.key === 'ArrowDown' ? Math.min(all.length - 1, at + 1) : Math.max(0, at < 0 ? 0 : at - 1)
    all[next].focus()
  }
  const m = NEEDS_YOU_METRICS
  return (
    <div role="dialog" aria-label="Needs you" tabIndex={-1} style={{ outline: 'none', userSelect: 'none', WebkitUserSelect: 'none', width: m.panel, maxWidth: 'calc(100vw - 24px)', maxHeight: m.maxH, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', overflow: 'hidden', background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 14, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...(style as CSSProperties) }}>
      <div style={{ flex: 'none', display: 'flex', alignItems: 'center', gap: 8, padding: '12px 14px', borderBottom: '1px solid var(--border-hair)' }}>
        <span style={{ fontSize: 14, fontWeight: 600 }}>Needs you</span>
        <span data-list-count="" style={{ boxSizing: 'border-box', minWidth: 20, height: 18, padding: '0 6px', borderRadius: 9, background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontFamily: 'var(--font-ui)', fontSize: 11, fontWeight: 600, lineHeight: 1, paddingTop: DIGIT_DROP, fontVariantNumeric: 'tabular-nums', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>{sorted.length}</span>
        {sorted.length > 1 ? <span data-list-sort="" onMouseEnter={() => setSortLit(true)} onMouseLeave={() => setSortLit(false)} onFocus={() => setSortLit(true)} onBlur={() => setSortLit(false)} style={{ marginLeft: 'auto', display: 'flex' }}><IconButton size={24} title={order + '. Click for ' + (newest ? 'oldest' : 'newest') + ' first'} label={order} onClick={() => setNewest((n) => !n)}><span style={{ display: 'flex', color: sortLit ? 'var(--text-1)' : 'var(--text-3)', transition: 'color var(--dur-hover) var(--ease-soft)' }}><SortMark newest={newest} /></span></IconButton></span> : null}
      </div>
      {sorted.length ? (
        <div data-list-entries="" onKeyDown={onKeys} style={{ overflow: 'auto', minHeight: 0 }}>{sorted.map((it) => <Entry key={it.key} item={it} now={t} onPick={onPick} />)}</div>
      ) : (
        <div style={{ padding: '18px 14px 20px', display: 'flex', flexDirection: 'column', gap: 4 }}>
          <span style={{ fontSize: 13.5 }}>Nothing needs you.</span>
          <span style={{ fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)' }}>A card shows up here when its run asks you something, is ready for your verdict, or fails.</span>
        </div>
      )}
    </div>
  )
}

/**
 * The bell and its list, together: the button, and the list anchored under it, right-aligned. A
 * click on the bell opens and closes it; Esc or a click anywhere else closes it and focus goes back
 * to the bell. Picking an entry closes it and calls `onPick`. The keyboard is its own: opening
 * moves focus to the first entry (or the list, when empty); ↑ ↓ move between entries, Home and End
 * to the ends, Enter picks, Esc closes.
 */
export function NeedsYou({ items = [], now, onPick }: { items: (NeedsYouItem | null)[]; now?: number; onPick?: (item: NeedsYouItem) => void }) {
  const [open, setOpen] = useState(false)
  const box = useRef<HTMLDivElement>(null), bell = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (!open) return
    const down = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false) }
    const key = (e: globalThis.KeyboardEvent) => { if (e.key === 'Escape') { e.preventDefault(); setOpen(false); bell.current?.focus() } }
    // Focus moves into the list as it opens: the first entry, or the list itself when it is empty.
    const first = box.current && (box.current.querySelector<HTMLElement>('[data-kind]') || box.current.querySelector<HTMLElement>('[role="dialog"]'))
    if (first) first.focus()
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  const count = items.filter(Boolean).length
  return (
    <div ref={box} style={{ position: 'relative', display: 'inline-flex' }}>
      <BellButton count={count} open={open} buttonRef={bell} onClick={() => setOpen((o) => !o)} />
      {open ? <NeedsYouList items={items} now={now} onPick={(it) => { setOpen(false); onPick?.(it) }} style={{ position: 'absolute', top: 'calc(100% + 8px)', right: 0, zIndex: NEEDS_YOU_METRICS.z }} /> : null}
    </div>
  )
}
