import { useEffect, useRef, useState } from 'react'
import type { BoardCard } from '../api/board'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { messageOf } from '../api/http'
import { levelKept, preselectedLevel, secondReviewerPart } from '../api/levels'
import { fetchRunDefaults, type RunDefaults, type ValueSource } from '../api/runs'
import { fetchSettings, type ReviewLevel } from '../api/settings'
import type { AgentChoice, RunChoice, SentChoice } from './useHeldStart'
import { useProfileChange } from './useProfileChange'

/**
 * The agents, and the choice of who writes, who reviews and who signs off, preselected from the
 * profile and the person's override once they have answered.
 *
 * The agents are asked each time a panel opens, because which ones can run, and which models
 * opencode offers, depend on what is set up at that moment (#162). `enabled` lets a panel that is
 * not always needed, the popup's, ask only when it is.
 */
export function useAgentChoice(card?: BoardCard | null, enabled = true) {
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [choice, setChoice] = useState<RunChoice | null>(null)
  // Empty when the settings could not be read: the pick is then left out and a start names no level,
  // so the server applies the person's default rather than this panel overriding it.
  const [levels, setLevels] = useState<ReviewLevel[]>([])
  // Null when the settings could not be read, so the panel shows the harness default without
  // claiming what it is.
  const [harnessPoints, setHarnessPoints] = useState<Record<string, number> | null>(null)
  const [defaults, setDefaults] = useState<RunDefaults | null>(null)
  // A defaults read that fails still stops Start: the start would meet the same GitHub failure.
  const [defaultsError, setDefaultsError] = useState<string | null>(null)
  // Kept with the choice, not in the panel that draws it: a reviewer the person picked stays picked
  // when the popup's sheet closes and opens again, and a writer change no longer replaces it.
  const [reviewerPicked, setReviewerPicked] = useState(false)
  const [secondReviewerPicked, setSecondReviewerPicked] = useState(false)
  // Kept apart from the person's own pick: a profile's reviewer is held for the same reason, but a
  // switch to one that leaves the role automatic must stop holding it, while their pick stays.
  const [reviewerBySetting, setReviewerBySetting] = useState(false)
  const [secondReviewerBySetting, setSecondReviewerBySetting] = useState(false)
  // A switch changes the next run, so an open panel asks the defaults again.
  const profileChange = useProfileChange()
  // The profile the lookup first chose, which a start compares the person's pick against.
  const [lookupProfile, setLookupProfile] = useState<string | null>(null)
  const [pickedProfile, setPickedProfile] = useState<string | null>(null)
  const [profileLoading, setProfileLoading] = useState(false)
  const [profileCleared, setProfileCleared] = useState(false)
  const profileRequest = useRef<AbortController | null>(null)

  useEffect(() => {
    if (!enabled) return

    profileRequest.current?.abort()
    profileRequest.current = null
    setPickedProfile(null)
    setLookupProfile(null)
    setProfileLoading(false)
    setProfileCleared(false)

    const controller = new AbortController()
    setDefaultsError(null)

    Promise.all([
      fetchAgents(controller.signal),
      // A settings read that fails leaves the level to the server rather than stopping the panel.
      fetchSettings(controller.signal).catch(() => null),
      // A read that fails is kept and shown as the refusal: the start would meet the same failure.
      fetchRunDefaults(
        card?.repository,
        card?.boardOwner,
        card?.boardNumber,
        undefined,
        controller.signal,
      ).catch((caught: unknown) => {
        if (!controller.signal.aborted) setDefaultsError(messageOf(caught))
        return null
      }),
    ])
      .then(([entries, settings, served]) => {
        setAgents(entries)
        setError(null)
        setDefaults(served)
        setLookupProfile(served?.profile ?? null)
        // The served reviewer is this person's pick when a profile or their own setting set it, so a
        // writer change must leave it where it is. A pick they made themselves stays picked when the
        // defaults are read again; whether a setting holds it follows what was just served.
        if (served !== null) {
          const flags = pickedFlagsAfterProfile(served)
          setReviewerBySetting(flags.reviewerBySetting)
          setSecondReviewerBySetting(flags.secondReviewerBySetting)
        }
        const levelList = settings?.levels ?? []
        setLevels(levelList)
        // A failed re-read clears the points rather than leaving the last read's label: the harness
        // reads its current setting at launch, so the stale one would claim a value it may not use.
        setHarnessPoints(settings ? settings.settings.harnesses?.compactAt ?? {} : null)
        // A choice the person already made stands: asking again must not undo it. A value they left
        // alone follows the profile just served, so the panel shows what a start will run.
        setChoice((current) =>
          current === null
            ? defaultChoice(entries, levelList, served)
            : afterServedDefaults(current, levelList, served),
        )
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setError(messageOf(caught))
      })

    return () => {
      controller.abort()
      profileRequest.current?.abort()
    }
  }, [enabled, card?.itemId, card?.repository, card?.boardOwner, card?.boardNumber, profileChange])

  const choose = (next: RunChoice) => {
    setProfileCleared(false)
    setChoice(next)
  }

  // Only the defaults are asked again: the agents and the settings are not touched, since asking
  // the agents starts each one's program.
  const pickProfile = (name: string) => {
    if (name === (pickedProfile ?? lookupProfile ?? '')) return

    setProfileCleared(anyChange(choice))
    setPickedProfile(name)
    setDefaultsError(null)
    setProfileLoading(true)
    profileRequest.current?.abort()

    const controller = new AbortController()
    profileRequest.current = controller

    fetchRunDefaults(card?.repository, card?.boardOwner, card?.boardNumber, name, controller.signal)
      .then((served) => {
        if (controller.signal.aborted) return

        setDefaults(served)
        const flags = pickedFlagsAfterProfile(served)
        setReviewerPicked(flags.reviewerPicked)
        setSecondReviewerPicked(flags.secondReviewerPicked)
        setReviewerBySetting(flags.reviewerBySetting)
        setSecondReviewerBySetting(flags.secondReviewerBySetting)
        setChoice(defaultChoice(agents ?? [], levels, served))
        setProfileLoading(false)
      })
      .catch((caught: unknown) => {
        if (controller.signal.aborted) return
        setDefaultsError(messageOf(caught))
        setProfileLoading(false)
      })
  }

  const profileToSend =
    pickedProfile !== null &&
    pickedProfile.toLowerCase() !== (lookupProfile ?? '').toLowerCase()
      ? pickedProfile
      : null

  // Only the answer for the profile now shown can say whether it is the person's own: while another
  // one loads, the last answer belongs to the profile before it.
  const shownProfile = pickedProfile ?? lookupProfile
  const profileIsOwn =
    defaults !== null &&
    defaults.profile !== null &&
    shownProfile !== null &&
    sameName(defaults.profile, shownProfile)
      ? defaults.profileIsOwn
      : false

  return {
    agents,
    error,
    choice,
    setChoice: choose,
    levels,
    harnessPoints,
    defaults,
    profile: shownProfile,
    profileIsOwn,
    profileToSend,
    pickProfile,
    profileLoading,
    profileCleared,
    refusal: defaultsError ?? defaults?.refusal ?? null,
    fallback: defaults?.fallback ?? null,
    notice: defaults?.notice ?? null,
    reviewerPicked: reviewerPicked || reviewerBySetting,
    setReviewerPicked,
    secondReviewerPicked: secondReviewerPicked || secondReviewerBySetting,
    setSecondReviewerPicked,
  }
}

