import { useEffect, useRef, useState } from 'react'
import { CARD_DROP_REASONS, StepDetail } from '../ds/components'
import type { RunEvent } from '../api/runEvents'
import { messageOf } from '../api/http'
import { answerRun, type Run, type RunSpend, type StepWords } from '../api/runs'
import {
  cardAnswerOf,
  cardChangedSince,
  chipOf,
  eventsOf,
  factsOf,
  heldAnswers,
  stopState,
  troubleOf,
} from './openedCardParts'
import { reviewPairAt, stopCountOf, type ReviewRole } from './reviewStops'
import { attemptLine, earlierAttemptsOf, shownAttemptOf } from './spending'

const LABEL = 'text-[10.5px] font-semibold tracking-wide text-ink-3 uppercase'

function endingRefusal(
  pause: Run['pauses'][number],
  choices: Record<string, 'Allow' | 'Drop'>,
  offline: boolean,
): string | null {
  if (offline) return CARD_DROP_REASONS.offline

  const held = pause.concerns.find(
    (concern) =>
      concern.kind === 'LockedFiles' &&
      concern.answer === null &&
      concern.file !== null &&
      choices[concern.id] === undefined,
  )
  if (held) return `Continue anyway is refused while ${held.file} has neither Allow nor Drop.`

  const card = pause.concerns.find(
    (concern) =>
      concern.kind === 'OutsideCard' &&
      concern.answer === null &&
      choices[concern.id] === undefined,
  )
  if (card) {
    return 'Continue anyway is refused until the card written by someone outside the repository has its Allow or Drop.'
  }

  return null
}

// The rule writes the sentence, refusal clause and all, when the pause is made; the reason beside the
// button follows the answers given since, so the sentence leaves that clause to it. Two backend tests
// pin these exact words (LoopRulesTests.WithoutResolution), so a reword fails there rather than
// silently leaving the clause behind.
function endingSentence(sentence: string): string {
  return sentence.replace(/(^|\. )Continue anyway is refused [^.]*\.\s?/g, '$1').trimEnd()
}

// A step's words are named for what the step is, so a reader knows whose they are.
const WORDS_LABEL: Partial<Record<string, string>> = {
  Plan: 'the plan',
  Review: 'the review',
  Check: 'the check',
}

/**
 * What one step did, as the popup's body for its stop: who ran it, how long it took, what it is
 * doing or why it failed, what it produced, and its events.
 *
 * A person's step asks here, in the answer box, and Send is the answer. At a decision Send is the
 * Continue with feedback answer, the ending choice sits under the box, and Pause run is the footer's.
 */
