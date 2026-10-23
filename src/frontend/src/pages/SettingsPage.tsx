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
  newBoardEntry,
  sameBoard,
  saveSettings,
  settled,
  type BoardEntry,
  type BoardRead,
  type BoardSettings,
  type JudgeSettings,
  type Moment,
  type SettingsView,
  type ToolSettings,
} from '../api/settings'

const SECONDARY_BUTTON =
  'flex items-center gap-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken'

/**
 * What was read of the saved board that is the same board as this one, or null for a board that
 * has not been saved yet or has had its owner or number edited since. Matched by board, never by
 * position: removing a middle board must not show one board's columns on another.
 */
const readOf = (view: SettingsView, board: BoardSettings): BoardRead | null => {
  const at = view.settings.boards.findIndex((saved) => sameBoard(saved.board, board))
  return view.boards[at] ?? null
}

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
 * What it exists for: the boards a run starts from ship as one specific GitHub project, whose
 * owner and number are inside the repository, and a run writes column names — "In progress",
 * "In review" — that are true of that project and of nobody else's. Both of those are somebody's
 * answer rather than something code can know.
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

  return (
    <div className="mx-auto max-w-3xl p-6">
      <header className="mb-6">
        <h2 className="text-xl font-semibold text-ink-1">Settings</h2>
        <p className="mt-1 text-sm text-ink-2">
          Which boards this tool runs cards from, and what its own steps mean on each. It ships
          listing the board it was built against, which is almost certainly not yours.
        </p>
      </header>

      <Notice style={{ marginBottom: 24 }}>
        <b>Saving this page changes nothing on GitHub.</b> A run moves its card when it reaches
        one of the moments below, on the board the card is on, and only to the column you choose
        for that moment there. A moment with no column chosen moves nothing.
      </Notice>

      {error && (
        <Notice tone="danger" title="That did not work" style={{ marginBottom: 24 }}>
          {error}
        </Notice>
      )}

      {draft === null && !error && <LoadingLine />}

      {draft && view && (
        <>
          {draft.boards.map((entry, index) => (
            <BoardBlock
              // The list has no other identity, and every field is controlled by the draft.
              key={index}
              number={index + 1}
              entry={entry}
              read={readOf(view, entry.board)}
              canRemove={draft.boards.length > 1}
              onChange={(next) =>
                setDraft({
                  ...draft,
                  boards: draft.boards.map((one, at) => (at === index ? next : one)),
                })
              }
              onRemove={() =>
                setDraft({ ...draft, boards: draft.boards.filter((_, at) => at !== index) })
              }
            />
          ))}

          <div className="mb-6">
            <button
              type="button"
              onClick={() => setDraft({ ...draft, boards: [...draft.boards, newBoardEntry()] })}
              className={SECONDARY_BUTTON}
            >
              <Plus size={16} />
              Add a board
            </button>
          </div>

          <Section title="Runs" blurb="How the tool shares this machine between runs.">
            <Field
              label="Runs at once"
              hint="How many runs may be under way at the same time. The rest wait to start, in the order they were asked for. A run counts from when it starts until it ends, including while it waits for a person or is paused. A retry always starts."
              value={draft.runs.runsAtOnce === 0 ? '' : String(draft.runs.runsAtOnce)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, runsAtOnce: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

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
              hint="The step ends interrupted, so it can be retried, and its run frees its place. An agent is silent while a long command runs, the whole test suite included, so keep this long. 0 turns it off."
              value={String(draft.runs.silenceStopMinutes)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  runs: { ...draft.runs, silenceStopMinutes: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />
          </Section>

          <Section
            title="Loops"
            blurb="How far a run goes on its own before it asks you. A run keeps the numbers it started with."
          >
            <label className="block">
              <span className="text-sm font-medium text-ink-1">Default review level</span>
              <Select
                size="md"
                value={settingsLevelChoices(draft.runs.level, view.levels).value}
                onChange={(level) =>
                  setDraft({ ...draft, runs: { ...draft.runs, level } })
                }
                ariaLabel="Default review level"
                options={settingsLevelChoices(draft.runs.level, view.levels).options}
                style={{ marginTop: 6 }}
              />
              <span className="mt-1 block text-xs text-ink-3">
                How hard the review of a new run is. The person starting a run can pick another
                level beside the agent and model choices.
              </span>
            </label>

            <Field
              label="Rounds of review"
              hint="How many times a review may send the change back for a fix before the run stops and asks you. The loop ends sooner at the first clean review. 1 or more."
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
          </Section>

          <Section
            title="Conflict judge"
            blurb="An agent that reads each run at fixed moments and records what went wrong into a folder on this machine; each session's cost is recorded with it."
          >
            <JudgeFields
              judge={draft.judge}
              saved={view.settings.judge}
              agents={agents}
              agentsFailed={agentsFailed}
              onChange={(judge) => setDraft({ ...draft, judge })}
            />
          </Section>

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
            Stored in{' '}
            <span className="font-mono break-all text-ink-3">{view.filePath}</span>. Deliberately
            not in the repository: that copy ships with the tool, so editing it would fight the next
            update and risk committing your account name into somebody else's project.
          </p>
        </>
      )}
    </div>
  )
}

/** One listed board: where it is, whether it can be read, and what a run's moments mean on it. */
function BoardBlock({
  number,
  entry,
  read,
  canRemove,
  onChange,
  onRemove,
}: {
  number: number
  entry: BoardEntry
  /** Null until the board, as it stands in the fields, has been saved and read. */
  read: BoardRead | null
  canRemove: boolean
  onChange: (entry: BoardEntry) => void
  onRemove: () => void
}) {
  const columns = read?.availableStatuses ?? []
  const missing = read?.missingStatuses ?? []

  return (
    <Section
      title={`Board ${number}`}
      blurb="A GitHub project this tool runs cards from."
    >
      <Field
        label="Owner"
        hint="The GitHub user or organisation that owns the project."
        value={entry.board.owner}
        onChange={(owner) => onChange({ ...entry, board: { ...entry.board, owner } })}
      />

      <Field
        label="Project number"
        hint="The number in the project's own URL — /projects/2 is project number 2."
        value={entry.board.projectNumber === 0 ? '' : String(entry.board.projectNumber)}
        inputMode="numeric"
        onChange={(text) =>
          onChange({
            ...entry,
            board: { ...entry.board, projectNumber: Number(text.replace(/\D/g, '')) || 0 },
          })
        }
      />

      <BoardStatus read={read} />

      <div>
        <h4 className="text-sm font-medium text-ink-1">
          What the tool's moments mean on this board
        </h4>
        <p className="mt-1 mb-4 text-sm leading-relaxed text-ink-2">
          The tool knows a fixed handful of moments in a run. Which of this board's columns each
          one corresponds to is your answer, not something it can work out.
        </p>

        {columns.length === 0 && (
          <p className="mb-4 text-sm text-ink-walk">
            This board's columns cannot be listed until it can be read, so these are shown as
            plain text. Once it can be read they become a list to pick from.
          </p>
        )}

        <div className="flex flex-col gap-4">
          {MOMENTS.map((moment) => (
            <MomentRow
              key={moment}
              moment={moment}
              value={entry.statusMapping[moment]}
              options={columns}
              onChange={(status) =>
                onChange({ ...entry, statusMapping: { ...entry.statusMapping, [moment]: status } })
              }
            />
          ))}
        </div>

        {missing.length > 0 && (
          <Notice tone="caution" size="sm" style={{ marginTop: 16 }}>
            {missing.length === 1 ? 'One setting points' : 'Some settings point'} at a column this
            board does not have — {missing.map((one) => `"${one.status}"`).join(', ')}. Probably a
            renamed or deleted column. Pick again, or leave it and nothing will be written.
          </Notice>
        )}
      </div>

      {canRemove && (
        <div>
          <button type="button" onClick={onRemove} className={SECONDARY_BUTTON}>
            <Trash2 size={16} />
            Remove this board
          </button>
        </div>
      )}
    </Section>
  )
}

/** Whether a board can actually be read, said plainly either way. */
function BoardStatus({ read }: { read: BoardRead | null }) {
  if (read === null) {
    return <p className="mt-1 text-sm text-ink-3">Not read yet. Save to read this board.</p>
  }

  if (read.boardError) {
    return (
      <Notice tone="danger" size="sm" title="This board cannot be read" style={{ marginTop: 4 }}>
        {read.boardError}
      </Notice>
    )
  }

  return (
    <p className="mt-1 flex items-center gap-2 text-sm text-ink-accent">
      <Check size={15} className="shrink-0" />
      Read this board — {read.availableStatuses.length} column
      {read.availableStatuses.length === 1 ? '' : 's'}: {read.availableStatuses.join(', ')}
    </p>
  )
}

function MomentRow({
  moment,
  value,
  options,
  onChange,
}: {
  moment: Moment
  value: string | null
  options: string[]
  onChange: (status: string | null) => void
}) {
  const text = MOMENT_TEXT[moment]
  const toValue = (raw: string) => (raw === '' ? null : raw)

  return (
    <div className="grid gap-3 sm:grid-cols-[1fr_14rem] sm:items-start">
      <div>
        <p className="text-sm font-medium text-ink-1">{text.label}</p>
        <p className="mt-0.5 text-xs leading-relaxed text-ink-3">{text.detail}</p>
      </div>

      {options.length > 0 ? (
        <Select
          size="md"
          value={value ?? ''}
          onChange={(raw) => onChange(toValue(raw))}
          options={[
            // First and default, so the tool that arrives touches nobody's board.
            { value: '', label: 'Leave the card alone' },
            ...options.map((option) => ({ value: option, label: `Move to “${option}”` })),
          ]}
        />
      ) : (
        <input
          type="text"
          value={value ?? ''}
          placeholder="Leave the card alone"
          onChange={(event) => onChange(toValue(event.target.value))}
          className="w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1 placeholder:text-ink-3 focus:border-primary focus:outline-none"
        />
      )}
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
    { value: '', label: 'Off' },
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
  // Until the agents are read, only the picked model and the saved one; after, the agent's own, and
  // the saved one too while the saved agent is picked. The picked model is always an option, so the
  // selector never shows one model while it holds another.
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
        label="Agent"
        hint="Off means runs started from now have no judge. A run keeps the judge it started with."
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