/** Whether a choice names any value the person changed, so a start carries it. */
export const anyChange = (choice: RunChoice | null) =>
  choice !== null && (choice.changed === undefined || Object.values(choice.changed).some(Boolean))

/**
 * The reviewer preselected for a writer: the other agent when it can run, so the review is
 * independent of the writing, and the same agent when it cannot. The server applies the same rule
 * to a start request that names no reviewer.
 */
export const otherThan = (agents: AgentEntry[], writer: string) =>
  agents.find((entry) => entry.available && entry.name !== writer)?.name ?? writer

/**
 * Whether the served value is one a writer change must leave alone: a profile or the person's own
 * setting chose it, so it is not the automatic pick that follows the writer.
 */
export const keptBySetting = (source: ValueSource | null | undefined) =>
  source === 'Profile' || source === 'Override' || source === 'OwnProfile'

/**
 * The reviewer flags after a profile is picked, as a fresh panel has them: no pick by the person,
 * and a role the served profile set held against a writer change.
 */
export const pickedFlagsAfterProfile = (served: RunDefaults | null) => ({
  reviewerPicked: false,
  secondReviewerPicked: false,
  reviewerBySetting: keptBySetting(served?.reviewer?.from),
  secondReviewerBySetting: keptBySetting(served?.secondReviewer?.from),
})

