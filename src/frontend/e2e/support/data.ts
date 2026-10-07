/**
 * What the stubbed API answers with.
 *
 * Typed with the app's own types, so a change to the API's shape fails the type check here and
 * not a test run.
 */
import type { AgentEntry } from '../../src/api/agents'
import type { BoardCard, ProjectBoard } from '../../src/api/board'
import type {
  Run,
  RunPerformer,
  RunQueue,
  RunStage,
  RunState,
  RunStep,
  RunStepKind,
  RunStepState,
  StepWords,
} from '../../src/api/runs'
import type { SettingsView } from '../../src/api/settings'

/** Where every test's clock starts. Times in the fixtures are counted back from it. */
export const NOW = Date.parse('2026-10-05T12:00:00Z')

const before = (seconds: number) => new Date(NOW - seconds * 1000).toISOString()

export const CARD_TITLE = 'Keep the query string when login redirects'

export function card(over: Partial<BoardCard> = {}): BoardCard {
  return {
    itemId: 'card-a',
    number: 101,
    title: CARD_TITLE,
    state: 'OPEN',
    isPullRequest: false,
    repository: 'acme/shop',
    url: 'https://github.com/acme/shop/issues/101',
    status: 'Ready',
    priority: null,
    size: null,
    labels: [],
    assignees: [],
    ...over,
  }
}

/** The columns left to right, each with its cards. */
export function board(columns: Record<string, BoardCard[]>): ProjectBoard {
  return {
    projectId: 'project-1',
    title: 'Shop board',
    url: null,
    archivedCount: 0,
    archivedUrl: null,
    columns: Object.entries(columns).map(([name, cards]) => ({ name, cards })),
    unsetColumnName: 'No Status',
    fetchedAt: before(0),
  }
}

/** The usual board: one card waiting in Ready, and nothing else anywhere. */
export const quietBoard = () => board({ Ready: [card()], 'In progress': [], Done: [] })

/** The card's text as GitHub holds it: an opening line, and a section that starts open. */
export const ISSUE_TEXT = [
  'Opening /login?next=/cart drops the query string once the redirect has happened.',
  '',
  '## Context',
  'The redirect rebuilds the address from the path alone.',
  '',
  '## Done when',
  '- [ ] The query string survives the redirect',
].join('\n')

export function step(
  name: string,
  kind: RunStepKind,
  stage: RunStage,
  performer: RunPerformer,
  over: Partial<RunStep> = {},
): RunStep {
  return {
    name,
    kind,
    performer,
    stage,
    agent: null,
    model: null,
    maxFixes: null,
    origin: 'Workflow',
    round: null,
    checkVerdict: null,
    ranWith: null,
    state: 'Waiting',
    attempt: 1,
    startCommit: null,
    startedAt: null,
    finishedAt: null,
    detail: null,
    askedWhenCancelled: null,
    commit: null,
    decision: null,
    sessionId: null,
    queueReleasedAt: null,
    durationSeconds: null,
    ...over,
  }
}

/** A run's steps as a workflow lays them out, none begun. */
export const workflow = (): RunStep[] => [
  step('Prepare', 'Prepare', 'Plan', 'Tool'),
  step('Plan', 'Plan', 'Plan', 'Agent'),
  step('Edit', 'Edit', 'Implementation', 'Agent'),
  step('Check', 'Check', 'Implementation', 'Tool'),
  step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3 }),
  step('Land', 'Land', 'Delivery', 'Tool'),
]

/**
 * The steps with everything before `at` done, the one at `at` in `state`, and the rest still to
 * come. A `null` position is a run that has done them all.
 */
export function progress(steps: RunStep[], at: number | null, state: RunStepState = 'Running'): RunStep[] {
  return steps.map((one, position) => {
    if (at !== null && position > at) return one

    const began = { startedAt: before(600 - position * 10), startCommit: 'c0ffee1' }

    if (at !== null && position === at) {
      const ended = state === 'Failed' || state === 'Succeeded'
      return { ...one, ...began, state, finishedAt: ended ? before(30) : null }
    }

    return { ...one, ...began, state: 'Succeeded', finishedAt: before(590 - position * 10), durationSeconds: 10 }
  })
}

/**
 * A run of the card. Where it stands is read off its steps, the way the server reads it: the first
 * step that has neither succeeded nor asked for a fix.
 */
export function run(state: RunState, steps: RunStep[], over: Partial<Run> = {}): Run {
  const at = steps.findIndex((one) => one.state !== 'Succeeded' && one.state !== 'FixRequested')

  return {
    id: 'run-1',
    repository: 'acme/shop',
    agent: 'claude',
    cardNumber: 101,
    cardTitle: CARD_TITLE,
    cardUrl: 'https://github.com/acme/shop/issues/101',
    itemId: 'card-a',
    startedFromStatus: 'Ready',
    startedAt: before(600),
    steps,
    branch: 'kn/101-query-string',
    directory: 'C:/kn/runs/101',
    baseBranch: 'main',
    baseCommit: 'a1b2c3d',
    pullRequestNumber: null,
    pullRequestUrl: null,
    currentStep: at < 0 ? null : steps[at].name,
    currentPosition: at < 0 ? null : at,
    state,
    finishedAt: null,
    ...over,
  }
}

