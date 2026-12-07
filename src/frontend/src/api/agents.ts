/**
 * The agents this tool can run, as the API serves them.
 *
 * These types mirror the C# in KnowledgeNetworkCode.Orchestration.Agents.
 */
import { request } from './http'

export interface AgentEntry {
  /** The name a run stores, e.g. `claude` or `opencode`. */
  name: string
  /** Whether the agent can be run on this machine now. Not a check that it is signed in. */
  available: boolean
  /** One sentence saying why the agent is not available. Null when it is. */
  unavailableReason: string | null
  /** The models the agent offers. Empty when the agent is not available. */
  models: string[]
  /** The configured model, which a run uses when a step names none. */
  defaultModel: string
  /** The efforts the agent offers. Empty when it offers no choice, or is not available. */
  efforts: string[]
  /** The configured effort, which a run uses when a step names none. Empty when it has none. */
  defaultEffort: string
}

export const fetchAgents = (signal?: AbortSignal) =>
  request<AgentEntry[]>('/api/agents', { signal })
