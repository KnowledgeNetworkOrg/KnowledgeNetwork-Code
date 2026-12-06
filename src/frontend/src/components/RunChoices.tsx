import { RadioGroup, Select } from '../ds/components'
import type { AgentEntry } from '../api/agents'
import { offeredLevels, secondReviewerPart } from '../api/levels'
import { mostRecentFirst, type Run, type RunDefaults, type ValueSource } from '../api/runs'
import { COMPACTION_POINTS, compactionName, harnessPointFor, type ReviewLevel } from '../api/settings'
import { defaultFor, reviewerAfterWriter, withSecondReviewer } from '../hooks/useAgentChoice'
import type { AgentChoice, RunChanges, RunChoice } from '../hooks/useHeldStart'

/**
 * The choices, preselected, once the agents have answered: who writes and fixes, who reviews, and
 * who signs off, with the second reviewer only where the level runs one.
 *
 * Controlled, so the grown card's Run panel and the opened card's sheet are one choice drawn in two
 * places.
 */
export function RunChoices({
  agents,
  choice,
  levels,
  harnessPoints,
  defaults,
  reviewerPicked,
  secondReviewerPicked,
  onChange,
  onReviewerPicked,
  onSecondReviewerPicked,
}: {
  agents: AgentEntry[]
  choice: RunChoice
  /** The review levels the server serves; empty when the settings could not be read. */
  levels: ReviewLevel[]
  /** Each harness's saved point, or null when the settings could not be read. */
  harnessPoints?: Record<string, number> | null
  /** The person picked the reviewer themselves, so changing the agent no longer overrides it. */
  reviewerPicked: boolean
  /** The person picked the second reviewer themselves, so changing the others no longer overrides it. */
  secondReviewerPicked: boolean
  /** The resolved values and their sources, so each pick says where it came from. */
  defaults?: RunDefaults | null
  onChange: (choice: RunChoice) => void
  onReviewerPicked: () => void
  onSecondReviewerPicked: () => void
}) {
  // The second reviewer follows the other two until the person picks it.
  const change = (next: RunChoice, what: keyof RunChanges) =>
    onChange(withSecondReviewer(agents, changed(next, what), secondReviewerPicked))

  const pickWriter = (agent: string) =>
    change(
      {
        ...choice,
        // The point is the person's choice for the role, so a different agent keeps it.
        writing: { ...defaultFor(agents, agent), compactAt: choice.writing.compactAt },
        reviewing: reviewerAfterWriter(agents, choice, agent, reviewerPicked),
      },
      'writing',
    )

  const pickReviewer = (reviewing: AgentChoice) => {
    onReviewerPicked()
    change({ ...choice, reviewing }, 'reviewing')
  }

  // Not through change: the person's own pick is never preselected over.
  const pickSecondReviewer = (secondReviewing: AgentChoice) => {
    onSecondReviewerPicked()
    onChange(changed({ ...choice, secondReviewing }, 'secondReviewing'))
  }

  // A point is the person's choice for the role, not a pick of its agent: the role keeps following
  // the writer (or, for the second reviewer, the writer and reviewer) after a point-only change.
  const pickReviewerCompactAt = (compactAt: number | null) =>
    change({ ...choice, reviewing: { ...choice.reviewing, compactAt } }, 'reviewingCompactAt')

  const pickSecondReviewerCompactAt = (compactAt: number | null) =>
    onChange(
      changed(
        { ...choice, secondReviewing: { ...choice.secondReviewing, compactAt } },
        'secondReviewingCompactAt',
      ),
    )

  const harnessPointOf = (agent: string) =>
    harnessPoints === null || harnessPoints === undefined
      ? undefined
      : harnessPointFor(harnessPoints, agent)

  const secondPart = secondReviewerPart(choice.level, levels)

  return (
    <div className="flex flex-col gap-3">
      <Role
        title="Agent"
        purpose="writes and fixes"
        agents={agents}
        choice={choice.writing}
        source={defaults?.writer?.from}
        changed={choice.changed?.writing || choice.changed?.writingCompactAt}
        harnessPoint={harnessPointOf(choice.writing.agent)}
        onAgent={pickWriter}
        onModel={(model) => change({ ...choice, writing: { ...choice.writing, model } }, 'writing')}
        onEffort={(effort) => change({ ...choice, writing: { ...choice.writing, effort } }, 'writing')}
        onCompactAt={(compactAt) =>
          change({ ...choice, writing: { ...choice.writing, compactAt } }, 'writingCompactAt')
        }
      />
      <Role
        title="Reviewer"
        purpose="reviews"
        agents={agents}
        choice={choice.reviewing}
        source={defaults?.reviewer?.from}
        changed={choice.changed?.reviewing || choice.changed?.reviewingCompactAt}
        harnessPoint={harnessPointOf(choice.reviewing.agent)}
        onAgent={(agent) =>
          pickReviewer({ ...defaultFor(agents, agent), compactAt: choice.reviewing.compactAt })
        }
        onModel={(model) => pickReviewer({ ...choice.reviewing, model })}
        onEffort={(effort) => pickReviewer({ ...choice.reviewing, effort })}
        onCompactAt={pickReviewerCompactAt}
      />
      {secondPart !== null && (
        <Role
          title="Second reviewer"
          purpose={secondPart}
          agents={agents}
          choice={choice.secondReviewing}
          source={defaults?.secondReviewer?.from}
          changed={choice.changed?.secondReviewing || choice.changed?.secondReviewingCompactAt}
          harnessPoint={harnessPointOf(choice.secondReviewing.agent)}
          onAgent={(agent) =>
            pickSecondReviewer({
              ...defaultFor(agents, agent),
              compactAt: choice.secondReviewing.compactAt,
            })
          }
          onModel={(model) => pickSecondReviewer({ ...choice.secondReviewing, model })}
          onEffort={(effort) => pickSecondReviewer({ ...choice.secondReviewing, effort })}
          onCompactAt={pickSecondReviewerCompactAt}
        />
      )}

      {offeredLevels(levels).length > 0 ? (
        <div>
          <RadioGroup
            legend="Review level"
            hint={
              choice.changed?.level
                ? 'how hard the review is · chosen for this run'
                : defaults?.levelFrom
                  ? `how hard the review is · from ${sourceText(defaults.levelFrom)}`
                  : 'how hard the review is'
            }
            value={choice.level}
            onChange={(level) => onChange(changed({ ...choice, level: level as string }, 'level'))}
            options={offeredLevels(levels).map((level) => ({
              value: level.name,
              label: level.name,
              detail: level.description,
            }))}
          />
        </div>
      ) : (
        <p className="text-xs leading-relaxed text-ink-2">
          Could not read the settings, so the review level is your saved default.
        </p>
      )}

      {defaults?.notice && (
        <p className="text-xs leading-relaxed text-ink-2">{defaults.notice}</p>
      )}

      {defaults?.warning && (
        <p className="text-xs leading-relaxed text-ink-2">{defaults.warning}</p>
      )}

      {defaults?.fallback && (
        <p className="text-xs leading-relaxed text-ink-2">{defaults.fallback}</p>
      )}
    </div>
  )
}

