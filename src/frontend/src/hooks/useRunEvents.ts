import { useEffect, useRef, useState } from 'react'
import { type RunEvent, watchRunEvents } from '../api/runEvents'

/**
 * Watches one run's live narration, or none at all when there is nothing to watch yet.
 *
 * One connection per run a tab actually has open — not one per card on the board — because
 * `runId` is only non-null while a step's transcript is expanded. Switching which step is open
 * within the same run reuses the connection; closing the last open step or switching to a
 * different run tears it down.
 *
 * De-duplicates on the event's own sequence number, because a reconnect always replays the whole
 * backlog rather than resuming precisely where a tab left off — cheap at the sizes a run produces,
 * and simpler than tracking a resume point.
 *
 * `attempts` is the run's total step attempts. A resume raises it, so the page watches again
 * after having stopped when the run ended.
 */
export function useRunEvents(runId: string | null, attempts: number) {
  const [events, setEvents] = useState<RunEvent[]>([])
  const seen = useRef<Set<number>>(new Set())

  useEffect(() => {
    setEvents([])
    seen.current = new Set()

    if (!runId) {
      return
    }

    const source = watchRunEvents(runId, (event) => {
      if (seen.current.has(event.sequence)) {
        return
      }

      seen.current.add(event.sequence)
      setEvents((current) => [...current, event])
    })

    return () => source.close()
  }, [runId, attempts])

  return events
}
