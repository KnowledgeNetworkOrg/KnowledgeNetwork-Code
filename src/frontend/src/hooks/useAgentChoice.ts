import { useEffect, useState } from 'react'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { messageOf } from '../api/http'
import { WRITER, type AgentChoice, type RunChoice } from './useHeldStart'

/**
 * The agents, and the choice of who writes and who reviews, preselected once they have answered.
 *
 * The agents are asked each time a panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162). `enabled` lets a panel that is
 * not always needed, the popup's, ask only when it is.
 */
export function useAgentChoice(enabled = true) {
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [choice, setChoice] = useState<RunChoice | null>(null)
  // Kept with the choice, not in the panel that draws it: a reviewer the person picked stays picked
  // when the popup's sheet closes and opens again, and a writer change no longer replaces it.
  const [reviewerPicked, setReviewerPicked] = useState(false)

  useEffect(() => {
    if (!enabled) return

    const controller = new AbortController()

    fetchAgents(controller.signal)
      .then((entries) => {
        setAgents(entries)
        setError(null)
        // A choice the person already made stands: asking again must not undo it.
        setChoice((current) => current ?? defaultChoice(entries))
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setError(messageOf(caught))
      })

    return () => controller.abort()
  }, [enabled])

  return { agents, error, choice, setChoice, reviewerPicked, setReviewerPicked }
}

/**
 * The reviewer preselected for a writer: the other agent when it can run, so the review is
 * independent of the writing, and the same agent when it cannot. The server applies the same rule
 * to a start request that names no reviewer.
 */
export const otherThan = (agents: AgentEntry[], writer: string) =>
  agents.find((entry) => entry.available && entry.name !== writer)?.name ?? writer

/** An agent with its own default model and effort. */
export const defaultFor = (agents: AgentEntry[], agent: string): AgentChoice => {
  const entry = agents.find((candidate) => candidate.name === agent)

  return {
    agent,
    model: entry?.defaultModel ?? '',
    effort: entry?.defaultEffort ?? '',
  }
}

const defaultChoice = (agents: AgentEntry[]): RunChoice => ({
  writing: defaultFor(agents, WRITER),
  reviewing: defaultFor(agents, otherThan(agents, WRITER)),
})

const isAvailable = (agents: AgentEntry[], agent: string) =>
  agents.some((entry) => entry.name === agent && entry.available)

/** Whether both agents of a choice can run here. */
export const canStartWith = (agents: AgentEntry[], choice: RunChoice) =>
  isAvailable(agents, choice.writing.agent) && isAvailable(agents, choice.reviewing.agent)
