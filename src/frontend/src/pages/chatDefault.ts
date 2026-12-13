import type { AgentEntry } from '../api/agents'
import type { ChatSettings } from '../api/settings'
import type { SelectOption } from '../ds/components'
import { labelOfAgent } from './agentLabels'

/**
 * The agent choices: none, then each available agent, then a saved agent the page does not offer.
 *
 * Before the agents have been read nothing is known about the saved one, so it is not called
 * unavailable.
 */
export function chatAgentOptions(
  agents: AgentEntry[] | null,
  savedAgent: string | null,
): SelectOption[] {
  const options: SelectOption[] = [{ value: '', label: 'No agent chosen' }]

  for (const entry of agents?.filter((one) => one.available) ?? []) {
    options.push({ value: entry.name, label: labelOfAgent(entry.name) })
  }

  const saved = savedAgent !== null && savedAgent.trim() !== '' ? savedAgent : null

  if (saved === null) return options

  if (agents === null) {
    options.push({ value: saved, label: labelOfAgent(saved) })
    return options
  }

  const matched = agents.find((one) => one.name.toLowerCase() === saved.toLowerCase())

  if (matched?.available === true) return options

  // A matched entry keeps the spelling the server sent; an unmatched one keeps the saved name.
  const name = matched?.name ?? saved
  options.push({ value: name, label: `${labelOfAgent(name)} (not available)` })

  return options
}

/** The models of the chosen agent, then a saved model the page does not offer. */
export function chatModelOptions(
  agents: AgentEntry[] | null,
  agent: string | null,
  savedModel: string | null,
): SelectOption[] {
  const chosen =
    agent === null || agent.trim() === ''
      ? undefined
      : agents?.find((one) => one.name.toLowerCase() === agent.toLowerCase())

  const options: SelectOption[] = (chosen?.models ?? []).map((model) => ({
    value: model,
    label: model,
  }))
  const saved = savedModel !== null && savedModel.trim() !== '' ? savedModel : null

  if (saved !== null && !options.some((option) => option.value === saved)) {
    options.push({ value: saved, label: saved })
  }

  return options
}

/** The effort levels of the chosen agent, then a saved level the page does not offer. */
export function chatEffortOptions(
  agents: AgentEntry[] | null,
  agent: string | null,
  savedEffort: string | null,
): SelectOption[] {
  const options: SelectOption[] = [{ value: '', label: "The agent's own default" }]

  const chosen =
    agent === null || agent.trim() === ''
      ? undefined
      : agents?.find((one) => one.name.toLowerCase() === agent.toLowerCase())

  for (const word of chosen?.efforts ?? []) {
    options.push({ value: word, label: word })
  }

  const saved = savedEffort !== null && savedEffort.trim() !== '' ? savedEffort : null

  if (saved === null) return options

  if (options.some((option) => option.value.toLowerCase() === saved.toLowerCase())) return options

  // With the agents unread nothing is known about the saved level, so it is not called unoffered.
  options.push(
    agents === null
      ? { value: saved, label: saved }
      : { value: saved, label: `${saved} (not offered)` },
  )

  return options
}

/** The chat default with a chosen agent, taking that agent's default model unless it is the same agent. */
export function withChatAgent(
  chat: ChatSettings,
  agent: string,
  agents: AgentEntry[] | null,
): ChatSettings {
  if (agent === '') return { agent: null, model: null, effort: null }

  if (chat.agent !== null && chat.agent.toLowerCase() === agent.toLowerCase()) {
    return { agent: chat.agent, model: chat.model, effort: chat.effort }
  }

  const entry = agents?.find((one) => one.name.toLowerCase() === agent.toLowerCase())

  return {
    agent,
    model: entry !== undefined && entry.defaultModel !== '' ? entry.defaultModel : null,
    effort: null,
  }
}

/** The chat default with a chosen model; a blank one clears the model and keeps the agent and level. */
export function withChatModel(chat: ChatSettings, model: string): ChatSettings {
  return { agent: chat.agent, model: model === '' ? null : model, effort: chat.effort }
}

/** The chat default with a chosen effort level; a blank one clears it and keeps the agent and model. */
export function withChatEffort(chat: ChatSettings, effort: string): ChatSettings {
  return { agent: chat.agent, model: chat.model, effort: effort === '' ? null : effort }
}
