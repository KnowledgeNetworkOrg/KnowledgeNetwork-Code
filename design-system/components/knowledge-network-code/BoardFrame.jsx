import React from 'react'
import { Spinner } from '../chrome/Spinner.jsx'
import { DIGIT_DROP } from './NeedsYou.jsx'

/** THE BOARD'S NUMBERS (owner 2026-10-05, from `ideas/kn-code-redesign.html` section 5).
 *  `column` 270 is DERIVED: a 250px card, the width `TITLE_LINE_MAX` was judged at, plus the
 *  well's 10px padding each side. `gap` 12, `pad` 18, `radius` 16 and `well` 10 are CHOSEN, the
 *  sketch's. `titleTop` 16 and `titleBottom` 12 are CHOSEN: the title row's air above and below.
 *  `bottom` 0 is CHOSEN (owner 2026-10-09): the board's air under the columns. None, so a long
 *  column runs to the bottom edge and its cards are visibly cut there, which says it scrolls; with
 *  18px of air the column ended in a rounded foot above the edge and read as finished. When the
 *  board scrolls SIDEWAYS, the browser still keeps its scrollbar's strip (about 12px) under the
 *  columns: KEPT ON PURPOSE (owner 2026-10-09, over drawing our own bar over the cards). Never hide
 *  the row's scrollbar to win it back.
 *  EVERY well keeps the system's scrollbar gutter (`scrollbar-gutter: stable`), scrolling or not,
 *  so cards are one width across the board: 250 less the system's 12px gutter in Chromium, 250
 *  under overlay bars. The bar is the SYSTEM'S, from `tokens/base.css` and `assets/scrollbars.js`
 *  (hidden at rest, shown while you are in the column): never set `scrollbar-width` here, which
 *  in Chromium swaps in the darker native bar that never fades (owner 2026-10-05). */
export const BOARD_METRICS = { column: 270, gap: 12, pad: 18, radius: 16, well: 10, titleTop: 16, titleBottom: 12, bottom: 0 }

/** the shadow under each column's title once anything has scrolled beneath it. CHOSEN: the
 *  sketch's soft fall, one-sided (a negative spread keeps it off the sides), cast in the brown
 *  every lift in `tokens/elevation.css` uses. It sits under each TITLE, never under the whole row:
 *  a shadow across the gaps between columns cut the titles off from their wells (owner 2026-10-05). */
export const BOARD_STUCK_SHADOW = '0 8px 10px -8px rgba(53, 49, 42, 0.22)'

/** the refresh mark, drawn: a three-quarter circle and its arrowhead. 14px, 1.5 stroke. */
export function RefreshMark({ size = 14 }) {
  return (
    <svg aria-hidden="true" width={size} height={size} viewBox="0 0 14 14" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block', flexShrink: 0 }}>
      <path d="M11.8 7A4.8 4.8 0 1 1 10.4 3.6" />
      <path d="M11 1.6v2.6H8.4" />
    </svg>
  )
}

/** THE BOARD'S REFRESH (owner 2026-10-05: "I like the original app's refresh button with an
 *  icon"): a raised, bordered button with the mark and "Refresh", in the title row's right end,
 *  away from the filters so it never reads as one. While a read is on its way the mark becomes the
 *  system's spinner and the button is disabled; the label does not change, so nothing moves. */
export function RefreshButton({ busy = false, onClick, title = 'Read the board from GitHub again' }) {
  const [lit, setLit] = React.useState(false)
  return (
    <button type="button" onClick={onClick} disabled={busy} title={title} aria-busy={busy || undefined}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'inline-flex', alignItems: 'center', gap: 7, boxSizing: 'border-box', minHeight: 32, padding: '6px 12px', borderRadius: 'var(--radius-md)', border: '1px solid ' + (lit && !busy ? 'var(--border-strong)' : 'var(--border-rule)'), background: lit && !busy ? 'var(--surface-hover-raised)' : 'var(--surface-raised)', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 13, fontWeight: 500, cursor: busy ? 'default' : 'pointer', whiteSpace: 'nowrap' }}>
      <span style={{ width: 14, height: 14, display: 'flex', alignItems: 'center', justifyContent: 'center', color: 'var(--text-2)' }}>{busy ? <Spinner size={13} /> : <RefreshMark />}</span>
      Refresh
    </button>
  )
}

