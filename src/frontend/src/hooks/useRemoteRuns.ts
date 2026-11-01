import { useEffect, useRef, useState } from 'react'
import type { ProjectBoard } from '../api/board'
import { fetchRemoteRuns, type RemoteRun } from '../api/runs'
import { remoteRunRepositories } from '../components/board/cardParts'

/**
 * Another computer's runs, asked for after each good board read and whenever the board is shown
 * again. A failed read keeps the last good answer, as a failed board read keeps the last board.
 */
export function useRemoteRuns(board: ProjectBoard | null, active = true) {
  const [kept, setKept] = useState<RemoteRun[]>([])
  // An older answer that lands after a newer one must not put its runs back.
  const latestRead = useRef(0)
  const fetchedAt = board?.fetchedAt ?? null
  // A board's repositories as a stable effect key, so a new array each render starts no read.
  const repositories = (board === null ? [] : remoteRunRepositories(board)).join('\n')

  useEffect(() => {
    if (!active || repositories === '') return

    const mine = ++latestRead.current
    const controller = new AbortController()

    void fetchRemoteRuns(repositories.split('\n'), controller.signal)
      .then((runs) => {
        if (mine === latestRead.current) setKept(runs)
      })
      .catch(() => {
        // The last good answer stays drawn until a later read replaces it.
      })

    return () => controller.abort()
  }, [active, fetchedAt, repositories])

  return kept
}
