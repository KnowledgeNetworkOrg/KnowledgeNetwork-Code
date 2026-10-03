import clsx from 'clsx'
import {
  AlertTriangle,
  Bot,
  Gauge,
  MessageSquare,
  ShieldAlert,
  Terminal,
  Undo2,
} from 'lucide-react'
import type { RunEvent } from '../api/runEvents'
import type { DrawnStepState } from '../api/runs'

/**
 * What actually happened inside one agent step, rather than a shell transcript.
 *
 * This is the second half of the test: a step on the run board draws before it runs, and
 * opening it shows the agent's own narration — what it said, which tool it used, whether a tool
 * answered or refused — translated into words rather than replayed as raw process output.
 */
export function StepTranscript({ events, state }: { events: RunEvent[]; state: DrawnStepState }) {
  if (events.length === 0) {
    return <p className="px-1 py-2 text-xs text-ink-3">{emptyMessage(state)}</p>
  }

  return (
    <ol className="max-h-64 space-y-1.5 overflow-y-auto rounded-md bg-sunken px-2 py-2">
      {events.map((event) => (
        <TranscriptLine key={event.sequence} event={event} />
      ))}
    </ol>
  )
}

function emptyMessage(state: DrawnStepState): string {
  switch (state) {
    case 'Waiting':
      return 'This step has not started yet.'
    case 'Skipped':
      return 'This step never ran.'
    case 'Running':
      return 'Waiting for the agent to say something…'
    default:
      return 'Nothing was recorded for this step.'
  }
}

function TranscriptLine({ event }: { event: RunEvent }) {
  switch (event.kind) {
    case 'said':
      return <Line icon={<MessageSquare size={12} className="text-ink-2" />} text={event.text} />

    case 'thought':
      return <Line icon={<MessageSquare size={12} className="text-ink-3" />} text={event.text} muted />

    case 'usedTool':
      return (
        <Line
          icon={<Terminal size={12} className="text-selected" />}
          text={event.summary ? `${event.tool} — ${event.summary}` : event.tool}
        />
      )

    case 'toolReturned':
      return (
        <Line
          icon={<Undo2 size={12} className={event.failed ? 'text-walk' : 'text-ink-3'} />}
          text={event.summary}
          muted={!event.failed}
        />
      )

    case 'refused':
      // Not an error: the central rule working as designed, so this must never read as one.
      return <Line icon={<ShieldAlert size={12} className="text-hue-violet" />} text={event.text} muted />

    case 'allowance':
      return (
        <Line
          icon={<Gauge size={12} className="text-hue-teal" />}
          text={`Allowance used: ${percent(event.fiveHourUsed)} of 5 hours, ${percent(event.sevenDayUsed)} of 7 days`}
          muted
        />
      )

    case 'trouble':
      return <Line icon={<AlertTriangle size={12} className="text-danger" />} text={event.text} />

    case 'started':
      return (
        <Line
          icon={<Bot size={12} className="text-hue-violet" />}
          text={`Started as ${event.model ?? 'an unknown model'}`}
          muted
        />
      )

    case 'finished':
      return <Line icon={<Bot size={12} className="text-hue-violet" />} text={event.text} />

    default:
      return null
  }
}

function Line({
  icon,
  text,
  muted = false,
}: {
  icon: React.ReactNode
  text: string | null
  muted?: boolean
}) {
  if (!text) {
    return null
  }

  return (
    <li className="flex items-start gap-1.5">
      <span className="mt-0.5 shrink-0">{icon}</span>
      <span className={clsx('text-xs leading-relaxed break-words', muted ? 'text-ink-3' : 'text-ink-2')}>
        {text}
      </span>
    </li>
  )
}

function percent(fraction: number | null): string {
  return fraction === null ? '?' : `${Math.round(fraction * 100)}%`
}
