import { useEffect, useState } from 'react'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { messageOf } from '../api/http'
import { offeredLevels } from '../api/levels'
import {
  saveRunProfile,
  type RunProfileRole,
  type RunProfileValues,
  type RunProfiles,
} from '../api/runProfiles'
import type { ReviewLevel } from '../api/settings'
import { RadioGroup } from '../ds/components'
import { RolePicker } from '../components/RolePicker'
import { Field } from './SettingsControls'

interface EditorRole {
  /** An agent's name, `off` for the judge, or empty for Not set. */
  agent: string
  model: string
  effort: string
}

interface EditorValues {
  writer: EditorRole
  reviewer: EditorRole
  secondReviewer: EditorRole
  judge: EditorRole
  level: string
  reviewRounds: string
  checkFixes: string
  conflictRounds: string
}

type RoleKey = 'writer' | 'reviewer' | 'secondReviewer' | 'judge'

const blankRole = (): EditorRole => ({ agent: '', model: '', effort: '' })

const roleOf = (role: RunProfileRole | null): EditorRole => {
  if (role === null || !role.agent) return blankRole()

  return {
    agent: role.agent,
    model: role.model ?? '',
    effort: role.effort ?? '',
  }
}

const fromValues = (values: RunProfileValues): EditorValues => ({
  writer: roleOf(values.writer),
  reviewer: roleOf(values.reviewer),
  secondReviewer: roleOf(values.secondReviewer),
  judge: roleOf(values.judge),
  level: values.level ?? '',
  reviewRounds: values.reviewRounds === null ? '' : String(values.reviewRounds),
  checkFixes: values.checkFixes === null ? '' : String(values.checkFixes),
  conflictRounds: values.conflictRounds === null ? '' : String(values.conflictRounds),
})

const roleToValues = (role: EditorRole): RunProfileRole | null => {
  if (role.agent === '') return null
  if (role.agent === 'off') return { agent: 'off', model: null, effort: null }

  return {
    agent: role.agent,
    model: role.model === '' ? null : role.model,
    effort: role.effort === '' ? null : role.effort,
  }
}

const wholeOf = (text: string) => (text.trim() === '' ? null : Number(text))

const wholeProblem = (label: string, text: string): string | null => {
  const trimmed = text.trim()

  return trimmed === '' || Number.isInteger(Number(trimmed))
    ? null
    : `${label} must be a whole number.`
}

const problemOf = (values: EditorValues): string | null =>
  wholeProblem('Review rounds', values.reviewRounds) ??
  wholeProblem('Check fixes', values.checkFixes) ??
  wholeProblem('Conflict rounds', values.conflictRounds)

const toValues = (values: EditorValues): RunProfileValues => ({
  writer: roleToValues(values.writer),
  reviewer: roleToValues(values.reviewer),
  secondReviewer: roleToValues(values.secondReviewer),
  judge: roleToValues(values.judge),
  level: values.level === '' ? null : values.level,
  reviewRounds: wholeOf(values.reviewRounds),
  checkFixes: wholeOf(values.checkFixes),
  conflictRounds: wholeOf(values.conflictRounds),
})

