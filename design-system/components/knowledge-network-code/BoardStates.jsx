import React from 'react'
import { LoadingLine, Spinner } from '../chrome/Spinner.jsx'

/** WHAT AN EMPTY COLUMN SAYS, by role (owner 2026-10-04). One quiet line, in words that say what the
 *  column is FOR, so an empty one reads as "nothing to do here", not "something failed to load".
 *  A role the host has not mapped gets `fallback`. */
export const EMPTY_COLUMN_WORDS = {
  backlog: 'Nothing in the backlog.',
  progress: 'Nothing running.',
  review: 'Nothing to judge.',
  done: 'Nothing done yet.',
  fallback: 'No cards here.',
}

/** the empty column's height, so a drag has somewhere to land and the board's columns keep one
 *  baseline. 96, CHOSEN: about one board card. */
export const EMPTY_COLUMN_MIN = 96

/**
 * AN EMPTY COLUMN (owner 2026-10-04): one quiet line inside the well, centred, at least one card
 * tall. While a card is dragged over it, the host passes `children` (a `CardDropLine`) and it sits
 * above the words, so the column accepts the drop like any other gap.
 */
export function EmptyColumn({ role, children }) {
  return (
    <div style={{ minHeight: EMPTY_COLUMN_MIN, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', justifyContent: 'center', alignItems: 'stretch', gap: 10, padding: '12px 8px', border: '1px dashed var(--border-hair)', borderRadius: 12, fontFamily: 'var(--font-ui)' }}>
      {children}
      <span style={{ textAlign: 'center', fontSize: 12.5, color: 'var(--text-3)' }}>{EMPTY_COLUMN_WORDS[role] || EMPTY_COLUMN_WORDS.fallback}</span>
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
export const BoardStates = { EmptyColumn, CardPlaceholder, BoardLoading, SavingLine, WORDS: EMPTY_COLUMN_WORDS, MIN: EMPTY_COLUMN_MIN }
