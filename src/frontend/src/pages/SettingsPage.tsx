import { useCallback, useEffect, useState } from 'react'
import { Check, Plus, Save, Trash2 } from 'lucide-react'
import clsx from 'clsx'
import { LoadingLine, Notice, Select, Spinner, type SelectOption } from '../ds/components'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { judgeEffortOptions } from '../components/judgeEffortOptions'
import { messageOf } from '../api/http'
import { settingsLevelChoices } from '../api/levels'
import {
  MOMENTS,
  MOMENT_TEXT,
  fetchSettings,
  projectName,
  saveSettings,
  settled,
  type JudgeSettings,
  type ProjectView,
  type SettingsView,
  type ToolSettings,
} from '../api/settings'

const SECONDARY_BUTTON =
  'flex items-center gap-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken'

/**
 * The settings to edit. A stored default that is no review level at all is shown as Balanced, so it
 * is saved as Balanced too, rather than sent back as text the server refuses.
 */
const withKnownLevel = (view: SettingsView): ToolSettings => ({
  ...view.settings,
  runs: {
    ...view.settings.runs,
    level: settingsLevelChoices(view.settings.runs.level, view.levels).value,
  },
})

/**
 * Settings — not a third board.
 *
 * The two boards slide sideways because they are two angles on one workspace. This is not a third
 * angle on that workspace, so it sits off the slider entirely. Keeping it off is what keeps the
 * slide meaning something.
 *
 * The board and its column mapping belong to the team and live in each project's committed
 * `.kncode/settings.json`; this page shows them and where they came from. What it writes is this
 * computer's file and this person's file.
 */
