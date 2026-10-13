import { useEffect, useState } from 'react'
import { fetchRunWords, type StepWords } from '../api/runs'
import { messageOf } from '../api/http'

/**
 * One run's words — the plan and the reviews — for the page to show beside a waiting step, or
 * nothing at all while no run is waiting.
 *
 * Read once when a run starts waiting rather than polled: the words only change when a step ends,
 * and the step the page is showing is the one that is not moving. A page that stays on a run raises
 * `version` when what it shows moves on, and the words are read again. A failure to read them is
 * reported rather than thrown away, because a person may still answer a run they know.
 *
 * What was read is kept with the run and version it came from, so a different run never shows the
 * last one's words. A new version shows none until its own land, since the Runs page's version is
 * the gate, and a second gate must not open on the first one's words, or say a review left none
 * while its own are on their way. `keep` is for a page whose versions only add words, the popup's:
 * there the last read stays on screen until the next one lands.
 */
export function useRunWords(
  runId: string | null,
  { version = 0, keep = false }: { version?: number | string; keep?: boolean } = {},
) {
  const [read, setRead] = useState<{ runId: string; version: number | string; words: StepWords[] } | null>(
    null,
  )
  const [failure, setFailure] = useState<{ runId: string; version: number | string; message: string } | null>(
    null,
  )

  useEffect(() => {
    if (!runId) {
      setRead(null)
      setFailure(null)
      return
    }

    const controller = new AbortController()

    fetchRunWords(runId, controller.signal)
      .then((words) => {
        setRead({ runId, version, words })
        setFailure(null)
      })
      .catch((caught) => {
        if (!controller.signal.aborted) {
          setFailure({
            runId,
            version,
            message: messageOf(caught),
          })
        }
      })

    return () => controller.abort()
  }, [runId, version])

  const holds = (held: { runId: string; version: number | string }) =>
    held.runId === runId && (keep || held.version === version)

  return {
    words: read !== null && holds(read) ? read.words : null,
    error: failure !== null && holds(failure) ? failure.message : null,
  }
}
