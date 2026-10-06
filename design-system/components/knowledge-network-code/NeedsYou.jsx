import React from 'react'
import { CardRunState, CardRunOf, CardNumber, RunChip, StatusDot } from './IssueCard.jsx'
import { IconButton } from '../chrome/IconButton.jsx'

/** THE RUN STATES THAT NEED A PERSON (owner 2026-10-05): a run asking a question, a run ready to
 *  judge, a run that failed. The bell lists these and the filter row's "needs me" matches these;
 *  one list, so the two cannot disagree. "Can start now" joins when the app reads blockers. */
export const NEEDS_YOU_STATES = ['asks', 'ready', 'failed']

/** the bell's numbers. `panel` 460 and `maxH` 520 are CHOSEN (the sketch's width; about six entries
 *  tall). `z` 40 is CHOSEN: above the board's sticky bands (3–4) and the card popup, which opens
 *  under the app header and must not cover the list opened from it. */
export const NEEDS_YOU_METRICS = { button: 34, panel: 460, maxH: 520, z: 40 }

/** A FIGURE IN A SMALL PILL SITS HIGH: a line box centres the em box, and a figure's ink sits in
 *  its upper part (the lower part is room for descenders, which figures do not have); in Nunito at
 *  10–11px it sat about 2px above the pill's centre. The pills centre their content with flex, so
 *  top padding moves the figure by HALF its size: 3px of padding moves the ink 1.5px, onto the
 *  centre (measured 2026-10-05 from the font's own ink box: within 0.5px on the 11px and 10px
 *  pills). DERIVED from that measurement, not chosen by eye. Used by the bell's count, the list's
 *  count and every column count. */
export const DIGIT_DROP = 3

/** the sort mark, drawn: three lines shortening downwards and an arrow beside them, pointing down
 *  for newest first and up for oldest first. 12px, 1.4 stroke. */
export function SortMark({ newest = true }) {
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block', transform: newest ? undefined : 'scaleY(-1)' }}>
      <path d="M1.5 3h5M1.5 6h3.6M1.5 9h2.2" />
      <path d="M9.4 1.8v8.4M7.4 8.2l2 2 2-2" />
    </svg>
  )
}

/** does this run need a person? The kind (`asks`, `ready`, `failed`) or null. Reads the app's run
 *  through `CardRunState`, so the bell, the card and the filter map states one way. */
export function NeedsYouKind(run) {
  const s = CardRunState(run)
  return NEEDS_YOU_STATES.indexOf(s) >= 0 ? s : null
}

/** WHEN IT STARTED NEEDING YOU, worked out from the run alone (2026-10-05: the app has no feed of
 *  events across runs, and needs none). Asks: when the person's step started. Ready or failed: when
 *  the run ended (`finishedAt`), else when its last step did. Falls back to `startedAt`. Epoch ms,
 *  or undefined when the run carries no time at all. */
export function NeedsYouSince(run) {
  if (!run) return undefined
  const steps = run.steps || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  const kind = NeedsYouKind(run)
  let t = null
  if (kind === 'asks') t = cur && cur.startedAt
  else if (kind) t = run.finishedAt || (steps.slice().reverse().find((s) => s && s.finishedAt) || {}).finishedAt
  t = t || run.startedAt
  const ms = t ? new Date(t).getTime() : NaN
  return isNaN(ms) ? undefined : ms
}

/** ONE ENTRY IN THE LIST, from the app's card and run, or null when the run needs nobody. The
 *  sentence is worked out here so every host says the same thing: what it asks, what is ready,
 *  or where it stopped and why. `at` defaults to `NeedsYouSince(run)`. A card that is closed or
 *  merged needs nobody, whatever its last run says (a pull request merged on GitHub leaves its run
 *  Finished). An Interrupted run is not called a failure: it was cut off, and retry carries on. */
