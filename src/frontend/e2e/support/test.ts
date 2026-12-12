/**
 * The app every test starts from: the built page, with every `/api` call answered here.
 *
 * Nothing reaches the real API. A call no test stubbed fails the test, naming its path, and a
 * request to anywhere but the app itself is refused.
 */
import { test as base, expect, type Request } from '@playwright/test'
import type { BoardConfig, ProjectBoard } from '../../src/api/board'
import type { McpCallersView } from '../../src/api/mcpCallers'
import type { RunEvent } from '../../src/api/runEvents'
import type { JudgeSession, Run, RunSpend, StartRunRequest, StepWords } from '../../src/api/runs'
import type { SettingsView, ToolSettings } from '../../src/api/settings'
import { chatStream, noChat } from './chat'
import {
  NOW,
  agents,
  idleQueue,
  ISSUE_TEXT,
  progress,
  projectProfile,
  quietBoard,
  readBoard,
  run,
  runDefaults,
  runProfiles,
  settings,
  workflow,
  workflowSteps,
} from './data'

export { expect }

/** One request the app made. */
export interface ApiCall {
  method: string
  path: string
  /** The part after `?`, with it, or an empty string. */
  query: string
  body: unknown
}

/** What a stubbed call answers with. */
export interface Reply {
  status?: number
  json?: unknown
  body?: string
  contentType?: string
}

type Answer = Reply | ((call: ApiCall) => Reply | Promise<Reply>)

export interface App {
  /** What the board and runs reads answer with. A test changes them, then lets the clock run to the next read. */
  board: ProjectBoard
  runs: Run[]
  /** The events of every run's live stream, before it ends. */
  events: RunEvent[]
  /** Every call the app has made, in order. `settle()`'s own round trips are not among them. */
  calls: ApiCall[]
  /** Answers one call in place of the usual reply, from now on: a refusal, or a read held back. */
  answer(method: string, path: string, answer: Answer): void
  /** The calls made with a method to a path. */
  sent(method: string, path: string): ApiCall[]
  /** Waits until every call the page has already sent is in `calls`, so a test can say none was. */
  settle(): Promise<void>
  /** Opens the app at a path with the clock stopped: time passes only when a test says so. */
  open(path?: string): Promise<void>
}

// The stream ends the way the server's does, because the app closes it on `end`: left open, the
// browser would reconnect to it in a loop.
const streamOf = (events: RunEvent[]) =>
  [...events.map((event) => `data: ${JSON.stringify(event)}\n\n`), 'event: end\ndata: {}\n\n'].join('')

const NO_CONTENT: Reply = { status: 204 }

/** Answered for `settle()`, and never recorded. */
const SETTLE_PATH = '/api/test/settle'

const bodyOf = (request: Request) => {
  try {
    return request.postDataJSON() as unknown
  } catch {
    return null
  }
}

