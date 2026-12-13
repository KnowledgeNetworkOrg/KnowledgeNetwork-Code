import { LoadingLine, Notice, type SelectOption } from '../ds/components'
import type { AgentEntry } from '../api/agents'
import { chatTakesEffort } from '../api/chatEffort'
import {
  COMPACTION_POINTS,
  compactionName,
  harnessKeyFor,
  type ChatSettings,
  type HarnessSettings,
} from '../api/settings'
import { AGENT_LABELS, labelOfAgent } from './agentLabels'
import {
  chatAgentOptions,
  chatEffortOptions,
  chatModelOptions,
  withChatAgent,
  withChatEffort,
  withChatModel,
} from './chatDefault'
import { Section, SelectField, StorageNote } from './SettingsControls'

/** The points the page offers; 0 is the agent's own. */
const COMPACTION_OPTIONS: SelectOption[] = [
  { value: '0', label: "Auto (the agent's own)" },
  ...COMPACTION_POINTS.map((point) => ({
    value: String(point),
    label: `${compactionName(point)} tokens`,
  })),
]

const HARNESS_HINTS: Record<string, string> = {
  claude: "Claude caps this at the model's real window. Auto is Claude's own choice.",
  opencode:
    "opencode compacts when its context reaches this point. It does not cap the point at the service's real window, so pick one the service allows. Auto is its own choice.",
}

const CHAT_EFFORT_HINT =
  'The level Claude Code works at. It is read at every message, so a change applies from the next message, even in a chat already under way. With "The agent\'s own default" the tool sends no level and Claude Code uses its own.'

export function AgentsTab({
  harnesses,
  saved,
  chat,
  onChatChange,
  agents,
  agentsFailed,
  onChange,
  userFilePath,
}: {
  harnesses: HarnessSettings
  saved: HarnessSettings
  chat: ChatSettings
  onChatChange: (chat: ChatSettings) => void
  agents: AgentEntry[] | null
  agentsFailed: boolean
  onChange: (harnesses: HarnessSettings) => void
  userFilePath: string
}) {
  return (
    <>
      <p className="mb-4 text-sm leading-relaxed text-ink-2">
        Each agent compacts automatically when its context fills. Set when each compacts, or leave
        Auto for the agent&apos;s own choice. A point hand-edited outside 100k–1M is used, and
        stored as the nearest point on the next save.
      </p>

      <ChatFields
        chat={chat}
        onChatChange={onChatChange}
        agents={agents}
        agentsFailed={agentsFailed}
      />

      <HarnessFields
        harnesses={harnesses}
        saved={saved}
        agents={agents}
        agentsFailed={agentsFailed}
        onChange={onChange}
      />

      <StorageNote>
        These settings are stored in{' '}
        <span className="font-mono break-all text-ink-3">{userFilePath}</span>, for every
        project.
      </StorageNote>
    </>
  )
}

/** The one agent, model and effort level chats use. */
function ChatFields({
  chat,
  onChatChange,
  agents,
  agentsFailed,
}: {
  chat: ChatSettings
  onChatChange: (chat: ChatSettings) => void
  /** Null while the agents are being read, or when they could not be. */
  agents: AgentEntry[] | null
  agentsFailed: boolean
}) {
  const savedAgent = chat.agent !== null && chat.agent.trim() !== '' ? chat.agent : null
  const agentOptions = chatAgentOptions(agents, savedAgent)
  const agentValue =
    savedAgent === null
      ? ''
      : (agentOptions.find((option) => option.value.toLowerCase() === savedAgent.toLowerCase())
          ?.value ?? '')
  const entry =
    savedAgent === null
      ? undefined
      : agents?.find((one) => one.name.toLowerCase() === savedAgent.toLowerCase())
  const hint =
    entry !== undefined && !entry.available
      ? `Not available: ${entry.unavailableReason ?? 'the reason is unknown'}.`
      : agents !== null && savedAgent !== null && entry === undefined
        ? "This computer's tool does not know this agent."
        : 'Chats are answered by this agent.'

  const effortOptions = chatEffortOptions(agents, chat.agent, chat.effort)
  const savedEffort = chat.effort === null ? '' : chat.effort.trim()
  const effortValue =
    savedEffort === ''
      ? ''
      : (effortOptions.find((option) => option.value.toLowerCase() === savedEffort.toLowerCase())
          ?.value ?? '')

  return (
    <Section
      title="Chat"
      blurb="The agent, model and effort level chats use. A chat keeps the agent and model it began with, so a change to those applies to the next new chat. The effort level, for Claude Code only, is read at every message."
    >
      {agentsFailed ? (
        <>
          <Notice tone="caution" size="sm">
            The agents could not be read, so the chat choice cannot be changed now.
          </Notice>
          <SelectField
            label="Agent"
            hint={hint}
            ariaLabel="Chat agent"
            value={agentValue}
            options={agentOptions}
            disabled
            onChange={(value) => onChatChange(withChatAgent(chat, value, agents))}
          />
          <SelectField
            label="Model"
            ariaLabel="Chat model"
            value={chat.model ?? ''}
            options={chatModelOptions(agents, chat.agent, chat.model)}
            disabled
            onChange={(value) => onChatChange(withChatModel(chat, value))}
          />
          {chatTakesEffort(savedAgent) && (
            <SelectField
              label="Effort level"
              hint={CHAT_EFFORT_HINT}
              ariaLabel="Chat effort level"
              value={effortValue}
              options={effortOptions}
              disabled
              onChange={(value) => onChatChange(withChatEffort(chat, value))}
            />
          )}
        </>
      ) : agents === null ? (
        <LoadingLine />
      ) : (
        <>
          <SelectField
            label="Agent"
            hint={hint}
            ariaLabel="Chat agent"
            value={agentValue}
            options={agentOptions}
            onChange={(value) => onChatChange(withChatAgent(chat, value, agents))}
          />
          <SelectField
            label="Model"
            ariaLabel="Chat model"
            value={chat.model ?? ''}
            options={chatModelOptions(agents, chat.agent, chat.model)}
            disabled={savedAgent === null}
            onChange={(value) => onChatChange(withChatModel(chat, value))}
          />
          {chatTakesEffort(savedAgent) && (
            <SelectField
              label="Effort level"
              hint={CHAT_EFFORT_HINT}
              ariaLabel="Chat effort level"
              value={effortValue}
              options={effortOptions}
              onChange={(value) => onChatChange(withChatEffort(chat, value))}
            />
          )}
        </>
      )}
    </Section>
  )
}

