import React from 'react'
import { Spinner } from '../chrome/Spinner.jsx'
import { DIGIT_DROP, SortMark } from './NeedsYou.jsx'
import { Check } from '../group/VersionedGroup.jsx'
import { CloseMark } from '../chrome/CloseMark.jsx'
import { useClipped } from '../chrome/IconButton.jsx'
import { PaneDivider } from '../chrome/PaneDivider.jsx'

/** THE BOARD'S NUMBERS (owner 2026-10-05, from `ideas/kn-code-redesign.html` section 5).
 *  `column` 270 is DERIVED: a 250px card, the width `TITLE_LINE_MAX` was judged at, plus the
 *  well's 10px padding each side. `gap` 12, `pad` 18, `radius` 16 and `well` 10 are CHOSEN, the
 *  sketch's. `titleTop` 16 and `titleBottom` 12 are CHOSEN: the title row's air above and below.
 *  `bottom` 0 is CHOSEN (owner 2026-10-09): the board's air under the columns. None, so a long
 *  column runs to the bottom edge and its cards are visibly cut there, which says it scrolls; with
 *  18px of air the column ended in a rounded foot above the edge and read as finished. When the
 *  board scrolls SIDEWAYS, the columns STILL run to the bottom edge and the sideways bar FLOATS over
 *  their foot (owner 2026-10-12, reversing 2026-10-09's kept strip). A browser's classic bar cannot:
 *  it sits outside the scrollport, so everything above it is cut there (tried 2026-10-12, twice). So
 *  the row hides its own bar (`data-sb-none`, `tokens/base.css`) and the frame draws `SidewaysBar`
 *  over the columns instead. Only the PICTURE is ours: wheel, trackpad, touch and keys still scroll
 *  the row natively.
 *  A COLUMN'S BAR IS DRAWN BY THE FRAME TOO (owner 2026-10-14, `ideas/kn-code-column-bar.html`
 *  option C): `ColumnBar`, from `COLUMN_BAR`. Firefox can only make a browser bar thin or normal,
 *  so it could never widen or show arrows; the drawn bar is the same in every engine. The well hides
 *  its own bar (`data-sb-none`) and still scrolls natively. Every well keeps the bar's 12px strip on
 *  its right whether it scrolls or not, so cards are one width across the board in every engine:
 *  270 less 16 each side, 238.
 *  `head` 40 is CHOSEN: the column title's height, the old title's own (10px air, an 18px count,
 *  10px air, rounded up). The title FLOATS over the top of the well (owner 2026-10-12, option C):
 *  so the well's top padding is `head + well`. The bar starts BELOW the title, its up arrow
 *  included (owner 2026-10-12: under the glass the arrow was hidden). */
export const BOARD_METRICS = { column: 270, gap: 12, pad: 18, radius: 16, well: 10, titleTop: 16, titleBottom: 12, bottom: 0, head: 40 }

/** @deprecated no longer drawn (owner 2026-10-12): the column title is frosted glass over the cards
 *  now, and needs no shadow. Kept so an import does not break; draw nothing with it. */
export const BOARD_STUCK_SHADOW = '0 8px 10px -8px rgba(53, 49, 42, 0.22)'

/** THE COLUMN TITLE'S GLASS (owner 2026-10-12): the column's own colour at 74%, blurred, so a card
 *  scrolling up is seen passing UNDER the title instead of being sliced on a line. 74% and 10px are
 *  CHOSEN, judged in `ideas/kn-code-column-scroll.html`. Over the empty column it is the column's
 *  colour exactly, so nothing shows until a card is under it. */
/** THE BOARD'S SIDEWAYS BAR (owner 2026-10-12): drawn by the frame over the columns' foot, the
 *  system bar's look, arrows and clock, CHOSEN to match it: `hit` 12 (the gutter a classic bar had, and
 *  each end arrow's square), `rest` 4 and `near` 7 (the bar's two widths), `inset` 2 (its air from the
 *  edges), `min` 32 (the shortest thumb a pointer can still catch), `flash` 900 (ms a scroll keeps it
 *  up, `scrollbars.js`'s FLASH), `step` 40 (px an arrow press scrolls), `hold` 350 and `repeat` 40
 *  (ms before and between repeats while an arrow is held). Hidden at rest; shown while the pointer is
 *  over the columns; 7px with a wash and its two end arrows while within `hit` of the bottom or
 *  dragging, as the vertical bars show theirs only near. A press on the track beside the thumb does
 *  NOTHING (owner 2026-10-12: a click that scrolled without a drag read as a mistake); only a drag or
 *  an arrow moves the board. No leave wait, as the columns' bars. */
export const SIDEWAYS_BAR = { hit: 12, rest: 4, near: 7, inset: 2, min: 32, flash: 900, step: 40, hold: 350, repeat: 40 }
/* the system's horizontal arrowheads: the same paths and stroke as the -webkit-scrollbar-button
   images in tokens/base.css (#c8bfaf, re-derived there); change both together */
function BarArrow({ dir, vertical }) {
  const d = vertical ? (dir < 0 ? 'M2.4 7.8L6 4.2l3.6 3.6' : 'M2.4 4.2L6 7.8l3.6-3.6') : (dir < 0 ? 'M7.8 2.4L4.2 6l3.6 3.6' : 'M4.2 2.4L7.8 6l-3.6 3.6')
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="#c8bfaf" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block' }}>
      <path d={d} />
    </svg>
  )
}
/* a wheel turn in px: Firefox reports a mouse wheel in LINES (deltaMode 1) and some devices in
   PAGES (2); read as px, one notch would move about 3px */
