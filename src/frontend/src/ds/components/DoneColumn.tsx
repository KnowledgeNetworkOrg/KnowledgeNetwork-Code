/* eslint-disable react-refresh/only-export-components -- the port exports the design system's rules and namespace object beside the components, as its module does. */
import { Fragment, useEffect, useMemo, useRef, useState } from 'react'
import type { CSSProperties, ReactNode, RefObject } from 'react'
import { Caret } from './TreeRow'
import { TextInput } from './TextInput'
import { FindMark } from './FindMark'
import { PillButton } from './PillButton'
import { LoadingLine } from './Spinner'
import { wrapTip } from './IconButton'
import { ColumnCount } from './BoardFrame'
import { CardChip } from './IssueCard'
import { EmptyColumn } from './BoardStates'

/** THE DONE COLUMN (owner 2026-10-12, from `ideas/kn-code-redesign.html` section 5). It stays short:
 *  its cards are the board's compact done cards, grouped by WHEN THE ISSUE WAS CLOSED, newest group
 *  first. "Not closed yet" (an open card someone put in Done) and "This week" are open (This week at the top
 *  draws no head, so its cards line up with the other columns'); every other
 *  group is folded to its name and count, and opens on a click. At the foot, "Search all N done
 *  cards" turns the column into a search over its cards and GitHub's archive.
 *
 *  It never decides WHICH column is Done: that is `ColumnRoles`. When no column has the done role,
 *  the host adds our own (`OWN_DONE_COLUMN`): it holds the board's closed issues, and its title is
 *  `OwnDoneName`, "Done" with a ? whose tooltip says GitHub has no such column (owner 2026-10-12:
 *  a mark in the title, not a note in the column). */

/** a week starts on Monday, local time. CHOSEN */
export const DONE_WEEK_START = 1
/** how many months, the current one included, get a group of their own before "Earlier". CHOSEN */
export const DONE_MONTHS = 12
/** our own Done column, for a board with none (owner 2026-10-12, option A). `key` cannot be a
 *  GitHub column's name, so it never collides with one */
export const OWN_DONE_COLUMN = { key: 'kn:own-done', name: 'Done' }
/** the tooltip on our own Done column's ?, so nobody looks for it on GitHub */
export const OWN_DONE_WORDS = 'Not a column on GitHub: this board’s closed issues. Dropping a card here closes it.'

export interface DoneCard {
  itemId?: string
  number?: number | null
  title?: string
  /** GitHub's: OPEN / CLOSED / MERGED */
  state?: string | null
  /** GitHub's ISO time (or ms) the issue or pull request closed */
  closedAt?: string | number | null
  /** owner/name, as the host's cards carry it; the search's `archived` items are matched by it */
  repository?: string | null
  labels?: (string | { name?: string; color?: string | null })[]
}

export interface DoneGroup<T = DoneCard> {
  /** 'notClosed', 'week', 'lastWeek', 'm-YYYY-MM' or 'earlier' */
  key: string
  /** "Not closed yet", "This week", "Last week", "September" ("December 2025" in another year), "Earlier" */
  label: string
  /** open by default: "Not closed yet" and "This week"; if neither exists, the first group */
  open: boolean
  /** newest closed first; "Not closed yet" keeps the order given */
  cards: T[]
}

const ms = (v: unknown): number => (v == null || v === '' ? NaN : typeof v === 'number' ? v : Date.parse(String(v)))
const closedCard = (c?: { state?: string | null } | null) => !!c && (c.state === 'CLOSED' || c.state === 'MERGED')

/** the help mark: a drawn ? in a ring, 14px, quiet ink (`--text-3`, `--text-1` on hover). DRAWN, not
 *  typed: a typed ? in a round button sat loose beside the title (owner 2026-10-12) */
