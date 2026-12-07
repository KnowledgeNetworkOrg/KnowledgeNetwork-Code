import { useEffect, useState } from 'react'
import { fetchProjects, type ProjectSummary } from '../api/board'
import { useComputerProjectsChange } from './useComputerProjectsChange'

/**
 * The projects the app can show, read again whenever this computer's list of projects is saved,
 * since that list decides whose boards are read. A failure leaves the menu with whatever it had.
 */
export function useProjects() {
  const [projects, setProjects] = useState<ProjectSummary[]>([])
  const change = useComputerProjectsChange()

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
  }, [change])

  return projects
}