/** The usual reply to each call the app makes today, by method and path. */
function usualReplies(app: App): Array<[method: string, path: RegExp, reply: (call: ApiCall) => Reply]> {
  const runOf = (call: ApiCall): Reply => {
    const found = app.runs.find((one) => call.path.split('/')[3] === one.id)
    return found ? { json: found } : { status: 404, json: { error: 'There is no such run.' } }
  }

  return [
    ['GET', /^\/api\/board$/, () => ({ json: app.board })],
    [
      'GET',
      /^\/api\/board\/projects$/,
      () => ({
        json: [
          {
            id: app.board.projectId,
            title: app.board.title,
            owner: 'acme',
            number: 1,
            layout: 'board',
            repository: 'acme/shop',
            open: 1,
          },
        ],
      }),
    ],
    [
      'GET',
      /^\/api\/board\/config$/,
      () => ({ json: { owner: 'acme', projectNumber: 1 } satisfies BoardConfig }),
    ],
    [
      'GET',
      /^\/api\/board\/issues\/[^/]+\/[^/]+\/\d+$/,
      () => ({
        json: {
          body: ISSUE_TEXT,
          author: 'cookc',
          createdAt: '2026-10-05T09:00:00Z',
          commentCount: 0,
          comments: [],
        },
      }),
    ],
    ['GET', /^\/api\/board\/cards\/[^/]+\/[^/]+\/\d+\/pull-request-run$/, () => NO_CONTENT],
    ['GET', /^\/api\/board\/remote-runs$/, () => ({ json: [] })],
    ['POST', /^\/api\/board\/(archive|close|reopen)$/, () => NO_CONTENT],
    ['POST', /^\/api\/board\/items\/[^/]+\/move$/, () => NO_CONTENT],
    ['GET', /^\/api\/chats\/places$/, () => ({ json: { kind: 'card', keys: [] } })],
    ['GET', /^\/api\/chats\/current$/, () => ({ json: noChat() })],
    ['GET', /^\/api\/chats$/, () => ({ json: [] })],
    [
      'GET',
      /^\/api\/chats\/[^/]+\/events$/,
      () => ({ body: chatStream([]), contentType: 'text/event-stream' }),
    ],
    ['GET', /^\/api\/runs\/defaults$/, () => ({ json: runDefaults() })],
    ['GET', /^\/api\/run-profiles$/, () => ({ json: runProfiles() })],
    ['GET', /^\/api\/runs$/, () => ({ json: app.runs })],
    [
      'POST',
      /^\/api\/runs$/,
      (call) => {
        const asked = call.body as StartRunRequest
        const started = run('Working', progress(workflow(), 0), {
          id: 'run-started',
          cardNumber: asked.cardNumber,
          itemId: asked.itemId,
        })
        app.runs = [...app.runs, started]
        return { status: 201, json: started }
      },
    ],
    ['GET', /^\/api\/runs\/queue$/, () => ({ json: idleQueue() })],
    ['POST', /^\/api\/runs\/queue\/release$/, () => NO_CONTENT],
    ['POST', /^\/api\/runs\/let-go$/, () => NO_CONTENT],
    [
      'GET',
      /^\/api\/runs\/[^/]+\/events$/,
      () => ({ body: streamOf(app.events), contentType: 'text/event-stream' }),
    ],
    ['GET', /^\/api\/runs\/[^/]+\/words$/, () => ({ json: [] satisfies StepWords[] })],
    [
      'GET',
      /^\/api\/runs\/[^/]+\/spend$/,
      () => ({
        json: {
          attempts: [],
          sizeInDollars: null,
          attemptsWithoutAFigure: 0,
          durationMs: null,
          turns: null,
          usage: null,
        } satisfies RunSpend,
      }),
    ],
    [
      'GET',
      /^\/api\/runs\/[^/]+\/judge-sessions$/,
      () => ({ json: [] satisfies JudgeSession[] }),
    ],
    ['POST', /^\/api\/runs\/[^/]+\/(cancel|retry|resume|answer)$/, runOf],
    ['POST', /^\/api\/runs\/[^/]+\/merge$/, () => NO_CONTENT],
    ['DELETE', /^\/api\/runs\/[^/]+$/, () => NO_CONTENT],
    ['GET', /^\/api\/agents$/, () => ({ json: agents() })],
    ['GET', /^\/api\/workflow$/, () => ({ json: workflowSteps() })],
    [
      'GET',
      /^\/api\/settings\/branches$/,
      () => ({ json: { defaultBranch: 'main', branches: ['main', 'release'], more: false } }),
    ],
    ['GET', /^\/api\/settings$/, () => ({ json: settings() })],
    [
      'GET',
      /^\/api\/mcp-callers$/,
      () => ({
        json: {
          address: 'http://127.0.0.1:5000/mcp',
          callers: [],
        } satisfies McpCallersView,
      }),
    ],
    [
      'GET',
      /^\/api\/projects\/[^/]+\/\d+$/,
      (call) => {
        const [, , owner, number] = call.path.split('/')
        return {
          json: projectProfile({ owner, number: Number(number), key: `${owner} #${number}` }),
        }
      },
    ],
    [
      'PUT',
      /^\/api\/projects\/[^/]+\/\d+\/active-profile$/,
      (call) => {
        const name = (call.body as { name?: string } | null)?.name ?? null
        return { json: projectProfile({ activeProfile: name, activeProfileFrom: 'your choice' }) }
      },
    ],
    [
      'DELETE',
      /^\/api\/projects\/[^/]+\/\d+\/active-profile$/,
      () => ({
        json: projectProfile({ activeProfile: 'default', activeProfileFrom: "the team's default" }),
      }),
    ],
    ['GET', /^\/api\/forge\/sign-in$/, () => ({ json: { login: 'tester' } })],
    [
      'PUT',
      /^\/api\/settings$/,
      // Echoes what was sent, as the server answers with what it stored, so a save shows its result.
      (call) => {
        const sent = call.body as ToolSettings
        const projects = sent.computer.homeRepositories.map((path, at) =>
          readBoard({
            path,
            sharedFile: `${path}/.kncode/settings.json`,
            key: `acme #${at + 1}`,
            owner: 'acme',
            number: at + 1,
            title: 'A project',
          }),
        )
        return {
          json: { ...settings(), settings: sent, projects } satisfies SettingsView,
        }
      },
    ],
  ]
}

