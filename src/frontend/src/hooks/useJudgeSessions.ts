import { useEffect, useRef, useState } from 'react'
import { ended, fetchJudgeSessions, type JudgeSession, type Run } from '../api/runs'

const REFRESH_MS = 5_000
const JUST_ENDED_MS = 2 * 60_000

/**
 * The viewed run's conflict judge sessions, oldest first, or none while there is no viewed run.
 *
 * Read when the card opens and again whenever `version` changes, as the run's words are. That alone
 * is not enough: the sessions after the run finished and after it failed begin once the run has
 * ended, when nothing on the run changes any more. So while the card is open, the run has a judge,
 * and a session could still begin or end, the sessions are read again every few seconds: the run is
 * not ended, a session has no outcome yet (it may run up to its time limit), or the run ended less
 * than two minutes ago.
 *
 * A failed read, a network error or a run a merge has discarded, keeps the last list it had and is
 * never reported: the sessions are a record, and the card has its own errors to say. What was read
 * is kept with the run it came from, so a different run never shows the last one's sessions.
 */
export function useJudgeSessions(run: Run | undefined, version: string, hidden: boolean) {
  const [read, setRead] = useState<{ runId: string; sessions: JudgeSession[] } | null>(null)
  // The last list read, for the timer to see a session still without an outcome after a failure.
  const known = useRef<{ runId: string; sessions: JudgeSession[] } | null>(null)

  const runId = run?.id ?? null
  const judged = run !== undefined && run.judge !== null
  const runEnded = run !== undefined && ended(run.state)
  const finishedAt = run?.finishedAt ?? null

  useEffect(() => {
    if (runId === null) return

    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined

    const sessionRunning = () =>
      known.current?.runId === runId && known.current.sessions.some((session) => session.outcome === null)
    const justEnded = () => finishedAt !== null && Date.now() - Date.parse(finishedAt) < JUST_ENDED_MS
    const watching = () => judged && !hidden && (!runEnded || sessionRunning() || justEnded())

    const load = async () => {
      try {
        const sessions = await fetchJudgeSessions(runId, controller.signal)
        if (controller.signal.aborted) return

        known.current = { runId, sessions }
        setRead({ runId, sessions })
      } catch {
        if (controller.signal.aborted) return
      }

      if (watching()) timer = setTimeout(() => void load(), REFRESH_MS)
    }

    void load()

    return () => {
      controller.abort()
      if (timer) clearTimeout(timer)
    }
  }, [runId, version, hidden, judged, runEnded, finishedAt])

  return read !== null && read.runId === runId ? read.sessions : []
}