const changed = (choice: RunChoice, what: keyof RunChanges): RunChoice => ({
  ...choice,
  changed: {
    writing: choice.changed?.writing ?? false,
    reviewing: choice.changed?.reviewing ?? false,
    secondReviewing: choice.changed?.secondReviewing ?? false,
    writingCompactAt: choice.changed?.writingCompactAt ?? false,
    reviewingCompactAt: choice.changed?.reviewingCompactAt ?? false,
    secondReviewingCompactAt: choice.changed?.secondReviewingCompactAt ?? false,
    level: choice.changed?.level ?? false,
    [what]: true,
  },
})

/** The compaction choices: the harness's own setting first, then Auto and the offered points. */
const compactOptions = (harnessPoint: number | undefined, chosen: number | null) => {
  const defaultLabel =
    harnessPoint === undefined
      ? 'The harness default'
      : `The harness default (${compactionName(harnessPoint)})`
  const steps: number[] = [...COMPACTION_POINTS]

  if (chosen !== null && chosen !== 0 && !steps.includes(chosen)) steps.push(chosen)
  steps.sort((one, other) => one - other)

  return [
    { value: '', label: defaultLabel },
    { value: '0', label: 'Auto (the agent’s own)' },
    ...steps.map((point) => ({ value: String(point), label: `${compactionName(point)} tokens` })),
  ]
}

/** Where a value came from, in the few words the panel shows. */
const sourceText = (source: ValueSource) => {
  switch (source) {
    case 'Profile':
      return 'team profile'
    case 'ShippedProfile':
      return "the tool's default profile"
    case 'Override':
      return 'your setting'
    case 'OwnProfile':
      return 'your profile'
    case 'Automatic':
      return 'automatic'
    default:
      return null
  }
}

