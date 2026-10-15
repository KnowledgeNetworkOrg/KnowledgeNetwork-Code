import React from 'react'
import { IconButton } from '../chrome/IconButton.jsx'
import { Caret, CARET_INK } from '../nav/TreeRow.jsx'
import { StatusDot, CardNumber, CardAssignees, LabelChip, LABEL_CHIP_PAD } from './IssueCard.jsx'
import { LabelName } from '../graph/DomainDot.jsx'
import { PaneScroller, SCROLLER_INSET } from '../chrome/Pane.jsx'

/** where the popup sits over the board, in px from the board area's edges (under the app
 *  header). CHOSEN so the dimmed board still shows a margin on every side — you never feel you
 *  have left it. The host applies these; the popup fills whatever box it is given. */
export const CARD_POPUP_INSET = { top: 24, right: 70, bottom: 24, left: 70 }

/** the side column's width. CHOSEN narrow on purpose: it holds only what the app knows (where the
 *  issue lives, who is on it, facts), never a section of the issue's text (owner 2026-10-06). The
 *  issue itself is read whole as the pipeline's first stop. */
export const CARD_POPUP_ASIDE = 280

/** THE POPUP'S WIDEST (owner 2026-10-06: on a wide screen it stretched edge to edge, the pipeline's
 *  stops drifted apart, the body's text stopped at its own measure and left a field of white, and
 *  "GitHub ↗" sat a screen away from the buttons). 920, CHOSEN (owner 2026-10-06, replacing 1200):
 *  the popup's width IS the reading width. Less the 280px side column and the body's padding, it
 *  leaves a body column of about 600px (about 74 characters at 13.5px), and the body's text fills
 *  that column with no measure of its own, so it always runs to the divider (at 1200 a 68ch
 *  measure left about 330px of white before it, which read as text cut off). Past it the popup
 *  keeps 920 and centres itself in the box the host gives it; the dimmed board shows either side.
 *  Height is untouched: it still fills the box. The host does nothing. */
export const CARD_POPUP_MAX_WIDTH = 920

/** BELOW THIS WIDTH THE POPUP STACKS (owner 2026-10-04): the side column moves under the body, and
 *  both scroll as ONE (two scrollers stacked is a trap). 720, CHOSEN: under it the body would be
 *  narrower than ~420px beside a 280px column, too narrow for a log line. The popup measures its
 *  own width, so the host does nothing. */
export const CARD_POPUP_STACK_AT = 720

/** THE ✕'S LIFT, NOW BESIDE THE TITLE (re-derived 2026-10-04, when the header put the title alone
 *  on row 1 with the run picker and ✕). The eye centres a line of text between its ascenders and
 *  its baseline, not on its line box; the ✕'s ink is centred on its 24px box, which flex centres
 *  on the title's line box. For Nunito (ascent 1.011em, descent 0.353em, ascender ≈ 0.74em) at the
 *  title's 17px and lineHeight 1.3, the baseline sits 0.979em from the line's top and the eye-centre
 *  at 0.609em, against a box centre of 0.65em: 0.041em, 0.7px above. 1, DERIVED from that 0.7,
 *  rounded to a whole pixel. LOOKED AT 1:1 on the specimen, 2026-10-04: the ✕ reads level with the
 *  title. History: first derived 2026-10-04 against the 12.5px meta text the ✕ used to sit
 *  beside, a neighbour that no longer exists. Change the title's size or line height and re-derive. */
const CLOSE_LIFT = 1

