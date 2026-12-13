/* eslint-disable react-refresh/only-export-components -- the port exports the design system's metrics beside the components, as its module does. */
import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent, ReactNode } from 'react'
import { IconButton } from './IconButton'
import { Caret, CARET_INK } from './TreeRow'
import { StatusDot, CardNumber, CardAssignees, LabelChip, LABEL_CHIP_PAD } from './IssueCard'
import { LabelName } from './labelPaint'
import type { IssueLabel } from './labelPaint'
import { PaneScroller, SCROLLER_INSET } from './Pane'

export interface CardPopupProps {
  /** leave out (or null) for a draft: "draft" where the number goes (`CardNumber`) */
  number?: number | null
  /** the traffic-light dot before the number, the same as the board card's: the run state ('running', 'asks', 'ready', 'failed', 'none'), 'blocked' or 'done'; `StatusDot` maps it */
  status?: string
  /** the issue is closed: the title takes the softer ink */
  done?: boolean
  /** a `RunChip` */
  state?: ReactNode
  title: ReactNode
  /** priority and size chips. They never wrap */
  chips?: ReactNode
  /** the run's total as one fact ("$0.28 cost so far"), not the agents: every step already names its own, and saying it again read as a duplicate. No middle dots */
  meta?: ReactNode
  /** a `RunPicker`, from the card's second run, in every state including done */
  runs?: ReactNode
  /** the GitHub issue's URL: draws "GitHub ↗" at the footer's left, which stays while an old run hides the buttons */
  issueUrl?: string
  /** a done card's pull request URL, the one its done body links. When it equals `issueUrl`, the card is itself a merged pull request, so the footer's "GitHub ↗" is left out and the page is linked once. Pass it on every done card; the component compares */
  prUrl?: string
  /** while an OLDER run is shown: a banner with a ✕ that calls `onLatest`. The footer's buttons are hidden, because an old run is read-only */
  viewing?: { label: ReactNode; onLatest?: () => void }
  /** a `Pipeline` */
  pipeline?: ReactNode
  /** the selected stop's detail */
  children?: ReactNode
  /** the 280px side column */
  aside?: ReactNode
  /** a column down the right edge of the body, as tall as the body; the host passes it only while it is to be shown */
  pane?: ReactNode
  /** a host's button in the header's first row, after `runs` and before the ✕ */
  paneToggle?: ReactNode
  footer?: ReactNode
  /** a layer over the body, above the footer (the agent and reviewer choice) */
  sheet?: ReactNode
  /** back to the grown card: the ✕. Esc and a scrim click should call it too */
  onShrink?: () => void
  /** @deprecated pass `onShrink`: there is one way back. If only this is given, the ✕ calls it */
  onClose?: () => void
  style?: Record<string, string | number>
}

/** Where the popup sits over the board, in px from the board area's edges. Chosen so the dimmed
 *  board still shows a margin on every side and you never feel you have left it. The host applies
 *  these; the popup fills whatever box it is given. */
export const CARD_POPUP_INSET = { top: 24, right: 70, bottom: 24, left: 70 }

/** The side column's width. Chosen narrow on purpose: it holds only what the app knows (where the
 *  issue lives, who is on it, facts), never a section of the issue's text. The issue itself is read
 *  whole as the pipeline's first stop. */
export const CARD_POPUP_ASIDE = 280

/** The pane's width: 360 keeps the popup, widened by a pane, under 1,300px and leaves the card text
 *  the width it has today. */
export const CARD_POPUP_PANE = 360

/** The body width from which a pane sits beside the body rather than over it: 420px of text, the
 *  280px side column and the 360px pane. */
export const CARD_POPUP_PANE_AT = 420 + CARD_POPUP_ASIDE + CARD_POPUP_PANE

/** The popup's widest: on a wide screen it used to stretch edge to edge, the pipeline's stops
 *  drifted apart, the body's text left a field of white, and "GitHub ↗" sat a screen away from the
 *  footer's buttons. At this width the popup's width IS the reading width. Past it the popup keeps
 *  this width and centres itself in the box the host gives it; the dimmed board shows either side.
 *  Height is untouched: it still fills the box. The host does nothing. */
export const CARD_POPUP_MAX_WIDTH = 920

/** Below this width the popup stacks: the side column moves under the body and both scroll as
 *  ONE, since two scrollers stacked is a trap. 720 is chosen: under it the body would be narrower
 *  than about 420px beside a 280px column, too narrow for a log line. */
export const CARD_POPUP_STACK_AT = 720

/** The ✕'s lift beside the title. The eye centres a line of text between its ascenders and its
 *  baseline, not on its line box, while the ✕'s ink is centred on its 24px box. For this font at
 *  the title's 17px and line height 1.3 that is 0.7px, rounded to a whole pixel. Change the
 *  title's size or line height and derive it again. */
