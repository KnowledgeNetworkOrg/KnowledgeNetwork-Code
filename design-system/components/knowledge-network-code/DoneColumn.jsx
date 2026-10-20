import React from 'react'
import { Caret } from '../nav/TreeRow.jsx'
import { LoadingLine } from '../chrome/Spinner.jsx'
import { wrapTip } from '../chrome/IconButton.jsx'
import { ColumnCount } from './BoardFrame.jsx'
import { CardChip } from './IssueCard.jsx'
import { EmptyColumn } from './BoardStates.jsx'

/** THE DONE COLUMN (owner 2026-10-12, from `ideas/kn-code-redesign.html` section 5). It stays short:
 *  its cards are the board's compact done cards, grouped by WHEN THE ISSUE WAS CLOSED, newest group
 *  first. "Not closed yet" (an open card someone put in Done) and "This week" are open (This week at the top
 *  draws no head, so its cards line up with the other columns'); every other
 *  group is folded to its name and count, and opens on a click. It has NO SEARCH OF ITS OWN
 *  (owner 2026-10-20, option C): while the board's filter has words (`filterQuery`), the column
 *  ends in an "Archived" group of GitHub's archived matches; the foot is one link, "N archived on
 *  GitHub ↗".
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

const ms = (v) => v == null || v === '' ? NaN : typeof v === 'number' ? v : Date.parse(v)
const closedCard = (c) => !!c && (c.state === 'CLOSED' || c.state === 'MERGED')

/** the help mark: a drawn ? in a ring, 14px, quiet ink (`--text-3`, `--text-1` on hover). DRAWN, not
 *  typed: a typed ? in a round button sat loose beside the title (owner 2026-10-12) */