/**
 * THE CARD, OPENED (the grown card's open pill, or a double-click on a card) — one popup per card, over the dimmed board. Its regions never move,
 * whatever state the card is in; only their contents change:
 *
 *   header   row 1: the title alone, then the run picker (`runs`, from two runs) and ✕.
 *            Row 2, one quiet line: number, state, chips, then `meta` (owner 2026-10-04: the
 *            chips under the title read messy beside a number above them).
 *            "GitHub ↗" (`issueUrl`) sits at the FOOTER's left (owner 2026-10-04), and
 *            stays there while an old run hides the buttons. 
 *            `viewing` (an earlier run) adds a banner under it, closed by its own ✕ (back to the
 *            latest run), and HIDES the footer's buttons: an old run
 *            is read-only. Before: ✕ close: back to the grown card (owner 2026-10-04: a close,
 *            not a restore; the one way back). At glyphSize 10, the 1.25px stroke the marks share
 *   pipeline the run's stops, the card first (`pipeline`, a `Pipeline`)
 *   body     the selected stop's detail (`children`) beside the side column (`aside`). Each
 *            scrolls on its own, in the system's `PaneScroller` (owner 2026-10-04), not a raw
 *            overflow: its inset keeps the bar's end arrows clear of the popup's round corners.
 *            The first line still starts 16px down: 4px of padding plus the scroller's 12 inset
 *   footer   the buttons for the state (`footer`), as `PillButton`s, lower case: ▶ Start and Change… for a card with no run;
 *            Send and carry on for a question; Merge / Run again / Discard when ready; Retry
 *            from a step when failed
 *   sheet    an optional layer that rises over the body from the footer (`sheet`) — the
 *            agent and reviewer choice opened by Change…
 *
 * WHAT THE HOST MUST DO: place it over the board with a `--scrim` behind it, at
 * `CARD_POPUP_INSET`; on Esc and on a scrim click, do what restore does (back to the grown card); decide which stop is selected
 * (the current step for a card with a run, the card for one without) and keep that choice while
 * the run moves on.
 */
/** THE POPUP OWNS ITS KEYBOARD (owner 2026-10-04). On open, focus moves INTO the dialog (its own
 *  box, so a screen reader starts at its name; `preventScroll` so nothing jumps). Tab and
 *  Shift+Tab cycle inside it and never reach the board behind. Esc goes back, the same as ✕.
 *  On close, focus returns to whatever had it before: the grown card's open pill, or the card. */
const FOCUSABLE = 'button:not([disabled]), [href], input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'
function usePopupKeys(back) {
  const box = React.useRef(null)
  React.useEffect(() => {
    const prev = typeof document !== 'undefined' ? document.activeElement : null
    if (box.current) box.current.focus({ preventScroll: true })
    return () => { if (prev && prev.focus && document.contains(prev)) prev.focus({ preventScroll: true }) }
  }, [])
  const onKeyDown = (e) => {
    if (e.key === 'Escape' && !e.defaultPrevented) { e.stopPropagation(); if (back) back(); return }
    if (e.key !== 'Tab' || !box.current) return
    const f = Array.prototype.filter.call(box.current.querySelectorAll(FOCUSABLE), (el) => el.offsetParent !== null || el === document.activeElement)
    if (!f.length) { e.preventDefault(); return }
    const first = f[0], last = f[f.length - 1], at = document.activeElement
    if (e.shiftKey && (at === first || at === box.current)) { e.preventDefault(); last.focus() }
    else if (!e.shiftKey && at === last) { e.preventDefault(); first.focus() }
  }
  return { ref: box, onKeyDown, tabIndex: -1 }
}

/** THE HEADER'S FACTS (owner 2026-10-04: no middle dots): labelled pairs, the label quiet and the
 *  value in ink, the same as `StepDetail`'s facts. `[{ label: 'writes', value: 'claude' }, …]`. */
export function CardMeta({ facts = [] }) {
  return <span style={{ display: 'flex', flexWrap: 'wrap', gap: '4px 16px', fontSize: 12.5, color: 'var(--text-3)' }}>{facts.filter((f) => f && f.value != null && f.value !== '').map((f) => <span key={f.label} style={{ whiteSpace: 'nowrap' }}><b style={{ color: 'var(--text-1)', fontWeight: 500, marginRight: 4 }}>{f.value}</b>{f.label}</span>)}</span>
}

/** the way out to the issue: a LINK, not a pill (owner 2026-10-04 asked; a wash would make it read
 *  as an action in the app, and it leaves the app). Underlined on hover and keyboard focus, colour
 *  unchanged, the same as `CardLink`. */
function IssueLink({ href, label }) {
  const [lit, setLit] = React.useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" title="Open the issue on GitHub, in a new tab" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ marginRight: label ? 0 : 'auto', fontSize: 12.5, fontWeight: 500, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, whiteSpace: 'nowrap' }}>{label || 'GitHub'} ↗</a>
}

/** WHICH RUN YOU ARE LOOKING AT (owner 2026-10-04): a quiet pill, "run 2 of 2", that opens the
 *  card's runs, newest first, each with its state, when, and cost. Only drawn from two runs up.
 *  Esc or a click away closes the list without leaving the popup. Lit on hover and focus (one wash,
 *  `--surface-hover`), held at `--surface-press` while open. ITS CARET POINTS DOWN while closed and
 *  UP while open (a menu's caret, not a tree's "›"), and sits 1px high closed / 1px low open:
 *  the V's ink is heavy at its point, so a centred box reads low (down) or high (up) beside text
 *  whose eye-centre is above its line box. CHOSEN by eye at this 12.5px size; looked at 1:1 on the
 *  specimen, 2026-10-04, closed: level with the words. */
