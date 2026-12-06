import { useEffect, useId, useRef, useState } from 'react'
import { Check } from 'lucide-react'
import clsx from 'clsx'
import { Caret, Notice } from '../ds/components'
import { afterBranchKey, branchList } from '../api/branchList'
import { messageOf } from '../api/http'
import {
  MOMENTS,
  MOMENT_TEXT,
  fetchBranches,
  type BranchList,
  type IgnoredValue,
  type OldBoardEntry,
  type ProfileValue,
  type ProjectProfile,
  type ProjectView,
} from '../api/settings'
import { ProfileMenu } from '../components/ProfileMenu'
import { IgnoredValues, OldBoards, StorageNote } from './SettingsControls'
import { nextLayerDown, projectLabel } from './settingsScopes'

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
    case 'OwnProfile':
      return profile.profileName === null ? 'your profile' : `your profile '${profile.profileName}'`
    case 'Automatic':
      return "the tool's automatic choice"
    default:
      return source
  }
}

/** One project's tab: where it is, what its shared file says, and how a run there goes. */
export function ProjectTab({
  project,
  draftBranch,
  onPick,
  switching,
  onSwitch,
  ignored,
  oldBoards,
  computerFilePath,
}: {
  project: ProjectView
  draftBranch: string | null
  onPick: (branch: string | null) => void
  switching: boolean
  onSwitch: (name: string | null) => void
  ignored: IgnoredValue[]
  oldBoards: OldBoardEntry[]
  computerFilePath: string
}) {
  const columns = project.availableStatuses
  const missing = project.missingStatuses
  const personalFile = project.profile?.personalFile ?? null

  return (
    <div>
      <h3 className="mb-4 font-medium text-ink-1">{projectLabel(project)}</h3>

      <TreeGroup title="Board and repository">
        <Notice>
          <b>The board and its column mapping are changed by pull request.</b> They are read from
          each project's <span className="font-mono">.kncode/settings.json</span>, so two people
          with the same board share one mapping. A run moves its card when it reaches one of the
          moments below, only to the column that file chooses.
        </Notice>

        <dl className="grid gap-1 text-sm">
          <Row label="Checkout" value={project.path} mono />
          {project.key !== null && <Row label="Project key" value={project.key} />}
          {project.repository !== null && (
            <Row label="Repository" value={project.repository} mono />
          )}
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
            <p className="text-xs text-ink-3">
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
          <p className="text-xs text-ink-3">{project.readProblem}</p>
        )}

        {project.clash !== null && (
          <Notice tone="caution" size="sm">
            {project.clash}
          </Notice>
        )}

        <p className="text-xs text-ink-3">
          From <span className="font-mono break-all">{project.sharedFile}</span>
        </p>

        {project.boardError !== null ? (
          <Notice tone="danger" size="sm" title="No board">
            {project.boardError}
          </Notice>
        ) : (
          <p className="flex items-center gap-2 text-sm text-ink-accent">
            <Check size={15} className="shrink-0" />
            Read this board — {columns.length} column{columns.length === 1 ? '' : 's'}:{' '}
            {columns.join(', ')}
          </p>
        )}

        {project.statusMapping !== null && (
          <div>
            <h4 className="text-sm font-medium text-ink-1">
              What the tool's moments mean on this board
            </h4>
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
                {missing.length === 1 ? 'One setting points' : 'Some settings point'} at a column
                this board does not have — {missing.map((one) => `"${one.status}"`).join(', ')}.
                Probably a renamed or deleted column.
              </Notice>
            )}
          </div>
        )}
      </TreeGroup>

      {project.profile !== null && (
        <TreeGroup title="How a run goes">
          <ProfilePart profile={project.profile} switching={switching} onSwitch={onSwitch} />
        </TreeGroup>
      )}

      <IgnoredValues values={ignored} />
      <OldBoards entries={oldBoards} />

      <StorageNote>
        {personalFile !== null && (
          <>
            The active profile is stored in this project&apos;s{' '}
            <span className="font-mono break-all text-ink-3">{personalFile}</span>.{' '}
          </>
        )}
        The branch this computer reads is stored in{' '}
        <span className="font-mono break-all text-ink-3">{computerFilePath}</span>.
      </StorageNote>
    </div>
  )
}

/** Both groups start open, so every value the page showed before is still visible on arrival. */
function TreeGroup({ title, children }: { title: string; children: React.ReactNode }) {
  const [open, setOpen] = useState(true)

  return (
    <section className="mb-6 rounded-xl border border-rule bg-paper p-5">
      <button
        type="button"
        aria-expanded={open}
        onClick={() => setOpen((was) => !was)}
        className="flex w-full items-center gap-2 text-left"
      >
        <span className="flex text-ink-3">
          <Caret open={open} />
        </span>
        <span className="font-medium text-ink-1">{title}</span>
      </button>
      {open && <div className="mt-3 flex flex-col gap-3">{children}</div>}
    </section>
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
    <>
      <div>
        <p className="text-sm text-ink-1">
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
      </div>

      {profile.problem !== null && (
        <Notice tone="danger" size="sm">
          {profile.problem}
        </Notice>
      )}

      {profile.values.length > 0 && (
        <div>
          <dl className="grid gap-2">
            {profile.values.map((row) => (
              <ProfileValueRow key={row.key} row={row} profile={profile} />
            ))}
          </dl>

          <p className="mt-3 text-xs leading-relaxed text-ink-3">
            A run in a card&apos;s repository that holds its own copy of this profile uses that copy
            first.
          </p>
        </div>
      )}

      {profile.unread.length > 0 && (
        <div>
          <h4 className="text-xs font-medium text-ink-2">Keys this version does not read</h4>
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
    </>
  )
}

function ProfileValueRow({ row, profile }: { row: ProfileValue; profile: ProjectProfile }) {
  const [open, setOpen] = useState(false)
  const layer = nextLayerDown(row)
  const label = PROFILE_VALUE_LABELS[row.key] ?? row.key

  return (
    <div className="grid gap-1 sm:grid-cols-[10rem_1fr] sm:items-start">
      <dt className="text-xs text-ink-3">{label}</dt>
      <dd className="text-sm text-ink-1">
        <span className="flex flex-wrap items-baseline gap-x-2">
          <span>
            {row.value ?? 'Automatic'}{' '}
            <span className="text-xs text-ink-3">
              from {profileSource(profile, row.source)}
            </span>
          </span>
          {layer !== null && (
            <button
              type="button"
              aria-expanded={open}
              aria-label={`${label}: the value your own value hides`}
              onClick={() => setOpen((was) => !was)}
              className="flex text-ink-3 transition-colors hover:text-ink-1"
            >
              <Caret open={open} />
            </button>
          )}
        </span>
        {layer !== null && open && (
          <span className="mt-0.5 block text-xs text-ink-2">
            {layer.value} is from {profileSource(profile, layer.source)}.
          </span>
        )}
      </dd>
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
