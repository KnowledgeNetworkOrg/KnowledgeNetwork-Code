import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import type { ChatSettings } from '../api/settings'
import { AGENT_LABELS, labelOfAgent } from './agentLabels'
import {
  chatAgentOptions,
  chatModelOptions,
  withChatAgent,
  withChatModel,
} from './chatDefault'

const entry = (name: string, over: Partial<AgentEntry> = {}): AgentEntry => ({
  name,
  available: true,
  unavailableReason: null,
  models: [],
  defaultModel: '',
  efforts: [],
  defaultEffort: '',
  ...over,
})

const claude = entry('claude', {
  models: ['claude-sonnet-5-5', 'claude-opus-5-5'],
  defaultModel: 'claude-sonnet-5-5',
})

const opencode = entry('opencode', {
  models: ['opencode/big-pickle'],
  defaultModel: 'opencode/big-pickle',
})

describe('chatAgentOptions', () => {
  it('chatAgentOptions_SavedAgentUnavailable_KeepsItMarkedNotAvailable', () => {
    expect(AGENT_LABELS.claude).toBe('Claude Code')
    expect(labelOfAgent('opencode')).toBe('opencode')
    expect(labelOfAgent('Claude')).toBe('Claude Code')
    expect(labelOfAgent('third')).toBe('third')

    const unavailable = entry('opencode', {
      available: false,
      unavailableReason: 'opencode is not installed',
    })

    expect(chatAgentOptions([claude, unavailable], 'opencode')).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'claude', label: 'Claude Code' },
      { value: 'opencode', label: 'opencode (not available)' },
    ])
    expect(chatAgentOptions([claude, unavailable], 'claude')).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'claude', label: 'Claude Code' },
    ])
  })

  it('chatAgentOptions_SavedAgentNotListed_KeepsItMarkedNotAvailable', () => {
    expect(chatAgentOptions([claude], 'gone')).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'claude', label: 'Claude Code' },
      { value: 'gone', label: 'gone (not available)' },
    ])
    expect(chatAgentOptions([claude, opencode], null)).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'claude', label: 'Claude Code' },
      { value: 'opencode', label: 'opencode' },
    ])
    expect(chatAgentOptions([claude, opencode], 'Claude')).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'claude', label: 'Claude Code' },
      { value: 'opencode', label: 'opencode' },
    ])
    expect(chatAgentOptions(null, 'Claude')).toEqual([
      { value: '', label: 'No agent chosen' },
      { value: 'Claude', label: 'Claude Code' },
    ])
  })
})

describe('chatModelOptions', () => {
  it('chatModelOptions_AgentChosen_ListsItsModels', () => {
    expect(chatModelOptions([claude, opencode], 'Claude', null)).toEqual([
      { value: 'claude-sonnet-5-5', label: 'claude-sonnet-5-5' },
      { value: 'claude-opus-5-5', label: 'claude-opus-5-5' },
    ])
    expect(chatModelOptions([claude, opencode], null, null)).toEqual([])
    expect(chatModelOptions([claude, opencode], 'gone', null)).toEqual([])
  })

  it('chatModelOptions_SavedModelNotOffered_KeepsIt', () => {
    expect(chatModelOptions([claude], 'claude', 'future-model')).toEqual([
      { value: 'claude-sonnet-5-5', label: 'claude-sonnet-5-5' },
      { value: 'claude-opus-5-5', label: 'claude-opus-5-5' },
      { value: 'future-model', label: 'future-model' },
    ])
  })
})

describe('withChatAgent', () => {
  it('withChatAgent_AnotherAgent_TakesItsDefaultModel', () => {
    expect(withChatAgent({ agent: null, model: null }, 'claude', [claude, opencode])).toEqual({
      agent: 'claude',
      model: 'claude-sonnet-5-5',
    })
    expect(withChatAgent({ agent: 'claude', model: 'x' }, 'opencode', [claude, opencode])).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
    })
    expect(withChatAgent({ agent: null, model: null }, 'third', [entry('third')])).toEqual({
      agent: 'third',
      model: null,
    })
    expect(withChatAgent({ agent: null, model: null }, 'gone', [claude])).toEqual({
      agent: 'gone',
      model: null,
    })
  })

  it('withChatAgent_Always_WritesTheAgentBeforeTheModel', () => {
    const rows: ChatSettings[] = [
      withChatAgent({ agent: null, model: null }, 'claude', [claude]),
      withChatAgent({ agent: 'claude', model: 'x' }, 'opencode', [claude, opencode]),
      withChatAgent({ agent: 'Claude', model: 'x' }, 'claude', [claude]),
    ]

    for (const row of rows) {
      expect(Object.keys(row)).toEqual(['agent', 'model'])
    }

    expect(withChatAgent({ agent: 'Claude', model: 'claude-opus-5-5' }, 'claude', [claude])).toEqual(
      { agent: 'Claude', model: 'claude-opus-5-5' },
    )
  })

  it('withChatAgent_NoAgent_ClearsBoth', () => {
    expect(withChatAgent({ agent: 'claude', model: 'claude-opus-5-5' }, '', [claude])).toEqual({
      agent: null,
      model: null,
    })
  })
})

describe('withChatModel', () => {
  it('withChatModel_AModel_KeepsTheAgent', () => {
    expect(withChatModel({ agent: 'claude', model: null }, 'claude-opus-5-5')).toEqual({
      agent: 'claude',
      model: 'claude-opus-5-5',
    })
    expect(withChatModel({ agent: 'claude', model: 'claude-opus-5-5' }, '')).toEqual({
      agent: 'claude',
      model: null,
    })
    expect(Object.keys(withChatModel({ agent: 'claude', model: null }, 'x'))).toEqual([
      'agent',
      'model',
    ])
  })
})