/** a column's count: the number, or "3 of 12" while a filter is on. The same pill as the bell
 *  list's count (owner 2026-10-05: the mono figure sat off-centre): UI font, flex-centred, figures
 *  dropped onto the centre by `DIGIT_DROP`. */
export function ColumnCount({ count, matches }) {
  const text = matches == null ? String(count) : matches + ' of ' + count
  return <span data-column-count="" style={{ flex: 'none', boxSizing: 'border-box', minWidth: 20, height: 18, padding: '0 6px', paddingTop: DIGIT_DROP, borderRadius: 9, background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontFamily: 'var(--font-ui)', fontSize: 11, fontWeight: 600, lineHeight: 1, whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>{text}</span>
}

/** BRING A CARD INTO VIEW (owner 2026-10-05: a card picked from the bell must be on screen). Pass
 *  the card's own element; the helper finds its column's scrolling well and the board's sideways
 *  scroller itself, and scrolls each only as far as needed to show the whole card with
 *  `CARD_INTO_VIEW_MARGIN` of air. Smooth, or instant under reduced motion. Never
 *  `scrollIntoView`, which also scrolls the page and every ancestor. Returns false when the
 *  element is not inside a `BoardFrame`.
 *  NO TIMED MARK (owner 2026-10-05: a ring, then a held wash, each read wrong; a mark that goes
 *  away on its own looks like a glitch). What makes the card findable is the host's call, still open. */
export const CARD_INTO_VIEW_MARGIN = 10
export function CardIntoView(cardEl) {
  if (!cardEl || !cardEl.closest) return false
  const well = cardEl.closest('[data-column-scroll]')
  const row = cardEl.closest('[data-board-scroll]')
  if (!well || !row) return false
  const still = typeof window !== 'undefined' && window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches
  const behavior = still ? 'auto' : 'smooth'
  const m = CARD_INTO_VIEW_MARGIN
  const c = cardEl.getBoundingClientRect(), w = well.getBoundingClientRect(), r = row.getBoundingClientRect()
  let dy = 0
  if (c.top < w.top + m) dy = c.top - w.top - m
  else if (c.bottom > w.bottom - m) dy = Math.min(c.top - w.top - m, c.bottom - w.bottom + m)
  if (dy) well.scrollTo({ top: well.scrollTop + dy, behavior })
  let dx = 0
  if (c.left < r.left + m) dx = c.left - r.left - m
  else if (c.right > r.right - m) dx = c.right - r.right + m
  if (dx) row.scrollTo({ left: row.scrollLeft + dx, behavior })
  return true
}

/** ONE COLUMN: its title, and under it its own scrolling well. No rule between them (owner
 *  2026-10-05: the hairline read as a cut in one surface); the title's shadow shows once a card has
 *  scrolled beneath it, and that is the only line the column ever draws. A short column stays short; a long one fills the board's height
 *  and scrolls inside itself. A column that FILLS the height runs to the board's bottom edge with
 *  its bottom corners square (owner 2026-10-09): a rounded foot at the edge read as the column's
 *  end. A short column keeps all four corners round. It measures itself (`data-column-full`). */
function Column({ c }) {
  const m = BOARD_METRICS
  const [stuck, setStuck] = React.useState(false)
  const ref = React.useRef(null)
  const [full, setFull] = React.useState(false)
  React.useLayoutEffect(() => {
    const el = ref.current, row = el && el.parentElement
    if (!el || !row || typeof ResizeObserver === 'undefined') return
    // the row's bottom padding (`m.bottom`) is inside its clientHeight; leave it out, or at 2+ no column ever counts as full
    const check = () => { const f = el.offsetHeight >= row.clientHeight - m.bottom - 1; setFull((o) => (o === f ? o : f)) }
    const ro = new ResizeObserver(check)
    ro.observe(el); ro.observe(row); check()
    return () => ro.disconnect()
  }, [])
  const foot = full ? 0 : m.radius
  return (
    <section ref={ref} data-column-full={full ? '' : undefined} aria-label={typeof c.name === 'string' ? c.name : undefined} style={{ width: m.column, flex: 'none', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', minHeight: 0, maxHeight: '100%', background: 'var(--surface-sunken)', borderRadius: m.radius + 'px ' + m.radius + 'px ' + foot + 'px ' + foot + 'px' }}>
      <div data-head="" style={{ flex: 'none', position: 'relative', zIndex: 1, display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, padding: '10px 14px', borderRadius: m.radius + 'px ' + m.radius + 'px 0 0', background: 'var(--surface-sunken)', boxShadow: stuck ? BOARD_STUCK_SHADOW : 'none', transition: 'box-shadow var(--dur-fade) var(--ease-soft)' }}>
        <h3 style={{ margin: 0, fontSize: 13, fontWeight: 500, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{c.name}</h3>
        <ColumnCount count={c.count} matches={c.matches} />
      </div>
      <div data-column-scroll="" data-column={c.key == null ? c.name : c.key} onScroll={(e) => { const s = e.currentTarget.scrollTop > 0; if (s !== stuck) setStuck(s) }} style={{ flex: '0 1 auto', minHeight: 0, overflowY: 'auto', scrollbarGutter: 'stable', userSelect: 'text', WebkitUserSelect: 'text', display: 'flex', flexDirection: 'column', gap: 8, padding: m.well, borderRadius: '0 0 ' + foot + 'px ' + foot + 'px' }}>
        {c.children}
      </div>
    </section>
  )
}

/** WHERE ESC BELONGS TO SOMETHING ELSE: a field being typed in (not a radio or checkbox, which have
 *  no use for Esc; the app's own `KEEPS_ESCAPE` rule in BoardPage.tsx, kept), and anything open. */
export const KEEPS_ESCAPE = 'select, textarea, [contenteditable], input:not([type="radio"]):not([type="checkbox"]), [role="dialog"], [role="menu"], [role="listbox"]'

/** WHAT A CLICK MAY LAND ON WITHOUT CLEARING THE SELECTION: anything that acts, any card, any open
 *  menu or list. Everything else in the frame (the wells' air, the gaps, the title row's empty
 *  stretch) is background. */
export const BOARD_INERT_SELECTOR = 'button, a, input, select, textarea, label, summary, [role="button"], [role="menu"], [role="menuitem"], [role="listbox"], [role="option"], [role="dialog"], [contenteditable], [data-grown], [data-board-card]'

/** A DRAG ON THE BOARD'S AIR SCROLLS IT (owner 2026-10-06): a press anywhere in a column that is
 *  not a card or a control, then a drag, scrolls that column up and down, like grabbing paper.
 *  Only up and down (owner 2026-10-06): sideways travel is ignored and the board never moves
 *  sideways from a drag. It never starts a text selection there (the well is selectable for its
 *  cards' sake, so the browser used to start one in the gap and catch the nearest card's text). A
 *  drag that starts INSIDE a card still selects its text. Mouse only: touch and pen already scroll.
 *  The slop is how far the pointer must move before it counts as a drag rather than a click: under
 *  it, the click still reaches `onBackgroundClick`; past it, the click that ends the drag does not.
 *  4px CHOSEN (the common click tolerance). */
export const DRAG_SCROLL_SLOP = 4

/** A CARD THAT CHANGES COLUMN BY ITSELF TRAVELS THERE (owner 2026-10-05): a run starting, a pull
 *  request opening, a merge, or someone else's move read in on the next refresh. The card glides
 *  from where it was to where it is now, over `--dur-flight` on `--ease-settle` (a whole card
 *  crossing the board is a flight, not a nudge), and the cards it leaves and lands among slide up
 *  and down over the same time, so nothing jumps. Under reduced motion the tokens are 1ms: it simply
 *  appears. A card the person DROPPED does not fly (`placedByHand`): it is already where their hand
 *  put it. Nothing moves when nothing changed column, so growing a card, a filter or a scroll never
 *  animates; and a reorder within one column (a drag up or down) never animates either: siblings
 *  slide only in a render where some card crossed. Cards are found by the wrapper the host already draws round each one, `data-face`
 *  (a face) or `data-open` (a grown card), holding the item id: nothing new to pass. */
export const CARD_MOVE = { dur: '--dur-flight', ease: '--ease-settle' }
function moveMs(root) {
  const v = getComputedStyle(root).getPropertyValue(CARD_MOVE.dur).trim()
  const n = parseFloat(v)
  return isNaN(n) ? 400 : v.endsWith('ms') ? n : n * 1000
}
function boardCards(root) {
  const out = new Map()
  root.querySelectorAll('[data-column-scroll]').forEach((well, i) => {
    /* a column is known by its key, not its place: adding or removing a column moves no card */
    const col = well.dataset.column || String(i)
    for (const el of well.children) {
      const id = el.dataset && (el.dataset.face || el.dataset.open)
      if (id) out.set(id, { el, col, well })
    }
  })
  return out
}
/* A crossing card is drawn as a GHOST on the frame while it travels: every well scrolls, and a
   scroller clips its content on both axes, so the real card could never be seen outside the well it
   lands in. The real card holds its new place, hidden, until the ghost arrives. */
function useCardMoves(root, placedByHand) {
  const prev = React.useRef(null)
  const hand = React.useRef(null)
  const handSeen = React.useRef('')
  /* armed only when the value CHANGES, so a prop the host leaves set is spent after one landing */
  const handKey = placedByHand && placedByHand.id ? placedByHand.id + '|' + (placedByHand.column == null ? '' : placedByHand.column) : ''
  if (handKey !== handSeen.current) { handSeen.current = handKey; hand.current = handKey ? placedByHand : null }
  React.useLayoutEffect(() => {
    const r = root.current
    if (!r || typeof window === 'undefined') return
    const now = boardCards(r)
    for (const { el } of now.values()) if (el._knMove) { el._knMove.cancel(); el._knMove = null }
    const at = new Map()
    for (const [id, c] of now) { const b = c.el.getBoundingClientRect(), w = c.well.getBoundingClientRect(); at.set(id, { col: c.col, x: b.left - w.left, y: b.top - w.top + c.well.scrollTop, box: b }) }
    const before = prev.current
    prev.current = at
    if (!before) return
    const crossed = []
    for (const [id, a] of at) { const p = before.get(id); if (p && p.col !== a.col) crossed.push(id) }
    if (!crossed.length) return
    const ms = moveMs(r), ease = getComputedStyle(r).getPropertyValue(CARD_MOVE.ease).trim() || 'ease-out'
    const wells = new Map()
    r.querySelectorAll('[data-column-scroll]').forEach((w, i) => wells.set(w.dataset.column || String(i), w))
    const rr = r.getBoundingClientRect()
    for (const [id, a] of at) {
      const p = before.get(id)
      if (!p) continue
      const c = now.get(id)
      if (p.col === a.col) {
        const dy = p.y - a.y
        if (!dy) continue
        const anim = c.el.animate([{ transform: 'translateY(' + dy + 'px)' }, { transform: 'translateY(0)' }], { duration: ms, easing: ease })
        c.el._knMove = anim
        anim.onfinish = () => { c.el._knMove = null }
        continue
      }
      const h = hand.current
      if (h && h.id === id && (h.column == null || c.well.dataset.column === String(h.column))) { hand.current = null; continue }
      const from = wells.get(p.col)
      if (!from) continue
      const fr = from.getBoundingClientRect()
      const dx = (fr.left + p.x) - a.box.left, dy = (fr.top + p.y - from.scrollTop) - a.box.top
      const ghost = c.el.cloneNode(true)
      ghost.setAttribute('aria-hidden', 'true')
      ghost.removeAttribute('data-face'); ghost.removeAttribute('data-open')
      Object.assign(ghost.style, { position: 'absolute', left: (a.box.left - rr.left) + 'px', top: (a.box.top - rr.top) + 'px', width: a.box.width + 'px', margin: '0', zIndex: '5', pointerEvents: 'none' })
      r.appendChild(ghost)
      c.el.style.visibility = 'hidden'
      const anim = ghost.animate([{ transform: 'translate(' + dx + 'px, ' + dy + 'px)' }, { transform: 'translate(0, 0)' }], { duration: ms, easing: ease })
      const end = () => { ghost.remove(); c.el.style.visibility = ''; c.el._knMove = null }
      c.el._knMove = { cancel: () => { anim.cancel(); end() } }
      anim.onfinish = end
    }
  })
}

/**
 * THE BOARD'S FRAME (owner 2026-10-05): the title row, then the columns side by side. EACH COLUMN
 * SCROLLS ON ITS OWN under its own title (owner 2026-10-05, option B: with the whole board
 * scrolling as one page, the short columns became empty lanes once the long one had scrolled). A
 * short column stays short and keeps its cards in view; a long one fills the board's height. The
 * board itself scrolls only sideways, in a narrow window. The title row never scrolls.
 *
 * THE FILTERS HAVE A LINE OF THEIR OWN (owner 2026-10-05), under the title row and left-aligned,
 * so a control that appears or changes ("clear") moves nothing before it. The title row's right
 * end holds only `tools`: the `RefreshButton`, CENTRED on the title's line (owner 2026-10-05:
 * bottom-aligned, the 32px button sat higher than the 18px title beside it).
 *
 * `columns` is the only way columns are drawn: each one's title and its well are one element, so
 * they cannot drift apart. Cards go in each column's `children`.
 */
/* WHAT A DRAG ACROSS THE BOARD SELECTS (owner 2026-10-05): the cards' text, the board's title and
 *  meta line, and a notice (an error's words are worth copying). Nothing else: column titles,
 *  counts, the filter line and Refresh are chrome, and buttons everywhere (`PillButton`,
 *  `IconButton`) never select their label; nor do chips, the GitHub link or avatars. The search box
 *  selects only while you are typing in it. A press on anything that cannot be selected clears a
 *  selection (`onPress`). A drag that starts on the board's air scrolls instead of selecting
 *  (`DRAG_SCROLL_SLOP`, owner 2026-10-06). */
export function BoardFrame({ title, meta, tools, filters, notice, columns = [], scrollRef, onBackgroundClick, placedByHand, style }) {
  const m = BOARD_METRICS
  const frameEl = React.useRef(null)
  useCardMoves(frameEl, placedByHand)
  /* ESC CLEARS IT TOO (owner 2026-10-05), wherever focus is (the clicked card unmounts as it grows,
     so focus is usually on the page). Not when something else used the Esc first (the bell's list,
     a menu: they call preventDefault), and not while typing in a field (Esc there is the field's). */
  const latest = React.useRef(onBackgroundClick)
  latest.current = onBackgroundClick
  const wantsKeys = !!onBackgroundClick
  React.useEffect(() => {
    if (!wantsKeys) return
    const key = (e) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return
      const t = e.target
      if (t && t.closest && t.closest(KEEPS_ESCAPE)) return
      latest.current && latest.current(e)
    }
    /* on WINDOW, so it runs after every document-level Esc handler (the bell's list, a menu) has
       had its turn and called preventDefault: on document, whichever mounted first ran first, and
       closing the bell's list also shrank the card */
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [wantsKeys])
  /* a click on the board's background clears the selection (owner 2026-10-05). Not after a drag
     that selected text or scrolled a column, and not on anything in BOARD_INERT_SELECTOR. */
  const panned = React.useRef(false)
  const onBg = onBackgroundClick ? (e) => {
    if (panned.current) { panned.current = false; return }
    if (e.button !== 0 || e.defaultPrevented) return
    if (e.target.closest && e.target.closest(BOARD_INERT_SELECTOR)) return
    const sel = typeof window !== 'undefined' && window.getSelection && window.getSelection()
    if (sel && !sel.isCollapsed) return
    onBackgroundClick(e)
  } : undefined
  /* A PRESS ON SOMETHING THAT CANNOT BE SELECTED CLEARS THE SELECTION (owner 2026-10-05). The
     browser clears it only on a press in selectable text; on chrome, buttons and the board's air it
     leaves a stale highlight. A shift-press still extends it. */
  const onPress = (e) => {
    if (e.button !== 0 || e.shiftKey || typeof window === 'undefined' || !window.getSelection) return
    const s = window.getSelection()
    if (!s || s.isCollapsed) return
    const t = e.target && e.target.nodeType === 1 ? e.target : e.target && e.target.parentElement
    if (t && getComputedStyle(t).userSelect !== 'none' && !t.closest('button, a, [role="button"]')) return
    s.removeAllRanges()
  }
  /* DRAG THE AIR TO SCROLL (DRAG_SCROLL_SLOP): the column under the press scrolls up and down,
     never sideways. A press on a scrollbar, or outside any column, is left alone. Because the press
     is prevented (so no selection starts), the two things the browser would have done on it are
     done here: an old selection is cleared, and focus leaves whatever had it. */
  const panEnd = React.useRef(null)
  React.useEffect(() => () => { if (panEnd.current) panEnd.current() }, [])
  const onPan = (e) => {
    if (e.button !== 0 || e.shiftKey || e.defaultPrevented) return
    const t = e.target && e.target.nodeType === 1 ? e.target : e.target && e.target.parentElement
    if (!t || !t.closest || t.closest(BOARD_INERT_SELECTOR)) return
    const col = t.closest('[data-board-scroll] > section')
    const well = col ? col.querySelector('[data-column-scroll]') : null
    if (!well) return
    /* a classic scrollbar sits past clientWidth (React's event has no offsetX, so measure) */
    if (t === well) { const r = well.getBoundingClientRect(); if (e.clientX - r.left - well.clientLeft >= well.clientWidth) return }
    e.preventDefault()
    const sel = window.getSelection && window.getSelection()
    if (sel && !sel.isCollapsed) sel.removeAllRanges()
    const had = document.activeElement
    if (had && had !== document.body && had.blur) had.blur()
    panned.current = false
    if (well.scrollHeight <= well.clientHeight) return
    const y0 = e.clientY, top0 = well.scrollTop
    const frame = frameEl.current
    const move = (ev) => {
      const dy = ev.clientY - y0
      if (!panned.current && Math.abs(dy) < DRAG_SCROLL_SLOP) return
      if (!panned.current) { panned.current = true; if (frame) frame.style.cursor = 'grabbing' }
      well.scrollTop = top0 - dy
    }
    const end = () => {
      window.removeEventListener('mousemove', move)
      window.removeEventListener('mouseup', up)
      window.removeEventListener('blur', up)
      if (frame) frame.style.cursor = ''
      panEnd.current = null
    }
    /* the click that ends a drag lands on whatever is under the pointer, maybe not the frame: let
       it reach onBg once, then forget the drag */
    const up = () => { end(); setTimeout(() => { panned.current = false }, 0) }
    window.addEventListener('mousemove', move)
    window.addEventListener('mouseup', up)
    window.addEventListener('blur', up)
    panEnd.current = end
  }
  return (
    <div ref={frameEl} onMouseDown={(e) => { onPress(e); onPan(e) }} onClick={onBg} data-board-frame="" style={{ position: 'relative', userSelect: 'none', WebkitUserSelect: 'none', height: '100%', minHeight: 0, minWidth: 0, display: 'flex', flexDirection: 'column', fontFamily: 'var(--font-ui)', color: 'var(--text-1)', ...style }}>
      <div data-board-title="" style={{ flex: 'none', position: 'relative', zIndex: 4, display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 14, rowGap: 10, padding: m.titleTop + 'px ' + m.pad + 'px ' + m.titleBottom + 'px' }}>
        <div style={{ display: 'flex', alignItems: 'baseline', flexWrap: 'wrap', columnGap: 14, rowGap: 2, minWidth: 0, marginRight: 'auto' }}>
          <h2 style={{ margin: 0, fontSize: 18, lineHeight: 1.3, fontWeight: 600, overflowWrap: 'anywhere', userSelect: 'text', WebkitUserSelect: 'text' }}>{title}</h2>
          {meta ? <span style={{ fontSize: 13, color: 'var(--text-2)', userSelect: 'text', WebkitUserSelect: 'text' }}>{meta}</span> : null}
        </div>
        {tools ? <div style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 6 }}>{tools}</div> : null}
      </div>
      {filters ? <div data-board-filters="" style={{ flex: 'none', position: 'relative', zIndex: 4, padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{filters}</div> : null}
      {notice ? <div style={{ flex: 'none', userSelect: 'text', WebkitUserSelect: 'text', padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{notice}</div> : null}
      <div ref={scrollRef} data-board-scroll="" style={{ flex: 1, minHeight: 0, overflowX: 'auto', overflowY: 'hidden', display: 'flex', alignItems: 'flex-start', gap: m.gap, padding: '0 ' + m.pad + 'px ' + m.bottom + 'px' }}>
        {columns.map((c) => <Column key={c.key == null ? c.name : c.key} c={c} />)}
      </div>
    </div>
  )
}