export const test = base.extend<{ app: App }>({
  app: async ({ page, baseURL }, use) => {
    const appOrigin = new URL(baseURL ?? 'http://localhost').origin
    const unstubbed: string[] = []
    const answers = new Map<string, Answer>()

    const app: App = {
      board: quietBoard(),
      runs: [],
      events: [],
      calls: [],
      answer: (method, path, answer) => answers.set(`${method} ${path}`, answer),
      sent: (method, path) => app.calls.filter((call) => call.method === method && call.path === path),
      // Calls reach the handler below in the order the page sent them, so one more round trip
      // lands after everything before it.
      settle: async () => {
        await page.evaluate((path) => fetch(path).then((reply) => reply.text()), SETTLE_PATH)
      },
      open: async (path = '/') => {
        await page.clock.install({ time: NOW })
        await page.clock.pauseAt(NOW + 1_000)
        await page.goto(path)
      },
    }
    const usual = usualReplies(app)

    // A route registered later is asked first, so this one, registered first, hears only what
    // every stub below passed over.
    await page.route(
      (url) => url.pathname.startsWith('/api/'),
      async (route) => {
        const request = route.request()
        unstubbed.push(`${request.method()} ${new URL(request.url()).pathname}`)
        await route.fulfill({ status: 501, json: { error: 'No test stubbed this call.' } })
      },
    )

    await page.route(
      (url) => url.pathname.startsWith('/api/'),
      async (route) => {
        const request = route.request()
        const { pathname: path, search: query } = new URL(request.url())
        if (path === SETTLE_PATH) return route.fulfill(NO_CONTENT)

        const call: ApiCall = { method: request.method(), path, query, body: bodyOf(request) }
        app.calls.push(call)

        const chosen = answers.get(`${call.method} ${call.path}`)
        const found = usual.find(([method, path]) => method === call.method && path.test(call.path))
        const answer: Answer | undefined = chosen ?? found?.[2]
        if (answer === undefined) return route.fallback()

        const reply = typeof answer === 'function' ? await answer(call) : answer
        const status = reply.status ?? 200

        if (reply.body !== undefined) {
          await route.fulfill({ status, contentType: reply.contentType ?? 'text/plain', body: reply.body })
        } else if (reply.json !== undefined) {
          await route.fulfill({ status, json: reply.json })
        } else {
          await route.fulfill({ status })
        }
      },
    )

    // Nothing elsewhere is reached: the web fonts need not be, and an `/api` call there fails the test.
    await page.route(
      (url) => url.protocol.startsWith('http') && url.origin !== appOrigin,
      async (route) => {
        const request = route.request()
        const url = new URL(request.url())
        if (url.pathname.startsWith('/api/')) unstubbed.push(`${request.method()} ${url.href}`)
        await route.abort()
      },
    )

    await use(app)

    expect(unstubbed, 'The app called an /api path that no test stubbed').toEqual([])
  },
})
