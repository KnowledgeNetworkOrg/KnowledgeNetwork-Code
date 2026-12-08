import { useState } from 'react'
import type { BoardCard } from '../../api/board'
import { LoadingLine } from '../../ds/components'
import { anyChange, canStartWith, sentChoiceOf, useAgentChoice } from '../../hooks/useAgentChoice'
import type { SentChoice } from '../../hooks/useHeldStart'
import { RunChoices } from '../RunChoices'
import { RunProfilePicker } from '../RunProfilePicker'
import { summaryOf } from '../runProfileOptions'
import { PanelButtons } from './PanelButtons'

/**
 * Between pressing Run and the run starting: which profile the run uses, with the full choices one
 * press away should the person want to change one for this run alone.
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
  const [open, setOpen] = useState(false)
  const {
    agents,
    error,
    choice,
    setChoice,
    levels,
    harnessPoints,
    defaults,
    profile,
    profileIsOwn,
    profileToSend,
    pickProfile,
    profileLoading,
    profileCleared,
    refusal,
    fallback,
    notice,
    reviewerPicked,
    setReviewerPicked,
    secondReviewerPicked,
    setSecondReviewerPicked,
  } = useAgentChoice(card)

  if (agents !== null && choice !== null) {
    return (
      <>
        <RunProfilePicker
          board={
            card.boardOwner !== null &&
            card.boardOwner !== undefined &&
            card.boardNumber !== null &&
            card.boardNumber !== undefined
              ? { owner: card.boardOwner, number: card.boardNumber }
              : null
          }
          selected={profile}
          selectedIsOwn={profileIsOwn}
          summary={summaryOf(choice)}
          changed={anyChange(choice)}
          cleared={profileCleared}
          loading={profileLoading}
          onPick={pickProfile}
        />

        {/* RunChoices draws these while it is open; with it closed they would otherwise go unsaid
            beside a one-press Start. */}
        {!open && notice && <p className="text-xs leading-relaxed text-ink-2">{notice}</p>}
        {!open && defaults?.warning && (
          <p className="text-xs leading-relaxed text-ink-2">{defaults.warning}</p>
        )}
        {!open && fallback && <p className="text-xs leading-relaxed text-ink-2">{fallback}</p>}

        <button
          type="button"
          aria-expanded={open}
          onClick={() => setOpen((shown) => !shown)}
          className="mt-1 self-start text-xs font-medium text-ink-2 hover:text-ink-1"
        >
          <span aria-hidden="true">{open ? '▾' : '▸'}</span> Change for this run
        </button>

        {open && (
          <fieldset className="mt-1 min-w-0" disabled={profileLoading}>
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
          </fieldset>
        )}

        {refusal && <p className="text-xs leading-relaxed text-danger">{refusal}</p>}
        <PanelButtons
          canStart={
            !profileLoading && refusal === null && canStartWith(agents, choice, levels)
          }
          isAgain={isAgain}
          offline={offline}
          onCancel={onCancel}
          onStart={() => onStart(sentChoiceOf(choice, levels, profileToSend))}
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
