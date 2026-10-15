import React from 'react'
import { LoadingLine, Spinner } from '../chrome/Spinner.jsx'

/** WHAT AN EMPTY COLUMN SAYS (owner 2026-10-15, replacing the role words of 2026-10-04): one of a
 *  handful of lines that NAME NO COLUMN, because the user names the columns on GitHub (a column called
 *  "Ready" plays the backlog role, and said "Nothing in the backlog."). Several, so a board with
 *  three empty columns does not say the same thing three times. CHOSEN wording. THE COUNT IS ODD ON
 *  PURPOSE (derived, not chosen): React's StrictMode runs `EmptyColumn`'s pick twice in development,
 *  so the counter below steps by 2 there; with an odd count a step of 2 still visits every line and
 *  neighbours still differ (with six, development showed three lines and repeated the fourth column).
 *  Adding or removing a line: keep the count odd. */
export const EMPTY_COLUMN_LINES = [
  'Nothing here yet.',
  'No cards here.',
  'Empty for now.',
  'All clear here.',
  'Quiet here for now.',
]

/** @deprecated (owner 2026-10-15): no longer drawn; `EmptyColumn` takes a line from
 *  `EMPTY_COLUMN_LINES`. Its words named roles, and the user names the columns. */
export const EMPTY_COLUMN_WORDS = {
  backlog: 'Nothing in the backlog.',
  progress: 'Nothing running.',
  review: 'Nothing to judge.',
  done: 'Nothing done yet.',
  fallback: 'No cards here.',
}

/* the next empty column's line: starts at a random line each page load, then steps on, so empty
   columns side by side never repeat each other while there are lines left */
let emptyNext = Math.floor(Math.random() * EMPTY_COLUMN_LINES.length)

/** the empty column's height, so a drag has somewhere to land and the board's columns keep one
 *  baseline. 96, CHOSEN: about one board card. */
export const EMPTY_COLUMN_MIN = 96

/**
 * AN EMPTY COLUMN (owner 2026-10-04): one quiet line inside the well, centred, at least one card
 * tall. While a card is dragged over it, the host passes `children` (a `CardDropLine`) and it sits
 * above the words, so the column accepts the drop like any other gap.
 *
 * ITS LINE (owner 2026-10-15) is picked once, when the empty column mounts, and kept while it stays
 * empty: a re-render or a drag over it never changes it. A host that remounts its columns (a new
 * `key`) gets a new line, which is harmless. `role` is accepted and no longer read.
 */
export function EmptyColumn({ role, children }) {
  const [line] = React.useState(() => EMPTY_COLUMN_LINES[emptyNext++ % EMPTY_COLUMN_LINES.length])
  return (
    <div style={{ minHeight: EMPTY_COLUMN_MIN, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', justifyContent: 'center', alignItems: 'stretch', gap: 10, padding: '12px 8px', border: '1px dashed var(--border-hair)', borderRadius: 12, fontFamily: 'var(--font-ui)' }}>
      {children}
      <span data-empty-line="" style={{ textAlign: 'center', fontSize: 12.5, color: 'var(--text-3)' }}>{line}</span>
    </div>
  )
}

/** a board card's shape while the board is first read: the card's own size and corners, a sunken
 *  face and two bars where the number and title go. STILL, not shimmering: one `LoadingLine` above
 *  the board carries the motion, and a column of moving blocks says nothing a single line does not. */
export function CardPlaceholder({ lines = 2 }) {
  const bar = (w) => <span style={{ display: 'block', height: 9, width: w, borderRadius: 4, background: 'var(--surface-sunken-2)' }} />
  return (
    <div aria-hidden="true" style={{ boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: '11px 12px 13px', minHeight: 74, borderRadius: 12, border: '1px solid var(--border-hair)', background: 'var(--surface-raised)' }}>
      {bar('28%')}
      {Array.from({ length: lines }, (_, i) => <React.Fragment key={i}>{bar(i === lines - 1 ? '62%' : '92%')}</React.Fragment>)}
    </div>
  )
}

/**
 * THE BOARD WHILE IT IS FIRST READ (owner 2026-10-04): one `LoadingLine` ("Reading the board from
 * GitHub…") above the columns, and each column holding still `CardPlaceholder`s, so the page has its
 * final shape before the cards arrive and nothing jumps when they do. The host draws its real
 * column headers; only the cards are placeholders.
 */
export function BoardLoading({ children = 'Reading the board from GitHub…' }) {
  return <LoadingLine>{children}</LoadingLine>
}

/** A CARD WAITING FOR GITHUB (owner 2026-10-04): after a drop, the card is ALREADY where it was
 *  dropped, at full strength, with this one quiet line in place of its footer until GitHub
 *  confirms. On confirm the line goes; on failure the card goes back and `SaveFailedNotice` speaks.
 *  Never faded: a faded card reads as filtered out. */
export function SavingLine({ children = 'saving…' }) {
  return <span role="status" style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontFamily: 'var(--font-ui)', fontSize: 11.5, color: 'var(--text-3)' }}><Spinner size={11} />{children}</span>
}

/** the pieces as one object, under the file's name: the same function objects */
export const BoardStates = { EmptyColumn, CardPlaceholder, BoardLoading, SavingLine, LINES: EMPTY_COLUMN_LINES, WORDS: EMPTY_COLUMN_WORDS, MIN: EMPTY_COLUMN_MIN }
