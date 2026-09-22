import { useCallback, useEffect, useState } from 'react'
import {
  AlertTriangle,
  Check,
  Info,
  Loader2,
  Save,
  TriangleAlert,
} from 'lucide-react'
import clsx from 'clsx'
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
 * Settings — not a third board.
 *
 * The two boards slide sideways because they are two angles on one workspace. This is not a third
 * angle on that workspace, so it sits off the slider entirely. Keeping it off is what keeps the
 * slide meaning something.
 *
 * What it exists for: this tool currently assumes one specific GitHub project, whose owner and
 * number ship inside the repository, and it plans to write column names — "In progress", "In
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
      setDraft(next.settings)
      setError(null)
    } catch (caught) {
      if (signal?.aborted) return
      setError(caught instanceof Error ? caught.message : String(caught))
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
      setDraft(next.settings)
      setSavedAt(new Date())
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : String(caught))
    } finally {
      setIsSaving(false)
    }
  }

  const isDirty =
    view !== null && draft !== null && JSON.stringify(view.settings) !== JSON.stringify(draft)

  return (
    <div className="mx-auto max-w-3xl p-6">
      <header className="mb-6">
        <h2 className="text-xl font-semibold text-gray-100">Settings</h2>
        <p className="mt-1 text-sm text-gray-400">
          Which board this tool reads, what its own steps mean on that board, and how much
          reviewing a change gets.
        </p>
      </header>

      <Note>
        <b>Nothing here changes anything on GitHub.</b> Writing a card's status back is not built
        yet. This page decides what the tool would be allowed to say when it is — and until a
        column is chosen below, the answer is nothing.
      </Note>

      {error && (
        <div className="mb-6 flex items-start gap-3 rounded-lg border border-red-800 bg-red-950/50 px-4 py-3">
          <AlertTriangle size={18} className="mt-0.5 shrink-0 text-red-400" />
          <div>
            <p className="font-medium text-red-200">That did not work</p>
            <p className="mt-1 text-sm break-words text-red-300">{error}</p>
          </div>
        </div>
      )}

      {draft === null && !error && (
        <div className="flex items-center gap-3 text-gray-400">
          <Loader2 size={18} className="animate-spin" />
          Loading…
        </div>
      )}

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
              <p className="mb-4 text-sm text-amber-300">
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
              <div className="mt-4 flex items-start gap-2.5 rounded-lg border border-amber-800/60 bg-amber-950/30 px-3 py-2.5">
                <TriangleAlert size={15} className="mt-0.5 shrink-0 text-amber-400" />
                <p className="text-sm leading-relaxed text-amber-200">
                  {view.missingStatuses.length === 1 ? 'One setting points' : 'Some settings point'}{' '}
                  at a column this board does not have —{' '}
                  {view.missingStatuses.map((missing) => `"${missing.status}"`).join(', ')}. Probably
                  a renamed or deleted column. Pick again, or leave it and nothing will be written.
                </p>
              </div>
            )}
          </Section>

          <Section
            title="Review"
            blurb="A run copies its rounds when it starts, so changing this never changes a run already under way."
          >
            <Field
              label="Review rounds"
              hint="Each round adds a fresh agent that reviews the change, then a step that fixes what it found, before the build and tests are checked. 0 turns review off."
              value={String(draft.review.rounds)}
              inputMode="numeric"
              onChange={(text) =>
                setDraft({
                  ...draft,
                  review: { ...draft.review, rounds: Number(text.replace(/\D/g, '')) || 0 },
                })
              }
            />
          </Section>

          <div className="flex flex-wrap items-center gap-4">
            <button
              type="button"
              onClick={() => void save()}
              disabled={isSaving || !isDirty}
              className="flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white transition-colors hover:bg-blue-500 disabled:cursor-not-allowed disabled:bg-gray-800 disabled:text-gray-600"
            >
              {isSaving ? <Loader2 size={16} className="animate-spin" /> : <Save size={16} />}
              {isDirty ? 'Save' : 'Saved'}
            </button>

            {savedAt && !isDirty && (
              <span className="flex items-center gap-1.5 text-sm text-emerald-400">
                <Check size={15} />
                Saved at {savedAt.toLocaleTimeString(undefined, { timeStyle: 'medium' })}
              </span>
            )}
          </div>

          <p className="mt-6 border-t border-gray-800 pt-4 text-xs leading-relaxed text-gray-600">
            Stored in{' '}
            <span className="font-mono break-all text-gray-500">{view.filePath}</span>. Deliberately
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
      <div className="mt-1 flex items-start gap-2.5 rounded-lg border border-red-900/70 bg-red-950/30 px-3 py-2.5">
        <AlertTriangle size={15} className="mt-0.5 shrink-0 text-red-400" />
        <div>
          <p className="text-sm font-medium text-red-200">This board cannot be read</p>
          <p className="mt-0.5 text-sm break-words text-red-300/90">{view.boardError}</p>
        </div>
      </div>
    )
  }

  return (
    <p className="mt-1 flex items-center gap-2 text-sm text-emerald-400">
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
        <p className="text-sm font-medium text-gray-200">{text.label}</p>
        <p className="mt-0.5 text-xs leading-relaxed text-gray-500">{text.detail}</p>
      </div>

      {options.length > 0 ? (
        <select
          value={value ?? ''}
          onChange={(event) => onChange(toValue(event.target.value))}
          className="w-full rounded-lg border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-gray-100 focus:border-blue-500 focus:outline-none"
        >
          {/* First and default, so the tool that arrives touches nobody's board. */}
          <option value="">Leave the card alone</option>
          {options.map((option) => (
            <option key={option} value={option}>
              Move to “{option}”
            </option>
          ))}
        </select>
      ) : (
        <input
          type="text"
          value={value ?? ''}
          placeholder="Leave the card alone"
          onChange={(event) => onChange(toValue(event.target.value))}
          className="w-full rounded-lg border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-gray-100 placeholder:text-gray-600 focus:border-blue-500 focus:outline-none"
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
    <section className="mb-6 rounded-xl border border-gray-800 bg-gray-800/40 p-5">
      <h3 className="font-medium text-gray-100">{title}</h3>
      <p className="mt-1 mb-4 text-sm leading-relaxed text-gray-400">{blurb}</p>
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
      <span className="text-sm font-medium text-gray-200">{label}</span>
      <input
        type="text"
        inputMode={inputMode}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        className={clsx(
          'mt-1.5 w-full rounded-lg border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-gray-100',
          'focus:border-blue-500 focus:outline-none',
        )}
      />
      <span className="mt-1 block text-xs text-gray-500">{hint}</span>
    </label>
  )
}

function Note({ children }: { children: React.ReactNode }) {
  return (
    <div className="mb-6 flex items-start gap-3 rounded-lg border border-blue-900/60 bg-blue-950/30 px-4 py-3">
      <Info size={17} className="mt-0.5 shrink-0 text-blue-400" />
      <p className="text-sm leading-relaxed text-blue-100/90">{children}</p>
    </div>
  )
}
