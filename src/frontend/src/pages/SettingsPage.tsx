import { useCallback, useEffect, useState } from 'react'
import { Check, Save } from 'lucide-react'
import clsx from 'clsx'
import { LoadingLine, Notice, Select, Spinner } from '../ds/components'
import { messageOf } from '../api/http'
import { settingsLevelChoices } from '../api/levels'
import {
  MOMENTS,
  MOMENT_TEXT,
  fetchSettings,
  saveSettings,
  type Moment,
  type SettingsView,
  type ToolSettings,
} from '../api/settings'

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
 * What it exists for: this tool currently assumes one specific GitHub project, whose owner and
 * number ship inside the repository, and a run writes column names — "In progress", "In
 * review" — that are true of that project and of nobody else's. Both of those are somebody's
 * answer rather than something code can know.
 */
export function SettingsPage() {
  const [view, setView] = useState<SettingsView | null>(null)
  const [draft, setDraft] = useState<ToolSettings | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)

  const load = useCallback(async (signal?: AbortSignal) => {
    try {
      const next = await fetchSettings(signal)
      if (signal?.aborted) return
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

  const save = async () => {
    if (!draft) return

    setIsSaving(true)
    setError(null)

    try {
      const next = await saveSettings(draft)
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
          Which board this tool reads, and what its own steps mean on that board.
        </p>
      </header>

      <Notice style={{ marginBottom: 24 }}>
        <b>Saving this page changes nothing on GitHub.</b> A run moves its card when it reaches
        one of the moments below, and only to the column you choose for that moment here. A moment
        with no column chosen moves nothing.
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
            title="Which board"
            blurb="The GitHub project this tool mirrors. It ships pointing at the board it was built against, which is almost certainly not yours."
          >
            <Field
              label="Owner"
              hint="The GitHub user or organisation that owns the project."
              value={draft.board.owner}
              onChange={(owner) => setDraft({ ...draft, board: { ...draft.board, owner } })}
            />

            <Field
              label="Project number"
              hint="The number in the project's own URL — /projects/2 is project number 2."
              value={draft.board.projectNumber === 0 ? '' : String(draft.board.projectNumber)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  board: { ...draft.board, projectNumber: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />

            <BoardStatus view={view} />
          </Section>

          <Section
            title="What the tool's moments mean on your board"
            blurb="The tool knows a fixed handful of moments in a run. Which of your columns each one corresponds to is your answer, not something it can work out."
          >
            {view.availableStatuses.length === 0 && (
              <p className="mb-4 text-sm text-ink-walk">
                Your board's columns cannot be listed until it can be read, so these are shown as
                plain text. Fix the board above and they become a list to pick from.
              </p>
            )}

            <div className="flex flex-col gap-4">
              {MOMENTS.map((moment) => (
                <MomentRow
                  key={moment}
                  moment={moment}
                  value={draft.statusMapping[moment]}
                  options={view.availableStatuses}
                  onChange={(status) =>
                    setDraft({
                      ...draft,
                      statusMapping: { ...draft.statusMapping, [moment]: status },
                    })
                  }
                />
              ))}
            </div>

            {view.missingStatuses.length > 0 && (
              <Notice tone="caution" size="sm" style={{ marginTop: 16 }}>
                {view.missingStatuses.length === 1 ? 'One setting points' : 'Some settings point'}{' '}
                at a column this board does not have —{' '}
                {view.missingStatuses.map((missing) => `"${missing.status}"`).join(', ')}. Probably
                a renamed or deleted column. Pick again, or leave it and nothing will be written.
              </Notice>
            )}
          </Section>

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

/** Whether the configured board can actually be read, said plainly either way. */
function BoardStatus({ view }: { view: SettingsView }) {
  if (view.boardError) {
    return (
      <Notice tone="danger" size="sm" title="This board cannot be read" style={{ marginTop: 4 }}>
        {view.boardError}
      </Notice>
    )
  }

  return (
    <p className="mt-1 flex items-center gap-2 text-sm text-ink-accent">
      <Check size={15} className="shrink-0" />
      Read this board — {view.availableStatuses.length} column
      {view.availableStatuses.length === 1 ? '' : 's'}: {view.availableStatuses.join(', ')}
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