/** A run that did everything it was asked and stopped. */
export const finishedRun = (over: Partial<Run> = {}) =>
  run('Finished', progress(workflow(), null), { finishedAt: before(30), ...over })

/** A run whose pull request is open and waiting to be merged. */
export const mergeableRun = () =>
  finishedRun({
    pullRequestNumber: 12,
    pullRequestUrl: 'https://github.com/acme/shop/pull/12',
  })

/** A run that stopped at its edit, with the working copy still there to retry from. */
export const failedRun = () =>
  run('Failed', progress(workflow(), 2, 'Failed'), { finishedAt: before(30) })

/** A run waiting at a person's step, which only an answer moves. */
export const askingRun = () => {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Approve', 'Approve', 'PlanReview', 'Person'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]

  return run('Idle', progress(steps, 2, 'Waiting'))
}

/**
 * A run whose review loop has stopped to ask. The Decide step is a person's, and a loop put it in
 * before the Land, so its origin is not the workflow's: that is what makes it a decision.
 */
const decisionSteps = (): RunStep[] => [
  step('Prepare', 'Prepare', 'Plan', 'Tool'),
  step('Plan', 'Plan', 'Plan', 'Agent'),
  step('Edit', 'Edit', 'Implementation', 'Agent'),
  step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3 }),
  step('Decide', 'Approve', 'Review', 'Person', {
    origin: 'ReviewLoop',
    detail: 'The review still asks for a change the fixer could not make.',
  }),
  step('Land', 'Land', 'Delivery', 'Tool'),
]

/** The draft pull request a run has by the time its loop asks: it is opened with the first push. */
const DRAFT: Partial<Run> = {
  pullRequestNumber: 12,
  pullRequestUrl: 'https://github.com/acme/shop/pull/12',
}

/** A run waiting at a decision, which a person answers with feedback, without resolution, or by pausing. */
export const decidingRun = (over: Partial<Run> = {}) =>
  run('Idle', progress(decisionSteps(), 4, 'Waiting'), { ...DRAFT, ...over })

/** The run above after Pause run: resting at its decision, its draft pull request still open. */
export const pausedRun = (over: Partial<Run> = {}) =>
  run('Paused', progress(decisionSteps(), 4, 'Paused'), { ...DRAFT, ...over })

/** A run a person cancelled while its edit was working. */
export const cancelledRun = () =>
  run('Cancelled', progress(workflow(), 2, 'Cancelled'), { finishedAt: before(30) })

/** A run the tool's stopping cut off at its edit. */
export const interruptedRun = () =>
  run('Interrupted', progress(workflow(), 2, 'Interrupted'), { finishedAt: before(30) })

/**
 * A run with two gates after two reviews. `gate` says which the run has reached. Both gates sit in
 * the Review stage, so the Runs page keeps one card for the run as it moves from the first to the
 * second.
 */
export function gatedRun(gate: 1 | 2): Run {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Review', 'Review', 'Review', 'Agent'),
    step('Approve', 'Approve', 'Review', 'Person'),
    step('Review', 'Review', 'Review', 'Agent'),
    step('Approve', 'Approve', 'Review', 'Person'),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]
  const at = gate === 1 ? 4 : 6

  return run('Idle', progress(steps, at, 'Waiting'))
}

/**
 * A run in its review, and the same run once the review said REVISE: it ends Succeeded, and a Fix
 * and a second Review come in before the Land, which moves along behind them.
 */
export function reviewedRun(fixed: boolean): Run {
  const steps = progress(workflow(), 4, 'Running')

  if (!fixed) return run('Working', steps)

  const [review, land] = [steps[4], steps[5]]
  const finishedAt = before(25)
  const durationSeconds = (Date.parse(finishedAt) - Date.parse(review.startedAt as string)) / 1000
  const later = [
    { ...review, state: 'Succeeded' as const, finishedAt, durationSeconds },
    step('Fix', 'Edit', 'Review', 'Agent', {
      origin: 'ReviewLoop',
      round: 1,
      state: 'Running',
      startedAt: before(20),
      startCommit: 'c0ffee2',
    }),
    step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3, origin: 'ReviewLoop', round: 1 }),
    land,
  ]

  return run('Working', [...steps.slice(0, 4), ...later])
}

export const words = (position: number, name: string, text: string): StepWords => ({
  position,
  name,
  words: text,
})

export const idleQueue = (): RunQueue => ({ runsAtOnce: 2, working: 0, held: false, waiting: [] })

export const agents = (): AgentEntry[] => [
  {
    name: 'claude',
    available: true,
    unavailableReason: null,
    models: ['claude-sonnet-5-5', 'claude-opus-5-5'],
    defaultModel: 'claude-sonnet-5-5',
  },
  {
    name: 'opencode',
    available: true,
    unavailableReason: null,
    models: ['opencode/big-pickle'],
    defaultModel: 'opencode/big-pickle',
  },
]

export const settings = (): SettingsView => ({
  settings: {
    board: { owner: 'acme', projectNumber: 1 },
    statusMapping: {
      runStarted: null,
      pullRequestOpened: null,
      pullRequestMerged: null,
      runFailed: null,
    },
    runs: { runsAtOnce: 2 },
  },
  filePath: 'C:/kn/settings.json',
  availableStatuses: ['Ready', 'In progress', 'Done'],
  boardError: null,
  missingStatuses: [],
})
