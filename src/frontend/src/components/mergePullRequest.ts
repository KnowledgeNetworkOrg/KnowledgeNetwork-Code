import { mergeRun, type Run } from '../api/runs'

/** The failure title both merges show, so the board's notice and the popup's read the same. */
export const MERGE_FAILED_TITLE = 'Could not merge the pull request'

// Kept here, not in either button: the grown card forgets its "merging…" when it shrinks, and the
// popup has its own busy flag, so neither can say a merge is already on its way.
const merging = new Map<string, Promise<void>>()

/**
 * Ask, then merge the run's pull request: the one merge the grown card and the popup share.
 *
 * Undefined when the person declines, so a cancelled confirm leaves the caller nothing to wait on;
 * a confirmed merge hands back the request's promise, for the pressed button to wait on. A press
 * while that run's merge is still on its way, from either place, asks nothing and gets the same
 * promise: the server would refuse a second request as busy.
 */
export const mergePullRequest = (run: Run): Promise<void> | undefined => {
  const already = merging.get(run.id)
  if (already !== undefined) return already

  if (!window.confirm(`Merge pull request #${run.pullRequestNumber}? This cannot be undone.`)) return undefined

  const pending = mergeRun(run.id).finally(() => merging.delete(run.id))
  merging.set(run.id, pending)
  return pending
}