function HelpMark({ size = 14 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 14 14" fill="none" aria-hidden="true" style={{ display: 'block' }}>
      <circle cx="7" cy="7" r="6.1" stroke="currentColor" strokeWidth="1.2" />
      <path d="M5.25 5.5a1.8 1.8 0 0 1 3.5.4c0 1.15-1.75 1.45-1.75 2.6" stroke="currentColor" strokeWidth="1.2" strokeLinecap="round" />
      <circle cx="7" cy="10.35" r="0.75" fill="currentColor" />
    </svg>
  )
}

/** OUR OWN DONE COLUMN'S TITLE: pass it as that column's `name`. "Done", then the help mark, whose
 *  tooltip and accessible name are `OWN_DONE_WORDS` (owner 2026-10-12: a mark in the title, not a
 *  note in the column) */
export function OwnDoneName() {
  const [hot, setHot] = useState(false)
  return (
    <span data-own-done="" style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
      {OWN_DONE_COLUMN.name}
      <span role="img" tabIndex={0} title={wrapTip(OWN_DONE_WORDS)} aria-label={'About this column: ' + OWN_DONE_WORDS} onMouseEnter={() => setHot(true)} onMouseLeave={() => setHot(false)} onFocus={() => setHot(true)} onBlur={() => setHot(false)} style={{ display: 'inline-flex', color: hot ? 'var(--text-1)' : 'var(--text-3)', cursor: 'help', borderRadius: 999, transition: 'color var(--dur-fade) ease' }}>
        <HelpMark />
      </span>
    </span>
  )
}

/** does this board need our own Done column? `roles` is `ColumnRoles(columns)`, read from the
 *  columns BEFORE any closed issue is taken out of them */
export function NeedsOwnDone(roles: string[] | null | undefined) {
  return (roles || []).indexOf('done') < 0
}

/** THE GROUPS, newest first. `cards` in any order, each `{ state, closedAt }` (GitHub's: the issue's
 *  or pull request's own `closedAt`, ISO or ms). Returns `[{ key, label, open, cards }]`, empty groups
 *  left out, cards newest-closed first:
 *    'notClosed' "Not closed yet"  an OPEN card in the Done column, in the order given. Open.
 *    'week'      "This week"       closed since Monday 00:00. Open.
 *    'lastWeek'  "Last week"       the seven days before.
 *    'm-YYYY-MM' "September"       a month, the year added when it is not this year's.
 *    'earlier'   "Earlier"         before those months, or closed with no date.
 *  `open` is the group's DEFAULT; when neither open group exists, the first group opens instead,
 *  so the column never shows only folds. */
export function DoneGroups<T extends DoneCard>(cards: T[], now?: number): DoneGroup<T>[] {
  const at = now == null ? Date.now() : now
  const d = new Date(at); d.setHours(0, 0, 0, 0)
  d.setDate(d.getDate() - ((d.getDay() - DONE_WEEK_START + 7) % 7))
  const week = d.getTime()
  d.setDate(d.getDate() - 7)
  const lastWeek = d.getTime()
  const n = new Date(at)
  const oldest = new Date(n.getFullYear(), n.getMonth() - DONE_MONTHS + 1, 1).getTime()
  const groups: Record<string, { key: string; label: string; rank: number; open: boolean; cards: T[]; at: number[] }> = {}
  const put = (key: string, label: string, rank: number, card: T, t: number) => { (groups[key] = groups[key] || { key, label, rank, open: false, cards: [], at: [] }).cards.push(card); groups[key].at.push(t) }
  for (const c of cards || []) {
    if (!closedCard(c)) { put('notClosed', 'Not closed yet', Infinity, c, 0); continue }
    const t = ms(c.closedAt)
    if (!(t >= oldest)) put('earlier', 'Earlier', -Infinity, c, t || 0)
    else if (t >= week) put('week', 'This week', week, c, t)
    else if (t >= lastWeek) put('lastWeek', 'Last week', lastWeek, c, t)
    else {
      const m = new Date(t), y = m.getFullYear(), mo = m.getMonth(), key = 'm-' + y + '-' + String(mo + 1).padStart(2, '0')
      if (groups[key]) { put(key, '', 0, c, t); continue }
      put(key, m.toLocaleString('en', { month: 'long' }) + (y === n.getFullYear() ? '' : ' ' + y), new Date(y, mo, 1).getTime(), c, t)
    }
  }
  const out = Object.values(groups).sort((a, b) => b.rank - a.rank)
  for (const g of out) {
    if (g.key !== 'notClosed') g.cards = g.cards.map((_, i) => i).sort((a, b) => (g.at[b] - g.at[a]) || a - b).map((i) => g.cards[i])
    g.open = g.key === 'notClosed' || g.key === 'week'
  }
  if (out.length && !out.some((g) => g.open)) out[0].open = true
  return out.map((g) => ({ key: g.key, label: g.label, open: g.open, cards: g.cards }))
}

