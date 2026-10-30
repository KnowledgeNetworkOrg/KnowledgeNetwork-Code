import { useCallback, useEffect, useId, useRef, useState } from 'react'
import { Check, Plus, Save, Trash2 } from 'lucide-react'
import clsx from 'clsx'
import { IconButton, LoadingLine, Notice, Select, Spinner, type SelectOption } from '../ds/components'
import { fetchAgents, type AgentEntry } from '../api/agents'
import { afterBranchKey, branchList } from '../api/branchList'
import { messageOf } from '../api/http'
import {
  COMPACTION_POINTS,
  MOMENTS,
  MOMENT_TEXT,
  clearActiveProfile,
  compactionName,
  fetchBranches,
  fetchProjectProfile,
  fetchSettings,
  harnessKeyFor,
  projectName,
  saveSettings,
  setActiveProfile,
  settled,
  type BranchList,
  type HarnessSettings,
  type JudgeSettings,
  type ProjectProfile,
  type ProjectView,
  type SettingsView,
  type ToolSettings,
} from '../api/settings'
import { ProfileMenu } from '../components/ProfileMenu'
import { notifyProfileChange, useProfileChange } from '../hooks/useProfileChange'

const SECONDARY_BUTTON =
  'flex items-center gap-2 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken'

/** The points the page offers; 0 is the agent's own. */
const COMPACTION_OPTIONS: SelectOption[] = [
  { value: '0', label: "Auto (the agent's own)" },
  ...COMPACTION_POINTS.map((point) => ({
    value: String(point),
    label: `${compactionName(point)} tokens`,
  })),
]

const HARNESS_NAMES: Record<string, string> = {
  claude: 'Claude Code',
  opencode: 'opencode',
}

const HARNESS_HINTS: Record<string, string> = {
  claude: "Claude caps this at the model's real window. Auto is Claude's own choice.",
  opencode:
    "opencode compacts when its context reaches this point. It does not cap the point at the service's real window, so pick one the service allows. Auto is its own choice.",
}

const PROFILE_VALUE_LABELS: Record<string, string> = {
  Writer: 'Writer',
  Reviewer: 'Journey reviewer',
  SecondReviewer: 'Second reviewer',
  Judge: 'Conflict judge',
  Level: 'Review level',
  ReviewRounds: 'Review rounds',
  CheckFixes: 'Check fixes',
  ConflictRounds: 'Tries at a merge conflict',
}

/** Where a value came from, in the words the page shows. */
const profileSource = (profile: ProjectProfile, source: string) => {
  switch (source) {
    case 'Profile':
      return profile.profileName === null
        ? 'the team profile'
        : `the profile '${profile.profileName}'${profile.profileCommit === null ? '' : ` at ${profile.profileCommit}`}`
    case 'ShippedProfile':
      return "the tool's default"
    case 'Override':
      return 'your own value'
    case 'Automatic':
      return "the tool's automatic choice"
    default:
      return source
  }
}

/** A checkout path matches ignoring case and a trailing separator, as picks do on the server. */
const samePath = (one: string, other: string) =>
  one.trim().replace(/[\\/]+$/, '').toLowerCase() ===
  other.trim().replace(/[\\/]+$/, '').toLowerCase()

/** Whether two point maps hold the same points, whatever order their keys were written in. */
const samePoints = (one: Record<string, number>, other: Record<string, number>) => {
  const keys = Object.keys(one)

  return keys.length === Object.keys(other).length && keys.every((key) => one[key] === other[key])
}

/**
 * Whether the page holds exactly what the server sent. The point map is compared without order,
 * because deleting and re-adding a row moves its key to the end without changing the setting.
 */
const sameSettings = (one: ToolSettings, other: ToolSettings) => {
  const { harnesses: oneHarnesses, ...oneRest } = one
  const { harnesses: otherHarnesses, ...otherRest } = other

  return (
    JSON.stringify(oneRest) === JSON.stringify(otherRest) &&
    samePoints(oneHarnesses.compactAt, otherHarnesses.compactAt)
  )
}

/**
 * Settings — not a third board.
 *
 * The two boards slide sideways because they are two angles on one workspace. This is not a third
 * angle on that workspace, so it sits off the slider entirely. Keeping it off is what keeps the
 * slide meaning something.
 *
 * The board and its column mapping belong to the team and live in each project's shared
 * `.kncode/settings.json` on GitHub, read at the branch this computer picks; this page shows them
 * and where they came from. What it writes is this computer's file, this person's file, and a
 * project's personal file when its active profile changes.
 */