function wheelPx(delta, mode, page) { return delta * (mode === 1 ? 16 : mode === 2 ? page : 1) }
function SidewaysBar({ row }) {
  const track = React.useRef(null), thumb = React.useRef(null), back = React.useRef(null), fwd = React.useRef(null)
  React.useLayoutEffect(() => {
    const r = row.current, tr = track.current, th = thumb.current, ab = back.current, af = fwd.current, frame = tr && tr.parentElement
    if (!r || !tr || !th || !ab || !af || !frame) return
    const S = SIDEWAYS_BAR
    let inside = false, near = false, drag = null, flash = false, timer = 0, len = 0, w = 0, over = 0, lit = null, held = null, rep = 0, raf = 0, at = null
    /* every paint is a style write, never a render: a scroll never re-renders the board. Pointer
       moves, scrolls and resizes only QUEUE a paint; at most one runs per frame, and it reads the
       layout once */
    const queue = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; sync() }) }
    const sync = () => {
      if (at) {
        const b = r.getBoundingClientRect()
        inside = at.x >= b.left && at.x <= b.right && at.y >= b.top && at.y <= b.bottom
        near = inside && at.y >= b.bottom - S.hit - 4
        lit = ab.contains(at.t) ? ab : af.contains(at.t) ? af : null
      }
      over = r.scrollWidth - r.clientWidth
      if (over <= 1) { tr.style.display = 'none'; return }
      tr.style.display = 'block'
      /* the arrows' squares are reserved always, painted only near, as the system bar's buttons */
      len = tr.clientWidth - 2 * S.hit - 2 * S.inset
      w = Math.max(S.min, len * r.clientWidth / r.scrollWidth)
      const big = near || !!drag || !!held, shown = inside || big || flash
      th.style.width = w + 'px'
      th.style.height = (big ? S.near : S.rest) + 'px'
      th.style.transform = 'translateX(' + (S.hit + S.inset + (len - w) * r.scrollLeft / over) + 'px)'
      th.style.opacity = shown ? '1' : '0'
      tr.style.background = big ? 'var(--surface-hover)' : 'transparent'
      tr.style.pointerEvents = shown ? 'auto' : 'none'
      for (const el of [ab, af]) {
        el.style.opacity = big ? '1' : '0'
        el.style.background = big && (lit === el || held === el) ? 'var(--surface-press)' : 'transparent'
      }
    }
    const move = (e) => { at = { x: e.clientX, y: e.clientY, t: e.target }; queue() }
    const leave = () => { at = null; inside = false; near = false; lit = null; queue() }
    const scrolled = () => { flash = true; clearTimeout(timer); timer = setTimeout(() => { flash = false; queue() }, S.flash); queue() }
    /* a press on the bar is the bar's: it never selects, pans a column or counts as the background */
    const mine = (e) => e.stopPropagation()
    /* THE BAR LIES OVER THE COLUMNS, so a wheel or swipe on it would scroll nothing: hand it to the
       row. Either axis moves the board sideways, as a wheel over a sideways bar always has */
    const wheel = (e) => {
      const d = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY
      if (!d) return
      e.preventDefault(); r.scrollLeft += wheelPx(d, e.deltaMode, r.clientWidth)
    }
    const stopHold = () => { clearTimeout(rep); clearInterval(rep); rep = 0; if (held) { held = null; queue() } }
    const grab = (e) => {
      if (e.button !== 0) return
      e.preventDefault(); e.stopPropagation()
      const arrow = ab.contains(e.target) ? ab : af.contains(e.target) ? af : null
      if (arrow) {
        const d = arrow === ab ? -1 : 1
        held = arrow; arrow.setPointerCapture(e.pointerId)
        const nudge = () => { const was = r.scrollLeft; r.scrollLeft += d * S.step; if (r.scrollLeft === was) stopHold() }
        nudge()
        rep = setTimeout(() => { if (held) rep = setInterval(nudge, S.repeat) }, S.hold)
        queue(); return
      }
      /* the thumb is 4 to 7px tall in a 12px strip: a press anywhere in the strip ABOVE OR BELOW it
         still takes it, or a near miss would do nothing. Beside it, nothing (owner 2026-10-12) */
      const b = th.getBoundingClientRect()
      if (e.clientX < b.left || e.clientX > b.right) return
      drag = { x: e.clientX, left: r.scrollLeft }; tr.setPointerCapture(e.pointerId); queue()
    }
    const pull = (e) => { if (drag && len > w) r.scrollLeft = drag.left + (e.clientX - drag.x) * over / (len - w) }
    const drop = () => { if (!drag) return; drag = null; queue() }
    /* a held arrow or a drag ends when the window loses focus, even with no pointerup */
    const lost = () => { stopHold(); drop() }
    frame.addEventListener('pointermove', move); frame.addEventListener('pointerleave', leave)
    r.addEventListener('scroll', scrolled, { passive: true })
    tr.addEventListener('pointerdown', grab); tr.addEventListener('mousedown', mine); tr.addEventListener('click', mine)
    tr.addEventListener('wheel', wheel, { passive: false })
    tr.addEventListener('pointermove', pull); tr.addEventListener('pointerup', drop); tr.addEventListener('pointercancel', drop); tr.addEventListener('lostpointercapture', drop)
    for (const el of [ab, af]) { el.addEventListener('pointerup', stopHold); el.addEventListener('pointercancel', stopHold); el.addEventListener('lostpointercapture', stopHold) }
    window.addEventListener('blur', lost)
    const ro = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(queue)
    if (ro) { ro.observe(r); ro.observe(tr) }
    const mo = typeof MutationObserver === 'undefined' ? null : new MutationObserver(queue)
    if (mo) mo.observe(r, { childList: true })
    sync()
    return () => {
      clearTimeout(timer); clearTimeout(rep); clearInterval(rep); if (raf) cancelAnimationFrame(raf)
      window.removeEventListener('blur', lost)
      frame.removeEventListener('pointermove', move); frame.removeEventListener('pointerleave', leave)
      r.removeEventListener('scroll', scrolled)
      tr.removeEventListener('pointerdown', grab); tr.removeEventListener('mousedown', mine); tr.removeEventListener('click', mine)
      tr.removeEventListener('wheel', wheel)
      tr.removeEventListener('pointermove', pull); tr.removeEventListener('pointerup', drop); tr.removeEventListener('pointercancel', drop); tr.removeEventListener('lostpointercapture', drop)
      for (const el of [ab, af]) { el.removeEventListener('pointerup', stopHold); el.removeEventListener('pointercancel', stopHold); el.removeEventListener('lostpointercapture', stopHold) }
      if (ro) ro.disconnect(); if (mo) mo.disconnect()
    }
  }, [])
  const S = SIDEWAYS_BAR
  const end = { position: 'absolute', bottom: 0, width: S.hit, height: S.hit, opacity: 0, touchAction: 'none' }
  return (
    <div ref={track} aria-hidden="true" data-board-bar="" style={{ display: 'none', position: 'absolute', left: 0, right: 0, bottom: 0, height: S.hit, zIndex: 3, pointerEvents: 'none', touchAction: 'none' }}>
      <div ref={back} style={{ ...end, left: 0 }}><BarArrow dir={-1} /></div>
      <div ref={thumb} style={{ position: 'absolute', left: 0, bottom: S.inset, height: S.rest, borderRadius: 999, background: 'var(--bark-300)', opacity: 0 }} />
      <div ref={fwd} style={{ ...end, right: 0 }}><BarArrow dir={1} /></div>
    </div>
  )
}

/** A COLUMN'S BAR (owner 2026-10-14, `ideas/kn-code-column-bar.html` option C, with 1A): drawn by
 *  the frame on each column's right edge, the sideways bar's look and arrows, in every engine.
 *  Always shown: `rest` 4px while the pointer is elsewhere; while the pointer is ANYWHERE in the
 *  column, `near` 7px with a wash and both end arrows (owner 2026-10-14: with the browser's bar the
 *  arrows waited for its 12px strip, and flashed as the pointer crossed it between columns). `hit`
 *  12 (the strip, and each arrow's square), `inset` 2, `min` 32, `step` 40, `hold` 350, `repeat` 40:
 *  all CHOSEN, the sideways bar's. `foot` 12 DERIVED: `SIDEWAYS_BAR.hit`, the strip the sideways
 *  bar floats over at the columns' foot, so the down arrow never lies under it. A press on the strip
 *  beside the thumb does nothing, as on the sideways bar. Only the picture is ours. */
export const COLUMN_BAR = { hit: 12, rest: 4, near: 7, inset: 2, min: 32, step: 40, hold: 350, repeat: 40, foot: 12 }
function ColumnBar({ well }) {
  const track = React.useRef(null), thumb = React.useRef(null), up = React.useRef(null), down = React.useRef(null)
  React.useLayoutEffect(() => {
    const sc = well.current, tr = track.current, th = thumb.current, au = up.current, ad = down.current, col = tr && tr.parentElement
    if (!sc || !tr || !th || !au || !ad || !col) return
    const B = COLUMN_BAR
    let inside = false, drag = null, held = null, lit = null, rep = 0, raf = 0, dirty = true, over = 0, len = 0, h = 0, painted = ''
    /* LAYOUT IS READ ONLY WHEN IT CAN CHANGE (a resize, cards added or removed): a scroll writes one
       transform. Style writes only when the look changes, never per pointer move */
    const queue = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; sync() }) }
    const remeasure = () => { dirty = true; queue() }
    const measure = () => {
      dirty = false
      over = sc.scrollHeight - sc.clientHeight
      if (over <= 1) { tr.style.display = 'none'; return }
      tr.style.display = 'block'
      len = tr.clientHeight - 2 * B.hit - 2 * B.inset
      h = Math.max(B.min, len * sc.clientHeight / sc.scrollHeight)
      th.style.height = h + 'px'
    }
    const sync = () => {
      if (dirty) measure()
      if (over <= 1) return
      th.style.transform = 'translateY(' + (B.hit + B.inset + (len - h) * Math.min(1, sc.scrollTop / over)) + 'px)'
      const big = inside || !!drag || !!held
      const press = big ? held || lit : null
      const key = (big ? 'b' : 'r') + (press === au ? 'u' : press === ad ? 'd' : '')
      if (key === painted) return
      painted = key
      th.style.width = (big ? B.near : B.rest) + 'px'
      tr.style.background = big ? 'var(--surface-hover)' : 'transparent'
      for (const el of [au, ad]) { el.style.opacity = big ? '1' : '0'; el.style.background = press === el ? 'var(--surface-press)' : 'transparent' }
    }
    const offs = []
    const on = (el, type, fn, opt) => { el.addEventListener(type, fn, opt); offs.push(() => el.removeEventListener(type, fn, opt)) }
    on(col, 'pointerenter', () => { inside = true; queue() })
    on(col, 'pointerleave', () => { inside = false; lit = null; queue() })
    for (const el of [au, ad]) { on(el, 'pointerenter', () => { lit = el; queue() }); on(el, 'pointerleave', () => { if (lit === el) { lit = null; queue() } }) }
    on(sc, 'scroll', queue, { passive: true })
    /* the strip lies OVER the well: hand a wheel on it to the well, or it scrolls nothing */
    on(tr, 'wheel', (e) => { if (!e.deltaY) return; e.preventDefault(); sc.scrollTop += wheelPx(e.deltaY, e.deltaMode, sc.clientHeight) }, { passive: false })
    /* a press on the bar is the bar's: it never selects, pans the column or counts as the background */
    const mine = (e) => e.stopPropagation()
    on(tr, 'mousedown', mine); on(tr, 'click', mine)
    const stopHold = () => { clearTimeout(rep); clearInterval(rep); rep = 0; if (held) { held = null; queue() } }
    on(tr, 'pointerdown', (e) => {
      if (e.button !== 0) return
      e.preventDefault(); e.stopPropagation()
      if (dirty) measure()
      const arrow = au.contains(e.target) ? au : ad.contains(e.target) ? ad : null
      if (arrow) {
        const d = arrow === au ? -1 : 1
        held = arrow; arrow.setPointerCapture(e.pointerId)
        const nudge = () => { const was = sc.scrollTop; sc.scrollTop += d * B.step; if (sc.scrollTop === was) stopHold() }
        nudge()
        rep = setTimeout(() => { if (held) rep = setInterval(nudge, B.repeat) }, B.hold)
        queue(); return
      }
      /* anywhere across the strip, level with the thumb, takes it; above or below it, nothing */
      const b = th.getBoundingClientRect()
      if (e.clientY < b.top || e.clientY > b.bottom) return
      /* the drag's ratio is fixed at the press: no layout read per move */
      drag = { y: e.clientY, top: sc.scrollTop, k: len > h ? over / (len - h) : 0 }
      tr.setPointerCapture(e.pointerId); queue()
    })
    on(tr, 'pointermove', (e) => { if (drag && drag.k) sc.scrollTop = drag.top + (e.clientY - drag.y) * drag.k })
    const drop = () => { if (drag) { drag = null; queue() } }
    for (const t of ['pointerup', 'pointercancel', 'lostpointercapture']) { on(tr, t, drop); on(au, t, stopHold); on(ad, t, stopHold) }
    /* a held arrow or a drag ends when the window loses focus, even with no pointerup */
    on(window, 'blur', () => { stopHold(); drop() })
    const ro = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(remeasure)
    if (ro) { ro.observe(sc); ro.observe(col) }
    const mo = typeof MutationObserver === 'undefined' ? null : new MutationObserver(remeasure)
    if (mo) mo.observe(sc, { childList: true, subtree: true, characterData: true })
    sync()
    return () => { stopHold(); if (raf) cancelAnimationFrame(raf); for (const off of offs) off(); if (ro) ro.disconnect(); if (mo) mo.disconnect() }
  }, [])
  const B = COLUMN_BAR, m = BOARD_METRICS
  const end = { position: 'absolute', left: 0, width: B.hit, height: B.hit, opacity: 0, touchAction: 'none' }
  return (
    <div ref={track} aria-hidden="true" data-column-bar="" style={{ display: 'none', position: 'absolute', right: 0, top: m.head, bottom: B.foot, width: B.hit, zIndex: 1, touchAction: 'none' }}>
      <div ref={up} style={{ ...end, top: 0 }}><BarArrow dir={-1} vertical /></div>
      <div ref={thumb} style={{ position: 'absolute', top: 0, right: B.inset, width: B.rest, borderRadius: 999, background: 'var(--bark-300)', willChange: 'transform' }} />
      <div ref={down} style={{ ...end, bottom: 0 }}><BarArrow dir={1} vertical /></div>
    </div>
  )
}