function HelpMark({ size = 14 }) {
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
  const [hot, setHot] = React.useState(false)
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
export function NeedsOwnDone(roles) {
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
export function DoneGroups(cards, now) {
  const at = now == null ? Date.now() : now
  const d = new Date(at); d.setHours(0, 0, 0, 0)
  d.setDate(d.getDate() - ((d.getDay() - DONE_WEEK_START + 7) % 7))
  const week = d.getTime()
  d.setDate(d.getDate() - 7)
  const lastWeek = d.getTime()
  const n = new Date(at)
  const oldest = new Date(n.getFullYear(), n.getMonth() - DONE_MONTHS + 1, 1).getTime()
  const groups = {}
  const put = (key, label, rank, card, t) => { (groups[key] = groups[key] || { key, label, rank, open: false, cards: [], at: [] }).cards.push(card); groups[key].at.push(t) }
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
    if (g.key !== 'notClosed') g.cards = g.cards.map((c, i) => i).sort((a, b) => (g.at[b] - g.at[a]) || a - b).map((i) => g.cards[i])
    g.open = g.key === 'notClosed' || g.key === 'week'
    delete g.rank; delete g.at
  }
  if (out.length && !out.some((g) => g.open)) out[0].open = true
  return out
}

/** the cards a person can SEE, in order: the cards of every open group. `open` is the host's map of
 *  group key → open (omitted keys take the group's default). Build the Done column's `CardFocusMove`
 *  column from THIS, so the arrow keys never land in a folded group */
export function DoneVisibleCards(groups, open) {
  const o = open || {}
  return (groups || []).flatMap((g) => (o[g.key] != null ? o[g.key] : g.open) ? g.cards : [])
}

/** does a done card match the search? Empty query: yes. "#218" or "218": its number starts with it.
 *  Otherwise every word must appear in the title or a label's name, any case */
export function DoneSearchHit(card, query) {
  const q = String(query || '').trim().toLowerCase()
  if (!q) return true
  const num = q.replace(/^#/, '')
  if (/^\d+$/.test(num)) return String(card && card.number != null ? card.number : '').indexOf(num) === 0
  const labels = ((card && card.labels) || []).map((l) => typeof l === 'string' ? l : l && l.name || '').join(' ')
  const hay = (String((card && card.title) || '') + ' ' + labels).toLowerCase()
  return q.split(/\s+/).every((w) => hay.indexOf(w) >= 0)
}

/** a group's head: the system's caret, the name, the count at the right. A button: Enter and Space
 *  open and fold it */
function GroupHead({ label, count, open, onToggle }) {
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
export function ArchivedDoneCard({ number, title, url }) {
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

const EMPTY = []
const quiet = { margin: 0, fontSize: 12, lineHeight: 1.45, color: 'var(--text-3)', textWrap: 'pretty' }

/**
 * The Done column's contents: pass it as the done-role column's `children` in `BoardFrame`.
 * `cards` are the column's cards in any order; `renderCard(card)` draws one (the host's
 * `IssueCard done`, with its own key, click and drag). Folding is the component's own unless
 * `open` and `onOpenChange` are passed.
 */
export function DoneColumn({ cards, renderCard, now, open: openProp, onOpenChange, dropLine, filterQuery, archived, archivedCount = 0, archivedUrl, archivedState, onArchiveNeeded, onSearchOpen }) {
  const list = cards || EMPTY
  /* the day changes the groups; a render inside the same minute reuses them */
  const minute = Math.floor((now == null ? Date.now() : now) / 60000)
  const groups = React.useMemo(() => DoneGroups(list, now), [list, now == null ? minute : now])
  const [openSelf, setOpenSelf] = React.useState({})
  const open = openProp || openSelf
  const isOpen = (g) => open[g.key] != null ? open[g.key] : g.open
  const toggle = (g) => { const next = { ...open, [g.key]: !isOpen(g) }; if (!openProp) setOpenSelf(next); if (onOpenChange) onOpenChange(next) }
  const draw = (c) => renderCard ? renderCard(c) : null
  /* THE BOARD'S FILTER REACHES THE ARCHIVE (owner 2026-10-20, option C): no search of its own. While
     the board's filter has words, archived matches list under "Archived" at the column's end. The
     archive is asked for once, the first time the filter has words, never before */
  const words = String(filterQuery || '').trim()
  const asked = React.useRef(false)
  React.useEffect(() => {
    /* once; after a FAILED read, again on the next change of words, so one network blip is not final */
    if (!words || (asked.current && archivedState !== 'failed')) return
    asked.current = true
    const need = onArchiveNeeded || onSearchOpen
    if (need) need()
  }, [words])
  const onBoard = React.useMemo(() => new Set(list.map((c) => (c.repository || '') + '#' + c.number)), [list])
  const old = words ? (archived || []).filter((c) => !onBoard.has((c.repository || '') + '#' + c.number) && DoneSearchHit(c, words)) : EMPTY
  /* a project with nothing archived draws no "Archived" group: "no archived card matches" under
     every filter would be noise */
  const hasArchive = archivedCount > 0 || (archived && archived.length > 0) || archivedState === 'loading' || archivedState === 'failed'
  const archive = words && hasArchive ? <ArchivedMatches old={old} state={archivedState} words={words} /> : null
  const foot = archivedCount && archivedUrl ? <Foot archivedCount={archivedCount} archivedUrl={archivedUrl} /> : null

  if (!groups.length) return <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}><EmptyColumn role="done">{dropLine}</EmptyColumn>{archive}{foot}</div>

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
            {on ? g.cards.map((c) => <React.Fragment key={c.itemId || c.number}>{draw(c)}</React.Fragment>) : null}
          </div>
        )
      })}
      {archive}
      {foot}
    </div>
  )
}

/* the archived matches, while the board's filter has words: a quiet "Archived" head with the count,
   then each match as `ArchivedDoneCard`; reading, failed, or none, said in one quiet line */
