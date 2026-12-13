import { Fragment, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import {
  CARD_POPUP_INSET,
  CARD_DROP_REASONS,
  CardBody,
  CardChip,
  CardComments,
  CardLink,
  CardMeta,
  CardPopup,
  CardRunState,
  CardWhere,
  LoadingLine,
  Notice,
  PillButton,
  Pipeline,
  RunChip,
  RunPicker,
  RunWarning,
  StepDetail,
} from '../ds/components'
import { moveCard, reopenIssue, type BoardCard } from '../api/board'
import { messageOf, reasonOf } from '../api/http'
import {
  answerRun,
  canCancel,
  cancelWaitsOffline,
  cancellable,
  canDiscard,
  canRetry,
  cardHeldByOtherRun,
  discardRun,
  ended,
  fetchPullRequestRun,
  gateOf,
  retryRun,
  resumeRun,
  shownRun,
  type DecideAnswer,
  type PullRequestRun,
  type PullRequestRunStep,
  type RemoteRun,
  type Run,
} from '../api/runs'
import { anyChange, canStartWith, sentChoiceOf, useAgentChoice } from '../hooks/useAgentChoice'
import { useCardChatPane } from '../hooks/useCardChatPane'
import { useIssueCard } from '../hooks/useIssueCard'
import { useRunEvents } from '../hooks/useRunEvents'
import { useJudgeSessions } from '../hooks/useJudgeSessions'
import { useRunSpend } from '../hooks/useRunSpend'
import { useRunWords } from '../hooks/useRunWords'
import { useWorkflow } from '../hooks/useWorkflow'
import type { SentChoice } from '../hooks/useHeldStart'
import { ArchiveButton, SAVING_TITLE } from './ArchiveButton'
import { CardChat } from './CardChat'
import { JudgeSessions } from './JudgeSessions'
import { isMerging, mergePullRequest, MERGE_FAILED_TITLE, MERGED_NOT_MOVED_TITLE } from './mergePullRequest'
import { ConfirmationText, RunChoices } from './RunChoices'
import { RunProfilePicker } from './RunProfilePicker'
import { summaryOf } from './runProfileOptions'
import { cardRemoteRun, remoteRunLine } from './board/cardParts'
import { RunStartNote } from './board/RunPanelCard'
import { StepStop } from './StepStop'
import {
  ago,
  cardAnswerOf,
  chipOf,
  currentStop,
  hasItsRecord,
  heldAnswers,
  numbered,
  paintable,
  plannedStopsOf,
  positionOf,
  prCurrentStop,
  prFactsOf,
  prStopsOf,
  remoteCurrentStop,
  runWords,
  stopsOf,
  workingCopyReleased,
} from './openedCardParts'
import { defaultReviewPart, reviewPairAt, reviewPartOf, type ReviewRole } from './reviewStops'
import {
  attemptFactsOf,
  attemptLine,
  earlierAttemptsOf,
  shownAttemptOf,
  totalOf,
} from './spending'

const FOCUSABLE =
  'button:not([disabled]), input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'

const focusDialogIn = (box: HTMLElement | null) =>
  box?.querySelector<HTMLElement>('[role="dialog"]')?.focus({ preventScroll: true })

const attemptsOf = (run: Run) => run.steps.reduce((sum, step) => sum + step.attempt, 0)

// The picked stop's owner when the pull request's run is shown: it has no id of its own.
const PR_RUN = 'pull-request'

/** What a refused pause says went wrong. */
const DECIDE_REFUSED: Record<Extract<DecideAnswer, 'Pause'>, string> = {
  Pause: 'Could not pause the run',
}

// The board sits inside the shell's sliding pair, whose transform would make a fixed box fixed to
// the pair and not to the screen, so the popup is drawn on the body. It sits under the app header,
// which is not part of the board it dims; the header marks itself, so nothing else on the page is
// mistaken for it.
function useHeaderBottom() {
  const [bottom, setBottom] = useState(0)

  useLayoutEffect(() => {
    const measure = () =>
      setBottom(
        Math.max(0, document.querySelector('[data-app-header]')?.getBoundingClientRect().bottom ?? 0),
      )

    measure()
    window.addEventListener('resize', measure)
    window.addEventListener('scroll', measure, { passive: true })

    return () => {
      window.removeEventListener('resize', measure)
      window.removeEventListener('scroll', measure)
    }
  }, [])

  return bottom
}

/**
 * One stop's detail when the run is not on this computer: the pull request's run block. The block
 * carries one sentence per step and no time or cost, so only the facts it has are drawn.
 */
function PrStepDetail({
  step,
  review,
  assumptions,
}: {
  step: PullRequestRunStep
  review?: PullRequestRun['review']
  assumptions?: string[]
}) {
  const chip = chipOf(step.state)
  const delivery = step.kind === 'Land'

  return (
    <StepDetail
      name={step.name}
      state={chip.state}
      label={chip.label}
      round={step.round !== undefined && step.round > 1 ? step.round : undefined}
      facts={prFactsOf(step)}
    >
      {step.sentence && <p className="text-[13px] leading-relaxed text-ink-2">{step.sentence}</p>}

      {delivery && review?.verdict && (
        <div className="flex flex-col gap-1.5">
          <span className="text-[10.5px] font-semibold tracking-wide text-ink-3 uppercase">
            review
          </span>
          <p className="text-[13px] leading-relaxed text-ink-2">{review.verdict}</p>
        </div>
      )}

      {delivery && assumptions !== undefined && assumptions.length > 0 && (
        <div className="flex flex-col gap-1.5">
          <span className="text-[10.5px] font-semibold tracking-wide text-ink-3 uppercase">
            assumptions
          </span>
          <ul className="list-disc pl-5 text-[13px] leading-relaxed text-ink-2">
            {assumptions.map((assumption, index) => (
              <li key={index}>{assumption}</li>
            ))}
          </ul>
        </div>
      )}
    </StepDetail>
  )
}

function RemoteRunNote({ remote }: { remote: RemoteRun }) {
  const profile = remote.block?.profile?.trim()

  return (
    <p className="mb-3 text-[13px] leading-relaxed text-ink-2">
      {remoteRunLine(remote)}
      {profile ? ` Profile: ${profile}.` : ''}{' '}
      <a
        href={remote.url}
        target="_blank"
        rel="noreferrer"
        className="font-medium text-ink-accent hover:text-primary"
      >
        pull request #{remote.pullRequest}
      </a>
    </p>
  )
}

/**
 * A card opened over the board: its issue and its run as a pipeline, one stop at a time, and the
 * buttons the card's state allows.
 *
 * The board owns when it opens and what a start or a cancel means; this owns which run and which stop
 * the reader is looking at, and says what went wrong where they are looking.
 */
export function OpenedCard({
  card,
  project,
  configured,
  settingsRefusal,
  runs: storedRuns,
  remoteRun = null,
  isClosed,
  prUrl,
  isWaiting,
  hidden,
  offline,
  saving,
  stillCancelling,
  reopenTo,
  reopenRefusal,
  onShrink,
  onHold,
  onCancel,
  onChanged,
  onMerged,
  onNotice,
  onArchived,
  onChatSent,
}: {
  card: BoardCard
  /** The shown project, whose item ids the card carries. */
  project?: string | null
  /** The shown board is a listed board, so its cards offer a start. */
  configured: boolean
  /** The missing-branch sentence when this board's project has lost its picked branch, else null. */
  settingsRefusal?: string | null
  /** The card's own runs, every one of them. */
  runs: Run[]
  /** A run on another computer, drawn read-only on an open card for as long as this computer holds none of its own. */
  remoteRun?: RemoteRun | null
  isClosed: boolean
  /** A done card's pull request: the footer leaves out its own GitHub link when the two are one. */
  prUrl?: string
  isWaiting: boolean
  /**
   * While the Runs page is showing. Kept drawn, out of sight, rather than taken down: a popup taken
   * down hands focus back to a board that is out of sight too, and one put up again on the slide
   * back would hand it, when closed, to the tab that slid there.
   */
  hidden: boolean
  /** GitHub can't be reached: every button that writes to it is refused at the source. */
  offline: boolean
  /** The card's move is still on its way: a reopen or an archive now would race it. */
  saving: boolean
  /** The runs whose cancel is still finishing in the background, by id: their Cancel stays disabled. */
  stillCancelling: string[]
  /** The column a reopened card goes back to, or null when it is not sitting in a done column. */
  reopenTo: string | null
  /** Why the drag rule refuses taking this card out of Done, offline included, or null when it may go. */
  reopenRefusal: string | null
  onShrink: () => void
  onHold: (choice: SentChoice | null) => void
  onCancel: (run: Run, report: (title: string, caught: unknown) => void) => Promise<void>
  /** After a run changed; `withBoard` when the card itself may have moved or closed. */
  onChanged: (withBoard: boolean) => void
  /** After a merge: the card is drawn closed before GitHub says so. */
  onMerged: () => void
  /** A sentence about something an action did not do, shown in the board's notice. */
  onNotice?: (title: string, message: string) => void
  onArchived: (itemId: string) => Promise<void>
  /** Told which card place a chat was just begun at, so its face carries a mark. */
  onChatSent?: (key: string) => void
}) {
  const headerBottom = useHeaderBottom()
  const chatPane = useCardChatPane()
  const chatCard =
    card.repository !== null && card.number !== null
      ? { repository: card.repository, number: card.number }
      : null

  const scrim = useRef<HTMLDivElement>(null)
  const sheetBox = useRef<HTMLDivElement>(null)
  // A click only on the dim margin closes: a text selection let go over it began inside.
  const pressedOnScrim = useRef(false)

  // Back from the Runs page, the reader is where they left off, so the popup takes focus again.
  useEffect(() => {
    if (!hidden) focusDialogIn(scrim.current)
  }, [hidden])

  // A button pressed and then replaced, by a merge, a retry, a sheet closing or an answer sent, takes
  // focus with it to the page itself, where neither the popup's Esc nor its Tab reach. Whatever
  // inside the popup took it away, focus goes back to the popup.
  useEffect(() => {
    const box = scrim.current
    if (hidden || box === null) return

    const watch = new MutationObserver(() => {
      if (document.activeElement === document.body) focusDialogIn(box)
    })
    watch.observe(box, { childList: true, subtree: true })

    return () => watch.disconnect()
  }, [hidden])

  // The run this popup merged stays drawn: the server discards it at once, and asking the pull
  // request for it again would blank the popup until GitHub answers.
  const [mergedHere, setMergedHere] = useState<Run | null>(null)
  const runs =
    !isClosed || mergedHere === null || storedRuns.some((run) => run.id === mergedHere.id)
      ? storedRuns
      : [...storedRuns, mergedHere]

  const latest = shownRun(runs)

  // A done card's pull request carries its run, for when this computer has no record of it: none
  // at all, or only earlier runs that never landed. Undefined while it is being asked.
  const [prBlock, setPrBlock] = useState<PullRequestRun | null | undefined>(undefined)

  useEffect(() => {
    if (!isClosed || card.repository === null || card.number === null) {
      setPrBlock(null)
      return
    }

    let live = true
    setPrBlock(undefined)

    fetchPullRequestRun(card.repository, card.number)
      .then((block) => {
        if (live) setPrBlock(block === null ? null : paintable(block))
      })
      .catch(() => {
        if (live) setPrBlock(null)
      })

    return () => {
      live = false
    }
  }, [isClosed, card.repository, card.number])

  const prRun = prBlock && !hasItsRecord(runs, prBlock) ? prBlock : null
  // Until the answer comes a done card draws no run the reader did not pick, so the answer never
  // moves them off a stop: even a finished run here may not be the one that merged.
  const asking = isClosed && prBlock === undefined && mergedHere === null

  // A run on another computer is drawn from its block as a done card draws its pull request's. A
  // state the board cannot paint draws nothing here either, as on the card's face.
  const remoteDrawn =
    !isClosed && storedRuns.length === 0 && remoteRun !== null ? cardRemoteRun(remoteRun) : undefined
  const remote = remoteDrawn === undefined ? null : remoteRun
  const shownBlock = prRun ?? (remote?.block ? paintable(remote.block) : null)

  // Null is the run the card stands on: the pull request's when this computer has no record of it,
  // another computer's run when it has none of its own, and otherwise the latest.
  const [viewedId, setViewedId] = useState<string | null>(null)
  const showingPr = shownBlock !== null && viewedId === null
  const viewed =
    showingPr || (asking && viewedId === null) ? undefined : (runs.find((run) => run.id === viewedId) ?? latest)
  const viewing = viewed !== undefined && (prRun !== null || viewed.id !== latest?.id)

  // The reader's stop is kept while the run moves on, and never taken back; a different run starts
  // over at its own current stop.
  const viewedKey = showingPr ? PR_RUN : (viewed?.id ?? null)
  const current = !showingPr
    ? currentStop(viewed)
    : prRun === null
      ? remoteCurrentStop(shownBlock)
      : prCurrentStop(shownBlock)
  const [picked, setPicked] = useState(() => ({ run: viewedKey, key: current }))
  const selected = picked.run === viewedKey ? picked.key : current
  const position = positionOf(viewed, selected)

  // The reader's pick of reviewer is kept the same way, on the run and stop it was made on.
  const [pickedReviewer, setPickedReviewer] = useState<{ run: string | null; key: string; role: ReviewRole } | null>(null)
  const reviewPair = viewed !== undefined && position !== null ? reviewPairAt(viewed, position) : undefined
  const pickedRole =
    pickedReviewer !== null && pickedReviewer.run === viewedKey && pickedReviewer.key === selected
      ? pickedReviewer.role
      : null
  const shownPosition =
    viewed === undefined || reviewPair === undefined
      ? position
      : (pickedRole === null ? undefined : reviewPartOf(reviewPair, pickedRole)?.position) ??
        defaultReviewPart(viewed, reviewPair)

  // Each held file's Allow or Drop chosen beside it, sent with whichever choice is pressed.
  const [heldChoices, setHeldChoices] = useState<Record<string, 'Allow' | 'Drop'>>({})

  const heldAnswersAtGate = (run: Run) => {
    const gate = gateOf(run)

    return heldAnswers(
      gate === null ? undefined : run.pauses.find((one) => one.position === gate),
      heldChoices,
    )
  }

  const chooseHeld = (concern: string, answer: 'Allow' | 'Drop') =>
    setHeldChoices((chosen) => ({ ...chosen, [concern]: answer }))

  const cardAnswerAtGate = (run: Run) => {
    const gate = gateOf(run)

    return cardAnswerOf(
      gate === null ? undefined : run.pauses.find((one) => one.position === gate),
      heldChoices,
    )
  }

  const attempts = viewed === undefined ? 0 : attemptsOf(viewed)
  const events = useRunEvents(viewed?.id ?? null, attempts)
  // The words of a step that has just ended are new, so a step ending is what reads them again. A
  // retried step ends again with the count where it was, so its attempt is counted too.
  const finished = viewed?.steps.filter((step) => step.finishedAt !== null).length ?? 0
  const { words, error: wordsError } = useRunWords(viewed?.id ?? null, {
    version: `${finished}:${attempts}`,
    keep: true,
  })
  const judgeSessions = useJudgeSessions(viewed, `${finished}:${attempts}`, hidden)
  const spend = useRunSpend(viewed, `${finished}:${attempts}`)
  const shownStep =
    viewed !== undefined && shownPosition !== null ? viewed.steps[shownPosition] : undefined
  const shownSpend = shownStep === undefined ? undefined : shownAttemptOf(spend, shownStep)
  const earlierSpend = shownStep === undefined ? [] : earlierAttemptsOf(spend, shownStep)
  const totalFacts = viewed === undefined ? [] : totalOf(spend, ended(viewed.state))
  const showsFigures =
    viewed !== undefined &&
    ((shownSpend !== undefined && attemptFactsOf(shownSpend).length > 0) ||
      earlierSpend.some((one) => attemptLine(one) !== null) ||
      totalFacts.length > 0)
  const issue = useIssueCard(card.repository, card.number)

  const prStep = showingPr ? shownBlock.steps.find((one) => one.key === selected) : undefined

  const runState = latest === undefined ? null : CardRunState(latest)
  const state = isClosed ? 'done' : (runState ?? remoteDrawn?.state ?? 'none')

  // Asked only where a start can be made: the agents are asked each time, which costs.
  const startable = !isClosed && (latest === undefined || ended(latest.state))
  const beforeRun = startable && viewed === undefined && remote === null
  const workflow = useWorkflow(beforeRun)
  const {
    agents,
    error: agentsError,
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
    reviewerPicked,
    setReviewerPicked,
    secondReviewerPicked,
    setSecondReviewerPicked,
  } = useAgentChoice(card, startable && configured)
  const plannedStops = plannedStopsOf(workflow ?? [], choice)
  const canStart =
    agents !== null && choice !== null
      ? !profileLoading && refusal === null && canStartWith(agents, choice, levels)
      : agentsError !== null
  const again = runs.length > 0 || isWaiting
  // The sheet belongs to the run it was opened on: drawn only over that run, still the latest, while
  // a start can be made, so one opened before a run started elsewhere does not come back later.
  const [sheetOpen, setSheetOpen] = useState<{ kind: 'change' | 'start'; on: string | null } | null>(
    null,
  )
  const setSheet = (kind: 'change' | 'start' | null) =>
    setSheetOpen(kind === null ? null : { kind, on: latest?.id ?? null })
  const sheet =
    configured && sheetOpen !== null && sheetOpen.on === (latest?.id ?? null) && startable && !viewing
      ? sheetOpen.kind
      : null

  // The sheet takes focus when it rises, so Esc and Tab are its own.
  useEffect(() => {
    if (sheet !== null) sheetBox.current?.querySelector<HTMLElement>(FOCUSABLE)?.focus()
  }, [sheet])

  const [busy, setBusy] = useState(false)
  // The one warning open now in the popup: a discard, or this run's merge. Its act is sent only
  // when it is confirmed, and it closes in both handlers.
  const [warning, setWarning] = useState<{ act: 'discard' | 'merge'; run: Run } | null>(null)
  // The run, and its attempt, whose retry the server refused: its working copy may be gone from disk,
  // which only the server can see, so "run again" is offered beside it until the run moves again.
  const [retryRefused, setRetryRefused] = useState<{ run: string; attempts: number } | null>(null)
  const [failed, setFailed] = useState<{ title: string; message: string } | null>(null)

  // A write to GitHub says the plain cause, as the board's drags do; the run calls say the server's words.
  const report = (title: string, caught: unknown, wording = messageOf) =>
    setFailed({ title, message: wording(caught) })

  const act = async (title: string, work: () => Promise<void>, wording = messageOf) => {
    setBusy(true)
    setFailed(null)

    try {
      await work()
    } catch (caught) {
      report(title, caught, wording)
    } finally {
      setBusy(false)
    }
  }

  // The board asks first and sends the cancel; the popup shows it on its way and clears its old notice.
  const cancel = async (run: Run) => {
    setBusy(true)
    setFailed(null)

    try {
      await onCancel(run, report)
    } finally {
      setBusy(false)
    }
  }

  const retry = (run: Run) =>
    act('Could not retry the run', async () => {
      try {
        await retryRun(run.id)
      } catch (caught) {
        setRetryRefused({ run: run.id, attempts: attemptsOf(run) })
        throw caught
      }

      onChanged(false)
    })

  const resume = (run: Run) =>
    act('Could not resume the run', async () => {
      await resumeRun(run.id)
      onChanged(false)
    })

  // The warning holds the run until it is answered; a sheet left open would sit behind it.
  const askWarning = (what: 'discard' | 'merge', run: Run) => {
    setSheet(null)
    setWarning({ act: what, run })
  }

  const doDiscard = (run: Run) =>
    act('Could not discard the run', async () => {
      try {
        await discardRun(run.id, { localOnly: isClosed })
        // The server writes the line a discard leaves before it answers, so the thread reads it now.
        issue.reload()
      } finally {
        // Also after a refusal: a run another tab discarded is gone, and should leave the board.
        onChanged(true)
      }
    })

  const discard = (run: Run) => askWarning('discard', run)

  const doMerge = (run: Run) => {
    const pending = mergePullRequest(run)

    return act(MERGE_FAILED_TITLE, async () => {
      const notice = await pending
      setMergedHere(run)
      onMerged()
      onChanged(true)
      if (notice !== null) onNotice?.(MERGED_NOT_MOVED_TITLE, notice)
    })
  }

  const merge = (run: Run) => {
    if (offline) return
    if (isMerging(run.id)) return doMerge(run)
    askWarning('merge', run)
  }

  const confirmWarning = () => {
    const a = warning
    if (a === null) return

    setWarning(null)
    if (a.act === 'discard') void doDiscard(a.run)
    else void doMerge(a.run)
  }

  const keepWarning = () => setWarning(null)

  // A done card's run is forgotten here only: its pull request, branch and column are not undone.
  const localDiscard = warning?.act === 'discard' && isClosed

  // The same two writes as a drag out of Done: the card goes back first, then its issue reopens.
  const reopen = () =>
    act('Could not reopen the issue', async () => {
      try {
        if (reopenTo !== null) await moveCard(card.itemId, reopenTo, null, project)
        await reopenIssue(card.itemId, project)
      } finally {
        onChanged(true)
      }
    }, reasonOf)

  const decide = (run: Run) =>
    act(DECIDE_REFUSED.Pause, async () => {
      await answerRun(run.id, '', 'Pause', heldAnswersAtGate(run), cardAnswerAtGate(run))
      setHeldChoices({})
      onChanged(false)
    })

  // A start the card has warnings for asks first, in the sheet, as the Run panel does.
  const start = () => {
    if (offline) return
    if (again) setSheet('start')
    else onHold(choice && sentChoiceOf(choice, levels, profileToSend))
  }

  const pick = (key: string) => {
    setPicked({ run: viewedKey, key })
    setPickedReviewer(null)
  }

  const numberedRuns = numbered(runs)
  // The pull request's run landed last, so it comes after every run this computer knows.
  const prNumber = prRun === null ? undefined : numberedRuns.length + 1
  const viewedNumber = showingPr ? prNumber : numberedRuns.find(({ run }) => run.id === viewed?.id)?.n

  const pickRun = (n: number) => {
    const run = numberedRuns.find((one) => one.n === n)?.run
    setViewedId(run === undefined || (prRun === null && !asking && run.id === latest?.id) ? null : run.id)
    setPickedReviewer(null)
    // An older run is read-only: the sheet that starts a new one closes rather than waits behind it.
    if (run !== undefined && run.id !== latest?.id) setSheet(null)
  }

  // A paused run, or one at a gate, has no agent going, and cancelling it closes its draft on
  // GitHub, so offline it waits like the other writes; a going run stays cancellable.
  const cancelButton = (run: Run) => {
    const waits = offline && cancelWaitsOffline(run)

    return (
      <PillButton
        tone="danger"
        disabled={busy || waits || stillCancelling.includes(run.id)}
        title={waits ? CARD_DROP_REASONS.offline : undefined}
        onClick={() => void cancel(run)}
      >
        cancel run
      </PillButton>
    )
  }

  // A done card's run is forgotten on this computer only, so it needs no GitHub and is not held back offline.
  const discardButton = (run: Run) => {
    const waits = offline && !isClosed
    const number = numberedRuns.find((one) => one.run.id === run.id)?.n
    const forgets = `Forget run ${number} on this computer. GitHub is left as it is.`

    return (
      <PillButton
        tone="danger"
        disabled={busy || waits}
        title={waits ? CARD_DROP_REASONS.offline : isClosed ? forgets : undefined}
        onClick={() => void discard(run)}
      >
        discard
      </PillButton>
    )
  }

  function footerOf(): ReactNode {
    if (isClosed) {
      // A run the server no longer stores, such as one just merged here, has nothing left to discard.
      const discardable =
        latest !== undefined && canDiscard(latest) && storedRuns.some((one) => one.id === latest.id)

      return (
        <>
          {/* An issue closed on GitHub does not stop a run on it. A closed card cannot answer a
              decision, so cancel is offered there too, which the open card's footer never does. */}
          {latest !== undefined && cancellable(latest) && cancelButton(latest)}
          {discardable && discardButton(latest)}
          {!card.isPullRequest && card.number !== null && card.repository !== null && (
            <PillButton
              disabled={busy || saving || reopenRefusal !== null}
              title={
                reopenRefusal ??
                (saving
                  ? SAVING_TITLE
                  : reopenTo !== null
                    ? `Reopen this issue and take its card back to ${reopenTo}.`
                    : 'Reopen this issue.')
              }
              onClick={() => void reopen()}
            >
              reopen
            </PillButton>
          )}
          <ArchiveButton
            card={card}
            project={project}
            offline={offline}
            saving={saving}
            onArchiving={() => setFailed(null)}
            onArchived={onArchived}
            onFailed={(caught) => report('Could not archive the card', caught, reasonOf)}
          />
        </>
      )
    }

    if (latest === undefined) {
      if (!configured) return <RunStartNote settingsRefusal={settingsRefusal} />

      return (
        <>
          <span className="text-xs text-ink-3">
            {choice !== null
              ? `${profile ? `${profile}: ` : ''}run with ${choice.writing.agent}, reviewed by ${choice.reviewing.agent}`
              : agentsError !== null
                ? 'run with the default agents'
                : 'asking the agents…'}
          </span>
          <PillButton onClick={() => setSheet('change')}>change…</PillButton>
          <PillButton
            tone="primary"
            glyph="▶"
            disabled={!canStart || offline}
            title={offline ? CARD_DROP_REASONS.offline : undefined}
            onClick={start}
          >
            start
          </PillButton>
        </>
      )
    }

    switch (state) {
      case 'running':
        // Live while GitHub is away too: an agent must always be cancellable, though the push of
        // what it did then fails.
        return (
          canCancel(latest) && (
            <PillButton
              tone="danger"
              disabled={busy || stillCancelling.includes(latest.id)}
              onClick={() => void cancel(latest)}
            >
              cancel run
            </PillButton>
          )
        )

      case 'asks': {
        const gate = gateOf(latest)
        const pause = gate === null ? undefined : latest.pauses.find((one) => one.position === gate)

        return (
          <>
            {pause !== undefined ? (
              pause.choices.includes('Pause') && (
                <PillButton disabled={busy} onClick={() => void decide(latest)}>
                  pause run
                </PillButton>
              )
            ) : (
              canCancel(latest) && cancelButton(latest)
            )}
          </>
        )
      }

      case 'paused':
        return (
          <>
            {canCancel(latest) && cancelButton(latest)}
            <PillButton tone="primary" glyph="▶" disabled={busy} onClick={() => void resume(latest)}>
              resume
            </PillButton>
          </>
        )

      case 'ready': {
        const mergeable = latest.pullRequestNumber !== null && latest.state === 'Finished'

        return (
          <>
            {canDiscard(latest) && discardButton(latest)}
            {configured ? (
              <PillButton
                glyph="▶"
                disabled={busy || offline}
                title={offline ? CARD_DROP_REASONS.offline : undefined}
                onClick={() => setSheet('start')}
              >
                run again
              </PillButton>
            ) : (
              <RunStartNote settingsRefusal={settingsRefusal} />
            )}
            {mergeable && (
              <PillButton
                tone="primary"
                disabled={busy || offline}
                title={offline ? CARD_DROP_REASONS.offline : undefined}
                onClick={() => void merge(latest)}
              >
                {`merge PR #${latest.pullRequestNumber}`}
              </PillButton>
            )}
          </>
        )
      }

      case 'failed':
      case 'interrupted':
      case 'cancelled': {
        const retryable = canRetry(latest)
        const refused = retryRefused?.run === latest.id && retryRefused.attempts === attemptsOf(latest)

        return (
          <>
            {canDiscard(latest) && discardButton(latest)}
            {(!retryable || refused) &&
              (configured ? (
                <PillButton
                  glyph="▶"
                  disabled={busy || offline}
                  title={offline ? CARD_DROP_REASONS.offline : undefined}
                  onClick={() => setSheet('start')}
                >
                  run again
                </PillButton>
              ) : (
                <RunStartNote settingsRefusal={settingsRefusal} />
              ))}
            {retryable && (
              <PillButton
                tone="primary"
                glyph="▶"
                disabled={busy || offline}
                title={offline ? CARD_DROP_REASONS.offline : undefined}
                onClick={() => void retry(latest)}
              >
                {latest.currentStep ? `retry ${latest.currentStep.toLowerCase()}` : 'retry'}
              </PillButton>
            )}
            {workingCopyReleased(latest) && (
              <p className="text-xs text-ink-3">
                Working copy released — this run can no longer be retried.
              </p>
            )}
          </>
        )
      }

      default:
        return null
    }
  }

  const footer = footerOf()

  const sheetView =
    sheet !== null ? (
      // Esc closes the sheet first, and the popup only after: the popup's own Esc skips a key
      // already used.
      <div
        ref={sheetBox}
        style={{ display: 'contents' }}
        onKeyDown={(event) => {
          if (event.key !== 'Escape' || event.defaultPrevented) return
          event.preventDefault()
          setSheet(null)
        }}
      >
        {sheet === 'start' && again && (
          <p className="text-xs leading-relaxed text-ink-2">
            <ConfirmationText runs={runs} isWaiting={isWaiting} />
          </p>
        )}

        {agents !== null && choice !== null ? (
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
            <fieldset className="min-w-0" disabled={profileLoading}>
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
          </>
        ) : agentsError === null ? (
          <LoadingLine size="sm">Asking the agents which models they offer…</LoadingLine>
        ) : (
          <p className="text-xs leading-relaxed text-ink-2">
            <span className="block break-words text-danger">{agentsError}</span>
            Could not ask the agents, so Start uses the defaults.
          </p>
        )}

        {refusal && <p className="text-xs leading-relaxed text-danger">{refusal}</p>}

        <div className="flex items-center justify-end gap-2">
          <PillButton onClick={() => setSheet(null)}>{sheet === 'start' ? 'cancel' : 'done'}</PillButton>
          {sheet === 'start' && (
            <PillButton
              tone="primary"
              glyph="▶"
              disabled={!canStart || offline}
              title={offline ? CARD_DROP_REASONS.offline : undefined}
              onClick={() => onHold(choice && sentChoiceOf(choice, levels, profileToSend))}
            >
              {again ? 'run again' : 'start'}
            </PillButton>
          )}
        </div>
      </div>
    ) : undefined

  const text =
    issue.card === null ? (
      issue.error === null ? (
        <LoadingLine>Reading the card…</LoadingLine>
      ) : (
        <Notice tone="danger" title="Could not read the card's text" size="sm">
          <span style={{ display: 'block', fontFamily: 'var(--font-mono)' }}>{issue.error}</span>
        </Notice>
      )
    ) : (
      <Fragment key={card.number}>
        {issue.card.body.trim() === '' ? (
          <p className="text-[13px] text-ink-3">The card has no text.</p>
        ) : (
          <CardBody markdown={issue.card.body} repository={card.repository ?? undefined} />
        )}
        <CardComments
          comments={issue.card.comments}
          total={issue.card.commentCount}
          repository={card.repository ?? undefined}
          issueUrl={card.url ?? undefined}
        />
      </Fragment>
    )

  return createPortal(
    <div
      ref={scrim}
      // Out of sight is out of reach too: Back to the Runs page leaves focus where it was.
      inert={hidden}
      onKeyDownCapture={(event) => {
        if (event.key !== 'Escape') return
        const target = event.target as Element

        // An answer being written is not thrown away by a key pressed from habit: Esc in a box that
        // holds words does nothing, and the popup's own Esc skips a key already used.
        if (target instanceof HTMLTextAreaElement && target.value.trim() !== '') {
          event.preventDefault()
          return
        }

        // Esc pressed outside the open sheet, on the footer's button that opened it, closes the
        // sheet and not the popup under it. Inside the sheet, or in an open list such as the run
        // picker's, the control under the key hears it first. A section of the card text shown open
        // is not a list, and has no Esc of its own.
        if (sheet === null || sheetBox.current?.contains(target)) return
        if (target.closest('[aria-haspopup][aria-expanded="true"], [role="listbox"]')) return
        event.preventDefault()
        setSheet(null)
      }}
      onMouseDown={(event) => {
        const onScrim = event.target === event.currentTarget
        // A press on the scrim takes no focus from the popup and selects none of its text, and a
        // click that goes on from the double-click which opened the popup is not a click on the scrim.
        if (onScrim) event.preventDefault()
        pressedOnScrim.current = onScrim && event.detail < 2
      }}
      onClick={(event) => {
        if (pressedOnScrim.current && event.target === event.currentTarget) onShrink()
      }}
      style={{
        position: 'fixed',
        top: headerBottom,
        right: 0,
        bottom: 0,
        left: 0,
        zIndex: 40,
        boxSizing: 'border-box',
        padding: `${CARD_POPUP_INSET.top}px ${CARD_POPUP_INSET.right}px ${CARD_POPUP_INSET.bottom}px ${CARD_POPUP_INSET.left}px`,
        background: 'var(--scrim)',
        visibility: hidden ? 'hidden' : 'visible',
      }}
    >
      <CardPopup
        number={card.number}
        status={state}
        done={isClosed}
        state={<RunChip state={state} />}
        title={card.title}
        chips={
          card.priority || card.size ? (
            <>
              {card.priority && (
                <CardChip tone="priority" quiet={isClosed}>
                  {card.priority}
                </CardChip>
              )}
              {card.size && (
                <CardChip tone="size" quiet={isClosed}>
                  {card.size}
                </CardChip>
              )}
            </>
          ) : undefined
        }
        meta={totalFacts.length > 0 ? <CardMeta facts={totalFacts} /> : undefined}
        runs={
          <RunPicker
            runs={[
              ...(prNumber === undefined ? [] : [{ n: prNumber, label: "the pull request's run" }]),
              ...[...numberedRuns].reverse().map(({ run, n }) => ({
                n,
                label: runWords(run),
                when: ago(run.startedAt),
              })),
            ]}
            current={viewedNumber}
            onPick={pickRun}
          />
        }
        paneToggle={
          chatCard === null ? undefined : (
            <span ref={chatPane.buttonBox}>
              <PillButton
                size="sm"
                selected={chatPane.shown}
                title="Open or close the chat about this card"
                onClick={chatPane.toggle}
              >
                chat
              </PillButton>
            </span>
          )
        }
        issueUrl={card.url ?? undefined}
        prUrl={prUrl}
        viewing={
          viewing && viewed !== undefined
            ? {
                label: `You are looking at run ${viewedNumber}: ${runWords(viewed)}, ${ago(viewed.startedAt)}.`,
                onLatest: () => setViewedId(null),
              }
            : undefined
        }
        pipeline={
          <>
            {remote !== null && <RemoteRunNote remote={remote} />}

            <Pipeline
              steps={beforeRun ? plannedStops : showingPr ? prStopsOf(shownBlock) : stopsOf(viewed)}
              selected={selected}
              onSelect={pick}
            />

            {selected !== current && (
              <div style={{ marginTop: 8 }}>
                <CardLink onClick={() => pick(current)}>← back to the current step</CardLink>
              </div>
            )}
          </>
        }
        aside={
          <CardWhere
            repository={card.repository ?? undefined}
            assignees={card.assignees}
            status={card.status ?? undefined}
            labels={card.labels}
            opened={issue.card === null ? undefined : { by: issue.card.author || undefined, at: issue.card.createdAt }}
            comments={issue.card === null ? undefined : { count: issue.card.commentCount }}
          />
        }
        pane={
          chatCard !== null && chatPane.shown ? (
            <CardChat
              repository={chatCard.repository}
              number={chatCard.number}
              title={card.title}
              run={latest ?? null}
              onSent={(key) => onChatSent?.(key)}
              onHide={chatPane.hide}
            />
          ) : undefined
        }
        footer={footer}
        sheet={sheetView}
        onShrink={onShrink}
      >
        {failed && (
          <Notice tone="danger" title={failed.title} size="sm">
            <span style={{ display: 'block', fontFamily: 'var(--font-mono)' }}>{failed.message}</span>
            <span style={{ display: 'block', marginTop: 8 }}>
              <PillButton size="sm" onClick={() => setFailed(null)}>
                dismiss
              </PillButton>
            </span>
          </Notice>
        )}

        {viewed !== undefined && shownPosition !== null && viewed.steps[shownPosition] !== undefined ? (
          <StepStop
            key={`${viewed.id}-${shownPosition}`}
            run={viewed}
            position={shownPosition}
            spend={spend}
            events={events}
            words={words}
            wordsError={wordsError}
            readOnly={viewing || isClosed}
            offline={offline}
            heldChoices={heldChoices}
            onHeldChoice={chooseHeld}
            onReviewer={(role) => setPickedReviewer({ run: viewedKey, key: selected, role })}
            liveTitle={card.title}
            liveBody={issue.card?.body ?? null}
            onAnswered={() => {
              setHeldChoices({})
              onChanged(false)
              issue.reload()
            }}
          />
        ) : prStep !== undefined ? (
          <PrStepDetail step={prStep} review={shownBlock?.review} assumptions={shownBlock?.assumptions} />
        ) : (
          text
        )}

        {showsFigures && (
          <p className="text-[12px] text-ink-3">
            Each cost is the agent's own estimate at pay-as-you-go prices, not a bill. On a
            subscription it measures use, not spend.
          </p>
        )}

        {viewed !== undefined && <JudgeSessions run={viewed} sessions={judgeSessions} />}
      </CardPopup>

      {warning !== null && (
        <RunWarning
          act={warning.act}
          pr={localDiscard ? null : warning.run.pullRequestNumber}
          into={warning.run.baseBranch}
          branch={localDiscard ? null : warning.run.branch}
          backTo={!localDiscard && warning.run.itemId ? warning.run.startedFromStatus : null}
          heldByOtherRun={cardHeldByOtherRun(warning.run, runs)}
          writesNote={!localDiscard && warning.run.cardNumber !== null}
          onConfirm={confirmWarning}
          onCancel={keepWarning}
        />
      )}
    </div>,
    document.body,
  )
}
