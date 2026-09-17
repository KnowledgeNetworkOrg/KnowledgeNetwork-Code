/**
 * One run's live narration, as the API serves it over server-sent events.
 *
 * This is a deliberately small wire shape — a "kind" plus only the fields that kind carries —
 * translated on the backend from its own event vocabulary rather than serialized straight out of
 * .NET's discriminated-union types. See RunEventWire.cs for why: the same "translate at the
 * boundary" rule this project already applies to a vendor's own JSON.
 */
import type { RunStepName } from './runs'

export type RunEventKind =
  | 'started'
  | 'said'
  | 'thought'
  | 'usedTool'
  | 'toolReturned'
  | 'refused'
  | 'allowance'
  | 'trouble'
  | 'finished'

export interface RunEvent {
  /** What a reconnecting tab de-duplicates on, after the backlog is replayed again. */
  sequence: number
  step: RunStepName
  /** Where the step sits in the run, from 0. Unused until the board draws steps by position. */
  position: number
  at: string
  kind: RunEventKind
  text: string | null
  tool: string | null
  summary: string | null
  failed: boolean | null
  model: string | null
  toolCount: number | null
  fiveHourUsed: number | null
  sevenDayUsed: number | null
}

/**
 * Opens a live connection to one run's narration and calls back with each event.
 *
 * Server-sent events, not a websocket: the traffic only ever flows one way, from the API to the
 * page. A browser's own EventSource reconnects on a dropped connection by itself, replaying the
 * backlog the API keeps — which is also why a full queue on the API side is answered by dropping
 * the connection rather than blocking the run: a dropped connection reconnects on its own.
 *
 * The API ends the stream with a named "end" event once the run's own story is over, and that is
 * the caller's signal to stop listening — without it, EventSource would reconnect to a finished
 * run forever, replaying the same backlog on a loop.
 */
export function watchRunEvents(runId: string, onEvent: (event: RunEvent) => void): EventSource {
  const source = new EventSource(`/api/runs/${runId}/events`)

  source.onmessage = (message) => {
    onEvent(JSON.parse(message.data) as RunEvent)
  }

  source.addEventListener('end', () => source.close())

  return source
}
