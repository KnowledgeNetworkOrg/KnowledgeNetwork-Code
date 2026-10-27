import { CardNumber, SaveFailedNotice, UndoNotice } from '../ds/components'
import type { HeldStarts } from '../hooks/useHeldStart'
import { useNotice } from '../hooks/useNotice'

/**
 * The undo notice after ▶ run, and in its place the refusal if the server turns the start down.
 *
 * Drawn by the shell, so it floats over whichever page is showing and its clock runs out whether
 * or not the board is still on screen.
 */
export function HeldStartNotice({ starts, offline }: { starts: HeldStarts; offline: boolean }) {
  const { held, refused } = starts
  const undo = useNotice(held?.id ?? null, () => held && starts.release(held.id), true)
  const refusal = useNotice(refused?.start.id ?? null, starts.dismiss)

  return (
    <>
      {refused && refusal.shown && (
        <SaveFailedNotice
          reason={refused.message}
          onRetry={offline ? undefined : starts.retry}
          onDismiss={starts.dismiss}
        >
          Could not start <CardNumber number={refused.start.card.number} />.
        </SaveFailedNotice>
      )}

      {held && undo.shown && (
        <UndoNotice
          key={held.id}
          onUndo={() => starts.undo(held.id)}
          onExpire={() => starts.release(held.id)}
        >
          {held.choice ? (
            <>
              Started <CardNumber number={held.card.number} /> with {held.choice.writing.agent}.
            </>
          ) : (
            <>
              Started <CardNumber number={held.card.number} />.
            </>
          )}
        </UndoNotice>
      )}
    </>
  )
}
