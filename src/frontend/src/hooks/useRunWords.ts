import { useEffect, useState } from 'react'
import { fetchRunWords, type StepWords } from '../api/runs'

/**
 * One run's words — the plan and the reviews — for the page to show beside a waiting step, or
 * nothing at all while no run is waiting.
 *
 * Read once when a run starts waiting rather than polled: the words only change when a step ends,
 * and the step the page is showing is the one that is not moving. A failure to read them is
 * reported rather than thrown away, because a person may still answer a run they know.
 */
export function useRunWords(runId: string | null) {
  const [words, setWords] = useState<StepWords[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    setWords(null)
    setError(null)

    if (!runId) {
      return
    }

    const controller = new AbortController()

    fetchRunWords(runId, controller.signal)
      .then(setWords)
      .catch((caught) => {
        if (!controller.signal.aborted) {
          setError(caught instanceof Error ? caught.message : String(caught))
        }
      })

    return () => controller.abort()
  }, [runId])

  return { words, error }
}