/** One section per agent: how much context it plans with before it compacts. */
function HarnessFields({
  harnesses,
  saved,
  agents,
  agentsFailed,
  onChange,
}: {
  harnesses: HarnessSettings
  /** What the server last returned, so a row can keep the spelling the file already has. */
  saved: HarnessSettings
  /** Null while the agents are being read, or when they could not be. */
  agents: AgentEntry[] | null
  agentsFailed: boolean
  onChange: (harnesses: HarnessSettings) => void
}) {
  const names: string[] = []
  const seen = new Set<string>()
  const listed =
    agents?.map((entry) => entry.name) ?? (agentsFailed ? Object.keys(AGENT_LABELS) : [])

  // The agent list's spelling wins, so a hand-edited `Claude` and the agent `claude` are one row.
  for (const name of [...listed, ...Object.keys(harnesses.compactAt)]) {
    const key = name.toLowerCase()

    if (!seen.has(key)) {
      seen.add(key)
      names.push(name)
    }
  }

  return (
    <>
      {agentsFailed && (
        <Notice tone="caution" size="sm">
          The agents could not be read. The usual agents and every saved point are shown.
        </Notice>
      )}

      {agents === null && !agentsFailed && names.length === 0 && <LoadingLine />}

      {agents !== null && !agentsFailed && names.length === 0 && (
        <p className="text-sm text-ink-3">No agents are available on this computer.</p>
      )}

      {names.map((name) => {
        const known = Object.keys(AGENT_LABELS).find(
          (key) => key.toLowerCase() === name.toLowerCase(),
        )
        const label = labelOfAgent(name)
        const entry = agents?.find(
          (agent) => agent.name.toLowerCase() === name.toLowerCase(),
        )
        const savedKey = harnessKeyFor(saved.compactAt, name)
        const draftKey = harnessKeyFor(harnesses.compactAt, name)
        const point = draftKey === undefined ? 0 : harnesses.compactAt[draftKey]
        const savedValue = String(point)
        const options = (
          COMPACTION_OPTIONS.some((option) => option.value === savedValue)
            ? COMPACTION_OPTIONS
            : [
                ...COMPACTION_OPTIONS,
                { value: savedValue, label: `${point.toLocaleString()} tokens` },
              ]
        )
          .slice()
          .sort((one, other) => Number(one.value) - Number(other.value))
        const baseHint =
          known !== undefined
            ? HARNESS_HINTS[known]
            : entry || agents === null
              ? "Leave Auto for the agent's own choice."
              : 'No agent this tool knows reads this point.'
        const hint = [
          baseHint,
          entry && !entry.available
            ? `Not available: ${entry.unavailableReason ?? 'the reason is unknown'}.`
            : null,
        ]
          .filter(Boolean)
          .join(' ')

        return (
          <Section
            key={name}
            title={label}
            blurb="How much context this agent plans with before it compacts."
          >
            <SelectField
              label="Compaction point"
              hint={hint}
              ariaLabel={`${label} compaction point`}
              value={savedValue}
              options={options}
              onChange={(value) => {
                const compactAt = { ...harnesses.compactAt }
                const point = Number(value)

                for (const key of Object.keys(compactAt)) {
                  if (key.toLowerCase() === name.toLowerCase()) delete compactAt[key]
                }

                // Auto is the absence of a point, so choosing it leaves no key behind and does not
                // light Save when the row was already Auto. A saved spelling is kept, so changing a
                // row away and back leaves the page unsaved for no reason.
                if (point !== 0) compactAt[savedKey ?? name] = point

                onChange({ ...harnesses, compactAt })
              }}
            />
          </Section>
        )
      })}

      {names.length > 0 && (
        <p className="mb-6 text-xs leading-relaxed text-ink-3">
          A lower point can cost more, not less: each compaction is a model call, and the agent can
          re-read what the summary dropped. It helps when a service&apos;s real limit is smaller than
          its catalog says.
        </p>
      )}
    </>
  )
}
