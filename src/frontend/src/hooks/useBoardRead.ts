import { useCallback, useEffect, useRef, useState } from 'react'
import { fetchBoard, type ProjectBoard } from '../api/board'
import { ApiError, messageOf } from '../api/http'
import { letGoOfRuns } from '../api/runs'

/** Refresh interval. Polling is the phase-one sync; webhooks later change the trigger, not the page. */
const REFRESH_MS = 30_000

/**
 * The board read, and the refresh loop that keeps it current.
 *
 * GitHub can't be reached: two failed reads in a row while a board is on screen bring `offline` up.
 * `onRead` is the page's seam, for the bookkeeping a good read does that is not the board itself.
 */
export function useBoardRead({
  active = true,
  project = null,
  onRead,
  onOffline,
  onMissingProject,
}: {
  active?: boolean
  /** The project shown in the header; null reads the first listed board. */
  project?: string | null
  onRead?: (board: ProjectBoard) => void
  onOffline?: (offline: boolean) => void
  /** GitHub no longer has the shown project: forget it and fall back to the first listed board. */
  onMissingProject?: () => void
} = {}) {
  // Kept with the project it was read for: a board read before a switch is never drawn after it, so
  // the header and the board cannot disagree, and no write goes out with the old board's card ids.
  const [kept, setKept] = useState<{ board: ProjectBoard; project: string | null } | null>(null)
  const read = kept !== null && kept.project === project ? kept.board : null
  const [error, setError] = useState<string | null>(null)
  const [isRefreshing, setIsRefreshing] = useState(false)
  const [offline, setOffline] = useState(false)
  const [lastReached, setLastReached] = useState<string | null>(null)
  const misses = useRef(0)
  const hadBoard = useRef(false)
  // Only the newest read may draw: an older timed refresh landing after the reload that follows an
  // archive would put the archived card back.
  const latestLoad = useRef(0)

  // The seam is read at call time, so a caller that redraws each render does not restart the loop.
  const readSeam = useRef(onRead)
  useEffect(() => {
    readSeam.current = onRead
  })

  const missingSeam = useRef(onMissingProject)
  useEffect(() => {
    missingSeam.current = onMissingProject
  })

  useEffect(() => {
    hadBoard.current = read !== null
  }, [read])

  // The last board's failure is not the new one's: a switch shows "reading" until its own answer.
  useEffect(() => {
    setError(null)
  }, [project])

  // The Runs page and the shell's notices go by the board's word. Gone, to Settings, it has none.
  useEffect(() => {
    onOffline?.(offline)
  }, [offline, onOffline])
  useEffect(() => () => onOffline?.(false), [onOffline])

  const load = useCallback(async (signal?: AbortSignal) => {
    const thisLoad = ++latestLoad.current
    const isStale = () => signal?.aborted || thisLoad !== latestLoad.current
    setIsRefreshing(true)

    try {
      const next = await fetchBoard(project, signal)
      if (isStale()) return
      // A good read ends an offline stretch at once; the last one is what "Last reached" says.
      misses.current = 0
      setOffline(false)
      setLastReached(next.fetchedAt)
      setKept({ board: next, project })
      readSeam.current?.(next)
      setError(null)
    } catch (caught) {
      if (isStale()) return
      // A stored board GitHub no longer has would fail every read; fall back to the first listed one.
      if (project !== null && caught instanceof ApiError && caught.status === 404) {
        missingSeam.current?.()
      }
      // Keep the last good board on screen: a failed refresh should not blank the page.
      setError(messageOf(caught))
      misses.current += 1
      if (hadBoard.current && misses.current >= 2) setOffline(true)
    } finally {
      if (!isStale()) setIsRefreshing(false)
    }
  }, [project])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    void letGoOfRuns().catch(() => {})

    // Out of sight it keeps reading: its reads are the only word on whether GitHub is there, and
    // the Runs page's writes go by that word.
    const timer = setInterval(() => {
      void load(controller.signal)
      // Every poll asks, and the server's own five-minute limit decides whether a pass runs.
      void letGoOfRuns().catch(() => {})
    }, REFRESH_MS)

    return () => {
      controller.abort()
      clearInterval(timer)
    }
  }, [load, active])

  return { read, error, isRefreshing, offline, lastReached, load }
}
