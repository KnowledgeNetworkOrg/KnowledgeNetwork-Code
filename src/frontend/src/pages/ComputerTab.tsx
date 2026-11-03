import clsx from 'clsx'
import { Plus, Trash2 } from 'lucide-react'
import type { IgnoredValue, OldBoardEntry, ToolSettings } from '../api/settings'
import { Field, IgnoredValues, OldBoards, Section, StorageNote } from './SettingsControls'

const SECONDARY_BUTTON =
  'flex items-center gap-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken'

export function ComputerTab({
  settings,
  onChange,
  ignored,
  oldBoards,
  computerFilePath,
}: {
  settings: ToolSettings
  onChange: (settings: ToolSettings) => void
  ignored: IgnoredValue[]
  oldBoards: OldBoardEntry[]
  computerFilePath: string
}) {
  const computer = settings.computer

  const setPaths = (homeRepositories: string[]) =>
    onChange({ ...settings, computer: { ...computer, homeRepositories } })

  return (
    <>
      <Section
        title="This computer"
        blurb="What this computer is called, which checkouts it serves, and how many runs it takes at once."
      >
        <Field
          label="Name"
          hint="The name this computer is known by."
          value={computer.name}
          onChange={(name) => onChange({ ...settings, computer: { ...computer, name } })}
        />

        <div>
          <span className="text-sm font-medium text-ink-1">Projects</span>
          <p className="mt-1 mb-3 text-xs text-ink-3">
            One checkout per project. Each one's committed .kncode/settings.json names its board.
          </p>

          <div className="flex flex-col gap-2">
            {computer.homeRepositories.length === 0 && (
              <p className="text-sm text-ink-3">
                No projects are listed on this computer. Add one below and save to give it its own
                tab.
              </p>
            )}

            {computer.homeRepositories.map((path, at) => (
              <div key={at} className="flex items-center gap-2">
                <input
                  type="text"
                  aria-label={`Project ${at + 1} checkout`}
                  value={path}
                  onChange={(event) =>
                    setPaths(
                      computer.homeRepositories.map((one, index) =>
                        index === at ? event.target.value : one,
                      ),
                    )
                  }
                  className="w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1 focus:border-primary focus:outline-none"
                />
                <button
                  type="button"
                  aria-label={`Remove project ${at + 1}`}
                  onClick={() =>
                    setPaths(computer.homeRepositories.filter((_, index) => index !== at))
                  }
                  className={SECONDARY_BUTTON}
                >
                  <Trash2 size={16} />
                  Remove
                </button>
              </div>
            ))}
          </div>

          <button
            type="button"
            onClick={() => setPaths([...computer.homeRepositories, ''])}
            className={clsx(SECONDARY_BUTTON, 'mt-3')}
          >
            <Plus size={16} />
            Add a project
          </button>
        </div>

        <Field
          label="Runs at once"
          hint="How many runs may be under way at the same time, across every project. The rest wait to start, in the order they were asked for. A retry always starts."
          value={settings.runs.runsAtOnce === 0 ? '' : String(settings.runs.runsAtOnce)}
          inputMode="numeric"
          onChange={(text) =>
            onChange({
              ...settings,
              runs: {
                ...settings.runs,
                runsAtOnce: Number(text.replace(/\D/g, '')) || 0,
              },
            })
          }
        />
      </Section>

      <IgnoredValues values={ignored} />
      <OldBoards entries={oldBoards} />

      <StorageNote>
        This computer is stored in{' '}
        <span className="font-mono break-all text-ink-3">{computerFilePath}</span>.
      </StorageNote>
    </>
  )
}