/** The four roles, their agents and models, the level and the loop limits of one profile. */
export function RunProfilesEditor({
  name,
  initial,
  levels,
  onSaved,
  onCancel,
}: {
  name: string
  initial: RunProfileValues
  levels: ReviewLevel[]
  onSaved: (next: RunProfiles) => void
  onCancel: () => void
}) {
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [agentsError, setAgentsError] = useState<string | null>(null)
  const [draft, setDraft] = useState<EditorValues | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    const controller = new AbortController()

    fetchAgents(controller.signal)
      .then((next) => {
        if (controller.signal.aborted) return
        setAgents(next)
        setDraft(fromValues(initial))
      })
      .catch((caught: unknown) => {
        if (!controller.signal.aborted) setAgentsError(messageOf(caught))
      })

    return () => controller.abort()
  }, [initial])

  const changeRole = (key: RoleKey, role: EditorRole) =>
    setDraft((current) => (current === null ? current : { ...current, [key]: role }))

  // A different agent drops the old model and effort, so both stay the agent's configured ones.
  const pickAgent = (key: RoleKey, agent: string) => {
    changeRole(key, { agent, model: '', effort: '' })
  }

  const save = async () => {
    if (draft === null) return

    const problem = problemOf(draft)
    if (problem !== null) {
      setError(problem)
      return
    }

    setSaving(true)
    setError(null)

    try {
      onSaved(await saveRunProfile(name, toValues(draft)))
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setSaving(false)
    }
  }

  const rolePicker = (key: RoleKey, title: string, purpose: string, allowOff = false) => {
    const role = draft?.[key] as EditorRole

    return (
      <RolePicker
        title={title}
        purpose={purpose}
        agents={agents ?? []}
        agent={role.agent}
        model={role.model}
        effort={role.effort}
        allowNotSet
        allowOff={allowOff}
        allowConfiguredModel
        allowEffortNotSet
        showCompactAt={false}
        onAgent={(agent) => pickAgent(key, agent)}
        onModel={(model) => changeRole(key, { ...role, model })}
        onEffort={(effort) => changeRole(key, { ...role, effort })}
      />
    )
  }

  return (
    <div className="mt-2 rounded-lg border border-rule bg-raised p-3">
      <h4 className="text-sm font-medium text-ink-1">{name}</h4>

      {agents === null && agentsError === null && (
        <p className="mt-2 text-xs text-ink-3">Asking the agents…</p>
      )}

      {agentsError !== null && (
        <div className="mt-2">
          <p className="text-xs text-ink-2">{agentsError}</p>
          <button
            type="button"
            onClick={onCancel}
            className="mt-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken"
          >
            Cancel
          </button>
        </div>
      )}

      {draft !== null && (
        <div className="mt-3 flex flex-col gap-3">
          {rolePicker('writer', 'Writer', 'writes and fixes')}
          {rolePicker('reviewer', 'Reviewer', 'reviews')}
          {rolePicker('secondReviewer', 'Second reviewer', 'signs off')}
          {rolePicker('judge', 'Judge', 'settles a merge conflict', true)}

          <RadioGroup
            legend="Review level"
            value={draft.level}
            onChange={(level) => setDraft({ ...draft, level })}
            options={[
              { value: '', label: 'Not set' },
              ...offeredLevels(levels).map((level) => ({
                value: level.name,
                label: level.name,
                detail: level.description,
              })),
            ]}
          />

          <Field
            label="Review rounds"
            hint="1 or more, or blank for not set."
            value={draft.reviewRounds}
            inputMode="numeric"
            onChange={(reviewRounds) => setDraft({ ...draft, reviewRounds })}
          />

          <Field
            label="Check fixes"
            hint="1 or more, or blank for not set."
            value={draft.checkFixes}
            inputMode="numeric"
            onChange={(checkFixes) => setDraft({ ...draft, checkFixes })}
          />

          <Field
            label="Conflict rounds"
            hint="1 or more, or blank for not set."
            value={draft.conflictRounds}
            inputMode="numeric"
            onChange={(conflictRounds) => setDraft({ ...draft, conflictRounds })}
          />

          <div className="flex flex-wrap items-center gap-3">
            <button
              type="button"
              onClick={() => void save()}
              disabled={saving}
              aria-label="Save profile"
              className="rounded-lg bg-primary px-3 py-1.5 text-sm font-medium text-ink-inverse transition-colors hover:bg-primary-ink disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
            >
              Save
            </button>
            <button
              type="button"
              onClick={onCancel}
              className="rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken"
            >
              Cancel
            </button>
            {error !== null && (
              <span role="alert" className="text-xs text-ink-2">
                {error}
              </span>
            )}
          </div>
        </div>
      )}
    </div>
  )
}
