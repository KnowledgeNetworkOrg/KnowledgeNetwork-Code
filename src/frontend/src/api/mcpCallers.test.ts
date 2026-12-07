import { describe, expect, it } from 'vitest'
import { authorizationHeader } from './mcpCallers'

describe('authorizationHeader', () => {
  it('puts the secret after Bearer, as a request header line', () => {
    expect(authorizationHeader('knc_abc')).toBe('Authorization: Bearer knc_abc')
  })
})
