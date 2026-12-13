/**
 * What the stubbed API answers with.
 *
 * Typed with the app's own types, so a change to the API's shape fails the type check here and
 * not a test run.
 */
import type { AgentEntry } from '../../src/api/agents'
import type { BoardCard, ProjectBoard } from '../../src/api/board'
import type { RunProfile, RunProfileValues, RunProfiles } from '../../src/api/runProfiles'
import type {
  DecideAnswer,
  JudgeSession,
  RemoteRun,
  Run,
  RunPause,
  RunPerformer,
  RunQueue,
  RunStage,
  RunState,
  RunStep,
  RunStepKind,
  RunDefaults,
  RunStepState,
  WorkflowStepApi,
} from '../../src/api/runs'
import type { ProjectProfile, ProjectView, SettingsView } from '../../src/api/settings'

/** Where every test's clock starts. Times in the fixtures are counted back from it. */
export const NOW = Date.parse('2026-10-05T12:00:00Z')

const before = (seconds: number) => new Date(NOW - seconds * 1000).toISOString()

export const CARD_TITLE = 'Keep the query string when login redirects'

export function card(over: Partial<BoardCard> = {}): BoardCard {
  return {
    itemId: 'card-a',
    number: 101,
    title: CARD_TITLE,
    boardOwner: 'acme',
    boardNumber: 1,
    state: 'OPEN',
    isPullRequest: false,
    repository: 'acme/shop',
    url: 'https://github.com/acme/shop/issues/101',
    createdAt: before(86_400),
    updatedAt: before(3_600),
    closedAt: before(1_800),
    status: 'Ready',
    priority: null,
    size: null,
    labels: [],
    assignees: [],
    ...over,
  }
}

