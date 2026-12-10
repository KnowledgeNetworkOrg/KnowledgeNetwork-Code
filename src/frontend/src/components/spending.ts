import type { AgentUsage, AttemptSpend, RunSpend, RunStep } from '../api/runs'

/** One fact as `StepDetail` and `CardMeta` take it. */
export interface SpendFact {
  label: string
  value: string
}

/** A reported figure in dollars, or null when there is none. A figure under half a cent is not zero. */
export const dollarsWords = (dollars: number | null): string | null => {
  if (dollars === null) return null
  if (dollars === 0) return '$0.00'
  if (dollars < 0.005) return '<$0.01'

  return `$${dollars.toFixed(2)}`
}

const countWords = (count: number): string => {
  const places = (value: number) => String(Math.round(value * 10) / 10)

  if (count < 1_000) return String(count)
  const thousands = Math.round((count / 1_000) * 10) / 10
  if (thousands < 1_000) return `${places(count / 1_000)}k`

  return `${places(count / 1_000_000)}M`
}

interface TokenHalves {
  in: string | null
  out: string | null
}

// An agent reading from its provider's cache reports almost nothing as plain input, so everything it
// read counts as "in".
const tokensOf = (usage: AgentUsage | null | undefined): TokenHalves => {
  const reads = [usage?.inputTokens, usage?.cacheReadTokens, usage?.cacheWriteTokens].filter(
    (count): count is number => count !== null && count !== undefined,
  )
  const read = reads.length > 0 ? reads.reduce((sum, count) => sum + count, 0) : null
  const wrote = usage?.outputTokens ?? null

  return {
    in: read === null ? null : countWords(read),
    out: wrote === null ? null : countWords(wrote),
  }
}

/** What an agent read and wrote, as "12.4k in, 3.1k out"; either half alone is written alone. */
export const tokensWords = (usage: AgentUsage | null | undefined): string | null => {
  const { in: read, out: wrote } = tokensOf(usage)

  if (read !== null && wrote !== null) return `${read} in, ${wrote} out`
  if (read !== null) return `${read} in`
  if (wrote !== null) return `${wrote} out`

  return null
}

/** A shown attempt's figures, each one only where the agent reported it. */
export const attemptFactsOf = (attempt: AttemptSpend | null | undefined): SpendFact[] => {
  if (attempt === null || attempt === undefined) return []

  const facts: SpendFact[] = []
  const cost = dollarsWords(attempt.sizeInDollars)
  if (cost !== null) facts.push({ label: 'cost', value: cost })
  if (attempt.turns !== null && attempt.turns !== 0) {
    facts.push({ label: 'turns', value: String(attempt.turns) })
  }

  const tokens = tokensWords(attempt.usage)
  if (tokens !== null) facts.push({ label: 'tokens', value: tokens })

  return facts
}

/** The row for the attempt a step shows, or none while the step has no row. */
export const shownAttemptOf = (
  spend: RunSpend | null | undefined,
  step: Pick<RunStep, 'id' | 'attempt'>,
): AttemptSpend | undefined =>
  spend?.attempts.find((attempt) => attempt.stepId === step.id && attempt.attempt === step.attempt)

/** The rows of a step's earlier attempts, oldest first. */
export const earlierAttemptsOf = (
  spend: RunSpend | null | undefined,
  step: Pick<RunStep, 'id' | 'attempt'>,
): AttemptSpend[] =>
  (spend?.attempts ?? [])
    .filter((attempt) => attempt.stepId === step.id && attempt.attempt < step.attempt)
    .sort((a, b) => a.attempt - b.attempt)

/** One earlier attempt as a quiet line, or null when it reported no figure at all. */
export const attemptLine = (attempt: AttemptSpend): string | null => {
  const parts: string[] = []
  const cost = dollarsWords(attempt.sizeInDollars)
  if (cost !== null) parts.push(cost)
  if (attempt.turns !== null && attempt.turns !== 0) {
    parts.push(`${attempt.turns} turn${attempt.turns === 1 ? '' : 's'}`)
  }

  const tokens = tokensWords(attempt.usage)
  if (tokens !== null) parts.push(tokens)

  return parts.length === 0 ? null : `attempt ${attempt.attempt}: ${parts.join(', ')}`
}

/**
 * The run's total of finished attempts: its dollars and tokens, then how many gave no dollar figure.
 * Nothing before the first attempt finishes.
 */
export const totalOf = (
  spend: RunSpend | null | undefined,
  runEnded: boolean,
): SpendFact[] => {
  if (spend === null || spend === undefined || spend.attempts.length === 0) return []

  const facts: SpendFact[] = []
  const cost = dollarsWords(spend.sizeInDollars)
  if (cost !== null) {
    facts.push({ label: runEnded ? 'step cost' : 'step cost so far', value: cost })
  }

  const { in: read, out: wrote } = tokensOf(spend.usage)
  if (read !== null && wrote !== null) {
    facts.push({ label: `tokens in, ${wrote} out`, value: read })
  } else if (read !== null) {
    facts.push({ label: 'tokens in', value: read })
  } else if (wrote !== null) {
    facts.push({ label: 'tokens out', value: wrote })
  }

  if (spend.attemptsWithoutAFigure > 0) {
    facts.push({
      label: 'attempts reported no cost',
      value: `${spend.attemptsWithoutAFigure} of ${spend.attempts.length}`,
    })
  }

  return facts
}
