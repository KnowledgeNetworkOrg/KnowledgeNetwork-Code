/**
 * The small amount of fetch plumbing every API call needs.
 *
 * It exists so that a failure reaches the screen as a sentence somebody can act on. The browser's
 * own message for "nothing is listening on that port" is "failed to fetch", which tells a person
 * nothing and sends them to the console.
 */

/** Thrown with the server's own message wherever there is one. */
export class ApiError extends Error {}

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
    const message =
      body && typeof body === 'object' && 'error' in body
        ? String((body as { error: unknown }).error)
        : `${response.status} ${response.statusText}`

    throw new ApiError(message)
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