/** The columns left to right, each with its cards. */
export function board(
  columns: Record<string, BoardCard[]>,
  over: Partial<ProjectBoard> = {},
): ProjectBoard {
  return {
    projectId: 'project-1',
    title: 'Shop board',
    owner: 'acme',
    number: 1,
    configured: true,
    settingsRefusal: null,
    url: null,
    archivedCount: 0,
    archivedUrl: null,
    columns: Object.entries(columns).map(([name, cards]) => ({ name, cards })),
    unsetColumnName: 'No Status',
    fetchedAt: before(0),
    ...over,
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
    id: 0,
    name,
    kind,
    performer,
    stage,
    agent: null,
    model: null,
    compactAt: null,
    maxFixes: null,
    origin: 'Workflow',
    round: null,
    checkVerdict: null,
    reviewVerdict: null,
    reviewerRole: null,
    blockPart: null,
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
    concerns: null,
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

/** The default workflow as `GET /api/workflow` answers it. */
export const workflowSteps = (): WorkflowStepApi[] => [
  { name: 'Prepare', kind: 'Prepare', performer: 'Tool', agent: null },
  { name: 'Plan', kind: 'Plan', performer: 'Agent', agent: null },
  { name: 'Edit', kind: 'Edit', performer: 'Agent', agent: null },
  { name: 'Check', kind: 'Check', performer: 'Agent', agent: null },
  { name: 'Review', kind: 'Review', performer: 'Agent', agent: null },
  { name: 'Land', kind: 'Land', performer: 'Tool', agent: null },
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

/** The three answers a decision offers, in the order the card shows them. */
const DECISION_CHOICES: DecideAnswer[] = ['ContinueWithFeedback', 'ContinueWithoutResolution', 'Pause']

/** The decision's sentence without the ending its recorded answer added (`LoopRules.ReasonOf`). */
function reasonOf(sentence: string, answer: DecideAnswer | null): string {
  const ending =
    answer === 'ContinueWithFeedback'
      ? ' — Continued with feedback.'
      : answer === 'ContinueWithoutResolution'
        ? ' — Continued anyway.'
        : null

  return ending !== null && sentence.endsWith(ending) ? sentence.slice(0, -ending.length) : sentence
}

/** Every decision in these steps, the way the server works its pause facts out. */
function pausesOf(steps: RunStep[], at: number | null): RunPause[] {
  return steps
    .map((one, position) => ({ one, position }))
    .filter(({ one }) => one.kind === 'Approve' && one.origin !== 'Workflow')
    .map(({ one, position }) => ({
      position,
      loop: one.origin,
      round: one.round,
      reason: reasonOf(one.detail ?? '', one.decision),
      choices: DECISION_CHOICES,
      waiting: position === at && (one.state === 'Waiting' || one.state === 'Paused'),
      answer: one.decision,
      ifContinuedWithoutResolution: null,
      concerns:
        one.concerns ??
        [
          {
            id: `${one.id}.1`,
            kind:
              one.origin === 'LockedFiles'
                ? 'LockedFiles'
                : one.origin === 'OutsideCard'
                  ? 'OutsideCard'
                  : 'LoopReason',
            sentence: reasonOf(one.detail ?? '', one.decision),
            seen: null,
            reason: null,
            session: null,
            place: null,
            file: null,
            cardVersion: null,
            cardText: null,
            earlierAllowNoLongerApplies: false,
            answer: null,
            missing: null,
          },
        ],
    }))
}

/**
 * A run of the card. Where it stands is read off its steps, the way the server reads it: the first
 * step that has neither succeeded nor asked for a fix.
 */
export function run(state: RunState, listed: RunStep[], over: Partial<Run> = {}): Run {
  // `step()` cannot know its place in the list, so a step left at id 0 takes its position plus 1.
  const steps = listed.map((one, i) => (one.id ? one : { ...one, id: i + 1 }))
  const at = steps.findIndex((one) => one.state !== 'Succeeded' && one.state !== 'FixRequested')

  return {
    id: 'run-1',
    repository: 'acme/shop',
    agent: 'claude',
    level: 'Balanced',
    judge: null,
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
    pauses: pausesOf(steps, at < 0 ? null : at),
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

/**
 * Another computer's run pull request, as the remote-runs read answers it. Under way on this
 * card's branch, with the block #598 writes at the end of the description.
 */
export function remoteRun(over: Partial<RemoteRun> = {}): RemoteRun {
  return {
    repository: 'acme/shop',
    card: 101,
    pullRequest: 12,
    url: 'https://github.com/acme/shop/pull/12',
    draft: true,
    closed: false,
    branch: 'run/101-query-string',
    updatedAt: before(60),
    state: 'under-way',
    block: {
      v: 1,
      card: 101,
      state: 'under-way',
      startedBy: 'cookc',
      steps: [
        { key: 'step-plan-1', name: 'plan', kind: 'Plan', state: 'done' },
        { key: 'step-edit-1', name: 'edit', kind: 'Edit', state: 'running' },
      ],
    },
    ...over,
  }
}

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

/** A run waiting at the conflict judge's pause, which carries two of the judge's questions. */
export const judgeAskingRun = (over: Partial<Run> = {}) => {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3 }),
    step('Decide', 'Approve', 'Review', 'Person', {
      origin: 'ConflictJudge',
      detail: 'The conflict judge has something to ask the person.',
      concerns: [
        {
          id: '5.1',
          kind: 'JudgeQuestion',
          sentence: 'Is this allowed?',
          seen: 'The change ignores the card.',
          reason: 'rule-gap',
          session: 1,
          place: 0,
          file: null,
          cardVersion: null,
          cardText: null,
          earlierAllowNoLongerApplies: false,
          answer: null,
          missing: null,
        },
        {
          id: '5.2',
          kind: 'JudgeQuestion',
          sentence: 'Should the reader stay unbuffered?',
          seen: 'The plan and the card disagree on buffering.',
          reason: 'rule-gap',
          session: 1,
          place: 1,
          file: null,
          cardVersion: null,
          cardText: null,
          earlierAllowNoLongerApplies: false,
          answer: null,
          missing: null,
        },
      ],
    }),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]

  return run('Idle', progress(steps, 4, 'Waiting'), { ...DRAFT, ...over })
}

/** A run waiting at a pause that asks again the judge's second question, with what the answer left out. */
export const judgeAskedAgainRun = (over: Partial<Run> = {}) => {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3 }),
    step('Decide', 'Approve', 'Review', 'Person', {
      origin: 'ConflictJudge',
      detail: 'The conflict judge read your answer and found it left some questions open.',
      concerns: [
        {
          id: '2.2',
          kind: 'JudgeQuestion',
          sentence: 'Should the reader stay unbuffered?',
          seen: 'The plan and the card disagree on buffering.',
          reason: 'rule-gap',
          session: 1,
          place: 1,
          file: null,
          cardVersion: null,
          cardText: null,
          earlierAllowNoLongerApplies: false,
          answer: null,
          missing: 'Say whether the reader stays unbuffered.',
        },
      ],
    }),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]

  return run('Idle', progress(steps, 4, 'Waiting'), { ...DRAFT, ...over })
}

