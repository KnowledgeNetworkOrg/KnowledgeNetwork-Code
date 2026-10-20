import { LoadingLine } from '../../ds/components'
import { canStartWith, useAgentChoice } from '../../hooks/useAgentChoice'
import type { RunChoice } from '../../hooks/useHeldStart'
import { RunChoices } from '../RunChoices'
import { PanelButtons } from './PanelButtons'

/**
 * Between pressing Run and the run starting: which agent and model write and fix, and which
 * review.
 *
 * The agents are asked each time the panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162).
 */
export function RunPanel({
  isAgain,
  offline,
  onCancel,
  onStart,
}: {
  isAgain: boolean
  offline: boolean
  onCancel: () => void
  onStart: (choice: RunChoice | null) => void
}) {
  const { agents, error, choice, setChoice, levels, reviewerPicked, setReviewerPicked } = useAgentChoice()

  if (agents !== null && choice !== null) {
    return (
      <>
        <RunChoices
          agents={agents}
          choice={choice}
          levels={levels}
          reviewerPicked={reviewerPicked}
          onChange={setChoice}
          onReviewerPicked={() => setReviewerPicked(true)}
        />
        <PanelButtons
          canStart={canStartWith(agents, choice)}
          isAgain={isAgain}
          offline={offline}
          onCancel={onCancel}
          onStart={() => onStart(choice)}
        />
      </>
    )
  }

  return (
    <>
      {error === null ? (
        <LoadingLine size="sm">Asking the agents which models they offer…</LoadingLine>
      ) : (
        <p className="text-xs leading-relaxed text-ink-2">
          <span className="block break-words text-danger">{error}</span>
          Could not ask the agents, so Start uses the defaults.
        </p>
      )}
      <PanelButtons
        canStart={error !== null}
        isAgain={isAgain}
        offline={offline}
        onCancel={onCancel}
        onStart={() => onStart(null)}
      />
    </>
  )
}
