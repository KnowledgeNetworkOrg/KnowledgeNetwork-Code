import { useEffect, useState } from 'react'
import { fetchIssueCard, type IssueCardDetail } from '../api/board'
import { messageOf } from '../api/http'

/**
 * The text of one card's issue, and the facts beside it, read when its card is opened.
 *
 * Kept with the issue it came from, so a card opened next never shows the last one's text while its
 * own is on its way.
 */
export function useIssueCard(repository: string | null, number: number | null) {
  const [read, setRead] = useState<{ key: string; card: IssueCardDetail } | null>(null)
  const [failure, setFailure] = useState<{ key: string; message: string } | null>(null)
  // Bumped to read the card again after an answer or a discard, so the thread shows any comment
  // posted since.
  const [again, setAgain] = useState(0)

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
          setFailure({ key, message: messageOf(caught) })
        }
      })

    return () => controller.abort()
  }, [repository, number, key, again])

  return {
    card: read !== null && read.key === key ? read.card : null,
    error: failure !== null && failure.key === key ? failure.message : null,
    reload: () => setAgain((count) => count + 1),
  }
}