/** Eight conflict judge sessions for `run-1`, enough to crowd a short popup's body. */
export const manyJudgeSessions = (): JudgeSession[] =>
  Array.from({ length: 8 }, (_, index) => ({
    runId: 'run-1',
    number: index + 1,
    moment: 'AfterRound',
    loop: 'ReviewLoop',
    round: index + 1,
    stepId: 4,
    stepAttempt: 1,
    startedAt: before(600 - index * 30),
    finishedAt: before(590 - index * 30),
    agent: 'claude',
    model: 'haiku',
    effort: null,
    outcome: 'Done',
    situations: [],
    filesLeft: [],
    filesPutBack: [],
    turns: 1,
    durationMs: 1000,
    sizeInDollars: null,
    usage: {
      inputTokens: null,
      outputTokens: null,
      cacheReadTokens: null,
      cacheWriteTokens: null,
      reasoningTokens: null,
      modelTime: '00:00:01',
    },
  }) satisfies JudgeSession)

/** A run waiting at a pause carrying one locked file, with an Allow or Drop to choose beside it. */
export const heldFilesRun = (over: Partial<Run> = {}) => {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Review', 'Review', 'Review', 'Agent', { maxFixes: 3 }),
    step('Decide', 'Approve', 'Review', 'Person', {
      origin: 'LockedFiles',
      detail: 'This run changed locked files: `CLAUDE.md`.',
      concerns: [
        {
          id: '5.1',
          kind: 'LockedFiles',
          sentence: '`CLAUDE.md` differs from the version you last allowed.',
          seen: null,
          reason: null,
          session: null,
          place: null,
          file: 'CLAUDE.md',
          cardVersion: null,
          cardText: null,
          earlierAllowNoLongerApplies: true,
          answer: null,
          missing: null,
        },
      ],
    }),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]

  return run('Idle', progress(steps, 4, 'Waiting'), { ...DRAFT, ...over })
}

/**
 * The card an outside writer opened, as the run stored it: the title, a newline, and the body. Kept
 * apart from the live card so a test can say the popup shows this text, not the live one.
 */
export const OUTSIDE_CARD_TEXT = `${CARD_TITLE}
A report from outside: <script>alert('not run')</script>, [the docs](https://example.test) and **bold**.`

/** A run waiting at an outside-card pause, with Allow and Drop to choose beside it. */
export const outsideCardRun = (over: Partial<Run> = {}) => {
  const steps = [
    step('Prepare', 'Prepare', 'Plan', 'Tool'),
    step('Decide', 'Approve', 'Plan', 'Person', {
      origin: 'OutsideCard',
      detail:
        'This card was opened by stranger, who is outside the repository. Allow runs it as it reads now. Drop ends the run.',
      concerns: [
        {
          id: '2.1',
          kind: 'OutsideCard',
          sentence:
            'This card was opened by stranger, who is outside the repository. Allow runs it as it reads now. Drop ends the run.',
          seen: null,
          reason: null,
          session: null,
          place: null,
          file: null,
          cardVersion: '0123456789abcdef',
          cardText: OUTSIDE_CARD_TEXT,
          earlierAllowNoLongerApplies: false,
          answer: null,
          missing: null,
        },
      ],
    }),
    step('Plan', 'Plan', 'Plan', 'Agent'),
    step('Edit', 'Edit', 'Implementation', 'Agent'),
    step('Check', 'Check', 'Review', 'Agent'),
    step('Land', 'Land', 'Delivery', 'Tool'),
  ]

  return run('Idle', progress(steps, 1, 'Waiting'), over)
}

/** A run a person cancelled while its edit was working. */
export const cancelledRun = () =>
  run('Cancelled', progress(workflow(), 2, 'Cancelled'), { finishedAt: before(30) })

/** A run the tool's stopping cut off at its edit. */
export const interruptedRun = () =>
  run('Interrupted', progress(workflow(), 2, 'Interrupted'), { finishedAt: before(30) })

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

/**
 * A run in its review block with both reviewers: the workflow's Review, a Fix, then the round of
 * two, its journey reviewer done. `second` is where that reviewer stands: still running, moved on
 * so the run has walked on to the Land, or failed so the pair opens on it.
 */