export function RunPicker({ runs = [], current, onPick }) {
  const [open, setOpen] = React.useState(false)
  const [hot, setHot] = React.useState(-1)
  const [lit, setLit] = React.useState(false)
  if (runs.length < 2) return null
  const at = runs.findIndex((r) => r.n === current)
  const cur = runs[at] || runs[0]
  return (
    <span style={{ position: 'relative', flex: 'none' }} onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }}
      onKeyDown={(e) => { if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); setOpen(false) } }}>
      <button type="button" aria-haspopup="listbox" aria-expanded={open} onClick={() => setOpen(!open)} onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '4px 10px 4px 11px', border: '1px solid var(--border-rule)', borderRadius: 'var(--radius-pill)', background: open ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', transition: 'var(--transition-wash)', font: 'inherit', fontSize: 12.5, fontWeight: 500, color: 'var(--text-2)', cursor: 'pointer', whiteSpace: 'nowrap' }}>
        run {cur.n} of {runs.length}<span aria-hidden="true" style={{ display: 'flex', alignItems: 'center', color: 'var(--text-3)', position: 'relative', top: open ? 1 : -1 }}><Caret open style={open ? { transform: 'rotate(225deg) translate(-' + CARET_INK + 'px, -' + CARET_INK + 'px)' } : undefined} /></span>
      </button>
      {open ? (
        <div role="listbox" aria-label="Runs of this card" style={{ position: 'absolute', right: 0, top: 'calc(100% + 6px)', zIndex: 5, minWidth: 280, padding: 4, background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 10, boxShadow: 'var(--lift-3)', display: 'flex', flexDirection: 'column' }}>
          {runs.slice().sort((a, b) => b.n - a.n).map((r, i) => (
            <button key={r.n} type="button" role="option" aria-selected={r.n === cur.n} onMouseEnter={() => setHot(i)} onMouseLeave={() => setHot(-1)} onClick={() => { setOpen(false); onPick && onPick(r.n) }}
              style={{ display: 'grid', gridTemplateColumns: 'auto minmax(0,1fr) auto', gap: 10, alignItems: 'baseline', padding: '7px 10px', border: 0, borderRadius: 7, background: r.n === cur.n ? 'var(--surface-press)' : hot === i ? 'var(--surface-hover)' : 'transparent', font: 'inherit', textAlign: 'left', cursor: 'pointer', color: 'var(--text-1)' }}>
              <span style={{ fontSize: 13, fontWeight: r.n === cur.n ? 600 : 500 }}>run {r.n}</span>
              <span style={{ fontSize: 12.5, color: 'var(--text-2)', minWidth: 0, overflowWrap: 'anywhere' }}>{r.label}{r.when ? <span style={{ color: 'var(--text-3)' }}>, {r.when}</span> : null}</span>
              <span style={{ fontSize: 12, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>{r.cost}</span>
            </button>
          ))}
        </div>
      ) : null}
    </span>
  )
}

/** one fact in the side column, on one line: a quiet label, then its value (owner 2026-10-06:
 *  label above value read as text heavy). The label column is `WHERE_LABEL_COL` wide */
function WhereFact({ label, children }) {
  return (
    <div style={{ display: 'grid', gridTemplateColumns: WHERE_LABEL_COL + 'px minmax(0,1fr)', gap: 8, alignItems: 'baseline', fontSize: 12.5, lineHeight: 1.45 }}>
      <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{label}</span>
      <span style={{ color: 'var(--text-1)', overflowWrap: 'anywhere' }}>{children}</span>
    </div>
  )
}
/** 64px, CHOSEN: fits "comments", the longest label, at 11.5px, so the values start on one edge */
const WHERE_LABEL_COL = 64

/** WHEN AN ISSUE WAS OPENED, as the side column words it (owner 2026-10-06): the reader's own time
 *  zone and clock, "5 Oct, 14:20", with the year only when it is not this year ("5 Oct 2025, 14:20").
 *  Takes epoch ms or an ISO string; anything unreadable gives "". Capitalised so it reaches the
 *  namespace: a host that words the same moment elsewhere uses this, not its own format. */