const CLOSE_LIFT = 1

// The host's pane is as tall as the body; its own scroll is only a last reach, so nothing such as
// an open list is ever out of reach while it sits beside the body.
const PANE_BASE: CSSProperties = { flex: 'none', width: CARD_POPUP_PANE, boxSizing: 'border-box', padding: 12, background: 'var(--surface-paper)', display: 'flex', flexDirection: 'column', minHeight: 0, overflowY: 'auto' }
const PANE_BESIDE: CSSProperties = { ...PANE_BASE, borderLeft: '1px solid var(--border-hair)' }
const PANE_OVER: CSSProperties = { ...PANE_BASE, position: 'absolute', top: 0, right: 0, bottom: 0, maxWidth: '100%', zIndex: 1, boxShadow: 'var(--lift-3)', borderLeft: '1px solid var(--border-rule)' }

/** The popup owns its keyboard: on mount focus moves into the dialog's own box (so a screen
 *  reader starts at its name), Tab and Shift+Tab cycle inside it and never reach the board
 *  behind, and Esc goes back. On unmount focus returns to whatever had it before. */
const FOCUSABLE = 'button:not([disabled]), [href], input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'
function usePopupKeys(back?: () => void) {
  const box = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const prev = typeof document !== 'undefined' ? (document.activeElement as HTMLElement | null) : null
    if (box.current) box.current.focus({ preventScroll: true })
    return () => { if (prev && document.contains(prev)) prev.focus({ preventScroll: true }) }
  }, [])
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === 'Escape' && !e.defaultPrevented) { e.stopPropagation(); back?.(); return }
    if (e.key !== 'Tab' || !box.current) return
    const f = Array.from(box.current.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((el) => el.offsetParent !== null || el === document.activeElement)
    if (!f.length) { e.preventDefault(); return }
    const first = f[0], last = f[f.length - 1], at = document.activeElement
    if (e.shiftKey && (at === first || at === box.current)) { e.preventDefault(); last.focus() }
    else if (!e.shiftKey && at === last) { e.preventDefault(); first.focus() }
  }
  return { ref: box, onKeyDown, tabIndex: -1 }
}

/** The header's facts, value first so each reads as a phrase ("$0.28 cost so far"), with no dots:
 *  the label quiet and the value in ink, as `StepDetail`'s facts (which stay label first). */
export function CardMeta({ facts = [] }: { facts?: Array<{ label: string; value: ReactNode }> }) {
  return <span style={{ display: 'flex', flexWrap: 'wrap', gap: '4px 16px', fontSize: 12.5, color: 'var(--text-3)' }}>{facts.filter((f) => f && f.value != null && f.value !== '').map((f) => <span key={f.label} style={{ whiteSpace: 'nowrap' }}><b style={{ color: 'var(--text-1)', fontWeight: 500, marginRight: 4 }}>{f.value}</b>{f.label}</span>)}</span>
}

/** The way out to the issue is a link, not a pill: a wash would make it read as an action in the
 *  app, and it leaves the app. Underlined on hover and keyboard focus, colour unchanged, as `CardLink`. */
function IssueLink({ href, label }: { href: string; label?: string }) {
  const [lit, setLit] = useState(false)
  return <a href={href} target="_blank" rel="noopener noreferrer" title="Open the issue on GitHub, in a new tab" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ marginRight: label ? 0 : 'auto', fontSize: 12.5, fontWeight: 500, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, whiteSpace: 'nowrap' }}>{label || 'GitHub'} ↗</a>
}

export interface RunPickerProps {
  /** the card's runs, each `{ n, label, when?, cost? }` ("failed at check", "yesterday", "$0.19"). Nothing is drawn below two */
  runs?: Array<{ n: number; label: ReactNode; when?: ReactNode; cost?: ReactNode }>
  /** the `n` of the run being shown. The host keeps which one it is */
  current?: number
  onPick?: (n: number) => void
}

/**
 * Which run you are looking at: a quiet pill, "run 2 of 2", that opens the card's runs, newest
 * first, each with its state, when and cost. Esc or a click away closes the list without leaving
 * the popup. The caret points down while closed and up while open, and sits 1px high closed and 1px
 * low open: the V's ink is heavy at its point, so a centred box reads low (down) or high (up)
 * beside text whose eye-centre is above its line box. Chosen by eye at this 12.5px size.
 */
