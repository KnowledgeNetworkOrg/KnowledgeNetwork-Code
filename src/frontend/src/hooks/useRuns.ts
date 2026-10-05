import { useCallback, useEffect, useRef, useState } from 'react'
import { fetchRunQueue, fetchRuns, type Run, type RunQueue } from '../api/runs'

/**
 * Keeps the list of runs current, and the queue of runs waiting to start beside it.
 *
 * Polling rather than a live connection, on purpose and only for now: streaming a run's output is
 * a separate piece of work, and until it exists a run changes a handful of times in its life.
 * Every field here comes from memory in the API process, so a poll costs nothing. The queue is
 * asked for on the same beat, so the page never draws a waiting run that the list has not caught
 * up with.
 */
export function useRuns(intervalMs: number, active = true) {
  const [runs, setRuns] = useState<Run[]>([])
  const [queue, setQueue] = useState<RunQueue | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [hasLoaded, setHasLoaded] = useState(false)

  // A read never draws over a newer one already drawn: a poll sent before a run started, landing
  // after the refresh that follows the start, would take the new run off the page again. Only a
  // newer read DRAWN counts, not one merely sent, so a server slower than the poll still updates.
  const sentLoads = useRef(0)
  const drawnLoad = useRef(0)

  const load = useCallback(async (signal?: AbortSignal) => {
    const thisLoad = ++sentLoads.current

    // Claims the page for this read, unless a newer one has already drawn on it.
    const mayDraw = () => {
      if (signal?.aborted || thisLoad < drawnLoad.current) return false
      drawnLoad.current = thisLoad
      return true
    }

    try {
      const [nextRuns, nextQueue] = await Promise.all([fetchRuns(signal), fetchRunQueue(signal)])
      if (!mayDraw()) return
      setRuns(nextRuns)
      setQueue(nextQueue)
      setError(null)
      setHasLoaded(true)
    } catch (caught) {
      if (!mayDraw()) return
      // Keep whatever is on screen: a failed poll should not blank the board.
      setError(caught instanceof Error ? caught.message : String(caught))
      setHasLoaded(true)
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)

    // Both boards stay mounted so they can slide, so the one nobody is looking at stops polling.
    const timer = active
      ? setInterval(() => void load(controller.signal), intervalMs)
      : undefined

    return () => {
      controller.abort()
      if (timer) clearInterval(timer)
    }
  }, [load, intervalMs, active])

  return { runs, queue, error, hasLoaded, refresh: () => void load() }
}
