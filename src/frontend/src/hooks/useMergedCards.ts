import { useCallback, useEffect, useRef, useState } from 'react'

/**
 * How long a card merged here is drawn closed before the board's own read decides again. A minute
 * is two of the board's refreshes: long enough for GitHub to close the issue the pull request names,
 * short enough that a pull request which closed nothing is not called done for long.
 */
export const MERGED_FOR_MS = 60_000

/**
 * The project items whose pull request was just merged on this machine, from the board's popup or
 * the Runs page.
 *
 * A merge clears its run away at once, and GitHub closes the issue a moment later, on its own side.
 * Drawn open in between, the card would fall back to an older run and offer to retry it. Held in
 * the shell, so a merge on either page is known to the board.
 */
export function useMergedCards() {
  const [merged, setMerged] = useState<string[]>([])
  // One timer per card: a second merge of the same card within the minute starts its minute again.
  const timers = useRef(new Map<string, ReturnType<typeof setTimeout>>())

  const add = useCallback((itemId: string) => {
    setMerged((current) => (current.includes(itemId) ? current : [...current, itemId]))

    clearTimeout(timers.current.get(itemId))
    timers.current.set(
      itemId,
      setTimeout(() => {
        timers.current.delete(itemId)
        setMerged((current) => current.filter((id) => id !== itemId))
      }, MERGED_FOR_MS),
    )
  }, [])

  useEffect(() => {
    const pending = timers.current
    return () => pending.forEach(clearTimeout)
  }, [])

  return { merged, add }
}
