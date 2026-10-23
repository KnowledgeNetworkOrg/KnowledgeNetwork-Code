import { useEffect, useState } from 'react'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { messageOf } from '../api/http'
import { levelKept, preselectedLevel, secondReviewerPart } from '../api/levels'
import { fetchSettings, type ReviewLevel } from '../api/settings'
import { WRITER, type AgentChoice, type RunChoice, type SentChoice } from './useHeldStart'

/**
 * The agents, and the choice of who writes, who reviews and who signs off, preselected once they have
 * answered.
 *
 * The agents are asked each time a panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162). `enabled` lets a panel that is
 * not always needed, the popup's, ask only when it is.
 */
export function useAgentChoice(enabled = true) {
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [choice, setChoice] = useState<RunChoice | null>(null)
  // Empty when the settings could not be read: the pick is then left out and a start names no level,
  // so the server applies the person's default rather than this panel overriding it.
  const [levels, setLevels] = useState<ReviewLevel[]>([])
  // Kept with the choice, not in the panel that draws it: a reviewer the person picked stays picked
  // when the popup's sheet closes and opens again, and a writer change no longer replaces it.
  const [reviewerPicked, setReviewerPicked] = useState(false)
  const [secondReviewerPicked, setSecondReviewerPicked] = useState(false)

  useEffect(() => {
    if (!enabled) return

    const controller = new AbortController()

    Promise.all([
      fetchAgents(controller.signal),
      // A settings read that fails leaves the level to the server rather than stopping the panel.
      fetchSettings(controller.signal).catch(() => null),
    ])
      .then(([entries, settings]) => {
        setAgents(entries)
        setError(null)
        const served = settings?.levels ?? []
        setLevels(served)
        const configured = settings?.settings.runs.level
        // A choice the person already made stands: asking again must not undo it. Only its level is
        // judged again, against the list just served.
        setChoice((current) =>
          current === null
            ? defaultChoice(entries, preselectedLevel(configured, served))
            : { ...current, level: levelKept(current.level, configured, served) },
        )
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setError(messageOf(caught))
      })

    return () => controller.abort()
  }, [enabled])

  return {
    agents,
    error,
    choice,
    setChoice,
    levels,
    reviewerPicked,
    setReviewerPicked,
    secondReviewerPicked,
    setSecondReviewerPicked,
  }
}

/**
 * The reviewer preselected for a writer: the other agent when it can run, so the review is
 * independent of the writing, and the same agent when it cannot. The server applies the same rule
 * to a start request that names no reviewer.
 */
export const otherThan = (agents: AgentEntry[], writer: string) =>
  agents.find((entry) => entry.available && entry.name !== writer)?.name ?? writer

const sameName = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()

/**
 * The second reviewer preselected for a writer and a reviewer: a model neither theirs, else any
 * model but the reviewer's, else the reviewer's own pick. The server applies the same rule
 * (`AgentAndModelChoice.SecondReviewer`) to a start request that names no second reviewer.
 */
export const secondReviewerFor = (
  agents: AgentEntry[],
  writing: AgentChoice,
  reviewing: AgentChoice,
): AgentChoice => {
  // A model is only the same as another when its agent is too: two agents may spell models alike.
  const isPick = (agent: string, model: string, pick: AgentChoice) =>
    sameName(agent, pick.agent) && sameName(model, pick.model)

  for (const avoidTheWriterToo of [true, false]) {
    for (const entry of agents.filter((candidate) => candidate.available)) {
      const fits = entry.models.filter(
        (model) =>
          !isPick(entry.name, model, reviewing) &&
          (!avoidTheWriterToo || !isPick(entry.name, model, writing)),
      )

      if (fits.length === 0) continue

      const configured = entry.defaultModel.trim()
      const model =
        (configured && fits.find((candidate) => sameName(candidate, configured))) || fits[0]
      const effort = entry.defaultEffort.trim()

      return {
        agent: entry.name,
        model,
        effort: entry.efforts.find((candidate) => sameName(candidate, effort)) ?? effort,
      }
    }
  }

  return { ...reviewing }
}

/**
 * A choice whose second reviewer follows its writer and reviewer: preselected again for them, unless
 * the person picked it themselves and it stays what they picked.
 */
export const withSecondReviewer = (agents: AgentEntry[], choice: RunChoice, picked: boolean): RunChoice =>
  picked
    ? choice
    : { ...choice, secondReviewing: secondReviewerFor(agents, choice.writing, choice.reviewing) }

/** An agent with its own default model and effort. */
export const defaultFor = (agents: AgentEntry[], agent: string): AgentChoice => {
  const entry = agents.find((candidate) => candidate.name === agent)

  return {
    agent,
    model: entry?.defaultModel ?? '',
    effort: entry?.defaultEffort ?? '',
  }
}

const defaultChoice = (agents: AgentEntry[], level: string): RunChoice => {
  const writing = defaultFor(agents, WRITER)
  const reviewing = defaultFor(agents, otherThan(agents, WRITER))

  return { writing, reviewing, secondReviewing: secondReviewerFor(agents, writing, reviewing), level }
}

const isAvailable = (agents: AgentEntry[], agent: string) =>
  agents.some((entry) => entry.name === agent && entry.available)

/** Whether every agent a choice will run can run here. */
export const canStartWith = (agents: AgentEntry[], choice: RunChoice, levels: ReviewLevel[]) =>
  isAvailable(agents, choice.writing.agent) &&
  isAvailable(agents, choice.reviewing.agent) &&
  (secondReviewerPart(choice.level, levels) === null ||
    isAvailable(agents, choice.secondReviewing.agent))

/** What Start sends for a choice: its second reviewer only at a level where one runs. */
export const sentChoiceOf = (choice: RunChoice, levels: ReviewLevel[]): SentChoice =>
  secondReviewerPart(choice.level, levels) === null ? { ...choice, secondReviewing: null } : choice
