import type { BoardCard } from '../../api/board'
import { LoadingLine } from '../../ds/components'
import { canStartWith, sentChoiceOf, useAgentChoice } from '../../hooks/useAgentChoice'
import type { SentChoice } from '../../hooks/useHeldStart'
import { RunChoices } from '../RunChoices'
import { PanelButtons } from './PanelButtons'

/**
 * Between pressing Run and the run starting: which agent and model write and fix, which review, and
 * which signs off.
 *
 * The agents are asked each time the panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162).
 */
export function RunPanel({
  card,
  isAgain,
  offline,
  onCancel,
  onStart,
}: {
  card: BoardCard
  isAgain: boolean
  offline: boolean
  onCancel: () => void
  onStart: (choice: SentChoice | null) => void
}) {
  const {
    agents,
    error,
    choice,
    setChoice,
    levels,
    harnessPoints,
    defaults,
    refusal,
    reviewerPicked,
    setReviewerPicked,
    secondReviewerPicked,
    setSecondReviewerPicked,
  } = useAgentChoice(card)

  if (agents !== null && choice !== null) {
    return (
      <>
        <RunChoices
          agents={agents}
          choice={choice}
          levels={levels}
          harnessPoints={harnessPoints}
          defaults={defaults}
          reviewerPicked={reviewerPicked}
          secondReviewerPicked={secondReviewerPicked}
          onChange={setChoice}
          onReviewerPicked={() => setReviewerPicked(true)}
          onSecondReviewerPicked={() => setSecondReviewerPicked(true)}
        />
        {refusal && <p className="text-xs leading-relaxed text-danger">{refusal}</p>}
        <PanelButtons
          canStart={refusal === null && canStartWith(agents, choice, levels)}
          isAgain={isAgain}
          offline={offline}
          onCancel={onCancel}
          onStart={() => onStart(sentChoiceOf(choice, levels))}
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
