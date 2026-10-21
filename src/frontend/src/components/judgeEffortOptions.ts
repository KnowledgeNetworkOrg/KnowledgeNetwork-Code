import type { AgentEntry } from '../api/agents'
import type { JudgeSettings } from '../api/settings'

/**
 * The conflict judge's Effort choices, or null when the selector is not shown.
 *
 * The picked effort and the saved one stay on offer, as the model selector keeps them, so the
 * selector never shows one effort while it holds another.
 */
export const judgeEffortOptions = (
  judge: JudgeSettings,
  saved: JudgeSettings,
  agents: AgentEntry[] | null,
): { value: string; label: string }[] | null => {
  if (judge.agent === '') return null

  const picked = judge.effort ?? ''
  const savedEffort = saved.effort ?? ''
  const configured = { value: '', label: "The agent's configured effort" }
  const kept = [picked, ...(judge.agent === saved.agent && savedEffort !== '' ? [savedEffort] : [])]

  if (agents === null) {
    if (kept.every((one) => one === '')) return null

    const options = [configured]
    for (const one of kept) {
      if (one === '' || options.some((option) => option.value === one)) continue
      options.push({ value: one, label: one })
    }

    return options
  }

  const chosen = agents.find((entry) => entry.name === judge.agent)
  if (chosen === undefined || chosen.efforts.length === 0) return null

  const options = [
    configured,
    ...chosen.efforts.map((one) => ({
      value: one,
      label: one === chosen.defaultEffort ? `${one} (default)` : one,
    })),
  ]

  for (const one of kept) {
    if (one === '' || options.some((option) => option.value === one)) continue

    const listed = chosen.efforts.some((effort) => effort.toLowerCase() === one.toLowerCase())
    options.push({
      value: one,
      label: listed ? one : `${one} (not listed by ${judge.agent}, so the judge ignores it)`,
    })
  }

  return options
}
