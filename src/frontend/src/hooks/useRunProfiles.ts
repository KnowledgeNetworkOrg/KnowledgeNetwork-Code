import { useEffect, useState } from 'react'
import { messageOf } from '../api/http'
import { fetchRunProfiles, type RunProfiles } from '../api/runProfiles'
import { useProfileChange } from './useProfileChange'

/**
 * The person's own run profiles, and with a board its team's profile names.
 *
 * It reads them again whenever a profile changes anywhere, so the menu always offers the names the
 * profile switch and the You tab have just made.
 */
export function useRunProfiles(board?: { owner: string; number: number } | null) {
  const [profiles, setProfiles] = useState<RunProfiles | null>(null)
  const [error, setError] = useState<string | null>(null)
  const change = useProfileChange()
  const owner = board?.owner ?? null
  const number = board?.number ?? null

  useEffect(() => {
    const controller = new AbortController()
    setError(null)

    fetchRunProfiles(
      owner !== null && number !== null ? { owner, number } : undefined,
      controller.signal,
    )
      .then((next) => {
        if (!controller.signal.aborted) setProfiles(next)
      })
      .catch((caught: unknown) => {
        if (!controller.signal.aborted) setError(messageOf(caught))
      })

    return () => controller.abort()
  }, [owner, number, change])

  return { profiles, error }
}
