/* eslint-disable react-refresh/only-export-components -- the port exports the design system's words, metrics and namespace object beside the components, as its module does. */
import { Fragment, useState } from 'react'
import type { ReactNode } from 'react'
import { LoadingLine, Spinner } from './Spinner'

/** What an empty column says: one of a few lines that name no column, because the user names the
 *  columns on GitHub (a column called "Ready" plays the backlog role, and said "Nothing in the
 *  backlog."). Several, so a board with three empty columns does not say the same thing three
 *  times. The count is odd on purpose: StrictMode runs `EmptyColumn`'s pick twice in development,
 *  so the counter steps by 2 there, and only an odd count still visits every line with neighbours
 *  differing. Adding or removing a line: keep the count odd. */
export const EMPTY_COLUMN_LINES = [
  'Nothing here yet.',
  'No cards here.',
  'Empty for now.',
  'All clear here.',
  'Quiet here for now.',
]

/** @deprecated (owner 2026-10-15): no longer drawn; `EmptyColumn` takes a line from
 *  `EMPTY_COLUMN_LINES`. Its words named roles, and the user names the columns. */
export const EMPTY_COLUMN_WORDS: Record<string, string> = {
  backlog: 'Nothing in the backlog.',
  progress: 'Nothing running.',
  review: 'Nothing to judge.',
  done: 'Nothing done yet.',
  fallback: 'No cards here.',
}

/** About one board card, chosen so a drag has somewhere to land and the columns keep one baseline. */
export const EMPTY_COLUMN_MIN = 96

/* the next empty column's line: starts at a random line each page load, then steps on, so empty
   columns side by side never repeat each other while there are lines left */
let emptyNext = Math.floor(Math.random() * EMPTY_COLUMN_LINES.length)

/** An empty column. While a card is dragged over it the host passes the drop line as `children`, so the column accepts the drop like any other gap. Its line is picked once, when the column mounts, and kept while it stays empty: a re-render or a drag over it never changes it. `role` is accepted and no longer read. */
export function EmptyColumn({ children }: {
  /** @deprecated (owner 2026-10-15): no longer read */
  role?: string
  children?: ReactNode
}) {
  const [line] = useState(() => EMPTY_COLUMN_LINES[emptyNext++ % EMPTY_COLUMN_LINES.length])
  return (
    <div style={{ minHeight: EMPTY_COLUMN_MIN, boxSizing: 'border-box', display: 'flex', flexDirection: 'column', justifyContent: 'center', alignItems: 'stretch', gap: 10, padding: '12px 8px', border: '1px dashed var(--border-hair)', borderRadius: 12, fontFamily: 'var(--font-ui)' }}>
      {children}
      <span data-empty-line="" style={{ textAlign: 'center', fontSize: 12.5, color: 'var(--text-3)' }}>{line}</span>
    </div>
  )
}

/** A board card's shape while the board is first read. Still rather than shimmering: the one `LoadingLine` above the board carries the motion, and a column of moving blocks says nothing a single line does not. */
export function CardPlaceholder({ lines = 2 }: { lines?: number }) {
  const bar = (w: string) => <span style={{ display: 'block', height: 9, width: w, borderRadius: 4, background: 'var(--surface-sunken-2)' }} />
  return (
    <div aria-hidden="true" style={{ boxSizing: 'border-box', display: 'flex', flexDirection: 'column', gap: 9, padding: '11px 12px 13px', minHeight: 74, borderRadius: 12, border: '1px solid var(--border-hair)', background: 'var(--surface-raised)' }}>
      {bar('28%')}
      {Array.from({ length: lines }, (_, i) => <Fragment key={i}>{bar(i === lines - 1 ? '62%' : '92%')}</Fragment>)}
    </div>
  )
}

/** The line above the columns while the board is first read; each column holds `CardPlaceholder`s under its own header, so nothing jumps when the cards arrive. */
export function BoardLoading({ children = 'Reading the board from GitHub…' }: { children?: ReactNode }) {
  return <LoadingLine>{children}</LoadingLine>
}

/** A card waiting for GitHub to confirm a move: it is already where it was dropped, at full strength, with this line in place of its footer. Never faded: a faded card reads as filtered out. */
export function SavingLine({ children = 'saving…' }: { children?: ReactNode }) {
  return <span role="status" style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontFamily: 'var(--font-ui)', fontSize: 11.5, color: 'var(--text-3)' }}><Spinner size={11} />{children}</span>
}

export interface BoardStatesApi {
  EmptyColumn: typeof EmptyColumn
  CardPlaceholder: typeof CardPlaceholder
  BoardLoading: typeof BoardLoading
  SavingLine: typeof SavingLine
  LINES: typeof EMPTY_COLUMN_LINES
  WORDS: typeof EMPTY_COLUMN_WORDS
  MIN: typeof EMPTY_COLUMN_MIN
}
export const BoardStates: BoardStatesApi = { EmptyColumn, CardPlaceholder, BoardLoading, SavingLine, LINES: EMPTY_COLUMN_LINES, WORDS: EMPTY_COLUMN_WORDS, MIN: EMPTY_COLUMN_MIN }