/**
 * One choice: an agent, one of its models, and one of its efforts when it offers a choice.
 *
 * Every agent is shown, so a person can see why one is missing: one that cannot run here cannot be
 * picked, and says why beside it.
 */
function Role({
  title,
  purpose,
  agents,
  choice,
  source,
  changed,
  harnessPoint,
  onAgent,
  onModel,
  onEffort,
  onCompactAt,
}: {
  title: string
  purpose: string
  agents: AgentEntry[]
  choice: AgentChoice
  source?: ValueSource | null
  changed?: boolean
  /** The harness's saved point for this role's agent, or undefined when it is not known. */
  harnessPoint?: number
  onAgent: (agent: string) => void
  onModel: (model: string) => void
  onEffort: (effort: string) => void
  onCompactAt: (point: number | null) => void
}) {
  const chosen = agents.find((entry) => entry.name === choice.agent)

  return (
    <div>
      <RadioGroup
        legend={title}
        hint={
          changed
            ? `${purpose} · chosen for this run`
            : source && sourceText(source)
              ? `${purpose} · from ${sourceText(source)}`
              : purpose
        }
        value={choice.agent}
        onChange={onAgent}
        options={agents.map((entry) => ({
          value: entry.name,
          label: entry.name,
          disabled: !entry.available,
          detail: entry.available ? null : entry.unavailableReason,
        }))}
      />

      {chosen && (
        <div className="flex flex-wrap gap-2" style={{ marginTop: 4 }}>
          {chosen.models.length > 0 && (
            <Select
              size="sm"
              value={choice.model}
              onChange={onModel}
              ariaLabel={`${title} model`}
              options={chosen.models.map((model) => ({
                value: model,
                label: model === chosen.defaultModel ? `${model} (default)` : model,
              }))}
            />
          )}

          {chosen.efforts.length > 0 && (
            <Select
              size="sm"
              value={choice.effort}
              onChange={onEffort}
              ariaLabel={`${title} effort`}
              options={chosen.efforts.map((effort) => ({
                value: effort,
                label: effort === chosen.defaultEffort ? `${effort} (default)` : effort,
              }))}
            />
          )}

          <Select
            size="sm"
            value={choice.compactAt === null ? '' : String(choice.compactAt)}
            onChange={(value) => onCompactAt(value === '' ? null : Number(value))}
            ariaLabel={`${title} compaction point`}
            options={compactOptions(harnessPoint, choice.compactAt)}
          />
        </div>
      )}
    </div>
  )
}

/**
 * What the Run panel warns of when the card already has runs, in the order the card sets: a run
 * still going beats a run waiting to start beats an earlier pull request beats however the last
 * run simply ended. Only one of
 * these is ever true at once for a given card, since the branches are checked in that order.
 */
export function ConfirmationText({ runs, isWaiting }: { runs: Run[]; isWaiting: boolean }) {
  const live = runs.some((run) => run.state === 'Working' || run.state === 'Idle')
  if (live) return <>A run is already working on this card.</>

  if (isWaiting || runs.some((run) => run.state === 'Queued')) {
    return <>A run of this card is already waiting to start.</>
  }

  const byRecency = mostRecentFirst(runs)
  const withPullRequest = byRecency.find(
    (run) => run.pullRequestNumber !== null && run.pullRequestUrl !== null,
  )

  if (withPullRequest && withPullRequest.pullRequestUrl !== null) {
    return (
      <>
        An earlier run opened pull request{' '}
        <a
          href={withPullRequest.pullRequestUrl}
          target="_blank"
          rel="noreferrer"
          className="font-medium text-ink-accent hover:text-primary"
        >
          #{withPullRequest.pullRequestNumber}
        </a>
        .
      </>
    )
  }

  const mostRecent = byRecency[0]
  const at = (mostRecent.currentStep ?? 'the end').toLowerCase()
  const ending =
    mostRecent.state === 'Failed'
      ? `failed at ${at}`
      : mostRecent.state === 'Interrupted'
        ? `was interrupted at ${at}`
        : mostRecent.state === 'Cancelled'
          ? `was cancelled at ${at}`
          : 'finished without a pull request'

  return (
    <>
      {runs.length > 1 ? `${runs.length} earlier runs; the last ${ending}.` : `The last run ${ending}.`}
    </>
  )
}