export function StepStop({
  run,
  position,
  spend,
  events,
  words,
  wordsError,
  readOnly,
  offline,
  heldChoices,
  onHeldChoice,
  onAnswered,
  onReviewer,
  liveTitle,
  liveBody,
}: {
  run: Run
  position: number
  /** The run's stored spend, for the shown attempt and its earlier ones. */
  spend: RunSpend | null
  /** The run's events, all of them: this stop takes its own by position. */
  events: RunEvent[]
  /** The run's words, or null while they are being read. */
  words: StepWords[] | null
  /** Why the words could not be read: said where they would be, not left as a quiet gap. */
  wordsError: string | null
  /** An older run, or a closed card: nothing here can be answered. */
  readOnly: boolean
  /** GitHub can't be reached: an answer would set the run pushing, so it is refused here. */
  offline: boolean
  /** Each held file's Allow or Drop chosen so far, by its concern's id. */
  heldChoices: Record<string, 'Allow' | 'Drop'>
  onHeldChoice: (concern: string, answer: 'Allow' | 'Drop') => void
  onAnswered: () => void
  /** The reader picked the other reviewer of this round. */
  onReviewer: (role: ReviewRole) => void
  /** The live card's title, as the board holds it. */
  liveTitle: string
  /** The live card's issue body, or null until it has loaded. */
  liveBody: string | null
}) {
  const step = run.steps[position]
  const state = stopState(run, position)
  const chip = chipOf(state)
  const own = events.filter((event) => event.position === position)
  const attempt = shownAttemptOf(spend, step)
  const earlier = earlierAttemptsOf(spend, step).flatMap((one) => {
    const line = attemptLine(one)
    return line === null ? [] : [{ attempt: one.attempt, line }]
  })

  // The answer the server turned down, with its sentence. The answer box says "Sent" for good once
  // it has been pressed, so a refusal needs a new, empty box; the words are kept beside it to copy.
  const [refusal, setRefusal] = useState<{ message: string; text: string } | null>(null)
  const [refusals, setRefusals] = useState(0)

  // The new box after a refusal takes focus, so the person can try again where they were.
  const box = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (refusals > 0) box.current?.querySelector('textarea')?.focus()
  }, [refusals])

  const pause = run.pauses.find((one) => one.position === position)
  const decision = pause !== undefined

  const send = async (text: string) => {
    setRefusal(null)

    // The answer box has no disabled state, so an answer offline comes back unsent, kept to copy.
    if (offline) {
      setRefusal({ message: CARD_DROP_REASONS.offline, text })
      setRefusals((count) => count + 1)
      return
    }

    try {
      await answerRun(
        run.id,
        text,
        decision ? 'ContinueWithFeedback' : undefined,
        decision ? heldAnswers(pause, heldChoices) : undefined,
        decision ? cardAnswerOf(pause, heldChoices) : undefined,
      )
      onAnswered()
    } catch (caught) {
      // The server's own sentence, kept where the person is looking: it is the difference between
      // a run already answered and a working copy that is gone.
      setRefusal({ message: messageOf(caught), text })
      setRefusals((count) => count + 1)
    }
  }

  const continueAnyway = async () => {
    setRefusal(null)

    try {
      await answerRun(
        run.id,
        '',
        'ContinueWithoutResolution',
        heldAnswers(pause, heldChoices),
        cardAnswerOf(pause, heldChoices),
      )
      onAnswered()
    } catch (caught) {
      setRefusal({ message: messageOf(caught), text: '' })
      setRefusals((count) => count + 1)
    }
  }

  const ending =
    pause !== undefined && pause.ifContinuedWithoutResolution !== null
      ? {
          sentence: endingSentence(pause.ifContinuedWithoutResolution),
          refused: endingRefusal(pause, heldChoices, offline),
          onChoose: () => void continueAnyway(),
        }
      : undefined

  const said = words?.find((one) => one.position === position)?.words
  const label = WORDS_LABEL[step.kind]
  const sentence = state === 'running' || state === 'asks' || state === 'failed' ? null : step.detail

  const pair = reviewPairAt(run, position)
  const chosen = pair?.parts.find((part) => part.position === position)
  const switcher =
    pair !== undefined && chosen !== undefined
      ? {
          label: 'which reviewer',
          options: pair.parts.map((part) => part.label),
          chosen: chosen.label,
          onChoose: (option: string) => {
            const picked = pair.parts.find((part) => part.label === option)
            if (picked !== undefined) onReviewer(picked.role)
          },
        }
      : undefined

  return (
    <div ref={box} style={{ display: 'contents' }}>
      <StepDetail
        key={refusals}
        name={step.name.toLowerCase()}
        state={chip.state}
        label={chip.label}
        round={stopCountOf(run, position)}
        facts={factsOf(run, step, attempt)}
        switcher={switcher}
        now={
          state === 'running' && step.detail ? { sentence: step.detail } : undefined
        }
        ask={
          state === 'asks' && !readOnly
            ? {
                question: step.detail || 'The run is waiting for your answer.',
                context: refusal ? (
                  <>
                    <span className="block text-danger">{refusal.message}</span>
                    {refusal.text.length > 0 && (
                      <span className="mt-1 block break-words whitespace-pre-wrap text-ink-2">
                        Your answer, not sent: {refusal.text}
                      </span>
                    )}
                  </>
                ) : decision ? (
                  'Continue with feedback carries on with your words. You can also continue anyway, or pause the run.'
                ) : undefined,
                who: 'the run',
                // The server posts no comment for an answer, so the box's own line would be untrue.
                where: 'Your answer goes to the run, which carries on.',
                sendLabel: decision ? 'continue with feedback' : undefined,
                onSend: (text) => void send(text),
                ending,
              }
            : undefined
        }
        failure={
          state === 'failed'
            ? { sentence: step.detail || 'The step failed and left no reason.', lines: troubleOf(own) }
            : undefined
        }
        events={eventsOf(step, own)}
      >
        {earlier.length > 0 && (
          <div className="flex flex-col gap-1">
            {earlier.map(({ attempt: n, line }) => (
              <p key={n} className="text-[12px] text-ink-3">
                {line}
              </p>
            ))}
          </div>
        )}

        {sentence && <p className="text-[13px] leading-relaxed text-ink-2">{sentence}</p>}

        {state === 'paused' && (
          <p className="text-[13px] leading-relaxed text-ink-2">
            The run rests here. Resume brings back its three choices, and cancel ends it.
          </p>
        )}

        {pause !== undefined && step.concerns !== null && pause.concerns.length > 0 && (
          <div className="flex flex-col gap-1.5">
            <span className={LABEL}>what the run is asking about</span>
            <ul className="flex flex-col gap-2">
              {pause.concerns.map((concern) => (
                <li
                  key={concern.id}
                  className="rounded-lg border border-rule bg-raised px-3.5 py-3 text-[13px] leading-relaxed text-ink-1"
                >
                  <span className="mr-2 font-mono text-[12px] text-ink-3">{concern.id}</span>
                  <span className="break-words">{concern.sentence}</span>
                  {concern.earlierAllowNoLongerApplies && (
                    <span className="mt-1 block text-[12.5px] text-ink-2">
                      The change you allowed no longer applies to the newer base.
                    </span>
                  )}
                  {concern.seen !== null && concern.seen.length > 0 && (
                    <span className="mt-1 block text-[12.5px] text-ink-2">It saw: {concern.seen}</span>
                  )}
                  {concern.missing !== null && concern.missing.length > 0 && (
                    <span className="mt-1 block text-[12.5px] text-ink-2">What is missing: {concern.missing}</span>
                  )}
                  {concern.kind === 'OutsideCard' && concern.cardText !== null && concern.answer === null && (
                    <>
                      <span className={`${LABEL} mt-2 block`}>the card as the run asked about it</span>
                      <div className="mt-1 max-h-64 overflow-auto rounded border border-rule bg-raised px-3 py-2 text-[12.5px] leading-relaxed break-words whitespace-pre-wrap text-ink-1">
                        {concern.cardText}
                      </div>
                      {liveBody !== null && cardChangedSince(concern, liveTitle, liveBody) && (
                        <span className="mt-1 block text-[12.5px] text-ink-2">
                          The card has changed on GitHub since the run asked. This is the text you would
                          be approving; the run will ask again about the new text.
                        </span>
                      )}
                    </>
                  )}
                  {((concern.kind === 'LockedFiles' && concern.file !== null) ||
                    concern.kind === 'OutsideCard') && (
                    <span className="mt-2 flex gap-2">
                      {(['Allow', 'Drop'] as const).map((one) => (
                        <button
                          key={one}
                          type="button"
                          disabled={readOnly || concern.answer !== null}
                          className={
                            'rounded-full border px-2.5 py-0.5 text-[12px] ' +
                            (concern.answer === one || heldChoices[concern.id] === one
                              ? 'border-ink-1 text-ink-1'
                              : 'border-rule text-ink-3')
                          }
                          onClick={() => onHeldChoice(concern.id, one)}
                        >
                          {one.toLowerCase()}
                        </button>
                      ))}
                      {concern.answer !== null && (
                        <span className="text-[12px] text-ink-3">{concern.answer.toLowerCase()}</span>
                      )}
                    </span>
                  )}
                </li>
              ))}
            </ul>
          </div>
        )}

        {said && (
          <div className="flex flex-col gap-1.5">
            <span className={LABEL}>{label ?? 'what it said'}</span>
            <div className="rounded-lg border border-rule bg-raised px-3.5 py-3 text-[13px] leading-relaxed break-words whitespace-pre-wrap text-ink-1">
              {said}
            </div>
          </div>
        )}

        {!said && label && wordsError && (
          <p className="text-[13px] leading-relaxed text-ink-2">
            Could not read {label}: <span className="break-words text-danger">{wordsError}</span>
          </p>
        )}
      </StepDetail>
    </div>
  )
}