export function SettingsPage() {
  const [view, setView] = useState<SettingsView | null>(null)
  const [draft, setDraft] = useState<ToolSettings | null>(null)
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [agentsFailed, setAgentsFailed] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)

  const load = useCallback(async (signal?: AbortSignal) => {
    try {
      const read = await fetchSettings(signal)
      if (signal?.aborted) return
      const next = { ...read, settings: settled(read.settings) }
      setView(next)
      setDraft(withKnownLevel(next))
      setError(null)
    } catch (caught) {
      if (signal?.aborted) return
      setError(messageOf(caught))
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    return () => controller.abort()
  }, [load])

  useEffect(() => {
    const controller = new AbortController()

    fetchAgents(controller.signal)
      .then((next) => {
        if (!controller.signal.aborted) setAgents(next)
      })
      .catch(() => {
        if (!controller.signal.aborted) setAgentsFailed(true)
      })

    return () => controller.abort()
  }, [])

  const save = async () => {
    if (!draft) return

    setIsSaving(true)
    setError(null)

    try {
      const saved = await saveSettings(draft)
      const next = { ...saved, settings: settled(saved.settings) }
      setView(next)
      setDraft(withKnownLevel(next))
      setSavedAt(new Date())
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setIsSaving(false)
    }
  }

  const isDirty =
    view !== null && draft !== null && JSON.stringify(view.settings) !== JSON.stringify(draft)

  const setPath = (at: number, path: string) => {
    if (!draft) return
    setDraft({
      ...draft,
      computer: {
        ...draft.computer,
        homeRepositories: draft.computer.homeRepositories.map((one, index) =>
          index === at ? path : one,
        ),
      },
    })
  }

  const removePath = (at: number) => {
    if (!draft) return
    setDraft({
      ...draft,
      computer: {
        ...draft.computer,
        homeRepositories: draft.computer.homeRepositories.filter((_, index) => index !== at),
      },
    })
  }

  const addPath = () => {
    if (!draft) return
    setDraft({
      ...draft,
      computer: {
        ...draft.computer,
        homeRepositories: [...draft.computer.homeRepositories, ''],
      },
    })
  }

  return (
    <div className="mx-auto max-w-3xl p-6">
      <header className="mb-6">
        <h2 className="text-xl font-semibold text-ink-1">Settings</h2>
        <p className="mt-1 text-sm text-ink-2">
          The board and its column mapping belong to each project and are committed in its
          repository. This page names the checkouts this computer serves, and holds your own
          settings.
        </p>
      </header>

      <Notice style={{ marginBottom: 24 }}>
        <b>The board and its column mapping are changed by pull request.</b> They are read from each
        project's <span className="font-mono">.kncode/settings.json</span>, so two people with the
        same board share one mapping. A run moves its card when it reaches one of the moments below,
        only to the column that file chooses.
      </Notice>

      {error && (
        <Notice tone="danger" title="That did not work" style={{ marginBottom: 24 }}>
          {error}
        </Notice>
      )}

      {draft === null && !error && <LoadingLine />}

      {draft && view && (
        <>
          <Section
            title="This computer"
            blurb="What this computer is called, which checkouts it serves, and how many runs it takes at once."
          >
            <Field
              label="Name"
              hint="The name this computer is known by."
              value={draft.computer.name}
              onChange={(name) =>
                setDraft({ ...draft, computer: { ...draft.computer, name } })
              }
            />

            <div>
              <span className="text-sm font-medium text-ink-1">Projects</span>
              <p className="mt-1 mb-3 text-xs text-ink-3">
                One checkout per project. Each one's committed .kncode/settings.json names its
                board.
              </p>

              <div className="flex flex-col gap-2">
                {draft.computer.homeRepositories.map((path, at) => (
                  <div key={at} className="flex items-center gap-2">
                    <input
                      type="text"
                      aria-label={`Project ${at + 1} checkout`}
                      value={path}
                      onChange={(event) => setPath(at, event.target.value)}
                      className="w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1 focus:border-primary focus:outline-none"
                    />
                    <button
                      type="button"
                      aria-label={`Remove project ${at + 1}`}
                      onClick={() => removePath(at)}
                      className={SECONDARY_BUTTON}
                    >
                      <Trash2 size={16} />
                      Remove
                    </button>
                  </div>
                ))}
              </div>

              <button type="button" onClick={addPath} className={clsx(SECONDARY_BUTTON, 'mt-3')}>
                <Plus size={16} />
                Add a project
              </button>
            </div>

            <Field
              label="Runs at once"
              hint="How many runs may be under way at the same time, across every project. The rest wait to start, in the order they were asked for. A retry always starts."
              value={draft.runs.runsAtOnce === 0 ? '' : String(draft.runs.runsAtOnce)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, runsAtOnce: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />
          </Section>

          <Section
            title="You"
            blurb="Your own settings on this computer. The level, the loop limits and the judge's pick become your own setting per project once profiles arrive."
          >
            <Field
              label="Say so after this many silent minutes"
              hint="No word from the agent for this long, and its step says so. Nothing is ended. 0 turns it off."
              value={String(draft.runs.silenceNoteMinutes)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, silenceNoteMinutes: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <Field
              label="Stop the step after this many silent minutes"
              hint="The step ends interrupted, so it can be retried, and its run frees its place. 0 turns it off."
              value={String(draft.runs.silenceStopMinutes)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, silenceStopMinutes: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <label className="block">
              <span className="text-sm font-medium text-ink-1">Default review level</span>
              <Select
                size="md"
                value={settingsLevelChoices(draft.runs.level, view.levels).value}
                onChange={(level) => setDraft({ ...draft, runs: { ...draft.runs, level } })}
                ariaLabel="Default review level"
                options={settingsLevelChoices(draft.runs.level, view.levels).options}
                style={{ marginTop: 6 }}
              />
              <span className="mt-1 block text-xs text-ink-3">
                How hard the review of a new run is. This becomes your own setting per project once
                profiles arrive.
              </span>
            </label>

            <Field
              label="Rounds of review"
              hint="How many times a review may send the change back for a fix before the run stops and asks you. 1 or more."
              value={draft.runs.reviewRounds === 0 ? '' : String(draft.runs.reviewRounds)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, reviewRounds: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <Field
              label="Fixes for a failing check"
              hint="How many times the agent may fix the build and tests before the run stops and asks you. 1 or more."
              value={draft.runs.checkFixes === 0 ? '' : String(draft.runs.checkFixes)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, checkFixes: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <Field
              label="Tries at a merge conflict"
              hint="How many times the agent may resolve a conflict with the base branch before Land stops and asks you. 1 or more."
              value={draft.runs.conflictRounds === 0 ? '' : String(draft.runs.conflictRounds)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, conflictRounds: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <JudgeFields
              judge={draft.judge}
              saved={view.settings.judge}
              agents={agents}
              agentsFailed={agentsFailed}
              onChange={(judge) => setDraft({ ...draft, judge })}
            />
          </Section>

          <Section
            title="Projects"
            blurb="Each checkout this computer serves, with the board its committed file names. These are read-only: a team changes them by pull request."
          >
            {view.projects.length === 0 && (
              <p className="text-sm text-ink-3">No projects are listed on this computer.</p>
            )}

            <div className="flex flex-col gap-4">
              {view.projects.map((project) => (
                <ProjectBlock key={project.path} project={project} />
              ))}
            </div>
          </Section>

          {view.ignored.length > 0 && (
            <Section
              title="Ignored values"
              blurb="These sit in a file that has no effect on them. Nothing is deleted; they are only reported."
            >
              <ul className="flex flex-col gap-3">
                {view.ignored.map((ignored, at) => (
                  <li key={at} className="text-sm">
                    <span className="font-mono text-ink-1">{ignored.key}</span> in{' '}
                    <span className="font-mono break-all text-ink-2">{ignored.file}</span>
                    <span className="mt-0.5 block text-xs text-ink-3">{ignored.why}</span>
                  </li>
                ))}
              </ul>
            </Section>
          )}

          {view.oldBoards.length > 0 && (
            <Section
              title="Boards from your old settings file"
              blurb="Each board from the one settings file, ready to commit into a project. This panel goes once a project's shared file names the same board."
            >
              <div className="flex flex-col gap-4">
                {view.oldBoards.map((old, at) => (
                  <div key={at} className="rounded-lg border border-rule bg-raised p-3">
                    <h4 className="text-sm font-medium text-ink-1">{old.board}</h4>
                    <pre className="mt-2 overflow-x-auto rounded bg-sunken p-3 text-xs text-ink-1">
                      {old.settingsText}
                    </pre>
                    {old.projectPath !== null ? (
                      <p className="mt-2 text-xs text-ink-2">
                        Commit this file in{' '}
                        <span className="font-mono break-all">{old.projectPath}</span>.
                      </p>
                    ) : (
                      <p className="mt-2 text-xs text-ink-2">{old.advice}</p>
                    )}
                  </div>
                ))}
              </div>
            </Section>
          )}

          <div className="flex flex-wrap items-center gap-4">
            <button
              type="button"
              onClick={() => void save()}
              disabled={isSaving || !isDirty}
              className="flex items-center gap-2 rounded-lg bg-primary px-4 py-2 text-sm font-medium text-ink-inverse transition-colors hover:bg-primary-ink disabled:cursor-not-allowed disabled:bg-sunken disabled:text-ink-3"
            >
              {isSaving ? <Spinner size={16} /> : <Save size={16} />}
              {isDirty ? 'Save' : 'Saved'}
            </button>

            {savedAt && !isDirty && (
              <span className="flex items-center gap-1.5 text-sm text-ink-accent">
                <Check size={15} />
                Saved at {savedAt.toLocaleTimeString(undefined, { timeStyle: 'medium' })}
              </span>
            )}
          </div>

          <p className="mt-6 border-t border-hair pt-4 text-xs leading-relaxed text-ink-3">
            This computer is stored in{' '}
            <span className="font-mono break-all text-ink-3">{view.computerFilePath}</span>, and you
            in <span className="font-mono break-all text-ink-3">{view.userFilePath}</span>.
          </p>
        </>
      )}
    </div>
  )
}

/** One project: where it is, what its committed file says, and what a run's moments mean on it. */
function ProjectBlock({ project }: { project: ProjectView }) {
  const named =
    project.owner !== null && project.number !== null
      ? projectName(project.owner, project.number, project.title)
      : project.path

  const columns = project.availableStatuses
  const missing = project.missingStatuses

  return (
    <div className="rounded-xl border border-rule bg-paper p-5">
      <h4 className="font-medium text-ink-1">{named}</h4>

      <dl className="mt-3 grid gap-1 text-sm">
        <Row label="Checkout" value={project.path} mono />
        {project.key !== null && <Row label="Project key" value={project.key} />}
        {project.repository !== null && <Row label="Repository" value={project.repository} mono />}
        {project.repositoryProblem !== null && (
          <p className="text-xs text-ink-2">{project.repositoryProblem}</p>
        )}
      </dl>

      {project.clash !== null && (
        <Notice tone="caution" size="sm" style={{ marginTop: 12 }}>
          {project.clash}
        </Notice>
      )}

      <p className="mt-3 text-xs text-ink-3">
        From <span className="font-mono break-all">{project.sharedFile}</span>
      </p>

      {project.boardError !== null ? (
        <Notice tone="danger" size="sm" title="No board" style={{ marginTop: 8 }}>
          {project.boardError}
        </Notice>
      ) : (
        <p className="mt-2 flex items-center gap-2 text-sm text-ink-accent">
          <Check size={15} className="shrink-0" />
          Read this board — {columns.length} column{columns.length === 1 ? '' : 's'}:{' '}
          {columns.join(', ')}
        </p>
      )}

      {project.statusMapping !== null && (
        <div className="mt-4">
          <h5 className="text-sm font-medium text-ink-1">
            What the tool's moments mean on this board
          </h5>
          <div className="mt-2 flex flex-col gap-2">
            {MOMENTS.map((moment) => (
              <div key={moment} className="grid gap-1 sm:grid-cols-[1fr_14rem] sm:items-start">
                <span className="text-sm text-ink-2">{MOMENT_TEXT[moment].label}</span>
                <span className="text-sm text-ink-1">
                  {project.statusMapping?.[moment] ?? (
                    <span className="text-ink-3">Leave the card alone</span>
                  )}
                </span>
              </div>
            ))}
          </div>

          {missing.length > 0 && (
            <Notice tone="caution" size="sm" style={{ marginTop: 12 }}>
              {missing.length === 1 ? 'One setting points' : 'Some settings point'} at a column this
              board does not have — {missing.map((one) => `"${one.status}"`).join(', ')}. Probably a
              renamed or deleted column.
            </Notice>
          )}
        </div>
      )}
    </div>
  )
}

function Row({ label, value, mono }: { label: string; value: string; mono?: boolean }) {
  return (
    <div className="flex flex-wrap gap-2">
      <dt className="text-ink-3">{label}</dt>
      <dd className={clsx('text-ink-1', mono && 'font-mono break-all')}>{value}</dd>
    </div>
  )
}

// The saved choice is always one of the options, even when the agents' list lacks it, could not be
// read, or the person has moved off it, so the page never shows a blank and a save never writes a
// different agent or model.
function JudgeFields({
  judge,
  saved,
  agents,
  agentsFailed,
  onChange,
}: {
  judge: JudgeSettings
  /** The judge as last saved, which stays on offer whatever is picked. */
  saved: JudgeSettings
  /** Null while the agents are being read, or when they could not be. */
  agents: AgentEntry[] | null
  agentsFailed: boolean
  onChange: (judge: JudgeSettings) => void
}) {
  const agent = judge.agent
  const model = judge.model ?? ''
  const savedModel = saved.model ?? ''
  const effort = judge.effort ?? ''
  const chosen = agents?.find((entry) => entry.name === agent)
  const effortOptions = judgeEffortOptions(judge, saved, agents)

  const agentOptions: SelectOption[] = [
    { value: '', label: 'No judge' },
    ...(agents ?? []).map((entry) => ({
      value: entry.name,
      label: entry.available
        ? entry.name
        : `${entry.name} (not available: ${entry.unavailableReason ?? 'no reason given'})`,
    })),
  ]
  if (saved.agent !== '' && !(agents ?? []).some((entry) => entry.name === saved.agent)) {
    agentOptions.push({
      value: saved.agent,
      label: agents === null ? saved.agent : `${saved.agent} (not listed)`,
    })
  }

  const configured: SelectOption = { value: '', label: "The agent's configured model" }
  const unlisted = (one: string): SelectOption => ({
    value: one,
    label: agents === null ? one : `${one} (not listed by ${agent})`,
  })
  const modelOptions: SelectOption[] =
    agents === null
      ? []
      : [
          configured,
          ...(chosen?.models ?? []).map((one) => ({
            value: one,
            label: one === chosen?.defaultModel ? `${one} (default)` : one,
          })),
        ]
  const kept = [model, ...(agent === saved.agent && savedModel !== '' ? [savedModel] : [])]
  for (const one of kept) {
    if (modelOptions.some((option) => option.value === one)) continue
    modelOptions.push(one === '' ? configured : unlisted(one))
  }

  return (
    <>
      <SelectField
        label="Conflict judge"
        hint="No judge means runs started from now have no judge. A run keeps the judge it started with."
        ariaLabel="Conflict judge agent"
        value={agent}
        options={agentOptions}
        onChange={(next) => onChange({ ...judge, agent: next, model: '', effort: '' })}
      />

      {agent !== '' && (
        <SelectField
          label="Model"
          ariaLabel="Conflict judge model"
          value={model}
          options={modelOptions}
          onChange={(next) => onChange({ ...judge, model: next })}
        />
      )}

      {effortOptions !== null && (
        <SelectField
          label="Effort"
          ariaLabel="Conflict judge effort"
          value={effort}
          options={effortOptions}
          onChange={(next) => onChange({ ...judge, effort: next })}
        />
      )}

      {agentsFailed && (
        <Notice tone="caution" size="sm">
          The agents could not be read, so only the saved choice is shown.
        </Notice>
      )}

      <Field
        label="Stop a session after this many minutes"
        hint="A session that runs longer is stopped and recorded as not run. The run never waits longer than this for its judge."
        value={judge.timeLimitMinutes === 0 ? '' : String(judge.timeLimitMinutes)}
        inputMode="numeric"
        onChange={(text) =>
          onChange({ ...judge, timeLimitMinutes: Number(text.replace(/\D/g, '')) || 0 })
        }
      />
    </>
  )
}

function Section({
  title,
  blurb,
  children,
}: {
  title: string
  blurb: string
  children: React.ReactNode
}) {
  return (
    <section className="mb-6 rounded-xl border border-rule bg-paper p-5">
      <h3 className="font-medium text-ink-1">{title}</h3>
      <p className="mt-1 mb-4 text-sm leading-relaxed text-ink-2">{blurb}</p>
      <div className="flex flex-col gap-4">{children}</div>
    </section>
  )
}

// A labelled selector laid out as `Field` is: the page's `Field` takes text only.
function SelectField({
  label,
  hint,
  ariaLabel,
  value,
  options,
  onChange,
}: {
  label: string
  hint?: string
  ariaLabel: string
  value: string
  options: SelectOption[]
  onChange: (value: string) => void
}) {
  return (
    <label className="block">
      <span className="text-sm font-medium text-ink-1">{label}</span>
      <Select
        size="md"
        ariaLabel={ariaLabel}
        value={value}
        onChange={onChange}
        options={options}
        style={{ marginTop: 6 }}
      />
      {hint !== undefined && <span className="mt-1 block text-xs text-ink-3">{hint}</span>}
    </label>
  )
}

function Field({
  label,
  hint,
  value,
  inputMode,
  onChange,
}: {
  label: string
  hint: string
  value: string
  inputMode?: 'numeric'
  onChange: (value: string) => void
}) {
  return (
    <label className="block">
      <span className="text-sm font-medium text-ink-1">{label}</span>
      <input
        type="text"
        inputMode={inputMode}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        className={clsx(
          'mt-1.5 w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1',
          'focus:border-primary focus:outline-none',
        )}
      />
      <span className="mt-1 block text-xs text-ink-3">{hint}</span>
    </label>
  )
}
