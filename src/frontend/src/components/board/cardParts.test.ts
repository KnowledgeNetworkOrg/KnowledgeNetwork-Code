import { describe, expect, it } from 'vitest'
import type { BoardCard, ProjectBoard } from '../../api/board'
import type { RemoteRun, RemoteRunState } from '../../api/runs'
import {
  cardRemoteRun,
  remoteRunLine,
  remoteRunOf,
  remoteRunRepositories,
} from './cardParts'

const card = (over: Partial<BoardCard> = {}): BoardCard => ({
  itemId: 'card-a',
  number: 101,
  title: 'Keep the query string when login redirects',
  state: 'OPEN',
  closedAt: null,
  isPullRequest: false,
  repository: 'acme/shop',
  url: 'https://github.com/acme/shop/issues/101',
  createdAt: '2026-11-01T09:00:00Z',
  updatedAt: '2026-11-01T10:00:00Z',
  status: 'Ready',
  priority: null,
  size: null,
  labels: [],
  assignees: [],
  ...over,
})

const remote = (over: Partial<RemoteRun> = {}): RemoteRun => ({
  repository: 'acme/shop',
  card: 101,
  pullRequest: 12,
  url: 'https://github.com/acme/shop/pull/12',
  draft: true,
  closed: false,
  branch: 'run/101-query-string',
  updatedAt: '2026-11-01T10:00:00Z',
  state: 'under-way',
  block: {
    v: 1,
    card: 101,
    state: 'under-way',
    startedBy: 'cookc',
    steps: [
      { key: 'step-plan-1', name: 'Plan', kind: 'Plan', state: 'done' },
      { key: 'step-edit-1', name: 'Edit', kind: 'Edit', state: 'running' },
    ],
  },
  ...over,
})

const boardOf = (...cards: BoardCard[]): ProjectBoard => ({
  projectId: 'project-1',
  title: 'Shop board',
  owner: 'acme',
  number: 1,
  configured: true,
  settingsRefusal: null,
  url: null,
  archivedCount: 0,
  archivedUrl: null,
  columns: [
    { name: 'Ready', cards },
    { name: 'Done', cards: [] },
  ],
  unsetColumnName: 'No Status',
  fetchedAt: '2026-11-01T12:00:00Z',
})

const CHIPS: Array<[RemoteRunState, string]> = [
  ['under-way', 'running'],
  ['waiting-on-a-person', 'asks'],
  ['failed', 'failed'],
  ['cancelled', 'cancelled'],
  ['interrupted', 'interrupted'],
  ['finished', 'ready'],
]

describe('cardRemoteRun', () => {
  it.each(CHIPS)('draws %s as the %s chip', (state, chip) => {
    expect(cardRemoteRun(remote({ state }))?.state).toBe(chip)
  })

  it('labels a finished run with its pull request, and no other state', () => {
    expect(cardRemoteRun(remote({ state: 'finished' }))?.label).toBe('PR #12')
    expect(cardRemoteRun(remote({ state: 'under-way' }))?.label).toBeUndefined()
  })

  it('draws one stop per step the block carries', () => {
    const drawn = cardRemoteRun(remote())

    expect(drawn?.steps.map((step) => (typeof step === 'string' ? step : step.state))).toEqual([
      'done',
      'running',
    ])
  })

  it('paints a block word the board does not know as the done-card path does', () => {
    const drawn = cardRemoteRun(
      remote({
        block: {
          v: 1,
          steps: [
            { key: 'step-plan-1', name: 'Plan', kind: 'Plan', state: 'paused' as never },
            {
              key: 'step-edit-1',
              name: 'Edit',
              kind: 'Edit',
              state: 'unknown' as never,
              sentence: 'It ran.',
            },
          ],
        },
      }),
    )

    expect(drawn?.steps.map((step) => (typeof step === 'string' ? step : step.state))).toEqual([
      'paused',
      'skipped',
    ])
  })

  it('draws no steps when the pull request carries no block', () => {
    expect(cardRemoteRun(remote({ block: undefined }))?.steps).toEqual([])
  })

  it('cardRemoteRun_StateIsConstructor_DrawsNothing', () => {
    // 'constructor' is the one word every object inherits, so an ordinary unknown word would not test the own-key guard.
    expect(cardRemoteRun(remote({ state: 'constructor' as never }))).toBeUndefined()
  })
})

describe('remoteRunLine', () => {
  const lines: Array<[RemoteRunState, string]> = [
    ['under-way', 'Running on another computer, started by cookc.'],
    ['waiting-on-a-person', 'Waiting for a person on another computer, started by cookc.'],
    ['failed', 'Failed on another computer, started by cookc.'],
    ['cancelled', 'Cancelled on another computer, started by cookc.'],
    ['interrupted', 'Interrupted on another computer, started by cookc.'],
    ['finished', 'Finished on another computer, started by cookc.'],
  ]

  it.each(lines)('says %s with who started it', (state, sentence) => {
    expect(remoteRunLine(remote({ state }))).toBe(sentence)
  })

  it('leaves out who started it when the block has no login', () => {
    const withoutLogin = remote({
      block: { v: 1, steps: [] },
    })

    expect(remoteRunLine(withoutLogin)).toBe('Running on another computer.')
  })

  it('never names a computer', () => {
    const line = remoteRunLine(remote())

    expect(line).not.toContain('DESK')
    expect(line).toContain('another computer')
  })

  it('remoteRunLine_StateNotKnown_SaysRunningOnAnotherComputer', () => {
    expect(remoteRunLine(remote({ state: 'resting' as never }))).toBe(
      'Running on another computer, started by cookc.',
    )
  })
})

describe('remoteRunOf', () => {
  it('matches by repository and card number', () => {
    expect(remoteRunOf(card(), [remote()])?.pullRequest).toBe(12)
    expect(remoteRunOf(card(), [remote({ repository: 'acme/other' })])).toBeNull()
    expect(remoteRunOf(card(), [remote({ card: 102 })])).toBeNull()
  })

  it('never draws on a closed card, a pull request, or a draft item', () => {
    expect(remoteRunOf(card({ state: 'CLOSED' }), [remote()])).toBeNull()
    expect(remoteRunOf(card({ isPullRequest: true }), [remote()])).toBeNull()
    expect(remoteRunOf(card({ number: null }), [remote()])).toBeNull()
  })
})

describe('remoteRunRepositories', () => {
  it('gives each repository of an open issue card once', () => {
    const board = boardOf(
      card(),
      card({ itemId: 'card-b', number: 102, repository: 'ACME/SHOP' }),
      card({ itemId: 'card-c', number: 7, repository: 'acme/lib' }),
    )

    expect(remoteRunRepositories(board)).toEqual(['acme/shop', 'acme/lib'])
  })

  it('leaves out a done card, a pull request and a draft item', () => {
    const board = boardOf(
      card({ itemId: 'done', state: 'CLOSED' }),
      card({ itemId: 'pr', isPullRequest: true }),
      card({ itemId: 'draft', number: null }),
    )

    expect(remoteRunRepositories(board)).toEqual([])
  })
})