export function NeedsYouEntry(card, run, at) {
  const kind = NeedsYouKind(run)
  if (!kind || !card) return null
  if (card.state === 'CLOSED' || card.state === 'MERGED') return null
  const steps = (run && run.steps) || []
  const cur = run.currentPosition != null ? steps[run.currentPosition] : null
  let summary
  if (kind === 'asks') summary = (cur && cur.detail) || 'It is waiting for your answer.'
  else if (kind === 'ready') summary = run.pullRequestNumber != null ? 'Pull request #' + run.pullRequestNumber + ' is open and waiting for your verdict.' : 'It finished and is waiting for your verdict.'
  else if (run.state === 'Interrupted') {
    const cut = steps.find((s) => s && s.state === 'Interrupted') || cur
    summary = (cut && cut.detail) || (cut && cut.name ? 'It was cut off at ' + String(cut.name).toLowerCase() + '; retry carries on from there.' : 'It was cut off; retry carries on from there.')
  } else {
    const bad = steps.find((s) => s && s.state === 'Failed') || cur
    summary = (bad && bad.detail) || (bad && bad.name ? 'It stopped at ' + String(bad.name).toLowerCase() + '.' : 'It stopped.')
  }
  return { key: card.itemId == null ? card.number : card.itemId, kind, number: card.number, title: card.title, summary, at: at == null ? NeedsYouSince(run) : at }
}

/** THE WHOLE LIST IN ONE CALL, FROM THE RUNS ALONE (2026-10-05). The bell sits in the shell's
 *  header, which holds the runs (`useRuns`) but not the boards (each `BoardPage` reads its own),
 *  and a run already carries its card: `repository`, `cardNumber`, `cardTitle`, `itemId`. So:
 *  one entry per card, from that card's run as `CardRunOf` picks it. `cards` is optional: pass
 *  every `BoardCard` the app has read and an entry also drops when its card is CLOSED or MERGED,
 *  and takes the board's title. Pass the result straight to `NeedsYou`'s `items`. */
export function NeedsYouItems(runs, cards) {
  const seen = new Set(), out = []
  const board = new Map()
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

/** "now", "4m", "2h", "3d": how long it has been waiting */
export function WaitingFor(at, now) {
  if (at == null) return ''
  const s = Math.max(0, Math.round((now - at) / 1000))
  if (s < 60) return 'now'
  if (s < 3600) return Math.floor(s / 60) + 'm'
  if (s < 86400) return Math.floor(s / 3600) + 'h'
  return Math.floor(s / 86400) + 'd'
}

/** the bell, drawn: a dome on a flared rim and a clapper arc. 18px, 1.5 stroke, the sketch's. */
export function BellMark({ size = 18 }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 18 18" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" style={{ display: 'block', flexShrink: 0 }}>
      <path d="M4.5 12.5V8a4.5 4.5 0 0 1 9 0v4.5l1.3 1.5H3.2Z" />
      <path d="M7.3 15.6a1.8 1.8 0 0 0 3.4 0" strokeLinecap="round" />
    </svg>
  )
}

/** the bell button: pressed while its list is open; the count in acorn (caution) only when
 *  something needs you. ONE DIGIT IS A 16px CIRCLE (owner 2026-10-05: the padded badge came out
 *  18×16 and the digit sat off-centre); two or more grow into a pill. The ring round it is a
 *  2px box-shadow in the header's paper, not a border, so it adds no width and clips nothing. Lit on hover and focus, the system's hover wash. */