export function OpenedAt(at, now = Date.now()) {
  const d = new Date(at)
  if (at == null || isNaN(d.getTime())) return ''
  const day = d.toLocaleDateString(undefined, d.getFullYear() === new Date(now).getFullYear() ? { day: 'numeric', month: 'short' } : { day: 'numeric', month: 'short', year: 'numeric' })
  return day + ', ' + d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
}

/** WHERE THE ISSUE LIVES, FOR THE SIDE COLUMN (owner 2026-10-05, reworked 2026-10-06): "on GitHub",
 *  the repository's full name as a LINK TO THE REPOSITORY (owner on its own line, so a long name
 *  breaks at the slash, never mid-word), and the assignees' avatars (`CardAssignees`). NO link to the
 *  issue here (owner 2026-10-06): the footer's "GitHub ↗" already opens it, and a second and third
 *  link to the same page were noise. Then what GitHub says about it, one line each: `status` (the
 *  board column), `labels` as chips with no label word (they explain themselves), each in its
 *  GitHub colour snapped to the ring (`LabelChip`, owner 2026-10-12), the row hung left by the chip's
 *  padding so each label's TEXT starts on the edge the lines above start on (owner 2026-10-15), and `comments`: the count alone, "3" ("none" at zero; owner 2026-10-12: the thread itself is `CardComments`, under the issue's text, so who wrote last and when is read there). Each is
 *  drawn only when passed. `number` and `issueUrl` are accepted and not drawn. `opened`
 *  (owner 2026-10-06): who opened the issue and when, "cookc, 5 Oct, 14:20", worded by `OpenedAt`. */
export function CardWhere({ repository, assignees = [], status, column, labels = [], comments, opened }) {
  const cut = repository ? repository.indexOf('/') : -1
  const st = status || column
  const nc = comments ? comments.count || 0 : 0
  const when = opened ? OpenedAt(opened.at) : ''
  const [lit, setLit] = React.useState(false)
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <span style={{ fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }}>on GitHub</span>
      {repository ? <a href={'https://github.com/' + repository} target="_blank" rel="noopener noreferrer" title="Open the repository on GitHub, in a new tab" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ fontFamily: 'var(--font-mono)', fontSize: 12, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, display: 'flex', flexDirection: 'column', overflowWrap: 'anywhere' }}>{cut > 0 ? <><span>{repository.slice(0, cut + 1)}</span><span>{repository.slice(cut + 1)} ↗</span></> : <span>{repository} ↗</span>}</a> : null}
      <CardAssignees names={assignees} />
      {st ? <WhereFact label="status">{st}</WhereFact> : null}
      {opened && (opened.by || when) ? <WhereFact label="opened">{opened.by ? <>{opened.by}{when ? <span style={{ color: 'var(--text-2)' }}>, {when}</span> : null}</> : when}</WhereFact> : null}
      {comments ? <WhereFact label="comments">{nc ? nc : <span style={{ color: 'var(--text-2)' }}>none</span>}</WhereFact> : null}
      {labels.length ? <span data-where-labels="" style={{ display: 'flex', flexWrap: 'wrap', gap: 4, marginLeft: -LABEL_CHIP_PAD }}>{labels.map((l) => <LabelChip key={LabelName(l)} label={l} />)}</span> : null}
    </div>
  )
}

