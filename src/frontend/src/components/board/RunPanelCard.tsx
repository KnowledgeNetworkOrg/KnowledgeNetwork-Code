import { CardNumber } from '../../ds/components'
import type { BoardCard } from '../../api/board'
import type { Run } from '../../api/runs'
import type { RunChoice } from '../../hooks/useHeldStart'
import { ConfirmationText } from '../RunChoices'
import { RunPanel } from './RunPanel'

// A run moves its card on the configured board, so another board offers no start. Removed when
// runs follow their own board (#539).
export function RunStartNote() {
  return <p className="text-xs text-ink-3">Runs start from the board set in Settings.</p>
}

/** Between pressing ▶ run and the run starting, drawn where the grown card was. */
export function RunPanelCard({
  card,
  runs,
  isWaiting,
  offline,
  onCancel,
  onStart,
}: {
  card: BoardCard
  runs: Run[]
  isWaiting: boolean
  offline: boolean
  onCancel: () => void
  onStart: (choice: RunChoice | null) => void
}) {
  // A start the undo notice still holds, or one sent that has not reached the runs list, has no
  // run yet, but it becomes the second one if this panel starts again.
  const isAgain = runs.length > 0 || isWaiting

  return (
    <div
      className="rounded-xl border border-frame bg-raised p-3"
      style={{ boxShadow: '0 0 0 1px var(--border-frame), var(--lift-2)' }}
    >
      <p className="mb-2 text-xs text-ink-3">
        <span className="font-mono">
          <CardNumber number={card.number} />
        </span>{' '}
        {card.title}
      </p>

      {/*
        A card that already has a run says so above the choices, since a second run is what
        opened a competing pull request before. ▶ run is drawn here only on a card with no run,
        since every run, a cancelled one too, stays on its card, so only a start still held shows
        a warning; the opened card's sheet draws the same text for a run again, where the others
        come back: already working, an earlier pull request, failed at, and finished without one.
      */}
      {isAgain && (
        <p className="mb-1.5 text-xs leading-relaxed text-ink-2">
          <ConfirmationText runs={runs} isWaiting={isWaiting} />
        </p>
      )}

      <RunPanel isAgain={isAgain} offline={offline} onCancel={onCancel} onStart={onStart} />
    </div>
  )
}
