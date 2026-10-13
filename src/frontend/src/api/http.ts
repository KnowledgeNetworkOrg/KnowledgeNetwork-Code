/**
 * The small amount of fetch plumbing every API call needs.
 *
 * It exists so that a failure reaches the screen as a sentence somebody can act on. The browser's
 * own message for "nothing is listening on that port" is "failed to fetch", which tells a person
 * nothing and sends them to the console.
 */

/** Thrown with the server's own message wherever there is one. */
export class ApiError extends Error {
  /** The HTTP status, or null when the API never answered. */
  readonly status: number | null
  /** Whether the message is the server's own sentence, not a status line. */
  readonly written: boolean

  constructor(message: string, status: number | null = null, written = false) {
    super(message)
    this.status = status
    this.written = written
  }
}

export const messageOf = (caught: unknown): string =>
  caught instanceof Error ? caught.message : String(caught)

/**
 * A failure as a notice's reason: the server's own sentence for a refusal it wrote for people, else
 * the plain cause. A status code, a stack trace or GitHub's command output is never a reason.
 */
export function reasonOf(caught: unknown): string {
  if (!(caught instanceof ApiError)) return 'The change could not be sent.'
  if (caught.status === null) return "The app's server didn't answer."
  if (caught.status < 500) {
    // A refusal with no sentence for people is a request the server could not read.
    return caught.written ? caught.message : "The app's server turned the request down."
  }
  // The API answers 502 for any GitHub failure, GitHub away or GitHub refusing (a token without
  // project scope), and which one is not known here. Any other is its own.
  if (caught.status === 502) {
    return "GitHub didn't take the change. It may be unreachable, or the token may not be allowed to make it."
  }

  return "The app's server ran into a problem."
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response

  try {
    response = await fetch(path, init)
  } catch {
    throw new ApiError('Could not reach the API. Is it running on port 5000?')
  }

  if (!response.ok) {
    // The API reports upstream problems as { error: "..." }; fall back to the status line.
    const body = await response.json().catch(() => null)
    const written = body !== null && typeof body === 'object' && 'error' in body
    const message = written ? String((body as { error: unknown }).error) : `${response.status} ${response.statusText}`

    throw new ApiError(message, response.status, written)
  }

  // 204 is how a delete answers: no body to parse, and no caller that wants one.
  if (response.status === 204) {
    return undefined as T
  }

  return (await response.json()) as T
}

export const postJson = <T>(path: string, body: unknown, signal?: AbortSignal) =>
  request<T>(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal,
  })

export const putJson = <T>(path: string, body: unknown, signal?: AbortSignal) =>
  request<T>(path, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    signal,
  })
