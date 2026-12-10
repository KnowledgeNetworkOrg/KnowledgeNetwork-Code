import { useEffect, useState } from 'react'
import { fetchRunSpend, type Run, type RunSpend } from '../api/runs'

/**
 * The viewed run's stored spend, or null while there is no run or nothing has been read yet.
 *
 * Read when the card opens and again whenever `version` changes, as the words and the judge sessions
 * are: a step that has just ended has a new row. A failed read keeps the last answer it had and is
 * never reported. What was read is kept with the run it came from, so a different run never shows
 * the last one's figures.
 */
export function useRunSpend(run: Run | undefined, version: string) {
  const [read, setRead] = useState<{ runId: string; spend: RunSpend } | null>(null)
  const runId = run?.id ?? null

  useEffect(() => {
    if (runId === null) return

    const controller = new AbortController()

    fetchRunSpend(runId, controller.signal)
      .then((spend) => {
        if (!controller.signal.aborted) setRead({ runId, spend })
      })
      .catch(() => undefined)

    return () => controller.abort()
  }, [runId, version])

  return read !== null && read.runId === runId ? read.spend : null
}