export function CardPopup({ number, status, done = false, state, title, chips, meta, runs, issueUrl, prUrl, viewing, pipeline, aside, footer, sheet, onShrink, onClose, children, style }) {
  const back = onShrink || onClose
  const footLink = issueUrl && issueUrl !== prUrl ? issueUrl : null // a card that IS its pull request links it once, from the done body (owner 2026-10-05)
  const keys = usePopupKeys(back)
  const bodyRef = React.useRef(null)
  const [narrow, setNarrow] = React.useState(false)
  React.useLayoutEffect(() => {
    const el = bodyRef.current
    if (!el || typeof ResizeObserver === 'undefined') return
    const ro = new ResizeObserver(() => setNarrow(el.getBoundingClientRect().width < CARD_POPUP_STACK_AT))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return (
    <div {...keys} role="dialog" aria-modal="true" aria-label={(number == null || number === '' ? 'draft' : '#' + number) + ' ' + (typeof title === 'string' ? title : '')} style={{
      position: 'relative', boxSizing: 'border-box', width: '100%', maxWidth: CARD_POPUP_MAX_WIDTH, marginLeft: 'auto', marginRight: 'auto', height: '100%', display: 'flex', flexDirection: 'column', overflow: 'hidden',
      background: 'var(--surface-paper)', border: '1px solid var(--border-rule)', borderRadius: 18, boxShadow: 'var(--lift-3)', outline: 'none', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...style,
    }}>
      <div style={{ flex: 'none', display: 'flex', flexDirection: 'column', gap: 6, padding: '14px 18px 12px', borderBottom: '1px solid var(--border-hair)' }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <span style={{ flex: '1 1 auto', minWidth: 0, fontSize: 17, fontWeight: 600, lineHeight: 1.3, color: done ? 'var(--text-2)' : undefined }}>{title}</span>
          {runs}
          <span style={{ display: 'flex', position: 'relative', top: -CLOSE_LIFT }}><IconButton size={24} glyphSize={10} title="close" onClick={back} /></span>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', rowGap: 6 }}>
          <span style={{ display: 'inline-flex', alignItems: 'baseline', gap: 7, fontFamily: 'var(--font-mono)', fontSize: 12.5, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>{status ? <StatusDot state={status} /> : null}<CardNumber number={number} /></span>
          {state}
          {chips ? <span style={{ flex: 'none', display: 'flex', gap: 5 }}>{chips}</span> : null}
          {meta ? <span style={{ marginLeft: 10, minWidth: 0 }}>{meta}</span> : null}
        </div>
      </div>
      {viewing ? (
        <div role="status" style={{ flex: 'none', display: 'flex', alignItems: 'center', gap: 12, padding: '5px 12px 5px 18px', borderBottom: '1px solid var(--border-hair)', background: 'var(--surface-sunken)', fontSize: 13, color: 'var(--text-1)' }}>
          <span style={{ minWidth: 0, overflowWrap: 'anywhere' }}>{viewing.label}</span>
          {viewing.onLatest ? <span style={{ marginLeft: 'auto', display: 'flex', alignSelf: 'center' }}><IconButton size={24} glyphSize={10} title="back to the latest run" onClick={viewing.onLatest} /></span> : null}
        </div>
      ) : null}
      {pipeline ? <div style={{ flex: 'none', padding: '14px 18px', borderBottom: '1px solid var(--border-hair)', background: 'var(--surface-canopy)' }}>{pipeline}</div> : null}
      <div ref={bodyRef} data-narrow={narrow ? '' : undefined} style={{ flex: 1, minHeight: 0, display: 'flex' }}>
        {narrow ? <div style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column' }}>
          <PaneScroller style={{ padding: (16 - SCROLLER_INSET) + 'px 16px', paddingRight: 16, display: 'flex', flexDirection: 'column', gap: 14 }}>{children}{aside ? <div style={{ marginTop: 6, padding: '14px 16px', borderRadius: 12, background: 'var(--surface-canopy)', border: '1px solid var(--border-hair)', display: 'flex', flexDirection: 'column', gap: 14 }}>{aside}</div> : null}</PaneScroller>
        </div> : <>
        <div style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column' }}>
          <PaneScroller style={{ padding: (16 - SCROLLER_INSET) + 'px 20px', paddingRight: 20, display: 'flex', flexDirection: 'column', gap: 14 }}>{children}</PaneScroller>
        </div>
        {aside ? <div style={{ width: CARD_POPUP_ASIDE, flex: 'none', boxSizing: 'border-box', borderLeft: '1px solid var(--border-hair)', background: 'var(--surface-canopy)', display: 'flex', flexDirection: 'column' }}>
          <PaneScroller style={{ padding: (16 - SCROLLER_INSET) + 'px 18px', paddingRight: 18, display: 'flex', flexDirection: 'column', gap: 14 }}>{aside}</PaneScroller>
        </div> : null}
        </>}
      </div>
      {sheet ? <div style={{ position: 'absolute', left: 18, right: 18, bottom: 60, zIndex: 2, background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 14, boxShadow: 'var(--lift-3)', padding: '14px 16px', display: 'flex', flexDirection: 'column', gap: 12 }}>{sheet}</div> : null}
      {(footer && !viewing) || footLink ? <div style={{ flex: 'none', display: 'flex', alignItems: 'center', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8, padding: '10px 18px', borderTop: '1px solid var(--border-hair)' }}>
        {footLink ? <IssueLink href={footLink} /> : null}
        {viewing ? null : footer}
      </div> : null}
    </div>
  )
}
