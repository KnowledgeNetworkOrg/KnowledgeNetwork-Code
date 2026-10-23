import { useEffect, useState } from 'react'
import { fetchProjects, type ProjectSummary } from '../api/board'

/** The projects the app can show, read once; a failure leaves the menu with whatever it had. */
export function useProjects() {
  const [projects, setProjects] = useState<ProjectSummary[]>([])

  useEffect(() => {
    const controller = new AbortController()

    fetchProjects(controller.signal)
      .then((next) => {
        if (!controller.signal.aborted) setProjects(next)
      })
      .catch(() => {
        // The board still reads the first listed board when no list is known.
      })

    return () => controller.abort()
  }, [])

  return projects
}
