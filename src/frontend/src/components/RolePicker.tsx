/* eslint-disable react-refresh/only-export-components -- the Run panel imports sourceText from beside the picker. */
import { RadioGroup, Select } from '../ds/components'
import type { AgentEntry } from '../api/agents'
import type { ValueSource } from '../api/runs'
import { COMPACTION_POINTS, compactionName } from '../api/settings'

/** The compaction choices: the harness's own setting first, then Auto and the offered points. */
const compactOptions = (harnessPoint: number | undefined, chosen: number | null) => {
  const defaultLabel =
    harnessPoint === undefined
      ? 'The harness default'
      : `The harness default (${compactionName(harnessPoint)})`
  const steps: number[] = [...COMPACTION_POINTS]

  if (chosen !== null && chosen !== 0 && !steps.includes(chosen)) steps.push(chosen)
  steps.sort((one, other) => one - other)

  return [
    { value: '', label: defaultLabel },
    { value: '0', label: 'Auto (the agent’s own)' },
    ...steps.map((point) => ({ value: String(point), label: `${compactionName(point)} tokens` })),
  ]
}

/** Where a value came from, in the few words the panel shows. */
export const sourceText = (source: ValueSource) => {
  switch (source) {
    case 'Profile':
      return 'team profile'
    case 'ShippedProfile':
      return "the tool's default profile"
    case 'Override':
      return 'your setting'
    case 'OwnProfile':
      return 'your profile'
    case 'Automatic':
      return 'automatic'
    default:
      return null
  }
}

/**
 * One choice: an agent, one of its models, and one of its efforts when it offers a choice.
 *
 * Every agent is shown, so a person can see why one is missing: one that cannot run here cannot be
 * picked, and says why beside it.
 *
 * The editor's options are switches, so the Run panel keeps the picker it has always drawn: a
 * "Not set" agent and a "configured model" are the profile's, not a run's, and the compaction point
 * belongs to the Run panel alone.
 */
export function RolePicker({
  title,
  purpose,
  agents,
  agent,
  model,
  effort,
  compactAt = null,
  source,
  changed,
  harnessPoint,
  allowNotSet = false,
  allowOff = false,
  allowConfiguredModel = false,
  allowEffortNotSet = false,
  showCompactAt = true,
  onAgent,
  onModel,
  onEffort,
  onCompactAt,
}: {
  title: string
  purpose: string
  agents: AgentEntry[]
  agent: string
  model: string
  effort: string
  compactAt?: number | null
  source?: ValueSource | null
  changed?: boolean
  /** The harness's saved point for this role's agent, or undefined when it is not known. */
  harnessPoint?: number
  /** Adds an empty agent choice that writes no key. */
  allowNotSet?: boolean
  /** Adds the judge's Off choice. */
  allowOff?: boolean
  /** Adds an empty model choice meaning the agent's configured model. */
  allowConfiguredModel?: boolean
  /** Adds an empty effort choice meaning the agent's configured effort. */
  allowEffortNotSet?: boolean
  /** Leaves the compaction point to the Run panel. */
  showCompactAt?: boolean
  onAgent: (agent: string) => void
  onModel: (model: string) => void
  onEffort: (effort: string) => void
  onCompactAt?: (point: number | null) => void
}) {
  const chosen = agents.find((entry) => entry.name === agent)
  const options = [
    ...(allowNotSet ? [{ value: '', label: 'Not set' }] : []),
    ...agents.map((entry) => ({
      value: entry.name,
      label: entry.name,
      disabled: !entry.available,
      detail: entry.available ? null : entry.unavailableReason,
    })),
    ...(allowOff ? [{ value: 'off', label: 'Off' }] : []),
  ]

  const modelOptions = chosen
    ? [
        ...(allowConfiguredModel
          ? [{ value: '', label: "The agent's configured model" }]
          : []),
        ...chosen.models.map((one) => ({
          value: one,
          label: one === chosen.defaultModel ? `${one} (default)` : one,
        })),
        ...(allowConfiguredModel && model !== '' && !chosen.models.includes(model)
          ? [{ value: model, label: model }]
          : []),
      ]
    : []

  const effortOptions = chosen
    ? [
        ...(allowEffortNotSet
          ? [{ value: '', label: "The agent's configured effort" }]
          : []),
        ...chosen.efforts.map((one) => ({
          value: one,
          label: one === chosen.defaultEffort ? `${one} (default)` : one,
        })),
      ]
    : []

  return (
    <div>
      <RadioGroup
        legend={title}
        hint={
          changed
            ? `${purpose} · chosen for this run`
            : source && sourceText(source)
              ? `${purpose} · from ${sourceText(source)}`
              : purpose
        }
        value={agent}
        onChange={onAgent}
        options={options}
      />

      {chosen && (
        <div className="flex flex-wrap gap-2" style={{ marginTop: 4 }}>
          {chosen.models.length > 0 && (
            <Select
              size="sm"
              value={model}
              onChange={onModel}
              ariaLabel={`${title} model`}
              options={modelOptions}
            />
          )}

          {chosen.efforts.length > 0 && (
            <Select
              size="sm"
              value={effort}
              onChange={onEffort}
              ariaLabel={`${title} effort`}
              options={effortOptions}
            />
          )}

          {showCompactAt && (
            <Select
              size="sm"
              value={compactAt === null ? '' : String(compactAt)}
              onChange={(value) => onCompactAt?.(value === '' ? null : Number(value))}
              ariaLabel={`${title} compaction point`}
              options={compactOptions(harnessPoint, compactAt)}
            />
          )}
        </div>
      )}
    </div>
  )
}