export function BellButton({ count = 0, open = false, onClick, buttonRef }) {
  const [lit, setLit] = React.useState(false)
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

/** ONE ENTRY (owner 2026-10-05, second pass: the dot did not line up with its text, the kind read
 *  as more text, and every line had the same weight). Three tiers: the card's status DOT and the
 *  kind as the RUN CHIP the card wears, centred on one line (owner 2026-10-05: keep the dot), with
 *  the wait at the right; the TITLE,
 *  the entry's headline, at 13.5px semibold; then the one sentence, quieter, cut at two lines.
 *  Every sentence is drawn alike (owner 2026-10-05: a grey well round a question grabbed too
 *  much attention; the chip already says it needs an answer). */
function Entry({ item, now, onPick }) {
  const [lit, setLit] = React.useState(false)
  const sentence = item.summary ? <span title={typeof item.summary === 'string' ? item.summary : undefined} style={{ fontSize: 12.5, lineHeight: 1.5, color: 'var(--text-2)', overflowWrap: 'anywhere', display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical', overflow: 'hidden' }}>{item.summary}</span> : null
  return (
    <button type="button" onClick={onPick ? () => onPick(item) : undefined} data-kind={item.kind}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'flex', flexDirection: 'column', gap: 6, width: '100%', textAlign: 'left', border: 0, borderBottom: '1px solid var(--border-hair)', padding: '12px 14px 13px', background: lit ? 'var(--surface-hover-raised)' : 'transparent', cursor: onPick ? 'pointer' : 'default', font: 'inherit', color: 'inherit' }}>
      <span data-entry-head="" style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
        {/* StatusDot carries the card face's inline nudge (top −1px, 5px right margin); undo both here */}
        <span data-entry-dot="" style={{ display: 'flex', alignItems: 'center', lineHeight: 0, transform: 'translateY(1px)', marginRight: -5 }}><StatusDot state={item.kind} /></span>
        <RunChip state={item.kind} />
        <span style={{ marginLeft: 'auto', paddingLeft: 3, fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-3)' }}>{WaitingFor(item.at, now)}</span>
      </span>
      <span style={{ fontSize: 13.5, lineHeight: 1.35, fontWeight: 600, color: 'var(--text-1)', overflowWrap: 'anywhere' }}><span style={{ fontFamily: 'var(--font-mono)', fontSize: 12, fontWeight: 400, color: 'var(--text-3)', marginRight: 6 }}><CardNumber number={item.number} /></span>{item.title}</span>
      {sentence}
    </button>
  )
}

/** THE LIST UNDER THE BELL: "Needs you", its count, and a sort button. One entry per card; the
 *  list sorts itself by `at`, newest first, and the button (a drawn mark, not words; owner
 *  2026-10-05) flips it to oldest first and back. The order is not remembered. Its mark rests in
 *  `--text-3`, quieter than the heading beside it, and lifts to `--text-1` under the pointer or
 *  focus (owner 2026-10-05: black read as loud as the title). Empty, it says so and says what would appear. */
export function NeedsYouList({ items = [], now, onPick, style }) {
  const t = now == null ? Date.now() : now
  const [newest, setNewest] = React.useState(true)
  const [sortLit, setSortLit] = React.useState(false)
  const sorted = items.filter(Boolean).slice().sort((a, b) => newest ? (b.at || 0) - (a.at || 0) : (a.at || 0) - (b.at || 0))
  const order = newest ? 'newest first' : 'oldest first'
  // ↑ ↓ between entries, Home and End to the ends; Tab still leaves the list as usual
  const onKeys = (e) => {
    if (['ArrowDown', 'ArrowUp', 'Home', 'End'].indexOf(e.key) < 0) return
    const all = [...e.currentTarget.querySelectorAll('[data-kind]')]
    if (!all.length) return
    e.preventDefault()
    const at = all.indexOf(document.activeElement)
    const next = e.key === 'Home' ? 0 : e.key === 'End' ? all.length - 1 : e.key === 'ArrowDown' ? Math.min(all.length - 1, at + 1) : Math.max(0, at < 0 ? 0 : at - 1)
    all[next].focus()
  }
  const m = NEEDS_YOU_METRICS
  return (
    <div role="dialog" aria-label="Needs you" tabIndex={-1} style={{ outline: 'none', userSelect: 'none', WebkitUserSelect: 'none',  width: m.panel, maxWidth: 'calc(100vw - 24px)', maxHeight: m.maxH, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', overflow: 'hidden', background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 14, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...style }}>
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
 * THE BELL AND ITS LIST, together (owner 2026-10-05): the button, and the list anchored under it,
 * right-aligned. A click on the bell opens and closes it; Esc or a click anywhere else closes it
 * and focus goes back to the bell. Picking an entry closes it and calls `onPick`. THE KEYBOARD
 * (owner 2026-10-05): opening moves focus to the first entry (or the list, when empty); ↑ ↓ move
 * between entries, Home and End to the ends, Enter picks, Esc closes.
 */
export function NeedsYou({ items = [], now, onPick }) {
  const [open, setOpen] = React.useState(false)
  const box = React.useRef(null), bell = React.useRef(null)
  React.useEffect(() => {
    if (!open) return
    const down = (e) => { if (box.current && !box.current.contains(e.target)) setOpen(false) }
    const key = (e) => { if (e.key === 'Escape') { e.preventDefault(); setOpen(false); bell.current && bell.current.focus() } }
    // focus moves into the list as it opens: the first entry, or the list itself when it is empty
    const first = box.current && (box.current.querySelector('[data-kind]') || box.current.querySelector('[role="dialog"]'))
    if (first) first.focus()
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  const count = items.filter(Boolean).length
  return (
    <div ref={box} style={{ position: 'relative', display: 'inline-flex' }}>
      <BellButton count={count} open={open} buttonRef={bell} onClick={() => setOpen((o) => !o)} />
      {open ? <NeedsYouList items={items} now={now} onPick={(it) => { setOpen(false); onPick && onPick(it) }} style={{ position: 'absolute', top: 'calc(100% + 8px)', right: 0, zIndex: NEEDS_YOU_METRICS.z }} /> : null}
    </div>
  )
}