/** the cards a person can SEE, in order: the cards of every open group. `open` is the host's map of
 *  group key → open (omitted keys take the group's default). Build the Done column's `CardFocusMove`
 *  column from THIS, so the arrow keys never land in a folded group */
export function DoneVisibleCards<T extends DoneCard>(groups: DoneGroup<T>[], open?: Record<string, boolean>): T[] {
  const o = open || {}
  return (groups || []).flatMap((g) => (o[g.key] != null ? o[g.key] : g.open) ? g.cards : [])
}

/** does a done card match the search? Empty query: yes. "#218" or "218": its number starts with it.
 *  Otherwise every word must appear in the title or a label's name, any case */
export function DoneSearchHit(card: DoneCard, query: string): boolean {
  const q = String(query || '').trim().toLowerCase()
  if (!q) return true
  const num = q.replace(/^#/, '')
  if (/^\d+$/.test(num)) return String(card && card.number != null ? card.number : '').indexOf(num) === 0
  const labels = ((card && card.labels) || []).map((l) => (typeof l === 'string' ? l : (l && l.name) || '')).join(' ')
  const hay = (String((card && card.title) || '') + ' ' + labels).toLowerCase()
  return q.split(/\s+/).every((w) => hay.indexOf(w) >= 0)
}

/** a group's head: the system's caret, the name, the count at the right. A button: Enter and Space
 *  open and fold it */
function GroupHead({ label, count, open, onToggle }: { label: string; count: number; open: boolean; onToggle: () => void }) {
  return (
    <button type="button" aria-expanded={open} onClick={onToggle} data-kn-hover="" style={{ display: 'flex', alignItems: 'center', gap: 8, width: '100%', boxSizing: 'border-box', padding: '5px 4px', border: 0, borderRadius: 8, background: 'transparent', font: 'inherit', fontSize: 12, fontWeight: 600, color: 'var(--text-2)', cursor: 'pointer', textAlign: 'left' }}>
      <span style={{ width: 10, display: 'flex', justifyContent: 'center' }}><Caret open={open} /></span>
      <span style={{ flex: 1, minWidth: 0 }}>{label}</span>
      <ColumnCount count={count} />
    </button>
  )
}

/** AN ARCHIVED DONE CARD, in search results only (owner 2026-10-12): the done card's face, marked
 *  "archived", and a link to the issue on GitHub (it is not on the board, so it cannot grow) */
export function ArchivedDoneCard({ number, title, url }: { number: number; title: string; url: string }) {
  return (
    <a href={url} target="_blank" rel="noreferrer" title={'Open #' + number + ' on GitHub (archived)'} style={{ display: 'flex', flexDirection: 'column', gap: 4, boxSizing: 'border-box', padding: '9px 12px 10px', borderRadius: 12, border: '1px solid var(--border-hair)', background: 'var(--surface-raised)', textDecoration: 'none', color: 'var(--text-2)', fontFamily: 'var(--font-ui)' }}>
      <span style={{ display: 'flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: 'var(--text-3)' }}>
        <span style={{ fontFamily: 'var(--font-mono)' }}>#{number}</span>
        <CardChip tone="plain" quiet>archived</CardChip>
        <span aria-hidden="true" style={{ marginLeft: 'auto' }}>↗</span>
      </span>
      <span style={{ fontSize: 13, lineHeight: 1.4, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{title}</span>
    </a>
  )
}

const EMPTY: never[] = []
const quiet: CSSProperties = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--text-3)', textWrap: 'pretty' }

export interface DoneColumnProps<T extends DoneCard = DoneCard> {
  /** the column's cards, any order */
  cards: T[]
  /** draws one card: the host's `IssueCard done={…}`, with its key, click, double-click and drag */
  renderCard: (card: T) => ReactNode
  /** now, ms; defaults to the clock. Pass it where the groups must not change under a test */
  now?: number
  /** group key → open; omitted keys take the group's default. Pass it to keep the map yourself;
   *  `onOpenChange` alone just reports changes (the column still folds on its own) */
  open?: Record<string, boolean>
  onOpenChange?: (open: Record<string, boolean>) => void
  /** `CardDropLine` while a card is dragged over the column */
  dropLine?: ReactNode
  /** the project's archived done items, read when the search opens. An item also on the board
   *  (same `repository` and `number`) is shown once, as the board's card */
  archived?: { number: number; title: string; url: string; repository?: string; labels?: DoneCard['labels'] }[]
  /** how many archived items the project has (the board header's count) */
  archivedCount?: number
  archivedState?: 'loading' | 'failed'
  /** the search opened: read the archive now */
  onSearchOpen?: () => void
}

/**
 * The Done column's contents: pass it as the done-role column's `children` in `BoardFrame`.
 * `cards` are the column's cards in any order; `renderCard(card)` draws one (the host's
 * `IssueCard done`, with its own key, click and drag). Folding is the component's own unless
 * `open` and `onOpenChange` are passed.
 */
export function DoneColumn<T extends DoneCard>({ cards, renderCard, now, open: openProp, onOpenChange, dropLine, archived, archivedCount = 0, archivedState, onSearchOpen }: DoneColumnProps<T>) {
  const list = cards || EMPTY
  /* the day changes the groups; a render inside the same minute reuses them */
  const minute = Math.floor((now == null ? Date.now() : now) / 60000)
  // eslint-disable-next-line react-hooks/exhaustive-deps -- the groups depend on the day, not on every millisecond
  const groups = useMemo(() => DoneGroups(list, now), [list, now == null ? minute : now])
  const [openSelf, setOpenSelf] = useState<Record<string, boolean>>({})
  const open = openProp || openSelf
  const isOpen = (g: DoneGroup<T>) => (open[g.key] != null ? open[g.key] : g.open)
  const toggle = (g: DoneGroup<T>) => { const next = { ...open, [g.key]: !isOpen(g) }; if (!openProp) setOpenSelf(next); if (onOpenChange) onOpenChange(next) }
  const [query, setQuery] = useState<string | null>(null)
  const footRef = useRef<HTMLButtonElement | null>(null)
  const refocus = useRef(false)
  useEffect(() => { if (query == null && refocus.current && footRef.current) { refocus.current = false; footRef.current.focus() } }, [query])
  const draw = (c: T) => (renderCard ? renderCard(c) : null)
  const total = list.length + (archivedCount || 0)
  const openSearch = () => { setQuery(''); if (onSearchOpen) onSearchOpen() }

  if (query != null) {
    const hits = groups.flatMap((g) => g.cards).filter((c) => DoneSearchHit(c, query))
    /* an archived item that is also on the board (archived after the board was read) shows once, as the board's */
    const onBoard = new Set(list.map((c) => (c.repository || '') + '#' + c.number))
    const old = (archived || []).filter((c) => !onBoard.has((c.repository || '') + '#' + c.number) && DoneSearchHit(c, query))
    const close = () => { refocus.current = true; setQuery(null) }
    return (
      <div data-done-search="" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          <TextInput value={query} onChange={setQuery} autoFocus placeholder="Search done cards" ariaLabel="Search done cards, archived ones included" leading={<FindMark size={12} />} onKeyDown={(e) => { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close() } }} style={{ flex: 1, minWidth: 0 }} />
          <PillButton size="sm" onClick={close} title="Back to the weeks">back</PillButton>
        </div>
        {hits.map((c) => <Fragment key={c.itemId || c.number}>{draw(c)}</Fragment>)}
        {archivedState === 'loading' ? <LoadingLine size="sm">Reading the archive…</LoadingLine> : null}
        {archivedState === 'failed' ? <p style={quiet}>The archive could not be read; these are the board’s done cards only.</p> : null}
        {old.map((c) => <ArchivedDoneCard key={'a' + (c.repository || '') + c.number} number={c.number} title={c.title} url={c.url} />)}
        {!hits.length && !old.length && archivedState !== 'loading' ? <p style={{ ...quiet, textAlign: 'center', padding: '10px 0' }}>{String(query).trim() ? 'No done card matches “' + String(query).trim() + '”.' : 'Type a title, a label or a number.'}</p> : null}
      </div>
    )
  }

  if (!groups.length) return <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}><EmptyColumn role="done">{dropLine}</EmptyColumn>{archivedCount ? <Foot total={total} onClick={openSearch} footRef={footRef} /> : null}</div>

  /* a drop lands in "This week": closing a card dates it today. Without that group, at the top */
  const dropAt = groups.some((g) => g.key === 'week') ? 'week' : groups[0].key
  /* THIS WEEK AT THE TOP DRAWS NO HEAD (owner 2026-10-12): its first card then starts level with
     the other columns' first cards, and the folds below it say what it is. While it is folded by
     hand (only possible before it reached the top), or "Not closed yet" sits above it, it keeps its head */
  return (
    <div data-done-column="" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
      {groups.map((g, i) => {
        const on = isOpen(g)
        const bare = DoneGroupBare(g, i, on)
        return (
          <div key={g.key} data-done-group={g.key} aria-label={bare ? g.label : undefined} role={bare ? 'group' : undefined} style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
            {bare ? null : <GroupHead label={g.label} count={g.cards.length} open={on} onToggle={() => toggle(g)} />}
            {g.key === dropAt ? dropLine : null}
            {on ? g.cards.map((c) => <Fragment key={c.itemId || c.number}>{draw(c)}</Fragment>) : null}
          </div>
        )
      })}
      <Foot total={total} onClick={openSearch} footRef={footRef} />
    </div>
  )
}

function Foot({ total, onClick, footRef }: { total: number; onClick: () => void; footRef: RefObject<HTMLButtonElement | null> }) {
  return <button ref={footRef} type="button" onClick={onClick} data-kn-hover="" style={{ alignSelf: 'stretch', padding: '8px 4px', border: 0, borderTop: '1px solid var(--border-hair)', borderRadius: 0, background: 'transparent', font: 'inherit', fontSize: 12.5, color: 'var(--text-2)', cursor: 'pointer' }}>Search all {total} done cards →</button>
}

/** does the group at index `i` draw without its head? Only "This week", open, at the top. It has
 *  no head to fold it by, so a bare group is always open */
export function DoneGroupBare(group: DoneGroup<DoneCard> | undefined, i: number, open?: boolean) {
  return i === 0 && !!group && group.key === 'week' && (open != null ? !!open : !!group.open)
}

/** the pieces as one object, under the file's name: the same function objects */
export const DoneColumnParts = { DoneColumn, groups: DoneGroups, visible: DoneVisibleCards, hit: DoneSearchHit, bare: DoneGroupBare, needsOwn: NeedsOwnDone, ArchivedDoneCard, OwnDoneName, OWN: OWN_DONE_COLUMN, OWN_WORDS: OWN_DONE_WORDS, WEEK_START: DONE_WEEK_START, MONTHS: DONE_MONTHS }