/** THE PROJECT MENU (owner 2026-10-20, replacing the same day's row of project tabs): the app
 *  header's top-left brand is a button; a press opens a menu of the project boards the app can show,
 *  and a pick switches the board to it. The shown board is ticked; picking it again just closes.
 *  IT SLIDES IN FROM THE LEFT (owner 2026-10-20, replacing the same day's dropdown): a full-height
 *  side menu under the header, from the header's bottom edge to the bottom of the app shell. It lies
 *  in a clip whose left is the shell's left edge, so it comes in from off the edge and goes back the
 *  way it came; the menu itself never fades. Behind it the board dims (`--scrim` at `scrim` 0.5, half
 *  a dialog's, as the board is set aside, not blocked), and a press on the dimmed board closes it.
 *  In over `--dur-enter` on `--ease-settle` (a panel arriving and settling), out over `--dur-move` on
 *  `--ease-soft` (leaving is quicker, so a dismissal never waits on the eye); the dimming rides the
 *  same timing. Tokens, so reduced motion makes both instant. Only `transform` and `opacity` move.
 *  All CHOSEN: `width` 320, `row` 52 (a two-line row with its tile), `tile` 32 (the tile holding the
 *  board's GitHub icon, 16px inside it, as GitHub draws it), `head` 52 (the app header's height, so the menu's title
 *  sits level with nothing and reads as its own bar), `trigger` 34 (the bell's box, so the header
 *  keeps one height), `scrim` 0.5.
 *  ITS WIDTH IS THE PERSON'S (owner 2026-10-20): drag the menu's right border (`PaneDivider`, its
 *  hairline shows on hover) between `minWidth` 260 and `maxWidth` 560, never past 86% of the shell;
 *  double-click the border to go back to `width` 320. Kept on this computer
 *  (`ProjectStore.readWidth`), written once at the end of a drag, never rewritten by the clamp.
 *  THE LOOK (owner 2026-10-20, "how do other apps do this"): a title bar with the count and a close
 *  button; boards grouped under their owner (`group`), in the order given; each row a tile with the board's GitHub icon,
 *  the name, a quieter `detail` line; the shown board pressed, its tile moss-washed, and a tick at the right.
 *  No caret on the brand: its pressed wash while open is the sign.
 *  KEYBOARD (built in): Enter, Space or ↓ on the brand opens it with focus on the ticked board (a
 *  pointer press opens it with focus on the panel, so no row wears a focus ring; ↓ enters the rows);
 *  ↑ ↓ Home End move, Enter picks, Esc closes (preventDefault, so the board's Esc does not also
 *  shrink a card) and Tab closes and moves on; focus returns to the brand after a pick or Esc. */
export const PROJECT_MENU = { width: 320, minWidth: 260, maxWidth: 560, row: 52, tile: 32, head: 52, trigger: 34, scrim: 0.5, side: 'left', enter: '--dur-enter', enterEase: '--ease-settle', leave: '--dur-move', leaveEase: '--ease-soft' }
/** the shown project, remembered on this computer (owner 2026-10-20): `read()` gives the key or
 *  null, `write(key)` keeps it. localStorage; a browser that refuses it just forgets */
export const PROJECT_STORE_KEY = 'kn-code.project'
export const PROJECT_WIDTH_KEY = 'kn-code.project-menu-width'
export const ProjectStore = {
  read() { try { return localStorage.getItem(PROJECT_STORE_KEY) } catch (e) { return null } },
  write(key) { try { if (key == null) localStorage.removeItem(PROJECT_STORE_KEY); else localStorage.setItem(PROJECT_STORE_KEY, String(key)) } catch (e) { /* forgets */ } },
  readWidth() { try { const n = parseFloat(localStorage.getItem(PROJECT_WIDTH_KEY)); return Number.isFinite(n) ? n : null } catch (e) { return null } },
  writeWidth(px) { try { if (px == null) localStorage.removeItem(PROJECT_WIDTH_KEY); else localStorage.setItem(PROJECT_WIDTH_KEY, String(Math.round(px))) } catch (e) { /* forgets */ } },
}
/* the brand carries no caret (owner 2026-10-20): the pressed wash while open is the whole sign */
/** A BOARD'S ICON, GitHub's own (owner 2026-10-20): GitHub marks a project by its layout, and so do
 *  we. Octicons `project-16` (board), `table-16`, `project-roadmap-16`, from primer/octicons@main
 *  read 2026-10-20, MIT licence; paths verbatim, filled in `currentColor`. Unknown layout: board */
const OCTICON = {
  board: ['M1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25V1.75C0 .784.784 0 1.75 0ZM1.5 1.75v12.5c0 .138.112.25.25.25h12.5a.25.25 0 0 0 .25-.25V1.75a.25.25 0 0 0-.25-.25H1.75a.25.25 0 0 0-.25.25ZM11.75 3a.75.75 0 0 1 .75.75v7.5a.75.75 0 0 1-1.5 0v-7.5a.75.75 0 0 1 .75-.75Zm-8.25.75a.75.75 0 0 1 1.5 0v5.5a.75.75 0 0 1-1.5 0ZM8 3a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 8 3Z'],
  table: ['M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25ZM6.5 6.5v8h7.75a.25.25 0 0 0 .25-.25V6.5Zm8-1.5V1.75a.25.25 0 0 0-.25-.25H6.5V5Zm-13 1.5v7.75c0 .138.112.25.25.25H5v-8ZM5 5V1.5H1.75a.25.25 0 0 0-.25.25V5Z'],
  roadmap: ['M4.75 7a.75.75 0 0 0 0 1.5h4.5a.75.75 0 0 0 0-1.5h-4.5ZM5 4.75A.75.75 0 0 1 5.75 4h5.5a.75.75 0 0 1 0 1.5h-5.5A.75.75 0 0 1 5 4.75ZM6.75 10a.75.75 0 0 0 0 1.5h4.5a.75.75 0 0 0 0-1.5h-4.5Z', 'M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v12.5A1.75 1.75 0 0 1 14.25 16H1.75A1.75 1.75 0 0 1 0 14.25Zm1.75-.25a.25.25 0 0 0-.25.25v12.5c0 .138.112.25.25.25h12.5a.25.25 0 0 0 .25-.25V1.75a.25.25 0 0 0-.25-.25Z'],
}
export function ProjectIcon({ layout = 'board', size = 16 }) {
  const d = OCTICON[layout] || OCTICON.board
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 16 16" fill="currentColor" data-octicon={layout} style={{ display: 'block', flexShrink: 0 }}>{d.map((x, i) => <path key={i} d={x} />)}</svg>
}
/** THE SIDE MENU'S PANEL, drawn alone: what `ProjectMenu` slides. `slide` is how far it has come in,
 *  0 (off the left edge) to 1 (fully in); `ProjectMenu` drives it, a still specimen may pass any
 *  value. Fills its box's height; place it at the left of a clip whose top is the header's bottom */
