import type { JudgeSession, Run } from '../api/runs'
import { ago } from './howLongAgo'
import { repeatOf } from './stepRepeats'

/** One judge session's line, in parts the card joins with " · ". */
export interface JudgeSessionLine {
  when: string
  moment: string
  step: string
  outcome: string
  cost: string | null
}

// The Land loop is the merge-conflict loop; a loop with no name of its own is "a round".
const loopWords = (loop: JudgeSession['loop']) => {
  switch (loop) {
    case 'ReviewLoop':
      return 'review'
    case 'CheckLoop':
      return 'check'
    case 'LandLoop':
      return 'merge-conflict'
    default:
      return null
  }
}

const momentWords = (session: JudgeSession, run: Run) => {
  switch (session.moment) {
    case 'AfterRound': {
      const loop = loopWords(session.loop)
      if (loop === null) return 'after a round'

      return session.round === null ? `after a ${loop} round` : `after ${loop} round ${session.round}`
    }
    case 'BeforeLand':
      return 'before publishing'
    case 'AfterSuccess':
      return 'after the run finished'
    case 'AfterFailure':
      return 'after the run failed'
    case 'AfterAnswer': {
      const position = run.steps.findIndex((step) => step.id === session.stepId)

      return position === -1 ? 'after reading an answer' : `after reading the answer to pause ${position + 1}`
    }
  }
}

// Named by the step's lasting id, not its position: a loop inserts steps before it while the run goes.
const stepWords = (session: JudgeSession, run: Run) => {
  const position = run.steps.findIndex((step) => step.id === session.stepId)
  if (position === -1) return 'a step no longer on the run'

  const times = repeatOf(run, position)
  const name = run.steps[position].name.toLowerCase()

  return times === undefined ? name : `${name} ×${times}`
}

// Only the judge's own situations count: the tool adds one of its own when the judge left files changed,
// and a reading of an answer keeps what it found open as presses, which are no situations.
const outcomeWords = (session: JudgeSession) => {
  switch (session.outcome) {
    case 'Done': {
      if (session.moment === 'AfterAnswer') {
        const open = session.situations.filter((situation) => situation.stillOpen !== null).length
        if (open === 0) return 'found nothing open'

        return `found ${open} question${open === 1 ? '' : 's'} still open`
      }

      const named = session.situations.filter(
        (situation) => situation.writtenBy === 'judge' && situation.stillOpen === null,
      ).length
      if (named === 0) return 'named nothing'

      return `named ${named} situation${named === 1 ? '' : 's'}`
    }
    case 'DidNotRun':
      return 'did not run'
    case 'Dropped':
      return 'stopped'
    case null:
      return 'reading the run…'
  }
}

/** What one judge session's line says: when, at which moment and step, how it ended, and its cost. */
export const judgeSessionLine = (session: JudgeSession, run: Run): JudgeSessionLine => ({
  when: ago(session.startedAt),
  moment: momentWords(session, run),
  step: stepWords(session, run),
  outcome: outcomeWords(session),
  cost: session.sizeInDollars === null ? null : `$${session.sizeInDollars.toFixed(2)}`,
})