export function twoReviewerRun(second: 'running' | 'succeeded' | 'failed' = 'running'): Run {
  const steps = progress(workflow(), 4, 'Running')
  const [first, land] = [steps[4], steps[5]]
  const finishedAt = before(40)
  const durationSeconds = (Date.parse(finishedAt) - Date.parse(first.startedAt as string)) / 1000

  return run('Working', [
    ...steps.slice(0, 4),
    {
      ...first,
      blockPart: 'Reviews',
      state: 'Succeeded',
      finishedAt,
      durationSeconds,
    },
    step('Fix', 'Edit', 'Review', 'Agent', {
      origin: 'ReviewLoop',
      round: 1,
      state: 'Succeeded',
      startedAt: before(35),
      startCommit: 'c0ffee2',
      finishedAt: before(25),
      durationSeconds: 10,
    }),
    step('Review', 'Review', 'Review', 'Agent', {
      maxFixes: 3,
      origin: 'ReviewLoop',
      round: 1,
      reviewerRole: 'Journey',
      blockPart: 'Reviews',
      agent: 'claude',
      model: 'claude-opus-5-5',
      state: 'Succeeded',
      startedAt: before(24),
      finishedAt: before(14),
      durationSeconds: 10,
    }),
    step('Review', 'Review', 'Review', 'Agent', {
      maxFixes: 3,
      origin: 'ReviewLoop',
      round: 1,
      reviewerRole: 'Second',
      blockPart: 'Reviews',
      agent: 'opencode',
      model: 'opencode/big-pickle',
      state: second === 'running' ? 'Running' : second === 'failed' ? 'Failed' : 'Succeeded',
      startedAt: before(13),
      ...(second === 'running'
        ? {}
        : { finishedAt: before(3), durationSeconds: second === 'failed' ? 20 : 10 }),
    }),
    land,
  ])
}

export const idleQueue = (): RunQueue => ({ runsAtOnce: 2, working: 0, held: false, waiting: [] })

export const agents = (): AgentEntry[] => [
  {
    name: 'claude',
    available: true,
    unavailableReason: null,
    models: ['claude-sonnet-5-5', 'claude-opus-5-5'],
    defaultModel: 'claude-sonnet-5-5',
    efforts: ['low', 'medium', 'high', 'xhigh', 'max'],
    defaultEffort: 'xhigh',
  },
  {
    name: 'opencode',
    available: true,
    unavailableReason: null,
    models: ['opencode/big-pickle'],
    defaultModel: 'opencode/big-pickle',
    efforts: [],
    defaultEffort: '',
  },
]

/** One project's active profile and how a run there goes, as the page reads it. */
export const projectProfile = (over: Partial<ProjectProfile> = {}): ProjectProfile => ({
  path: 'C:/kn/one',
  key: 'acme #1',
  owner: 'acme',
  number: 1,
  repository: 'acme/one',
  repositoryProblem: null,
  activeProfile: 'team',
  activeProfileFrom: 'your choice',
  fallback: null,
  profiles: ['team', 'default'],
  values: [
    { key: 'Writer', value: 'claude / claude-sonnet-5-5 / xhigh', source: 'Profile' },
    { key: 'Reviewer', value: 'opencode / opencode/big-pickle', source: 'Profile' },
    { key: 'SecondReviewer', value: null, source: 'Automatic' },
    { key: 'Judge', value: 'opencode / deepseek-v4.1-flash', source: 'Profile' },
    { key: 'Level', value: 'Balanced', source: 'Profile' },
    { key: 'ReviewRounds', value: '3', source: 'Profile' },
    { key: 'CheckFixes', value: '2', source: 'Profile' },
    { key: 'ConflictRounds', value: '1', source: 'Profile' },
  ],
  problem: null,
  notice: null,
  unread: [],
  profileName: 'team',
  profileRepository: 'acme/one',
  profileCommit: 'abc1234',
  profileIsOwn: false,
  personalFile: 'C:/kn/one/.kncode/settings.local.json',
  canSwitch: true,
  ...over,
})