export function ProjectMenuPanel({ projects = [], project, onPick, onClose, slide = 1, label = 'Project boards', transition, panelRef, onKeyDown, width, resize }) {
  const M = PROJECT_MENU
  const groups = []
  for (const p of projects) { const g = p.group || ''; const at = groups.find((x) => x.name === g); if (at) at.items.push(p); else groups.push({ name: g, items: [p] }) }
  return (
    <div ref={panelRef} role="menu" aria-label={label} data-project-menu="" tabIndex={-1} onKeyDown={onKeyDown}
      style={{ outline: 'none', position: 'absolute', left: 0, top: 0, bottom: 0, display: 'flex', flexDirection: 'column', boxSizing: 'border-box', width: width || M.width, maxWidth: '86%', background: 'var(--surface-raised)', borderRight: '1px solid var(--border-strong)', boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)', transform: 'translateX(' + ((slide - 1) * 100) + '%)', transition: transition || 'none', willChange: 'transform' }}>
      <div style={{ flex: 'none', display: 'flex', alignItems: 'center', gap: 8, height: M.head, boxSizing: 'border-box', padding: '0 10px 0 20px', borderBottom: '1px solid var(--border-rule)' }}>
        <span style={{ fontSize: 15, fontWeight: 600, color: 'var(--text-1)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis', minWidth: 0 }}>{label}</span>
        <span style={{ fontSize: 13, fontWeight: 500, color: 'var(--text-3)', fontVariantNumeric: 'tabular-nums' }}>{projects.length}</span>
        {onClose ? <PanelClose onClose={onClose} /> : <span style={{ marginLeft: 'auto' }}></span>}
      </div>
      <div style={{ flex: 1, minHeight: 0, overflowY: 'auto', padding: '8px 10px 14px', display: 'flex', flexDirection: 'column', gap: 2 }}>
        {!projects.length ? <p style={{ margin: 0, padding: '14px 10px', fontSize: 13, color: 'var(--text-3)' }}>No project boards to show yet.</p> : null}
        {groups.map((g) => (
          <React.Fragment key={g.name || '-'}>
            {g.name ? <div role="presentation" style={{ padding: '12px 10px 6px', fontSize: 12, fontWeight: 600, color: 'var(--text-3)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{g.name}</div> : null}
            {g.items.map((p) => <ProjectRow key={p.key} p={p} on={p.key === project} onPick={() => onPick && onPick(p.key)} />)}
          </React.Fragment>
        ))}
      </div>
      {resize ? <PaneDivider label="resize the project menu" {...resize} style={{ position: 'absolute', top: 0, bottom: 0, right: -PANE_HALF, zIndex: 1 }} /> : null}
    </div>
  )
}
const PANE_HALF = 7
function PanelClose({ onClose }) {
  const [lit, setLit] = React.useState(false)
  return (
    <button type="button" aria-label="Close" title="Close" tabIndex={-1} onClick={onClose}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)}
      style={{ marginLeft: 'auto', width: 32, height: 32, display: 'flex', alignItems: 'center', justifyContent: 'center', border: 0, borderRadius: 8, background: lit ? 'var(--surface-hover)' : 'transparent', color: lit ? 'var(--text-1)' : 'var(--text-3)', cursor: 'pointer', transition: 'var(--transition-wash)' }}>
      <CloseMark size={11} />
    </button>
  )
}
function ProjectRow({ p, on, onPick }) {
  const [lit, setLit] = React.useState(false)
  /* keyboard focus draws a moss ring: the ticked row's pressed fill and `outline: none` left focus
     on it invisible. Pointer focus draws none (`:focus-visible` decides) */
  const [ring, setRing] = React.useState(false)
  /* a tooltip ONLY when the name or its line is cut (owner 2026-10-20): measured on pointer entry */
  const nameCut = useClipped(p.name), detailCut = useClipped(p.detail)
  return (
    <button type="button" role="menuitemradio" aria-checked={on} title={nameCut.title || detailCut.title} onClick={onPick}
      onPointerEnter={() => { nameCut.onPointerEnter(); detailCut.onPointerEnter() }}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)}
      onFocus={(e) => { setLit(true); setRing(!!(e.currentTarget.matches && e.currentTarget.matches(':focus-visible'))) }} onBlur={() => { setLit(false); setRing(false) }}
      style={{ display: 'flex', alignItems: 'center', gap: 12, width: '100%', minHeight: PROJECT_MENU.row, boxSizing: 'border-box', textAlign: 'left', border: 0, borderRadius: 10, padding: '6px 12px 6px 8px', background: on ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', cursor: 'pointer', outline: 'none', boxShadow: ring ? 'inset 0 0 0 2px var(--accent-primary)' : lit && !on ? 'inset 0 0 0 1px var(--border-rule)' : 'none', transition: 'var(--transition-wash-tracking)' }}>
      <span aria-hidden="true" style={{ flex: 'none', width: PROJECT_MENU.tile, height: PROJECT_MENU.tile, borderRadius: 8, display: 'flex', alignItems: 'center', justifyContent: 'center', background: on ? 'var(--accent-primary-wash)' : 'var(--surface-sunken)', color: on ? 'var(--accent-primary-ink)' : 'var(--text-2)', boxShadow: on ? 'none' : 'inset 0 0 0 1px var(--border-rule)', fontSize: 14, fontWeight: 700 }}>{p.mark || <ProjectIcon layout={p.layout} />}</span>
      <span style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column', gap: 2 }}>
        <span ref={nameCut.ref} style={{ fontSize: 14, fontWeight: on ? 600 : 500, color: 'var(--text-1)', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{p.name}</span>
        {p.detail || p.open != null ? (
          <span style={{ display: 'flex', minWidth: 0, fontSize: 12, color: 'var(--text-3)', whiteSpace: 'nowrap' }}>
            {p.detail ? <span ref={detailCut.ref} style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{p.detail}</span> : null}
            {p.open != null ? <span style={{ flex: 'none', fontVariantNumeric: 'tabular-nums' }}>{p.detail ? <span aria-hidden="true" style={{ padding: '0 5px' }}>·</span> : null}{p.open + ' open'}</span> : null}
          </span>
        ) : null}
      </span>
      <span aria-hidden="true" style={{ flex: 'none', width: 14, display: 'flex', justifyContent: 'center', color: 'var(--accent-primary)' }}>{on ? <Check /> : null}</span>
    </button>
  )
}
/** the brand button and its sliding menu, for the app header's top left. THE BRAND SAYS THE SHOWN
 *  BOARD (owner 2026-10-20): its words are the shown project's `name`; `name` (the app's name) is
 *  only the fallback while no project is known. NO WIDTH CAP of its own (owner 2026-10-20: a fixed
 *  360 cut names with room to spare): it takes the header's free width and is cut with an ellipsis,
 *  a tooltip only when cut, only once the header is actually full. The board's own title row no longer repeats it (`BoardFrame` `title` is optional) */
export function ProjectMenu({ projects = [], project, onProject, name = 'Knowledge Network Code', mark, label = 'Project boards' }) {
  const M = PROJECT_MENU
  const root = React.useRef(null), trigger = React.useRef(null), panel = React.useRef(null)
  const [open, setOpen] = React.useState(false)
  /* mounted while open AND while sliding out; `out` is where the panel is drawn now */
  const [mounted, setMounted] = React.useState(false)
  const [out, setOut] = React.useState(false)
  const [box, setBox] = React.useState(null)
  const [lit, setLit] = React.useState(false)
  /* how it was opened decides where focus lands: from the keyboard, on the ticked row (its ring
     shows); from a pointer, on the panel itself, so no ring appears on a row nobody chose. ↓ then
     enters the rows */
  const byKey = React.useRef(false)
  const shown = projects.some((p) => p.key === project) ? project : projects[0] && projects[0].key
  const current = projects.find((p) => p.key === shown)
  /* the side menu's room: below the header, across the app shell (`data-app-shell`, else the window),
     as offsets from the brand's own box. The clip is ABSOLUTE inside that box, so it moves with the
     page in the same frame: a fixed clip re-measured on scroll trailed it by a frame and jiggled */
  const measure = React.useCallback(() => {
    const r = root.current
    if (!r) return
    const head = r.closest('[data-app-header]') || r.parentElement, shell = r.closest('[data-app-shell]')
    const me = r.getBoundingClientRect(), hb = head.getBoundingClientRect().bottom
    const s = shell ? shell.getBoundingClientRect() : { left: 0, width: document.documentElement.clientWidth, bottom: window.innerHeight }
    setBox({ left: s.left - me.left, top: hb - me.top, width: s.width, height: Math.max(0, s.bottom - hb) })
  }, [])
  React.useEffect(() => {
    if (!mounted) return
    window.addEventListener('resize', measure)
    return () => window.removeEventListener('resize', measure)
  }, [mounted, measure])
  React.useLayoutEffect(() => {
    if (open) {
      measure()
      setMounted(true)
      /* two frames: the first paints it hidden, the second starts the slide from there */
      let f2 = 0
      const f1 = requestAnimationFrame(() => { f2 = requestAnimationFrame(() => setOut(true)) })
      return () => { cancelAnimationFrame(f1); cancelAnimationFrame(f2) }
    }
    setOut(false)
  }, [open])
  /* unmount once the slide back has ended; a timer too, as a transition can be skipped */
  React.useEffect(() => {
    if (open || !mounted) return
    const p = panel.current
    /* only the PANEL'S OWN slide ends it: a row's or a button's hover wash ending inside it bubbles a
       transitionend too, and unmounted the menu mid-slide */
    const done = (e) => { if (!e || (e.target === p && e.propertyName === 'transform')) setMounted(false) }
    const ms = p ? parseFloat(getComputedStyle(p).transitionDuration) * 1000 || 0 : 0
    const t = setTimeout(() => done(), ms + 60)
    if (p) p.addEventListener('transitionend', done)
    return () => { clearTimeout(t); if (p) p.removeEventListener('transitionend', done) }
  }, [open, mounted])
  const close = (refocus) => { setOpen(false); if (refocus && trigger.current) trigger.current.focus() }
  React.useEffect(() => {
    if (!open) return
    const down = (e) => { if (root.current && !root.current.contains(e.target)) setOpen(false) }
    const key = (e) => {
      if (e.key === 'Escape') { e.preventDefault(); close(true) }
      else if (e.key === 'Tab' && panel.current && panel.current.contains(document.activeElement)) setOpen(false)
    }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  /* focus goes in once the panel exists, without scrolling anything */
  React.useEffect(() => {
    if (!open || !mounted || !panel.current) return
    const first = byKey.current ? (panel.current.querySelector('[aria-checked="true"]') || panel.current.querySelector('[role="menuitemradio"]')) : null
    ;(first || panel.current).focus({ preventScroll: true })
  }, [open, mounted])
  const moveIn = (e) => {
    if (e.defaultPrevented) return
    const rows = Array.from(panel.current.querySelectorAll('[role="menuitemradio"]'))
    const i = rows.indexOf(document.activeElement)
    let n = -1
    if (e.key === 'ArrowDown') n = (i + 1) % rows.length
    else if (e.key === 'ArrowUp') n = i < 0 ? rows.length - 1 : (i - 1 + rows.length) % rows.length
    else if (e.key === 'Home') n = 0
    else if (e.key === 'End') n = rows.length - 1
    if (n < 0 || !rows[n]) return
    e.preventDefault(); rows[n].focus()
  }
  /* the width: `chosen` is what the person dragged to (stored); the drawn width is it clamped to
     this shell, every render, so a narrow moment never rewrites their choice */
  const [chosen, setChosen] = React.useState(() => ProjectStore.readWidth() ?? M.width)
  const [drag, setDrag] = React.useState(null)
  const span = (v) => Math.min(M.maxWidth, Math.max(M.minWidth, v))
  const cap = box ? Math.max(M.minWidth, Math.floor(box.width * 0.86)) : M.maxWidth
  const drawn = Math.min(cap, span(drag != null ? drag : chosen))
  const resize = {
    onDrag: (d) => setDrag(span(Math.min(cap, span(chosen)) + d)),
    onDragEnd: (d) => { if (d !== 0) { const v = span(Math.min(cap, span(chosen)) + d); setChosen(v); ProjectStore.writeWidth(v) } setDrag(null) },
    onReset: () => { setChosen(M.width); setDrag(null); ProjectStore.writeWidth(null) },
    now: drawn, min: M.minWidth, max: Math.min(cap, M.maxWidth),
  }
  /* EVERY pick reaches the host, the shown board's too (owner 2026-10-26): off the board (Settings),
     picking the board you are on is the way back to it */
  const pick = (key) => { close(true); if (onProject) onProject(key) }
  const slideIn = 'transform var(' + M.enter + ') var(' + M.enterEase + ')'
  const slideOut = 'transform var(' + M.leave + ') var(' + M.leaveEase + ')'
  const fadeIn = 'opacity var(' + M.enter + ') var(' + M.enterEase + ')'
  const fadeOut = 'opacity var(' + M.leave + ') var(' + M.leaveEase + ')'
  const tip = current ? 'Showing ' + current.name + '. Switch project board' : 'Switch project board'
  const words = current ? current.name : name
  const brandCut = useClipped(words)
  return (
    <div ref={root} data-project-menu-root="" style={{ position: 'relative', flex: '0 1 auto', minWidth: 0, display: 'flex', alignItems: 'center' }}>
      <button ref={trigger} type="button" title={brandCut.title} onPointerEnter={brandCut.onPointerEnter} aria-label={tip} aria-haspopup="menu" aria-expanded={open}
        onPointerDown={() => { byKey.current = false }} onClick={(e) => { if (e.detail === 0) byKey.current = true; setOpen((o) => !o) }}
        onKeyDown={(e) => { if (e.key === 'ArrowDown' && !open) { e.preventDefault(); byKey.current = true; setOpen(true) } }}
        onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
        style={{ display: 'flex', alignItems: 'center', gap: 9, minWidth: 0, boxSizing: 'border-box', height: M.trigger, margin: '0 -8px', padding: '0 8px', border: 0, borderRadius: 10, background: open ? 'var(--surface-press)' : lit ? 'var(--surface-hover)' : 'transparent', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 14, fontWeight: 600, cursor: 'pointer', whiteSpace: 'nowrap', transition: 'var(--transition-wash)' }}>
        {current ? <span aria-hidden="true" style={{ display: 'flex', color: 'var(--accent-primary)' }}><ProjectIcon layout={current.layout} /></span> : (mark || <span aria-hidden="true" style={{ width: 16, height: 16, borderRadius: 4, border: '2px solid var(--accent-primary)', boxSizing: 'border-box' }}></span>)}
        <span ref={brandCut.ref} style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{words}</span>
      </button>
      {mounted && box ? (
        <div data-project-menu-clip="" style={{ position: 'absolute', left: box.left, top: box.top, width: box.width, height: box.height, zIndex: 7, overflow: 'hidden', pointerEvents: out ? 'auto' : 'none' }}>
          <div aria-hidden="true" data-project-menu-scrim="" onMouseDown={() => close(false)}
            style={{ position: 'absolute', inset: 0, background: 'var(--scrim)', opacity: out ? M.scrim : 0, transition: out ? fadeIn : fadeOut }}></div>
          <ProjectMenuPanel panelRef={panel} projects={projects} project={shown} onPick={pick} onClose={() => close(true)} width={drawn} resize={resize} slide={out ? 1 : 0} label={label} transition={out ? slideIn : slideOut} onKeyDown={moveIn} />
        </div>
      ) : null}
    </div>
  )
}

export const COLUMN_GLASS = { fill: 'color-mix(in srgb, var(--surface-sunken) 74%, transparent)', blur: 'blur(10px) saturate(1.1)' }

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
export function RefreshButton({ busy = false, onClick, title = 'Read the board from GitHub again', updated }) {
  const [lit, setLit] = React.useState(false)
  const button = (
    <button type="button" onClick={onClick} disabled={busy} title={title} aria-busy={busy || undefined}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'inline-flex', alignItems: 'center', gap: 7, boxSizing: 'border-box', minHeight: 32, padding: '6px 12px', borderRadius: 'var(--radius-md)', border: '1px solid ' + (lit && !busy ? 'var(--border-strong)' : 'var(--border-rule)'), background: lit && !busy ? 'var(--surface-hover-raised)' : 'var(--surface-raised)', color: 'var(--text-1)', fontFamily: 'var(--font-ui)', fontSize: 13, fontWeight: 500, cursor: busy ? 'default' : 'pointer', whiteSpace: 'nowrap' }}>
      <span style={{ width: 14, height: 14, display: 'flex', alignItems: 'center', justifyContent: 'center', color: 'var(--text-2)' }}>{busy ? <Spinner size={13} /> : <RefreshMark />}</span>
      Refresh
    </button>
  )
  /* when the board was read, quiet, just before the button it answers to (owner 2026-10-20) */
  if (!updated) return button
  return (
    <span data-refresh-updated="" style={{ display: 'inline-flex', alignItems: 'center', gap: 10 }}>
      <span style={{ fontSize: 12.5, color: 'var(--text-3)', fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap', userSelect: 'text', WebkitUserSelect: 'text' }}>{busy ? 'reading…' : 'updated ' + updated}</span>
      {button}
    </span>
  )
}

/** a column's count: the number, or "3 of 12" while a filter is on. The same pill as the bell
 *  list's count (owner 2026-10-05: the mono figure sat off-centre): UI font, flex-centred, figures
 *  dropped onto the centre by `DIGIT_DROP`. */
export function ColumnCount({ count, matches }) {
  const text = matches == null ? String(count) : matches + ' of ' + count
  return <span data-column-count="" style={{ flex: 'none', boxSizing: 'border-box', minWidth: 20, height: 18, padding: '0 6px', paddingTop: DIGIT_DROP, borderRadius: 9, background: 'var(--surface-sunken-2)', color: 'var(--text-2)', fontFamily: 'var(--font-ui)', fontSize: 11, fontWeight: 600, lineHeight: 1, whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>{text}</span>
}

/** WHAT A COLUMN CAN BE SORTED BY (owner 2026-10-12). A sort is a TEMPORARY VIEW in the app,
 *  remembered on this computer and never written to GitHub. No sort (`'own'`) is GitHub's order and
 *  the default; it is NOT a choice row (owner 2026-10-12): while sorted, the menu's last row
 *  "clear sort" clears it. `created`: by when the card was made on GitHub, the card's `createdAt`
 *  (owner 2026-10-12, replacing "issue number": numbers count from #1 in each repository, so they
 *  mix up a board spanning several, and a draft has none; a creation time is right for both). `updated`: most recently updated on GitHub
 *  first, by the card's `updatedAt` (a card without one goes last).
 *  BOTH WAYS (owner 2026-10-12): picking the sort that is already on flips it. A sort value is the
 *  key, newest first (`'created'`), or the key and `:asc`, oldest first (`'created:asc'`); `down` and
 *  `up` are the two directions in words. The first pick is always newest first, CHOSEN. `own` has
 *  no direction. A card with no value still goes last either way. */
export const COLUMN_SORTS = [
  { key: 'created', label: 'created', down: 'newest first', up: 'oldest first' },
  { key: 'updated', label: 'last updated', down: 'most recent first', up: 'least recent first' },
]
/* `own` is no sort: GitHub's order. It is not a menu row (owner 2026-10-12): "clear sort", the menu's last row while sorted, returns to it */
const OWN = { key: 'own' }
const sortOf = (key) => COLUMN_SORTS.find((s) => s.key === key) || OWN
/** a sort value read apart: `{ key, asc }`. Unknown keys read as `own` */
export function ParseColumnSort(sort) {
  const [k, d] = String(sort || 'own').split(':')
  const s = sortOf(k)
  return { key: s.key, asc: s.key !== 'own' && d === 'asc' }
}
/** the value a pick of `key` gives while `sort` is on: the same key flips, another starts newest first */
export function NextColumnSort(sort, key) {
  const cur = ParseColumnSort(sort)
  if (key === 'own') return 'own'
  if (key !== cur.key) return key
  return cur.asc ? key : key + ':asc'
}

/** THE SORT, as code: a NEW array of the column's cards in `sort` order; `cards` is never touched.
 *  Stable, so equal cards keep GitHub's order. Pass the cards in GitHub's order every time. Each
 *  card needs `createdAt` (for `created`) and `updatedAt` (for `updated`), GitHub's ISO times or ms. */
export function SortColumnCards(cards, sort) {
  const list = (cards || []).slice()
  const { key, asc } = ParseColumnSort(sort)
  if (key === 'own' || list.length < 2) return list
  const time = (f) => (c) => { const t = c && c[f] != null ? new Date(c[f]).getTime() : NaN; return isNaN(t) ? null : t }
  const v = key === 'created' ? time('createdAt') : key === 'updated' ? time('updatedAt') : null
  if (!v) return list
  return list.map((c, i) => ({ c, i, k: v(c) })).sort((a, b) => (a.k == null) - (b.k == null) || (a.k == null ? 0 : asc ? a.k - b.k : b.k - a.k) || a.i - b.i).map((x) => x.c)
}

/** A COLUMN'S SORT IS REMEMBERED (owner 2026-10-12), on this computer, per board and column:
 *  `read(board)` gives `{ [columnKey]: sortKey }`, `write(board, map)` keeps it. `board` is any
 *  stable id the host has (the project's node id). A sort key this build does not know reads as
 *  `own`. localStorage; a browser that refuses it just forgets. */
export const COLUMN_SORT_STORE_KEY = 'kn-code.column-sort.'
export const ColumnSortStore = {
  read(board) {
    try { const m = JSON.parse(localStorage.getItem(COLUMN_SORT_STORE_KEY + board) || '{}'); const out = {}; for (const k in m) { const p = ParseColumnSort(m[k]); if (p.key !== 'own') out[k] = p.asc ? p.key + ':asc' : p.key } return out } catch (e) { return {} }
  },
  write(board, map) {
    try { const out = {}; for (const k in map || {}) if (map[k] && map[k] !== 'own') out[k] = map[k]; localStorage.setItem(COLUMN_SORT_STORE_KEY + board, JSON.stringify(out)) } catch (e) { /* forgets */ }
  },
}

/** the sort button's numbers. CHOSEN: `button` 24 (the small pill's height, inside the 40px
 *  title), `menu` 216 (the menu's width only outside a column: in one it takes the cards' width),
 *  `drop` 4 (the menu's air under the column title) */
export const COLUMN_SORT_METRICS = { button: 24, menu: 216, drop: 4 }

/** THE SORT BUTTON in a column's title, just before its count (owner 2026-10-12): the bell list's
 *  sort mark, no words, so the title never changes width. While sorted, its menu ends with "clear
 *  sort" (`SortClear`, owner 2026-10-12, option B). Quiet at rest (`--text-3`), `--text-1`
 *  under the pointer; while a sort is on it takes the pill's ON state (moss ring, wash, ink) and its
 *  tooltip names the sort. Opens a menu of `COLUMN_SORTS`, the current one ticked (none while
 *  unsorted); a pick closes it and focus returns to the button. Focus moves into the menu on open
 *  (the ticked row, else the first); ↑ ↓ move, Tab closes it and moves on. Esc closes it alone
 *  (preventDefault: the board's Esc must not also shrink the grown card). */
export function ColumnSortButton({ sort = 'own', onSort, column }) {
  const [open, setOpen] = React.useState(false)
  const [lit, setLit] = React.useState(false)
  const box = React.useRef(null)
  const p = ParseColumnSort(sort)
  const cur = sortOf(p.key)
  const on = cur.key !== 'own'
  const way = on ? (p.asc ? cur.up : cur.down) : ''
  const trigger = React.useRef(null)
  /* close, and give focus back to the button: a picked row unmounts with the menu, and focus on a
     removed element falls to the page */
  const close = () => { setOpen(false); if (trigger.current) trigger.current.focus() }
  React.useEffect(() => {
    if (!open) return
    const down = (e) => { if (box.current && !box.current.contains(e.target)) setOpen(false) }
    const key = (e) => {
      if (e.key === 'Escape') { e.preventDefault(); close() }
      /* Tab leaves the menu and closes it; the focus moves on as Tab would */
      else if (e.key === 'Tab' && box.current && box.current.contains(document.activeElement)) setOpen(false)
    }
    document.addEventListener('mousedown', down)
    document.addEventListener('keydown', key)
    const first = box.current && (box.current.querySelector('[role="menuitemradio"][aria-checked="true"]') || box.current.querySelector('[role="menuitemradio"]'))
    if (first) first.focus({ preventScroll: true })
    return () => { document.removeEventListener('mousedown', down); document.removeEventListener('keydown', key) }
  }, [open])
  /* THE MENU LIES OVER THE CARDS' OWN COLUMN (owner 2026-10-12: anchored to the small button it hung
     a few px off the card edges, so a sliver of the card under it showed beside it and the two read
     as one muddle). Measured on open: the menu takes the cards' left edge and width exactly, and
     starts `COLUMN_SORT_METRICS.drop` under the title. Outside a column it falls back to the button */
  const [place, setPlace] = React.useState(null)
  React.useLayoutEffect(() => {
    if (!open) { setPlace(null); return }
    const el = box.current, sec = el && el.closest('section'), well = sec && sec.querySelector('[data-column-scroll]')
    if (!well) return
    const b = el.getBoundingClientRect(), w = well.getBoundingClientRect(), st = getComputedStyle(well)
    const left = w.left + well.clientLeft + parseFloat(st.paddingLeft), width = well.clientWidth - parseFloat(st.paddingLeft) - parseFloat(st.paddingRight)
    setPlace({ left: left - b.left, width, top: sec.getBoundingClientRect().top + BOARD_METRICS.head + COLUMN_SORT_METRICS.drop - b.top })
  }, [open])
  const tip = on ? 'Sorted by ' + cur.label + ', ' + way + '. Only your view: GitHub’s order is unchanged.' : 'Sort ' + (column ? column : 'this column')
  const clearTip = 'Clear the sort'
  const moveIn = (e) => {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return
    e.preventDefault()
    const rows = Array.from(box.current.querySelectorAll('[role="menuitemradio"], [role="menuitem"]'))
    const i = rows.indexOf(document.activeElement)
    const n = rows[(i + (e.key === 'ArrowDown' ? 1 : -1) + rows.length) % rows.length]
    n && n.focus()
  }
  return (
    <div ref={box} data-column-sort="" style={{ position: 'relative', flex: 'none', display: 'flex', alignItems: 'center' }}>
      <button ref={trigger} type="button" title={tip} aria-label={tip} aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen((o) => !o)}
        onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
        style={{ boxSizing: 'border-box', width: COLUMN_SORT_METRICS.button, height: COLUMN_SORT_METRICS.button, padding: 0, borderRadius: 999, display: 'flex', alignItems: 'center', justifyContent: 'center', border: '1px solid ' + (on ? 'var(--moss-400)' : 'transparent'), background: on ? 'var(--accent-primary-wash)' : lit || open ? 'var(--surface-hover)' : 'transparent', color: on ? 'var(--accent-primary-ink)' : lit || open ? 'var(--text-1)' : 'var(--text-3)', cursor: 'pointer', transition: 'var(--transition-wash)' }}>
        <SortMark newest={!p.asc} />
      </button>
      {open ? (
        <div role="menu" aria-label={'Sort ' + (column || 'this column')} onKeyDown={moveIn} style={{ position: 'absolute', ...(place ? { top: place.top, left: place.left, width: place.width } : { top: 'calc(100% + 6px)', right: 0, width: COLUMN_SORT_METRICS.menu }), zIndex: 6, boxSizing: 'border-box', padding: 4, background: 'var(--surface-raised)', border: '1px solid var(--border-strong)', borderRadius: 12, boxShadow: 'var(--lift-3)', fontFamily: 'var(--font-ui)' }}>
          {COLUMN_SORTS.map((s) => <SortRow key={s.key} s={s} on={s.key === cur.key} asc={s.key === cur.key && p.asc} onPick={() => { close(); onSort && onSort(NextColumnSort(sort, s.key)) }} />)}
          {on ? <SortClear title={clearTip} onClear={() => { close(); onSort && onSort('own') }} /> : null}
        </div>
      ) : null}
    </div>
  )
}
/* THE CLEAR-SORT MARK (owner 2026-10-12). Drawn as the sort mark with a cross where its arrow
   is (owner 2026-10-12: "the same icon but with an x"), so it reads as "no sort" and never as
   closing the column. The lines are quiet like the mark at rest; the cross is red, berry-600 (owner
   2026-10-12), so the clear reads at a glance */
export function SortClearMark() {
  return (
    <svg aria-hidden="true" width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.4" strokeLinecap="round" strokeLinejoin="round" style={{ display: 'block' }}>
      <path d="M1.5 3h5M1.5 6h3.6M1.5 9h2.2" />
      <path d="M7.6 6.6l3 3M10.6 6.6l-3 3" stroke="var(--berry-600)" />
    </svg>
  )
}
/* "CLEAR SORT", THE MENU'S LAST ROW (owner 2026-10-12, option B of ideas/kn-code-sort-clear-rig.html),
   shown only while the column is sorted, under a hairline, the way the filter menus end with "clear
   labels". Laid on the sort rows' own grid: `SortClearMark` in their 14px dot column, so "clear sort"
   starts where the sort names above it start (owner 2026-10-12). One line, no hint. Focus goes back
   to the sort button after it */
function SortClear({ title, onClear }) {
  const [lit, setLit] = React.useState(false)
  return (
    <button type="button" role="menuitem" data-column-sort-clear="" title={title} onClick={onClear}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', columnGap: 8, alignItems: 'center', width: '100%', boxSizing: 'border-box', marginTop: 4, textAlign: 'left', border: 0, borderTop: '1px solid var(--border-hair)', borderRadius: '0 0 7px 7px', padding: '8px 8px 7px', background: lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', fontSize: 12.5, color: 'var(--text-1)', cursor: 'pointer', outline: 'none' }}>
      <span style={{ display: 'flex', justifyContent: 'center', color: 'var(--text-3)' }}><SortClearMark /></span>
      <span>clear sort</span>
    </button>
  )
}
/* a row's second line: what it does now. The ticked row says what a pick does NEXT ("oldest first;
   pick again for newest first"), so the flip is discoverable; an unticked row says where it starts */
function SortRow({ s, on, asc, onPick }) {
  const [lit, setLit] = React.useState(false)
  const hint = on ? (asc ? s.up : s.down) + '; pick again for ' + (asc ? s.down : s.up) : s.down
  return (
    <button type="button" role="menuitemradio" aria-checked={on} onClick={onPick}
      onMouseEnter={() => setLit(true)} onMouseLeave={() => setLit(false)} onFocus={() => setLit(true)} onBlur={() => setLit(false)}
      style={{ display: 'grid', gridTemplateColumns: '14px minmax(0,1fr)', columnGap: 8, rowGap: 1, alignItems: 'baseline', width: '100%', textAlign: 'left', border: 0, borderRadius: 7, padding: '6px 8px', background: lit ? 'var(--surface-hover)' : 'transparent', font: 'inherit', cursor: 'pointer', outline: 'none' }}>
      <span aria-hidden="true" style={{ alignSelf: 'center', width: 6, height: 6, justifySelf: 'center', borderRadius: 999, background: on ? 'var(--accent-primary)' : 'transparent' }}></span>
      <span style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, fontSize: 12.5, fontWeight: on ? 600 : 400, color: 'var(--text-1)' }}>{s.label}{on ? <span style={{ color: 'var(--accent-primary-ink)' }}><SortMark newest={!asc} /></span> : null}</span>
      <span></span>
      <span style={{ fontSize: 11.5, color: 'var(--text-3)' }}>{hint}</span>
    </button>
  )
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
  /* the column's title floats over the well's top `head` px: a card is in view only below it */
  const top = w.top + BOARD_METRICS.head
  let dy = 0
  if (c.top < top + m) dy = c.top - top - m
  else if (c.bottom > w.bottom - m) dy = Math.min(c.top - top - m, c.bottom - w.bottom + m)
  if (dy) well.scrollTo({ top: well.scrollTop + dy, behavior })
  let dx = 0
  if (c.left < r.left + m) dx = c.left - r.left - m
  else if (c.right > r.right - m) dx = c.right - r.right + m
  if (dx) row.scrollTo({ left: row.scrollLeft + dx, behavior })
  return true
}

/** ONE COLUMN: its own scrolling well, and its title floating over the well's top as frosted glass
 *  (`COLUMN_GLASS`, owner 2026-10-12): a card scrolling up passes visibly under the title. No rule
 *  and no shadow (owner 2026-10-05: the hairline read as a cut; 2026-10-12: with the shadow, cards
 *  still looked sliced on a line). A short column stays short; a long one fills the board's height
 *  and scrolls inside itself. A column that FILLS the height runs to the board's bottom edge with
 *  its bottom corners square (owner 2026-10-09): a rounded foot at the edge read as the column's
 *  end. A short column keeps all four corners round. It measures itself (`data-column-full`). */
function Column({ c }) {
  const m = BOARD_METRICS
  const ref = React.useRef(null)
  const scroller = React.useRef(null)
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
  /* CARDS CENTRED IN THE COLUMN (owner 2026-10-12): the bar's 12px strip is on the right, so half of
     it goes into each side's padding: 16 and 16, the strip inside the right one. The same in every
     engine now that the bar is drawn (2026-10-14). THE TITLE ROW SPANS EXACTLY THE CARDS: the same
     16 both sides, so the name starts on the cards' left edge and the count ends on their right */
  const pl = m.well + COLUMN_BAR.hit / 2
  return (
    <section ref={ref} data-column-full={full ? '' : undefined} aria-label={typeof c.name === 'string' ? c.name : undefined} style={{ position: 'relative', width: m.column, flex: 'none', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', minHeight: 0, maxHeight: '100%', background: 'var(--surface-sunken)', borderRadius: m.radius + 'px ' + m.radius + 'px ' + foot + 'px ' + foot + 'px' }}>
      <div data-head="" data-sorted={c.sort && c.sort !== 'own' ? c.sort : undefined} style={{ position: 'absolute', top: 0, left: 0, right: 0, zIndex: 2, boxSizing: 'border-box', height: m.head, display: 'flex', alignItems: 'center', gap: 6, padding: '0 ' + pl + 'px', borderRadius: m.radius + 'px ' + m.radius + 'px 0 0', background: COLUMN_GLASS.fill, backdropFilter: COLUMN_GLASS.blur, WebkitBackdropFilter: COLUMN_GLASS.blur }}>
        <h3 style={{ margin: 0, fontSize: 13, fontWeight: 500, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', marginRight: 'auto' }}>{c.name}</h3>
        {c.onSort ? <ColumnSortButton sort={c.sort} onSort={c.onSort} column={typeof c.name === 'string' ? c.name : undefined} /> : null}
        <ColumnCount count={c.count} matches={c.matches} />
      </div>
      <div ref={scroller} data-column-scroll="" data-sb-none="" data-column={c.key == null ? c.name : c.key} style={{ flex: '0 1 auto', minHeight: 0, overflowY: 'auto', scrollPaddingTop: m.head + m.well, userSelect: 'text', WebkitUserSelect: 'text', display: 'flex', flexDirection: 'column', gap: 8, padding: (m.head + m.well) + 'px ' + pl + 'px ' + m.well + 'px ' + pl + 'px', borderRadius: m.radius + 'px ' + m.radius + 'px ' + foot + 'px ' + foot + 'px' }}>
        {c.children}
      </div>
      <ColumnBar well={scroller} />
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
 *  SIDEWAYS TOO when the board scrolls sideways (owner 2026-10-12, reversing 2026-10-06's "only up
 *  and down"): a drag that starts mostly sideways scrolls the row of columns, and a press in the gap
 *  between columns, or past the last one, drags the board sideways only. A drag picks ONE direction
 *  when it passes the slop and keeps it to the end, so an up-and-down drag that drifts never moves
 *  the board (the worry behind the 10-06 rule). It never starts a text selection there (the well is selectable for its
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
  /* the row's element, for `SidewaysBar`; `scrollRef` still receives it */
  const rowEl = React.useRef(null)
  const rowRef = React.useCallback((n) => { rowEl.current = n; if (scrollRef) scrollRef.current = n }, [scrollRef])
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
  /* DRAG THE AIR TO SCROLL (DRAG_SCROLL_SLOP): up and down scrolls the column under the press;
     sideways scrolls the row, when it scrolls. The direction is locked once the slop is passed. A
     press on a column's scrollbar, or outside the row, is left alone; the sideways bar stops its own
     presses. A press in a gap does nothing unless the row scrolls sideways. Because the press
     is prevented (so no selection starts), the two things the browser would have done on it are
     done here: an old selection is cleared, and focus leaves whatever had it. */
  const panEnd = React.useRef(null)
  React.useEffect(() => () => { if (panEnd.current) panEnd.current() }, [])
  const onPan = (e) => {
    if (e.button !== 0 || e.shiftKey || e.defaultPrevented) return
    const t = e.target && e.target.nodeType === 1 ? e.target : e.target && e.target.parentElement
    if (!t || !t.closest || t.closest(BOARD_INERT_SELECTOR)) return
    const row = rowEl.current
    if (!row || !row.contains(t)) return
    const col = t.closest('[data-board-scroll] > section')
    const well = col ? col.querySelector('[data-column-scroll]') : null
    const canX = row.scrollWidth > row.clientWidth
    if (!well && !canX) return
    /* a classic scrollbar sits past clientWidth (React's event has no offsetX, so measure) */
    if (t === well) { const r = well.getBoundingClientRect(); if (e.clientX - r.left - well.clientLeft >= well.clientWidth) return }
    e.preventDefault()
    const sel = window.getSelection && window.getSelection()
    if (sel && !sel.isCollapsed) sel.removeAllRanges()
    const had = document.activeElement
    if (had && had !== document.body && had.blur) had.blur()
    panned.current = false
    const canY = !!well && well.scrollHeight > well.clientHeight
    if (!canX && !canY) return
    const x0 = e.clientX, y0 = e.clientY, top0 = well ? well.scrollTop : 0, rowLeft0 = row.scrollLeft
    const frame = frameEl.current
    let axis = null, dx = 0, dy = 0, raf = 0
    /* one scroll write per frame: a fast mouse sends moves faster than the screen draws */
    const paint = () => { raf = 0; if (axis === 'x') row.scrollLeft = rowLeft0 - dx; else well.scrollTop = top0 - dy }
    const move = (ev) => {
      dx = ev.clientX - x0; dy = ev.clientY - y0
      if (!axis) {
        if (Math.max(Math.abs(dx), Math.abs(dy)) < DRAG_SCROLL_SLOP) return
        axis = Math.abs(dx) > Math.abs(dy) ? 'x' : 'y'
      }
      /* a drag along a way that cannot scroll moves nothing and stays a click, as before */
      if (axis === 'x' ? !canX : !canY) return
      if (!panned.current) { panned.current = true; if (frame) frame.style.cursor = 'grabbing' }
      if (!raf) raf = requestAnimationFrame(paint)
    }
    const end = () => {
      /* the last move is never dropped: a pending frame is painted now */
      if (raf) { cancelAnimationFrame(raf); paint() }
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
      {title || meta ? (
      <div data-board-title="" style={{ flex: 'none', position: 'relative', zIndex: 4, display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 14, rowGap: 10, padding: m.titleTop + 'px ' + m.pad + 'px ' + m.titleBottom + 'px' }}>
        <div style={{ display: 'flex', alignItems: 'baseline', flexWrap: 'wrap', columnGap: 14, rowGap: 2, minWidth: 0, marginRight: 'auto' }}>
          {title ? <h2 style={{ margin: 0, fontSize: 18, lineHeight: 1.3, fontWeight: 600, overflowWrap: 'anywhere', userSelect: 'text', WebkitUserSelect: 'text' }}>{title}</h2> : null}
          {meta ? <span style={{ fontSize: 13, color: 'var(--text-2)', userSelect: 'text', WebkitUserSelect: 'text' }}>{meta}</span> : null}
        </div>
        {tools ? <div style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: 6 }}>{tools}</div> : null}
      </div>
      ) : null}
      {!(title || meta) && (filters || tools) ? (
        /* ONE ROW (owner 2026-10-20): with no title or meta, the filters on the left and the tools at
           the far right end of the same row, a whole row of height given back to the columns */
        <div data-board-filters="" style={{ flex: 'none', position: 'relative', zIndex: 4, display: 'flex', flexWrap: 'wrap', alignItems: 'center', columnGap: 24, rowGap: 10, padding: m.titleTop + 'px ' + m.pad + 'px ' + m.titleBottom + 'px' }}>
          {filters ? <div style={{ flex: '1 1 auto', minWidth: 0 }}>{filters}</div> : null}
          {tools ? <div style={{ flex: 'none', marginLeft: 'auto', display: 'flex', alignItems: 'center', gap: 6 }}>{tools}</div> : null}
        </div>
      ) : null}
      {filters && (title || meta) ? <div data-board-filters="" style={{ flex: 'none', position: 'relative', zIndex: 4, padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{filters}</div> : null}
      {notice ? <div style={{ flex: 'none', userSelect: 'text', WebkitUserSelect: 'text', padding: '0 ' + m.pad + 'px ' + m.titleBottom + 'px' }}>{notice}</div> : null}
      <div ref={rowRef} data-board-scroll="" data-sb-none="" style={{ flex: 1, minHeight: 0, overflowX: 'auto', overflowY: 'hidden', display: 'flex', alignItems: 'flex-start', gap: m.gap, padding: '0 ' + m.pad + 'px ' + m.bottom + 'px' }}>
        {columns.map((c) => <Column key={c.key == null ? c.name : c.key} c={c} />)}
      </div>
      <SidewaysBar row={rowEl} />
    </div>
  )
}
