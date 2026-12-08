import { useEffect, useRef, useState } from 'react'
import type { BoardCard } from '../api/board'
import { reasonOf } from '../api/http'
import { startRun, type Run, type StartRunRequest } from '../api/runs'

/** An agent and the model, effort and compaction point it runs with. */
export interface AgentChoice {
  agent: string
  model: string
  effort: string
  /** The run's point: 0 is Auto, a positive number is tokens, and null is the harness's setting. */
  compactAt: number | null
}

/** Which of a panel's values the person changed, so a start names only those. */
export interface RunChanges {
  writing: boolean
  reviewing: boolean
  secondReviewing: boolean
  writingCompactAt: boolean
  reviewingCompactAt: boolean
  secondReviewingCompactAt: boolean
  level: boolean
}

/** What the Run panel asks: who writes and fixes, who reviews, who signs off, and how hard the review is. */
export interface RunChoice {
  writing: AgentChoice
  reviewing: AgentChoice
  secondReviewing: AgentChoice
  level: string
  /** Omitted means every value was named, which is a start that names the whole panel. */
  changed?: RunChanges
}

/**
 * What a start sends: the panel's choice, with no second reviewer at a level that has none. The
 * panel keeps the person's pick for when the level changes back; the server picks its own for a
 * start that names none, and at such a level that reviewer never runs.
 */
export type SentChoice = Omit<RunChoice, 'secondReviewing'> & {
  secondReviewing: AgentChoice | null
  /** A profile picked for this run only; absent means the profile the lookup chose. */
  profile?: string
}

/** A start the undo notice is holding: nothing is sent until it lets go, so undo costs nothing. */
export interface HeldStart {
  id: number
  card: BoardCard
  choice: SentChoice | null
}

/** A start the server refused after the notice had already said it began. */
export interface RefusedStart {
  start: HeldStart
  /** The server's own refusal sentence, or the plain cause (`reasonOf`). */
  message: string
}

/** A start that has been sent, until its run shows up in the list. */
interface SentStart {
  id: number
  itemId: string
  runId: string | null
}

/**
 * The start a held card sends. No choice means the agents could not be asked, and the server's
 * defaults are the same rule the panel would have preselected with. A value the person left alone
 * is not sent, so the server records it as the profile's or the override's.
 */
export const startRequestOf = (start: HeldStart): StartRunRequest => {
  const changed = start.choice?.changed
  const names = (what: keyof RunChanges) => changed?.[what] !== false

  return {
    repository: start.card.repository ?? '',
    cardNumber: start.card.number,
    cardTitle: start.card.title,
    cardUrl: start.card.url,
    itemId: start.card.itemId,
    boardOwner: start.card.boardOwner,
    boardNumber: start.card.boardNumber,
    startedFromStatus: start.card.status,
    ...(start.choice
      ? {
          ...(start.choice.profile ? { profile: start.choice.profile } : {}),
          ...(names('writing')
            ? {
                agent: start.choice.writing.agent,
                model: start.choice.writing.model || undefined,
                effort: start.choice.writing.effort || undefined,
              }
            : {}),
          ...(names('writingCompactAt') && start.choice.writing.compactAt !== null
            ? { compactAt: start.choice.writing.compactAt }
            : {}),
          ...(names('reviewing')
            ? {
                reviewer: start.choice.reviewing.agent,
                reviewerModel: start.choice.reviewing.model || undefined,
                reviewerEffort: start.choice.reviewing.effort || undefined,
              }
            : {}),
          ...(names('reviewingCompactAt') && start.choice.reviewing.compactAt !== null
            ? { reviewerCompactAt: start.choice.reviewing.compactAt }
            : {}),
          ...(names('secondReviewing') && start.choice.secondReviewing
            ? {
                secondReviewer: start.choice.secondReviewing.agent,
                secondReviewerModel: start.choice.secondReviewing.model || undefined,
                secondReviewerEffort: start.choice.secondReviewing.effort || undefined,
              }
            : {}),
          ...(names('secondReviewingCompactAt') &&
          start.choice.secondReviewing &&
          start.choice.secondReviewing.compactAt !== null
            ? { secondReviewerCompactAt: start.choice.secondReviewing.compactAt }
            : {}),
          ...(names('level') ? { level: start.choice.level || undefined } : {}),
        }
      : {}),
  }
}

/**
 * The start the undo notice holds, from ▶ run until the run shows up in the list.
 *
 * Kept above the pages rather than in the board, because the five seconds outlive the board: the
 * person can slide to Runs or open Settings while the notice counts. A start the board held would
 * then go early or be lost, and a refusal would land on a page nobody is looking at.
 */
export function useHeldStart(runs: Run[], onStarted: () => void) {
  const [held, setHeld] = useState<HeldStart | null>(null)
  const heldStart = useRef<HeldStart | null>(null)
  const heldCount = useRef(0)
  const [sent, setSent] = useState<SentStart[]>([])
  const [refused, setRefused] = useState<RefusedStart | null>(null)

  // A sent start stops waiting once its run is in the list. Pruned rather than filtered on each
  // render, so a run discarded later does not bring its start back.
  const [seenRuns, setSeenRuns] = useState(runs)
  if (runs !== seenRuns) {
    setSeenRuns(runs)
    setSent((all) => {
      const left = all.filter((one) => one.runId === null || !runs.some((run) => run.id === one.runId))
      return left.length === all.length ? all : left
    })
  }

  const send = async (start: HeldStart) => {
    setSent((all) => [...all, { id: start.id, itemId: start.card.itemId, runId: null }])

    try {
      const run = await startRun(startRequestOf(start))

      setSent((all) => all.map((one) => (one.id === start.id ? { ...one, runId: run.id } : one)))
      onStarted()
    } catch (caught) {
      setSent((all) => all.filter((one) => one.id !== start.id))
      setRefused({ start, message: reasonOf(caught) })
    }
  }

  // Only the start this notice holds: an expiry landing after a newer hold has nothing left to send.
  const release = (id: number) => {
    const start = heldStart.current
    if (start === null || start.id !== id) return

    heldStart.current = null
    setHeld(null)
    void send(start)
  }

  // A second start while one is held lets the first go ahead, as the undo notice's rule says.
  const hold = (card: BoardCard, choice: SentChoice | null) => {
    if (heldStart.current !== null) release(heldStart.current.id)

    const next = { id: ++heldCount.current, card, choice }
    heldStart.current = next
    setHeld(next)
  }

  const undo = (id: number) => {
    if (heldStart.current?.id !== id) return
    heldStart.current = null
    setHeld(null)
  }

  // Closing the tab inside the five seconds would drop a start the notice already announced, so
  // the browser asks first.
  useEffect(() => {
    if (held === null) return

    // returnValue as well, for the engines that ask only when it is set.
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [held])

  // Held or sent, a card is waiting to start: a second ▶ run on it would be a second run.
  const waiting = [...(held ? [held.card.itemId] : []), ...sent.map((one) => one.itemId)]

  return {
    held,
    refused,
    waiting,
    hold,
    undo,
    release,
    // Through the notice again, so trying again can still be undone.
    retry: () => refused && hold(refused.start.card, refused.start.choice),
    dismiss: () => setRefused(null),
  }
}

export type HeldStarts = ReturnType<typeof useHeldStart>