/** One project as the page reads it, with its board readable unless a test says otherwise. */
export const readBoard = (over: Partial<ProjectView> = {}): ProjectView => {
  const path = over.path ?? 'C:/kn/one'
  const owner = over.owner !== undefined ? over.owner : 'acme'
  const number = over.number !== undefined ? over.number : 1
  const key =
    over.key !== undefined ? over.key : owner !== null && number !== null ? `${owner} #${number}` : null

  return {
    path,
    sharedFile: `${path}/.kncode/settings.json`,
    key,
    owner,
    number,
    title: 'A project',
    repository: 'acme/one',
    repositoryProblem: null,
    boardError: null,
    availableStatuses: ['Ready', 'In progress', 'Done'],
    missingStatuses: [],
    statusMapping: {
      runStarted: null,
      pullRequestOpened: null,
      pullRequestMerged: null,
      runFailed: null,
    },
    clash: null,
    branch: 'main',
    defaultBranch: 'main',
    commit: 'abcdef1234',
    readFrom: 'GitHub',
    readAt: before(0),
    readProblem: null,
    profile:
      key === null
        ? null
        : projectProfile({
            path,
            key,
            owner,
            number,
            personalFile: `${path}/.kncode/settings.local.json`,
          }),
    ...over,
  }
}

export const settings = (): SettingsView => ({
  settings: {
    computer: {
      name: 'This computer',
      homeRepositories: ['C:/kn/one'],
      pickedBranches: [],
    },
    runs: {
      runsAtOnce: 2,
      silenceNoteMinutes: 20,
      silenceStopMinutes: 60,
      releaseEndedRunsAfterDays: 14,
    },
    judge: { timeLimitMinutes: 15 },
    harnesses: { compactAt: {} },
    chat: { agent: null, model: null, effort: null },
  },
  userFilePath: 'C:/kn/user/settings.json',
  computerFilePath: 'C:/kn/user/computer.json',
  projects: [readBoard()],
  ignored: [],
  oldBoards: [],
  levels: [
    {
      name: 'Exhaustive',
      description: 'Fix every finding, Nits included.',
      secondReviewer: 'joins after 2 reviews, and signs off',
      offered: true,
    },
    {
      name: 'Strict',
      description: 'Fix Must fix and Optional findings.',
      secondReviewer: 'joins after 3 reviews, and signs off',
      offered: true,
    },
    {
      name: 'Balanced',
      description: 'Fix Must fix and Optional findings.',
      secondReviewer: 'signs off',
      offered: true,
    },
    {
      name: 'Lenient',
      description: 'Fix Must fix findings only.',
      secondReviewer: 'signs off',
      offered: true,
    },
    {
      name: 'Minimal',
      description: 'Fix Must fix findings only.',
      secondReviewer: null,
      offered: true,
    },
  ],
})

/** The Run choices' defaults: the team profile's writer and reviewer, and the level the tool's default profile sets. */
export const runDefaults = (over: Partial<RunDefaults> = {}): RunDefaults => ({
  refusal: null,
  profile: 'team',
  profileRepository: 'acme/shop',
  profileCommit: 'abc1234',
  profileIsOwn: false,
  fallback: null,
  notice: null,
  warning: null,
  writer: { agent: 'claude', model: 'claude-sonnet-5-5', effort: 'xhigh', from: 'Profile' },
  reviewer: { agent: 'opencode', model: 'opencode/big-pickle', effort: '', from: 'Profile' },
  secondReviewer: { agent: 'claude', model: 'claude-opus-5-5', effort: 'xhigh', from: 'Automatic' },
  level: 'Balanced',
  levelFrom: 'ShippedProfile',
  ...over,
})

/** One profile's values, with every key left unset unless a test sets it. */
export const runProfileValues = (over: Partial<RunProfileValues> = {}): RunProfileValues => ({
  writer: null,
  reviewer: null,
  secondReviewer: null,
  judge: null,
  level: null,
  reviewRounds: null,
  checkFixes: null,
  conflictRounds: null,
  ...over,
})

/** One of the person's own profiles. */
export const ownRunProfile = (name: string, over: Partial<RunProfile> = {}): RunProfile => ({
  name,
  isDefault: false,
  values: runProfileValues(),
  ...over,
})

/** The person's own run profiles as the page reads them, empty unless a test says otherwise. */
export const runProfiles = (over: Partial<RunProfiles> = {}): RunProfiles => ({
  profiles: [],
  defaultProfile: null,
  problem: null,
  team: null,
  teamProblem: null,
  ...over,
})
