/**
 * The secrets an outside AI application reaches the tool's MCP server with.
 *
 * A secret leaves the server once, in the answer to a make. Everything else carries only an id,
 * so a lost secret is withdrawn and a new one made rather than read again.
 */
import { postJson, request } from './http'

/** One AI application the person made a secret for. */
export interface McpCaller {
  id: string
  name: string
  madeAt: string
}

/** The MCP server's address, and every AI application that may call it. */
export interface McpCallersView {
  address: string | null
  callers: McpCaller[]
}

/** A caller just made, with the one copy of its secret the tool ever shows. */
export interface MadeMcpCaller extends McpCaller {
  secret: string
}

export const readMcpCallers = (signal?: AbortSignal) =>
  request<McpCallersView>('/api/mcp-callers', { signal })

export const makeMcpCaller = (name: string, signal?: AbortSignal) =>
  postJson<MadeMcpCaller>('/api/mcp-callers', { name }, signal)

export const withdrawMcpCaller = (id: string, signal?: AbortSignal) =>
  request<void>(`/api/mcp-callers/${encodeURIComponent(id)}`, { method: 'DELETE', signal })

/** The request line an AI application's settings take for this server. */
export const authorizationHeader = (secret: string) => `Authorization: Bearer ${secret}`
