import { useEffect, useState } from 'react'
import { fetchWorkflow, type WorkflowStepApi } from '../api/runs'

/**
 * Read afresh each time rather than kept, so a preview follows the settings as they stand. A failed
 * read says nothing: the card is usable without it.
 */
export function useWorkflow(enabled: boolean) {
  const [steps, setSteps] = useState<WorkflowStepApi[] | null>(null)

  useEffect(() => {
    if (!enabled) return

    const controller = new AbortController()

    fetchWorkflow(controller.signal)
      .then((read) => {
        if (!controller.signal.aborted) setSteps(read)
      })
      .catch(() => {})

    return () => controller.abort()
  }, [enabled])

  return steps
}