export function RunPicker({ runs = [], current, onPick }: RunPickerProps) {
  const [open, setOpen] = useState(false)
  const [hot, setHot] = useState(-1)
  const [lit, setLit] = useState(false)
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
            <button key={r.n} type="button" role="option" aria-selected={r.n === cur.n} onMouseEnter={() => setHot(i)} onMouseLeave={() => setHot(-1)} onClick={() => { setOpen(false); onPick?.(r.n) }}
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

/** One fact in the side column, on one line: a quiet label, then its value. The label column is `WHERE_LABEL_COL` wide. */
function WhereFact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div style={{ display: 'grid', gridTemplateColumns: WHERE_LABEL_COL + 'px minmax(0,1fr)', gap: 8, alignItems: 'baseline', fontSize: 12.5, lineHeight: 1.45 }}>
      <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{label}</span>
      <span style={{ color: 'var(--text-1)', overflowWrap: 'anywhere' }}>{children}</span>
    </div>
  )
}
/** 64px, chosen: fits "comments", the longest label, at 11.5px, so the values start on one edge. */
const WHERE_LABEL_COL = 64

/** When an issue was opened, as the side column words it: the reader's own time zone and clock,
 *  "5 Oct, 14:20", with the year only when it is not this year. Takes epoch ms or an ISO string;
 *  anything unreadable gives "". */
export function OpenedAt(at: number | string | null | undefined, now = Date.now()): string {
  if (at == null) return ''
  const d = new Date(at)
  if (isNaN(d.getTime())) return ''
  const day = d.toLocaleDateString(undefined, d.getFullYear() === new Date(now).getFullYear() ? { day: 'numeric', month: 'short' } : { day: 'numeric', month: 'short', year: 'numeric' })
  return day + ', ' + d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })
}

/** Where the issue lives, for the side column: "on GitHub", the repository's full name as a link
 *  to the repository (the owner on its own line, so a long name breaks at the slash, never
 *  mid-word), and the assignees' avatars. There is no link to the issue here: the footer's
 *  "GitHub ↗" already opens it. Then what GitHub says about it, one line each: `status`, `opened`,
 *  `comments` and the labels as chips in their GitHub colours. The labels row hangs left by the
 *  chip's padding, so each label's text starts on the edge the lines above start on (owner
 *  2026-10-15). Each fact is drawn only when passed. `number` and `issueUrl` are accepted and not
 *  drawn. */
export function CardWhere({ repository, assignees = [], status, column, labels = [], comments, opened }: {
  repository?: string
  assignees?: string[]
  /** accepted and not drawn: the footer links the issue */
  number?: number | null
  /** accepted and not drawn: the footer links the issue */
  issueUrl?: string
  /** the card's board column, labelled "status" */
  status?: string
  /** @deprecated pass `status` (same value) */
  column?: string
  /** pass GitHub's `{ name, color }`: a bare name takes its hue from the name */
  labels?: IssueLabel[]
  /** the issue's comments: `count` alone, drawn as the number ("3"; 0 says "none"). Leave the whole
   *  prop out only while the comments have not loaded. `latestBy` and
   *  `latestWhen` are accepted and NOT drawn since 2026-10-12 (owner): the thread itself is
   *  `CardComments`, under the issue's text in the card stop. Stop passing them */
  comments?: { count: number; latestBy?: string; latestWhen?: ReactNode }
  opened?: { by?: string; at?: number | string }
}) {
  const cut = repository ? repository.indexOf('/') : -1
  const st = status || column
  const nc = comments ? comments.count || 0 : 0
  const when = opened ? OpenedAt(opened.at) : ''
  const [lit, setLit] = useState(false)
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <span style={{ fontSize: 10.5, fontWeight: 600, letterSpacing: '.04em', textTransform: 'uppercase', color: 'var(--text-3)' }}>on GitHub</span>
      {repository ? <a href={'https://github.com/' + repository} target="_blank" rel="noopener noreferrer" title="Open the repository on GitHub, in a new tab" onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)} style={{ fontFamily: 'var(--font-mono)', fontSize: 12, color: 'var(--text-accent)', textDecoration: lit ? 'underline' : 'none', textUnderlineOffset: 2, display: 'flex', flexDirection: 'column', overflowWrap: 'anywhere' }}>{cut > 0 ? <><span>{repository.slice(0, cut + 1)}</span><span>{repository.slice(cut + 1)} ↗</span></> : <span>{repository} ↗</span>}</a> : null}
      <CardAssignees names={assignees} />
      {st ? <WhereFact label="status">{st}</WhereFact> : null}
      {opened && (opened.by || when) ? <WhereFact label="opened">{opened.by ? <>{opened.by}{when ? <span style={{ color: 'var(--text-2)' }}>, {when}</span> : null}</> : when}</WhereFact> : null}
      {comments ? <WhereFact label="comments">{nc ? nc : <span style={{ color: 'var(--text-2)' }}>none</span>}</WhereFact> : null}
      {labels.length ? <span style={{ display: 'flex', flexWrap: 'wrap', gap: 4, marginLeft: -LABEL_CHIP_PAD }}>{labels.map((l) => <LabelChip key={LabelName(l)} label={l} />)}</span> : null}
    </div>
  )
}

