import { useEffect, useState } from 'react'
import { fetchIssueBody } from '../api/board'

/**
 * The text of one card's issue, read when its card is opened, or nothing for a draft.
 *
 * Kept with the issue it came from, so a card opened next never shows the last one's text while its
 * own is on its way.
 */
export function useIssueBody(repository: string | null, number: number | null) {
  const [read, setRead] = useState<{ key: string; body: string } | null>(null)
  const [failure, setFailure] = useState<{ key: string; message: string } | null>(null)

  const key = repository !== null && number !== null ? `${repository}#${number}` : null

  useEffect(() => {
    if (repository === null || number === null || key === null) {
      return
    }

    const controller = new AbortController()

    fetchIssueBody(repository, number, controller.signal)
      .then((body) => setRead({ key, body }))
      .catch((caught) => {
        if (!controller.signal.aborted) {
          setFailure({ key, message: caught instanceof Error ? caught.message : String(caught) })
        }
      })

    return () => controller.abort()
  }, [repository, number, key])

  return {
    body: read !== null && read.key === key ? read.body : null,
    error: failure !== null && failure.key === key ? failure.message : null,
  }
}
