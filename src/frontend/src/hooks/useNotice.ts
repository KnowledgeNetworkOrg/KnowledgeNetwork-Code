import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'

interface Spot {
  element: HTMLElement | null
  /** The count of the newest undo notice claimed, and of the newest of any other kind. */
  newest: { undo: number; other: number }
  /** The undo notice up now, which nothing but a newer undo notice ends. */
  live: number | null
  claim: (undo: boolean) => number
  leave: (claim: number) => void
}

/** The shell's place for floating notices. */
export const NoticeSpot = createContext<Spot>({
  element: null,
  newest: { undo: 0, other: 0 },
  live: null,
  claim: () => 0,
  leave: () => {},
})

/** What the shell provides as `NoticeSpot`, drawing into `element`. */
export function useNoticeSpot(element: HTMLElement | null): Spot {
  const count = useRef(0)
  const [newest, setNewest] = useState({ undo: 0, other: 0 })
  const [live, setLive] = useState<number | null>(null)

  const claim = useCallback((undo: boolean) => {
    const claimed = ++count.current
    setNewest((last) => (undo ? { ...last, undo: claimed } : { ...last, other: claimed }))
    if (undo) setLive(claimed)

    return claimed
  }, [])

  const leave = useCallback((claimed: number) => setLive((last) => (last === claimed ? null : last)), [])

  return useMemo(() => ({ element, newest, live, claim, leave }), [element, newest, live, claim, leave])
}

/**
 * Shows one floating notice: one at a time, the newest replacing the last (UndoNotice.d.ts).
 *
 * An undo notice holds a run until it ends, so a newer notice of another kind does not end it: that
 * one waits, drawn once the undo notice has gone. A newer undo notice ends only a notice already
 * drawn; one still waiting keeps waiting. `key` names the notice up now, or null for none; a
 * new key is a new notice. `end` is called once a newer notice takes the place, and must take this
 * one down.
 */
export function useNotice(key: number | null, end: () => void, undo = false) {
  const { element, newest, live, claim, leave } = useContext(NoticeSpot)
  const mine = useRef(0)
  const drawn = useRef(false)
  const ending = useRef(end)
  const shown = key !== null && (undo || live === null)

  useEffect(() => {
    ending.current = end
  })

  useEffect(() => {
    if (key === null) return

    const claimed = claim(undo)
    mine.current = claimed
    drawn.current = false

    return () => {
      if (undo) leave(claimed)
    }
  }, [key, undo, claim, leave])

  useEffect(() => {
    if (shown) drawn.current = true
  })

  useEffect(() => {
    if (key === null || mine.current === 0) return
    const newer = newest.undo > mine.current
    if (undo ? newer : newest.other > mine.current || (newer && drawn.current)) ending.current()
  }, [key, undo, newest])

  return { element, shown }
}
