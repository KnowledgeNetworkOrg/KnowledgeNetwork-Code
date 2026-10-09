import { useEffect, useState } from 'react'
import { fetchIssueCard, type IssueCardDetail } from '../api/board'

/**
 * The text of one card's issue, and the facts beside it, read when its card is opened.
 *
 * Kept with the issue it came from, so a card opened next never shows the last one's text while its
 * own is on its way.
 */
export function useIssueCard(repository: string | null, number: number | null) {
  const [read, setRead] = useState<{ key: string; card: IssueCardDetail } | null>(null)
  const [failure, setFailure] = useState<{ key: string; message: string } | null>(null)

  const key = repository !== null && number !== null ? `${repository}#${number}` : null

  useEffect(() => {
    if (repository === null || number === null || key === null) {
      return
    }

    const controller = new AbortController()

    fetchIssueCard(repository, number, controller.signal)
      .then((card) => setRead({ key, card }))
      .catch((caught) => {
        if (!controller.signal.aborted) {
          setFailure({ key, message: caught instanceof Error ? caught.message : String(caught) })
        }
      })

    return () => controller.abort()
  }, [repository, number, key])

  return {
    card: read !== null && read.key === key ? read.card : null,
    error: failure !== null && failure.key === key ? failure.message : null,
  }
}
