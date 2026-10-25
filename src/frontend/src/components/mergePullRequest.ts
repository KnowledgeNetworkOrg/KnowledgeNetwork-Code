import { mergeRun, type Run } from '../api/runs'

/** The failure title both merges show, so the board's notice and the popup's read the same. */
export const MERGE_FAILED_TITLE = 'Could not merge the pull request'

/** The notice title when the merge worked but the card could not be moved. */
export const MERGED_NOT_MOVED_TITLE = 'The pull request was merged, but its card was not moved'

// Kept here, not in either button: the grown card forgets its "merging…" when it shrinks, and the
// popup has its own busy flag, so neither can say a merge is already on its way.
const merging = new Map<string, Promise<string | null>>()

/** Whether this run's merge is already on its way, so a press asks nothing and waits on it. */
export const isMerging = (runId: string) => merging.has(runId)

/**
 * Merge the run's pull request: the one merge the grown card and the popup share.
 *
 * The ask is the caller's: the board and the popup open a `RunWarning` and call this only from its
 * confirm. A second call while that run's merge is still on its way, from either place, makes no
 * request and gets the same promise, since the server would refuse a second one as busy.
 */
export const mergePullRequest = (run: Run): Promise<string | null> => {
  const already = merging.get(run.id)
  if (already !== undefined) return already

  const pending = mergeRun(run.id)
    .then((answer) => answer.notice ?? null)
    .finally(() => merging.delete(run.id))
  merging.set(run.id, pending)
  return pending
}
