import { useCallback, useEffect, useState } from 'react'
import { messageOf } from '../api/http'
import {
  deleteRunProfile,
  fetchRunProfiles,
  fetchTeamProfile,
  renameRunProfile,
  saveRunProfile,
  setDefaultRunProfile,
  type RunProfile,
  type RunProfileValues,
  type RunProfiles,
} from '../api/runProfiles'
import type { ProjectView, ReviewLevel } from '../api/settings'
import { notifyProfileChange } from '../hooks/useProfileChange'
import { RunProfilesEditor } from './RunProfilesEditor'
import { copyNameOf, newNameOf, sameName, summaryOf, teamCopyNameOf } from './runProfileWords'

const EMPTY_VALUES: RunProfileValues = {
  writer: null,
  reviewer: null,
  secondReviewer: null,
  judge: null,
  level: null,
  reviewRounds: null,
  checkFixes: null,
  conflictRounds: null,
}

const BUTTON =
  'rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 transition-colors hover:bg-sunken disabled:cursor-not-allowed disabled:text-ink-3'

/** The You tab's run profiles: the person's own list, the default mark and the editor. */
export function RunProfilesSection({
  levels,
  projects,
}: {
  levels: ReviewLevel[]
  projects: ProjectView[]
}) {
  const [data, setData] = useState<RunProfiles | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [menuFor, setMenuFor] = useState<string | null>(null)
  const [renaming, setRenaming] = useState<string | null>(null)
  const [renameText, setRenameText] = useState('')
  const [renameError, setRenameError] = useState<string | null>(null)
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null)
  const [copyOpen, setCopyOpen] = useState(false)
  const [editing, setEditing] = useState<{ name: string; initial: RunProfileValues } | null>(null)

  const load = useCallback(async (signal?: AbortSignal) => {
    try {
      const next = await fetchRunProfiles(undefined, signal)
      if (signal?.aborted) return
      setData(next)
      setLoadError(null)
    } catch (caught) {
      if (!signal?.aborted) setLoadError(messageOf(caught))
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    return () => controller.abort()
  }, [load])

  const profiles = data?.profiles ?? []
  const names = profiles.map((one) => one.name)
  const defaultProfile = profiles.find((one) => one.isDefault) ?? null
  const blocked = data?.problem ?? loadError
  const canWrite = data !== null && blocked === null

  const changed = (next: RunProfiles) => {
    setData(next)
    setActionError(null)
    notifyProfileChange()
  }

  const makeDefault = async (profile: RunProfile) => {
    setBusy(true)
    setActionError(null)

    try {
      changed(await setDefaultRunProfile(profile.name))
    } catch (caught) {
      setActionError(messageOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const startRename = (profile: RunProfile) => {
    setMenuFor(null)
    setRenaming(profile.name)
    setRenameText(profile.name)
    setRenameError(null)
  }

  const saveRename = async (profile: RunProfile) => {
    setBusy(true)
    setRenameError(null)
    setActionError(null)

    try {
      changed(await renameRunProfile(profile.name, renameText))
      setRenaming(null)
      // The editor names the profile it saves to, so it closes rather than following the new name.
      setEditing((current) =>
        current !== null && sameName(current.name, profile.name) ? null : current,
      )
    } catch (caught) {
      setRenameError(messageOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const duplicate = async (profile: RunProfile) => {
    setBusy(true)
    setMenuFor(null)
    setActionError(null)

    try {
      const name = copyNameOf(profile.name, names)
      changed(await saveRunProfile(name, profile.values))
      setEditing({ name, initial: profile.values })
    } catch (caught) {
      setActionError(messageOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const remove = async (profile: RunProfile) => {
    setBusy(true)
    setActionError(null)

    try {
      changed(await deleteRunProfile(profile.name))
      setConfirmDelete(null)
      if (editing?.name === profile.name) setEditing(null)
    } catch (caught) {
      setActionError(messageOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const startNew = () => {
    setEditing({ name: newNameOf(names), initial: defaultProfile?.values ?? EMPTY_VALUES })
    setCopyOpen(false)
    setMenuFor(null)
    setConfirmDelete(null)
    setRenaming(null)
  }

  const copyTeam = async (project: ProjectView, teamName: string) => {
    if (project.owner === null || project.number === null || project.key === null) return

    setBusy(true)
    setCopyOpen(false)
    setActionError(null)

    try {
      const values = await fetchTeamProfile(teamName, {
        owner: project.owner,
        number: project.number,
      })
      const name = teamCopyNameOf(teamName, project.key, names)
      changed(await saveRunProfile(name, values))
    } catch (caught) {
      setActionError(messageOf(caught))
    } finally {
      setBusy(false)
    }
  }

  const teamGroups = projects
    .map((project) => ({ project, names: project.profile?.profiles ?? [] }))
    .filter(
      (group) =>
        group.names.length > 0 &&
        group.project.owner !== null &&
        group.project.number !== null &&
        group.project.key !== null,
    )

  const deleteSentence = (profile: RunProfile) => {
    const picks = projects.filter(
      (project) =>
        project.profile !== null &&
        project.profile.activeProfileFrom === 'your choice' &&
        project.profile.activeProfile !== null &&
        sameName(project.profile.activeProfile, profile.name),
    )

    const base = profile.isDefault
      ? `Delete ${profile.name}? It is your default, so runs will use the team's default until you pick another.`
      : `Delete ${profile.name}?`

    if (picks.length === 0) return base

    // A cleared pick falls to the default that remains, and a team profile of that name keeps the pick.
    const fallback =
      profile.isDefault || defaultProfile === null
        ? "the team's default"
        : `your default '${defaultProfile.name}'`

    const picked = picks.map((project) => {
      const key = project.key ?? project.path
      const teamHasIt = (project.profile?.profiles ?? []).some((one) => sameName(one, profile.name))

      return teamHasIt
        ? `The project '${key}' picks it; after the delete it uses the team profile '${profile.name}'.`
        : `The project '${key}' picks it; after the delete it uses ${fallback}.`
    })

    return `${base} ${picked.join(' ')}`
  }

  return (
    <section aria-labelledby="run-profiles-heading" className="mb-6 rounded-xl border border-rule bg-paper p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h3 id="run-profiles-heading" className="font-medium text-ink-1">
            Run profiles
          </h3>
          <p className="mt-1 text-sm leading-relaxed text-ink-2">
            Your own way for a run to go, kept on this computer beside your other settings.
          </p>
        </div>

        {canWrite && (
          <div className="flex flex-wrap items-start gap-2">
            <button type="button" onClick={startNew} className={BUTTON}>
              New profile
            </button>

            <div className="relative">
              <button
                type="button"
                onClick={() => setCopyOpen((was) => !was)}
                aria-expanded={copyOpen}
                className={BUTTON}
              >
                Copy a team profile ▾
              </button>

              {copyOpen && (
                <div className="absolute right-0 z-10 mt-1 w-64 rounded-lg border border-rule bg-paper p-2 shadow">
                  {teamGroups.length === 0 ? (
                    <p className="px-2 py-1 text-xs text-ink-2">
                      No team profile was found in your projects.
                    </p>
                  ) : (
                    teamGroups.map(({ project, names: teamNames }) => (
                      <div key={project.path} className="py-1">
                        <p className="px-2 text-xs text-ink-3">{project.key ?? project.path}</p>
                        {teamNames.map((teamName) => (
                          <button
                            key={teamName}
                            type="button"
                            onClick={() => void copyTeam(project, teamName)}
                            className="block w-full rounded px-2 py-1 text-left text-sm text-ink-1 hover:bg-sunken"
                          >
                            {teamName}
                          </button>
                        ))}
                      </div>
                    ))
                  )}
                </div>
              )}
            </div>
          </div>
        )}
      </div>

      {blocked !== null && (
        <p role="alert" className="mt-3 text-sm text-ink-2">
          {blocked}
        </p>
      )}

      {data === null && loadError === null && (
        <p className="mt-3 text-sm text-ink-3">Reading your run profiles…</p>
      )}

      {canWrite && profiles.length === 0 && (
        <p className="mt-3 text-sm text-ink-2">
          You have no run profiles; runs use each project&apos;s team default.
        </p>
      )}

      {profiles.length > 0 && (
        <ul className="mt-3 flex flex-col gap-2">
          {profiles.map((profile) => (
            <li key={profile.name} className="text-sm">
              <div className="flex flex-wrap items-center gap-2">
                <button
                  type="button"
                  aria-label={`Make ${profile.name} the default`}
                  aria-pressed={profile.isDefault}
                  disabled={busy}
                  onClick={() => void makeDefault(profile)}
                  className="text-base text-ink-1 disabled:cursor-not-allowed"
                >
                  {profile.isDefault ? '●' : '○'}
                </button>

                {renaming === profile.name ? (
                  <span className="flex flex-col">
                    <input
                      autoFocus
                      type="text"
                      aria-label={`Rename ${profile.name}`}
                      value={renameText}
                      onChange={(event) => setRenameText(event.target.value)}
                      onKeyDown={(event) => {
                        if (event.key === 'Enter') {
                          event.preventDefault()
                          void saveRename(profile)
                        } else if (event.key === 'Escape') {
                          event.preventDefault()
                          setRenaming(null)
                          setRenameError(null)
                        }
                      }}
                      className="w-40 rounded-lg border border-rule bg-raised px-3 py-1.5 text-sm text-ink-1 focus:border-primary focus:outline-none"
                    />
                    {renameError !== null && (
                      <p role="alert" className="mt-1 text-xs text-ink-2">
                        {renameError}
                      </p>
                    )}
                  </span>
                ) : (
                  <>
                    <span className="font-medium text-ink-1">{profile.name}</span>
                    {profile.isDefault && <span className="text-xs text-ink-3">(default)</span>}
                  </>
                )}

                <span className="text-xs text-ink-2">{summaryOf(profile.values)}</span>

                <button
                  type="button"
                  onClick={() =>
                    setEditing((current) =>
                      current !== null && current.name === profile.name
                        ? current
                        : { name: profile.name, initial: profile.values },
                    )
                  }
                  className="ml-auto rounded px-2 py-0.5 text-xs text-ink-2 hover:bg-sunken"
                >
                  Edit
                </button>

                <button
                  type="button"
                  aria-label={`More for ${profile.name}`}
                  aria-expanded={menuFor === profile.name}
                  onClick={() => setMenuFor((was) => (was === profile.name ? null : profile.name))}
                  className="rounded px-2 py-0.5 text-xs text-ink-2 hover:bg-sunken"
                >
                  ⋯
                </button>
              </div>

              {menuFor === profile.name && (
                <div className="mt-1 flex gap-2">
                  <button type="button" onClick={() => startRename(profile)} className={BUTTON}>
                    Rename
                  </button>
                  <button
                    type="button"
                    onClick={() => void duplicate(profile)}
                    disabled={busy}
                    className={BUTTON}
                  >
                    Duplicate
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      setMenuFor(null)
                      setConfirmDelete(profile.name)
                    }}
                    className={BUTTON}
                  >
                    Delete
                  </button>
                </div>
              )}

              {confirmDelete === profile.name && (
                <div className="mt-1 text-xs text-ink-2">
                  <p>{deleteSentence(profile)}</p>
                  <div className="mt-1 flex gap-2">
                    <button
                      type="button"
                      onClick={() => void remove(profile)}
                      disabled={busy}
                      className={BUTTON}
                    >
                      Delete
                    </button>
                    <button
                      type="button"
                      onClick={() => setConfirmDelete(null)}
                      className={BUTTON}
                    >
                      Keep it
                    </button>
                  </div>
                </div>
              )}

              {editing?.name === profile.name && (
                <RunProfilesEditor
                  key={editing.name}
                  name={editing.name}
                  initial={editing.initial}
                  levels={levels}
                  onSaved={(next) => {
                    changed(next)
                    setEditing(null)
                  }}
                  onCancel={() => setEditing(null)}
                />
              )}
            </li>
          ))}
        </ul>
      )}

      {editing !== null && !names.includes(editing.name) && (
        <RunProfilesEditor
          key={editing.name}
          name={editing.name}
          initial={editing.initial}
          levels={levels}
          onSaved={(next) => {
            changed(next)
            setEditing(null)
          }}
          onCancel={() => setEditing(null)}
        />
      )}

      {profiles.length > 0 && (
        <p className="mt-3 text-xs leading-relaxed text-ink-3">
          A run uses your default unless its project picks another profile, or you change it for
          one run.
        </p>
      )}

      {actionError !== null && (
        <p role="alert" className="mt-2 text-xs text-ink-2">
          {actionError}
        </p>
      )}
    </section>
  )
}
