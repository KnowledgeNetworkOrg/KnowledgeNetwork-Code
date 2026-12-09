import type { IgnoredValue, ProjectView, ReviewLevel, ToolSettings } from '../api/settings'
import { RunProfilesSection } from './RunProfilesSection'
import { Field, IgnoredValues, Section, StorageNote } from './SettingsControls'

export function YouTab({
  settings,
  onChange,
  ignored,
  userFilePath,
  levels,
  projects,
}: {
  settings: ToolSettings
  onChange: (settings: ToolSettings) => void
  ignored: IgnoredValue[]
  userFilePath: string
  levels: ReviewLevel[]
  projects: ProjectView[]
}) {
  const { runs, judge } = settings

  return (
    <>
      <RunProfilesSection levels={levels} projects={projects} />

      <Section
        title="You"
        blurb="Your own settings on this computer. How a run goes — its agents, level and loop limits — is each project's pick of a profile, and your own run profiles on this tab."
      >
        <Field
          label="Say so after this many silent minutes"
          hint="No word from the agent for this long, and its step says so. Nothing is ended. 0 turns it off."
          value={String(runs.silenceNoteMinutes)}
          inputMode="numeric"
          onChange={(text) =>
            onChange({
              ...settings,
              runs: { ...runs, silenceNoteMinutes: Number(text.replace(/\D/g, '')) || 0 },
            })
          }
        />

        <Field
          label="Stop the step after this many silent minutes"
          hint="The step ends interrupted, so it can be retried, and its run frees its place. 0 turns it off."
          value={String(runs.silenceStopMinutes)}
          inputMode="numeric"
          onChange={(text) =>
            onChange({
              ...settings,
              runs: { ...runs, silenceStopMinutes: Number(text.replace(/\D/g, '')) || 0 },
            })
          }
        />

        <Field
          label="Release an ended run's working copy after this many days"
          hint="Checked when the tool starts. The run stays on its card and its branch stays on GitHub, but it can no longer be retried; run again is still there. 0 means never."
          value={String(runs.releaseEndedRunsAfterDays)}
          inputMode="numeric"
          onChange={(text) =>
            onChange({
              ...settings,
              runs: { ...runs, releaseEndedRunsAfterDays: Number(text.replace(/\D/g, '')) || 0 },
            })
          }
        />

        <Field
          label="Stop a session after this many minutes"
          hint="A session that runs longer is stopped and recorded as not run. The run never waits longer than this for its judge."
          value={judge.timeLimitMinutes === 0 ? '' : String(judge.timeLimitMinutes)}
          inputMode="numeric"
          onChange={(text) =>
            onChange({
              ...settings,
              judge: { ...judge, timeLimitMinutes: Number(text.replace(/\D/g, '')) || 0 },
            })
          }
        />
      </Section>

      <IgnoredValues values={ignored} />

      <StorageNote>
        You are stored in <span className="font-mono break-all text-ink-3">{userFilePath}</span>.
        Your run profiles are kept in the same file,{' '}
        <span className="font-mono break-all text-ink-3">~/.kncode/settings.json</span>.
      </StorageNote>
    </>
  )
}