/** The reviewer after the writer changes: kept when it was set or picked, else the other agent. */
export const reviewerAfterWriter = (
  agents: AgentEntry[],
  choice: RunChoice,
  writer: string,
  reviewerPicked: boolean,
) => {
  if (reviewerPicked) return choice.reviewing

  // The reviewer's agent, model and effort follow the writer; its point is the person's own choice
  // for the role and stays where they put it.
  return {
    ...defaultFor(agents, otherThan(agents, writer)),
    compactAt: choice.reviewing.compactAt,
  }
}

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
        compactAt: null,
      }
    }
  }

  return { ...reviewing, compactAt: null }
}

/**
 * A choice whose second reviewer follows its writer and reviewer: preselected again for them, unless
 * the person picked it themselves and it stays what they picked. Its point is the person's own
 * choice for the role, so it stays even while the agent, model and effort follow.
 */
export const withSecondReviewer = (agents: AgentEntry[], choice: RunChoice, picked: boolean): RunChoice =>
  picked
    ? choice
    : {
        ...choice,
        secondReviewing: {
          ...secondReviewerFor(agents, choice.writing, choice.reviewing),
          compactAt: choice.secondReviewing.compactAt,
        },
      }

/** An agent with its own default model and effort. */
export const defaultFor = (agents: AgentEntry[], agent: string): AgentChoice => {
  const entry = agents.find((candidate) => candidate.name === agent)

  return {
    agent,
    model: entry?.defaultModel ?? '',
    effort: entry?.defaultEffort ?? '',
    compactAt: null,
  }
}

const fromPanel = (role: { agent: string; model: string | null; effort: string | null } | null | undefined) =>
  role
    ? { agent: role.agent, model: role.model ?? '', effort: role.effort ?? '', compactAt: null }
    : null

export const defaultChoice = (agents: AgentEntry[], levels: ReviewLevel[], defaults: RunDefaults | null): RunChoice => {
  const first = agents.find((entry) => entry.available)?.name ?? agents[0]?.name ?? ''

  const writing = fromPanel(defaults?.writer) ?? defaultFor(agents, first)
  const reviewing = fromPanel(defaults?.reviewer) ?? defaultFor(agents, otherThan(agents, writing.agent))
  const secondReviewing =
    fromPanel(defaults?.secondReviewer) ?? secondReviewerFor(agents, writing, reviewing)

  return {
    writing,
    reviewing,
    secondReviewing,
    level: preselectedLevel(defaults?.level, levels),
    changed: {
      writing: false,
      reviewing: false,
      secondReviewing: false,
      writingCompactAt: false,
      reviewingCompactAt: false,
      secondReviewingCompactAt: false,
      level: false,
    },
  }
}

/**
 * The choice after the defaults are served again: a role the person changed themselves stays, and
 * one they left alone takes the agent just served, with the point they chose for it.
 */
export const afterServedDefaults = (
  current: RunChoice,
  levels: ReviewLevel[],
  served: RunDefaults | null,
): RunChoice => {
  if (served === null) {
    return { ...current, level: levelKept(current.level, undefined, levels) }
  }

  const following = (
    role: { agent: string; model: string | null; effort: string | null } | null | undefined,
    held: AgentChoice,
  ) => {
    const pick = fromPanel(role)

    return pick === null ? held : { ...pick, compactAt: held.compactAt }
  }

  return {
    ...current,
    writing: current.changed?.writing ? current.writing : following(served.writer, current.writing),
    reviewing: current.changed?.reviewing
      ? current.reviewing
      : following(served.reviewer, current.reviewing),
    secondReviewing: current.changed?.secondReviewing
      ? current.secondReviewing
      : following(served.secondReviewer, current.secondReviewing),
    level: current.changed?.level
      ? levelKept(current.level, served.level, levels)
      : preselectedLevel(served.level, levels),
  }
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
export const sentChoiceOf = (
  choice: RunChoice,
  levels: ReviewLevel[],
  profile?: string | null,
): SentChoice => {
  const sent: SentChoice =
    secondReviewerPart(choice.level, levels) === null ? { ...choice, secondReviewing: null } : choice

  return profile ? { ...sent, profile } : sent
}