/**
 * The card, opened (the grown card's open pill, or a double-click on a card): one popup per card, over the dimmed board.
 * Its regions never move whatever state the card is in, only their contents:
 *
 *   header    row 1 is the title alone, then the run picker (`runs`), the host's `paneToggle` and
 *             ✕; row 2 is one quiet line
 *             of number, state, chips and `meta`. `viewing` (an earlier run) adds a banner and hides the footer's buttons
 *   pipeline  the run's stops, the card first
 *   body      the selected stop's detail (`children`) beside the side column (`aside`), each
 *             scrolling on its own in a `PaneScroller` so its inset keeps the bar's end arrows
 *             clear of the popup's round corners. The first line still starts 16px down: 4px of
 *             padding plus the scroller's 12 inset. A host's `pane` is a column down the right
 *             edge, as tall as the body: beside it when the body has room, over it otherwise
 *   footer    the buttons for the state, as `PillButton`s
 *   sheet     an optional layer that rises over the body from the footer
 *
 * The ✕, Esc and a scrim click all go back to the GROWN card, not the face, and the popup takes
 * focus on mount, so mount it when it opens and unmount it when it closes.
 */
export function CardPopup({ number, status, done = false, state, title, chips, meta, runs, issueUrl, prUrl, viewing, pipeline, aside, pane, paneToggle, footer, sheet, onShrink, onClose, children, style }: CardPopupProps) {
  const back = onShrink || onClose
  // A card that is its pull request links it once, from the done body.
  const footLink = issueUrl && issueUrl !== prUrl ? issueUrl : null
  const keys = usePopupKeys(back)
  const bodyRef = useRef<HTMLDivElement>(null)
  const [narrow, setNarrow] = useState(false)
  const [roomForPane, setRoomForPane] = useState(false)
  useLayoutEffect(() => {
    const el = bodyRef.current
    if (!el || typeof ResizeObserver === 'undefined') return
    const ro = new ResizeObserver(() => {
      const width = el.getBoundingClientRect().width
      setNarrow(width < CARD_POPUP_STACK_AT)
      // Rounded up so a body a fraction under the figure on a zoomed page still counts.
      setRoomForPane(Math.ceil(width) >= CARD_POPUP_PANE_AT)
    })
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return (
    <div {...keys} role="dialog" aria-modal="true" aria-label={(number == null ? 'draft' : '#' + number) + ' ' + (typeof title === 'string' ? title : '')} style={{
      position: 'relative', boxSizing: 'border-box', width: '100%', maxWidth: CARD_POPUP_MAX_WIDTH + (pane ? CARD_POPUP_PANE : 0), marginLeft: 'auto', marginRight: 'auto', height: '100%', display: 'flex', flexDirection: 'column', overflow: 'hidden',
      background: 'var(--surface-paper)', border: '1px solid var(--border-rule)', borderRadius: 18, boxShadow: 'var(--lift-3)', outline: 'none', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...(style as CSSProperties),
    }}>
      <div style={{ flex: 'none', display: 'flex', flexDirection: 'column', gap: 6, padding: '14px 18px 12px', borderBottom: '1px solid var(--border-hair)' }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <span style={{ flex: '1 1 auto', minWidth: 0, fontSize: 17, fontWeight: 600, lineHeight: 1.3, color: done ? 'var(--text-2)' : undefined }}>{title}</span>
          {runs}
          {paneToggle}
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
      <div ref={bodyRef} data-narrow={narrow ? '' : undefined} style={{ flex: 1, minHeight: 0, display: 'flex', position: 'relative' }}>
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
        {pane ? <div data-card-pane={roomForPane ? 'beside' : 'over'} style={roomForPane ? PANE_BESIDE : PANE_OVER}>{pane}</div> : null}
      </div>
      {/* The popup clips whatever leaves its box, so a sheet taller than the popup used to lose its top
          edge where no scroll could reach it. 76 is the 60 it stands above the footer plus 16 of the
          popup's own top, which keeps that edge in sight. */}
      {sheet ? <div style={{ position: 'absolute', left: 18, right: 18, bottom: 60, zIndex: 2, background: 'var(--surface-raised)', border: '1px solid var(--border-rule)', borderRadius: 14, boxShadow: 'var(--lift-3)', padding: '14px 16px', display: 'flex', flexDirection: 'column', gap: 12, maxHeight: 'calc(100% - 76px)', overflowY: 'auto' }}>{sheet}</div> : null}
      {(footer && !viewing) || footLink ? <div style={{ flex: 'none', display: 'flex', alignItems: 'center', justifyContent: 'flex-end', flexWrap: 'wrap', gap: 8, padding: '10px 18px', borderTop: '1px solid var(--border-hair)' }}>
        {footLink ? <IssueLink href={footLink} /> : null}
        {viewing ? null : footer}
      </div> : null}
    </div>
  )
}
