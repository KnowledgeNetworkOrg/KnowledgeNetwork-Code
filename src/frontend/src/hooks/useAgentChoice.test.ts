import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import { defaultFor } from './useAgentChoice'

const claude: AgentEntry = {
  name: 'claude',
  available: true,
  unavailableReason: null,
  models: ['fable', 'opus', 'sonnet', 'haiku'],
  defaultModel: 'sonnet',
  efforts: ['low', 'medium', 'high', 'xhigh', 'max'],
  defaultEffort: 'xhigh',
}

const opencode: AgentEntry = {
  name: 'opencode',
  available: true,
  unavailableReason: null,
  models: ['opencode/big-pickle'],
  defaultModel: 'opencode/big-pickle',
  efforts: [],
  defaultEffort: '',
}

describe('defaultFor', () => {
  it('preselects the agent default effort beside its default model', () => {
    expect(defaultFor([claude, opencode], 'claude')).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'xhigh',
    })
  })

  it('leaves the effort empty for an agent that offers none', () => {
    expect(defaultFor([claude, opencode], 'opencode')).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: '',
    })
  })

  it('leaves both empty for an agent that is not listed', () => {
    expect(defaultFor([claude], 'mystery')).toEqual({
      agent: 'mystery',
      model: '',
      effort: '',
    })
  })
})