export function SettingsPage({ onClose }: { onClose: () => void }) {
  const [view, setView] = useState<SettingsView | null>(null)
  const [draft, setDraft] = useState<ToolSettings | null>(null)
  const [agents, setAgents] = useState<AgentEntry[] | null>(null)
  const [agentsFailed, setAgentsFailed] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [isSaving, setIsSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [switching, setSwitching] = useState<string | null>(null)

  const load = useCallback(async (signal?: AbortSignal) => {
    try {
      const read = await fetchSettings(signal)
      if (signal?.aborted) return
      const next = { ...read, settings: settled(read.settings) }
      setView(next)
      setDraft(next.settings)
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

  // A switch made elsewhere, the header's included, changes these blocks too. Only the profiles are
  // read again: the draft may hold edits nobody has saved yet.
  const handledChange = useRef(0)
  const profileChange = useProfileChange()

  useEffect(() => {
    if (profileChange === handledChange.current) return
    handledChange.current = profileChange

    const controller = new AbortController()
    const keyed = (view?.projects ?? []).flatMap((one) =>
      one.key === null || one.owner === null || one.number === null
        ? []
        : [{ path: one.path, owner: one.owner, number: one.number }],
    )

    Promise.all(
      keyed.map((one) =>
        fetchProjectProfile(one.owner, one.number, controller.signal)
          .then((next) => ({ path: one.path, next }))
          .catch(() => null),
      ),
    ).then((answers) => {
      if (controller.signal.aborted) return

      setView((current) =>
        current === null
          ? current
          : {
              ...current,
              projects: current.projects.map((one) => {
                const found = answers.find((answer) => answer?.path === one.path)

                return found ? { ...one, profile: found.next } : one
              }),
            },
      )
    })

    return () => controller.abort()
  }, [profileChange, view])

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
      setDraft(next.settings)
      setSavedAt(new Date())
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setIsSaving(false)
    }
  }

  const switchProfile = async (project: ProjectView, name: string | null) => {
    const profile = project.profile
    if (profile?.owner == null || profile.number == null) return

    setSwitching(project.path)
    setError(null)

    try {
      const next =
        name === null
          ? await clearActiveProfile(profile.owner, profile.number)
          : await setActiveProfile(profile.owner, profile.number, name)

      setView((current) =>
        current === null
          ? current
          : {
              ...current,
              projects: current.projects.map((one) =>
                one.path === project.path ? { ...one, profile: next } : one,
              ),
            },
      )
      notifyProfileChange()
    } catch (caught) {
      setError(messageOf(caught))
    } finally {
      setSwitching(null)
    }
  }

  const isDirty = view !== null && draft !== null && !sameSettings(view.settings, draft)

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

  // A pick equal to the default branch is removed, so the project follows it if GitHub changes it.
  // A changed pick keeps its place, so picking the saved branch again leaves Save unlit.
  const setPick = (path: string, branch: string | null) => {
    if (!draft) return

    const picks = draft.computer.pickedBranches
    const had = picks.some((one) => samePath(one.path, path))

    setDraft({
      ...draft,
      computer: {
        ...draft.computer,
        pickedBranches:
          branch === null
            ? picks.filter((one) => !samePath(one.path, path))
            : had
              ? picks.map((one) => (samePath(one.path, path) ? { ...one, branch } : one))
              : [...picks, { path: path.trim(), branch }],
      },
    })
  }

  const pickOf = (path: string) =>
    draft?.computer.pickedBranches.find((one) => samePath(one.path, path))?.branch ?? null

  return (
    <div className="mx-auto max-w-3xl p-6">
      <header className="mb-6 flex items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-ink-1">Settings</h2>
          <p className="mt-1 text-sm text-ink-2">
            The board and its column mapping belong to each project and are committed in its
            repository. This page names the checkouts this computer serves, and holds your own
            settings.
          </p>
        </div>
        <IconButton tone="chrome" size={24} title="Back to the board" onClick={onClose} />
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
            title="Agents"
            blurb="Each agent compacts automatically when its context fills. Set when each compacts, or leave Auto for the agent's own choice. A point hand-edited outside 100k–1M is used, and stored as the nearest point on the next save."
          >
            <HarnessFields
              harnesses={draft.harnesses}
              saved={view.settings.harnesses}
              agents={agents}
              agentsFailed={agentsFailed}
              onChange={(harnesses) => setDraft({ ...draft, harnesses })}
            />
          </Section>

          <Section
            title="You"
            blurb="Your own settings on this computer. How a run goes — its agents, level and loop limits — is each project's profile and your own override."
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

            <JudgeFields
              judge={draft.judge}
              onChange={(judge) => setDraft({ ...draft, judge })}
            />
          </Section>

          <Section
            title="Projects"
            blurb="Each checkout this computer serves, with the board its committed file names. The board and its mapping change by pull request; the active profile is yours to switch."
          >
            {view.projects.length === 0 && (
              <p className="text-sm text-ink-3">No projects are listed on this computer.</p>
            )}

            <div className="flex flex-col gap-4">
              {view.projects.map((project) => (
                <ProjectBlock
                  key={project.path}
                  project={project}
                  draftBranch={pickOf(project.path)}
                  onPick={(branch) => setPick(project.path, branch)}
                  switching={switching === project.path}
                  onSwitch={(name) => void switchProfile(project, name)}
                />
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
            <span className="font-mono break-all text-ink-3">{view.computerFilePath}</span>, you in{' '}
            <span className="font-mono break-all text-ink-3">{view.userFilePath}</span>, and a
            project's active profile in that project's{' '}
            <span className="font-mono break-all text-ink-3">.kncode/settings.local.json</span>.
          </p>
        </>
      )}
    </div>
  )
}

/** One project: where it is, what its shared file says, and what a run's moments mean on it. */
function ProjectBlock({
  project,
  draftBranch,
  onPick,
  switching,
  onSwitch,
}: {
  project: ProjectView
  draftBranch: string | null
  onPick: (branch: string | null) => void
  switching: boolean
  onSwitch: (name: string | null) => void
}) {
  const named =
    project.key !== null && project.owner !== null && project.number !== null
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
        {project.repository !== null && (
          <BranchRow project={project} draftBranch={draftBranch} onPick={onPick} />
        )}
      </dl>

      {project.readFrom === 'GitHub' &&
        project.branch !== null &&
        project.commit !== null &&
        project.readAt !== null && (
        <p className="mt-2 text-xs text-ink-3">
          Read from GitHub at {project.branch}, commit{' '}
          {project.commit.slice(0, 7)},{' '}
          {new Date(project.readAt).toLocaleString(undefined, {
            dateStyle: 'medium',
            timeStyle: 'short',
          })}
          .
        </p>
      )}

      {project.readProblem !== null && (
        <p className="mt-1 text-xs text-ink-3">{project.readProblem}</p>
      )}

      {project.clash !== null && (
        <Notice tone="caution" size="sm" style={{ marginTop: 12 }}>
          {project.clash}
        </Notice>
      )}

      <p className="mt-3 text-xs text-ink-3">
        From <span className="font-mono break-all">{project.sharedFile}</span>
      </p>

      {project.profile !== null && (
        <ProfilePart profile={project.profile} switching={switching} onSwitch={onSwitch} />
      )}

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

/** One project's active profile, the profiles GitHub offers, and how a run there goes. */
function ProfilePart({
  profile,
  switching,
  onSwitch,
}: {
  profile: ProjectProfile
  switching: boolean
  onSwitch: (name: string | null) => void
}) {
  return (
    <div className="mt-4 rounded-lg border border-rule bg-sunken p-3">
      <h5 className="text-sm font-medium text-ink-1">Profile</h5>

      <p className="mt-1 text-sm text-ink-1">
        Active profile: <span className="font-medium">{profile.activeProfile ?? 'default'}</span>{' '}
        <span className="text-ink-3">— {profile.activeProfileFrom}</span>
      </p>

      {profile.fallback !== null && (
        <p className="mt-1 text-xs text-ink-2">{profile.fallback}</p>
      )}

      {profile.canSwitch && (
        <div className="mt-2">
          <ProfileMenu
            profile={profile}
            label={`Active profile for ${profile.key ?? profile.path}`}
            disabled={switching}
            onChoose={onSwitch}
          />
        </div>
      )}

      {profile.problem !== null && (
        <Notice tone="danger" size="sm" style={{ marginTop: 12 }}>
          {profile.problem}
        </Notice>
      )}

      {profile.values.length > 0 && (
        <div className="mt-3">
          <h6 className="text-xs font-medium text-ink-2">How a run goes</h6>
          <dl className="mt-1 grid gap-2">
            {profile.values.map((row) => (
              <div key={row.key} className="grid gap-1 sm:grid-cols-[10rem_1fr] sm:items-start">
                <dt className="text-xs text-ink-3">
                  {PROFILE_VALUE_LABELS[row.key] ?? row.key}
                </dt>
                <dd className="text-sm text-ink-1">
                  {row.value ?? 'Automatic'}{' '}
                  <span className="text-xs text-ink-3">
                    from {profileSource(profile, row.source)}
                  </span>
                  {row.profileValue !== null && (
                    <span className="mt-0.5 block text-xs text-ink-2">
                      {row.profileValueSource === 'ShippedProfile'
                        ? `The tool's default is ${row.profileValue}.`
                        : `The profile's value is ${row.profileValue}.`}
                    </span>
                  )}
                </dd>
              </div>
            ))}
          </dl>

          <p className="mt-3 text-xs leading-relaxed text-ink-3">
            A run in a card&apos;s repository that holds its own copy of this profile uses that copy
            first.
          </p>
        </div>
      )}

      {profile.unread.length > 0 && (
        <div className="mt-3">
          <h6 className="text-xs font-medium text-ink-2">Keys this version does not read</h6>
          <ul className="mt-1 flex flex-col gap-1">
            {profile.unread.map((unread) => (
              <li key={`${unread.file}-${unread.key}`} className="text-xs">
                <span className="font-mono text-ink-1">{unread.key}</span> in{' '}
                <span className="font-mono break-all text-ink-2">{unread.file}</span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  )
}

function BranchRow({
  project,
  draftBranch,
  onPick,
}: {
  project: ProjectView
  draftBranch: string | null
  onPick: (branch: string | null) => void
}) {
  const [open, setOpen] = useState(false)
  // The draft is what is shown: with no pick in it the project follows the default branch, even
  // while the saved settings still name another.
  const shown = draftBranch ?? project.defaultBranch
  const isDefault =
    shown !== null && project.defaultBranch !== null && shown === project.defaultBranch

  return (
    <div className="flex flex-wrap gap-2">
      <dt className="text-ink-3">Branch</dt>
      <dd className="text-ink-1">
        <button
          type="button"
          onClick={() => setOpen((was) => !was)}
          aria-expanded={open}
          className="text-left underline decoration-dotted underline-offset-2 hover:text-primary-ink"
        >
          {shown === null ? 'The default branch' : shown}
          {isDefault && <span className="text-ink-3"> (default)</span>}
        </button>

        {open && (
          <BranchPicker
            path={project.path}
            defaultBranch={project.defaultBranch}
            onPick={onPick}
            onClose={() => setOpen(false)}
          />
        )}
      </dd>
    </div>
  )
}

function BranchPicker({
  path,
  defaultBranch,
  onPick,
  onClose,
}: {
  path: string
  defaultBranch: string | null
  onPick: (branch: string | null) => void
  onClose: () => void
}) {
  const [text, setText] = useState('')
  const [list, setList] = useState<BranchList | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [highlight, setHighlight] = useState(0)
  const input = useRef<HTMLInputElement>(null)
  const id = useId()

  useEffect(() => {
    input.current?.focus()
  }, [])

  useEffect(() => {
    const controller = new AbortController()

    const timer = window.setTimeout(() => {
      fetchBranches(path, text, controller.signal)
        .then((answer) => {
          if (controller.signal.aborted) return
          setList(answer)
          setError(null)
          setHighlight(0)
        })
        .catch((caught) => {
          if (!controller.signal.aborted) setError(messageOf(caught))
        })
    }, 250)

    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [path, text])

  const names = list === null ? [] : branchList(text, list.defaultBranch, list.branches)
  const active = names.length === 0 ? -1 : Math.min(highlight, names.length - 1)

  const choose = (name: string) => {
    onPick(name === defaultBranch ? null : name)
    onClose()
  }

  const onKeyDown = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'Escape') {
      event.preventDefault()
      onClose()
      return
    }

    if (event.key === 'Enter') {
      event.preventDefault()
      const name = names[active]
      if (name !== undefined) choose(name)
      return
    }

    if (
      event.key === 'ArrowDown' ||
      event.key === 'ArrowUp' ||
      event.key === 'Home' ||
      event.key === 'End'
    ) {
      event.preventDefault()
      setHighlight(afterBranchKey(active, event.key, names.length))
    }
  }

  return (
    <div className="mt-2">
      <input
        ref={input}
        type="text"
        value={text}
        onChange={(event) => {
          setText(event.target.value)
          setHighlight(0)
        }}
        onKeyDown={onKeyDown}
        role="combobox"
        aria-label="Search branches"
        aria-expanded
        aria-controls={`${id}-list`}
        aria-autocomplete="list"
        aria-activedescendant={active >= 0 ? `${id}-${active}` : undefined}
        className="w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1 focus:border-primary focus:outline-none"
      />

      <ul
        id={`${id}-list`}
        role="listbox"
        aria-label="Branches"
        className="mt-1 max-h-56 overflow-y-auto rounded-lg border border-rule bg-raised py-1 text-sm"
      >
        {error !== null && (
          <li role="presentation" className="px-3 py-1.5 text-ink-2">
            {error}
          </li>
        )}

        {error === null && list !== null && names.length === 0 && (
          <li role="presentation" className="px-3 py-1.5 text-ink-3">
            No branch matches.
          </li>
        )}

        {error === null &&
          names.map((name, at) => (
            <li
              key={name}
              id={`${id}-${at}`}
              role="option"
              aria-selected={at === active}
              onMouseDown={(event) => event.preventDefault()}
              onClick={() => choose(name)}
              className={clsx(
                'cursor-pointer px-3 py-1.5 text-ink-1',
                at === active && 'bg-sunken',
              )}
            >
              {name}
            </li>
          ))}

        {error === null && list?.more === true && (
          <li role="presentation" className="px-3 py-1.5 text-xs text-ink-3">
            Type to narrow the list.
          </li>
        )}
      </ul>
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

/** One row per agent: how much context it plans with before it compacts. */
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
    agents?.map((entry) => entry.name) ?? (agentsFailed ? Object.keys(HARNESS_NAMES) : [])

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
        const known = Object.keys(HARNESS_NAMES).find(
          (key) => key.toLowerCase() === name.toLowerCase(),
        )
        const label = known === undefined ? name : HARNESS_NAMES[known]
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
          <SelectField
            key={name}
            label={`${label} compaction point`}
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
        )
      })}

      <p className="text-xs leading-relaxed text-ink-3">
        A lower point can cost more, not less: each compaction is a model call, and the agent can
        re-read what the summary dropped. It helps when a service's real limit is smaller than its
        catalog says.
      </p>
    </>
  )
}

function JudgeFields({
  judge,
  onChange,
}: {
  judge: JudgeSettings
  onChange: (judge: JudgeSettings) => void
}) {
  return (
    <Field
      label="Stop a session after this many minutes"
      hint="A session that runs longer is stopped and recorded as not run. The run never waits longer than this for its judge."
      value={judge.timeLimitMinutes === 0 ? '' : String(judge.timeLimitMinutes)}
      inputMode="numeric"
      onChange={(text) =>
        onChange({ ...judge, timeLimitMinutes: Number(text.replace(/\D/g, '')) || 0 })
      }
    />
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
  const hintId = useId()

  return (
    <label className="block">
      <span className="text-sm font-medium text-ink-1">{label}</span>
      <Select
        size="md"
        ariaLabel={ariaLabel}
        describedBy={hint === undefined ? undefined : hintId}
        value={value}
        onChange={onChange}
        options={options}
        style={{ marginTop: 6 }}
      />
      {hint !== undefined && (
        <span id={hintId} className="mt-1 block text-xs text-ink-3">
          {hint}
        </span>
      )}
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
  const hintId = useId()

  return (
    <div>
      <label className="block">
        <span className="text-sm font-medium text-ink-1">{label}</span>
        <input
          type="text"
          inputMode={inputMode}
          value={value}
          aria-describedby={hintId}
          onChange={(event) => onChange(event.target.value)}
          className={clsx(
            'mt-1.5 w-full rounded-lg border border-rule bg-raised px-3 py-2 text-sm text-ink-1',
            'focus:border-primary focus:outline-none',
          )}
        />
      </label>
      <span id={hintId} className="mt-1 block text-xs text-ink-3">
        {hint}
      </span>
    </div>
  )
}