function ArchivedMatches({ old, state, words }) {
  return (
    <div data-done-archived="" role="group" aria-label="Archived" style={{ display: 'flex', flexDirection: 'column', gap: 8, paddingTop: 4, borderTop: '1px solid var(--border-hair)' }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '5px 4px 0', fontSize: 12.5, fontWeight: 600, color: 'var(--text-2)' }}>
        <span>Archived</span>
        {state !== 'loading' && old.length ? <span style={{ marginLeft: 'auto' }}><ColumnCount count={old.length} /></span> : null}
      </div>
      {state === 'loading' ? <LoadingLine size="sm">Reading the archive…</LoadingLine> : null}
      {state === 'failed' ? <p style={{ ...quiet, padding: '0 4px' }}>The archive could not be read. Change the filter to try again.</p> : null}
      {state !== 'loading' && state !== 'failed' && !old.length ? <p style={{ ...quiet, padding: '0 4px' }}>{'No archived card matches “' + words + '”.'}</p> : null}
      {old.map((c) => <ArchivedDoneCard key={'a' + (c.repository || '') + c.number} number={c.number} title={c.title} url={c.url} />)}
    </div>
  )
}
function Foot({ archivedCount, archivedUrl }) {
  return (
    <div data-done-foot="" style={{ alignSelf: 'stretch', display: 'flex', justifyContent: 'center', borderTop: '1px solid var(--border-hair)' }}>
      <ArchiveLink n={archivedCount} href={archivedUrl} />
    </div>
  )
}
/* THE ARCHIVE, ON GITHUB (owner 2026-10-20): where people look for old cards, at the Done column's
   foot. It names the count, which the board shows nowhere else. Moss, underlined on hover, GitHub's Octicon `link-external-16` (MIT) */
const LINK_EXTERNAL = 'M3.75 2h3.5a.75.75 0 0 1 0 1.5h-3.5a.25.25 0 0 0-.25.25v8.5c0 .138.112.25.25.25h8.5a.25.25 0 0 0 .25-.25v-3.5a.75.75 0 0 1 1.5 0v3.5A1.75 1.75 0 0 1 12.25 14h-8.5A1.75 1.75 0 0 1 2 12.25v-8.5C2 2.784 2.784 2 3.75 2Zm6.854-1h4.146a.25.25 0 0 1 .25.25v4.146a.25.25 0 0 1-.427.177L13.03 4.03 9.28 7.78a.751.751 0 0 1-1.042-.018.751.751 0 0 1-.018-1.042l3.75-3.75-1.543-1.543A.25.25 0 0 1 10.604 1Z'
function ArchiveLink({ n, href }) {
  const [lit, setLit] = React.useState(false)
  return (
    <a href={href} target="_blank" rel="noreferrer" title={'Open the ' + n + ' archived cards on GitHub'} aria-label={n + ' archived, opens on GitHub'}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ flex: 'none', display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 4px', fontSize: 12.5, color: 'var(--accent-primary-ink)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, whiteSpace: 'nowrap' }}>
      {n} archived on GitHub<svg aria-hidden="true" width="11" height="11" viewBox="0 0 16 16" fill="currentColor" style={{ display: 'block' }}><path d={LINK_EXTERNAL} /></svg>
    </a>
  )
}

/** does the group at index `i` draw without its head? Only "This week", open, at the top. It has
 *  no head to fold it by, so a bare group is always open */
export function DoneGroupBare(group, i, open) {
  return i === 0 && !!group && group.key === 'week' && (open != null ? !!open : !!group.open)
}

/** the pieces as one object, under the file's name: the same function objects */
export const DoneColumnParts = { DoneColumn, groups: DoneGroups, visible: DoneVisibleCards, hit: DoneSearchHit, bare: DoneGroupBare, needsOwn: NeedsOwnDone, ArchivedDoneCard, OwnDoneName, OWN: OWN_DONE_COLUMN, OWN_WORDS: OWN_DONE_WORDS, WEEK_START: DONE_WEEK_START, MONTHS: DONE_MONTHS }
