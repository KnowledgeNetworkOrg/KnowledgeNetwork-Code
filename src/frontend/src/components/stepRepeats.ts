import type { Run } from '../api/runs'

/** How many times a step's name has come up in the run, up to and including this step. */
export const timesOf = (run: Run, position: number) => {
  const name = run.steps[position].name.toLowerCase()

  return run.steps.slice(0, position + 1).filter((step) => step.name.toLowerCase() === name).length
}
