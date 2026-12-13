import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import type { ChatSettings } from '../api/settings'
import { AGENT_LABELS, labelOfAgent } from './agentLabels'
import {
  chatAgentOptions,
  chatEffortOptions,
  chatModelOptions,
  withChatAgent,
  withChatEffort,
  withChatModel,
} from './chatDefault'

const EFFORTS = ['low', 'medium', 'high', 'xhigh', 'max']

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
  efforts: EFFORTS,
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

describe('chatEffortOptions', () => {
  it('chatEffortOptions_ClaudeChosen_OffersItsEffortsAfterTheAgentsOwnDefault', () => {
    const expected = [
      { value: '', label: "The agent's own default" },
      ...EFFORTS.map((word) => ({ value: word, label: word })),
    ]

    expect(chatEffortOptions([claude, opencode], 'claude', null)).toEqual(expected)
    expect(chatEffortOptions([claude, opencode], 'Claude', null)).toEqual(expected)
    expect(chatEffortOptions([claude, opencode], null, null)).toEqual([
      { value: '', label: "The agent's own default" },
    ])
    expect(chatEffortOptions([claude, opencode], 'gone', null)).toEqual([
      { value: '', label: "The agent's own default" },
    ])
    expect(chatEffortOptions(null, 'claude', null)).toEqual([
      { value: '', label: "The agent's own default" },
    ])
    expect(chatEffortOptions([entry('claude')], 'claude', null)).toEqual([
      { value: '', label: "The agent's own default" },
    ])
  })

  it('chatEffortOptions_SavedEffortNotOffered_KeepsItMarkedNotOffered', () => {
    const expected = [
      { value: '', label: "The agent's own default" },
      ...EFFORTS.map((word) => ({ value: word, label: word })),
    ]

    expect(chatEffortOptions([claude], 'claude', 'banana')).toEqual([
      ...expected,
      { value: 'banana', label: 'banana (not offered)' },
    ])
    expect(chatEffortOptions([claude], 'claude', 'HIGH')).toEqual(expected)
    expect(chatEffortOptions([claude], 'claude', '  ')).toEqual(expected)
    expect(chatEffortOptions(null, 'claude', 'high')).toEqual([
      { value: '', label: "The agent's own default" },
      { value: 'high', label: 'high' },
    ])
  })
})

describe('withChatAgent', () => {
  it('withChatAgent_AnotherAgent_TakesItsDefaultModel', () => {
    expect(withChatAgent({ agent: null, model: null, effort: null }, 'claude', [claude, opencode])).toEqual({
      agent: 'claude',
      model: 'claude-sonnet-5-5',
      effort: null,
    })
    expect(withChatAgent({ agent: null, model: null, effort: null }, 'third', [entry('third')])).toEqual({
      agent: 'third',
      model: null,
      effort: null,
    })
    expect(withChatAgent({ agent: null, model: null, effort: null }, 'gone', [claude])).toEqual({
      agent: 'gone',
      model: null,
      effort: null,
    })
  })

  it('withChatAgent_Always_WritesTheAgentBeforeTheModel', () => {
    const rows: ChatSettings[] = [
      withChatAgent({ agent: null, model: null, effort: null }, 'claude', [claude]),
      withChatAgent({ agent: 'claude', model: 'x', effort: null }, 'opencode', [claude, opencode]),
    ]

    for (const row of rows) {
      expect(Object.keys(row)).toEqual(['agent', 'model', 'effort'])
    }
  })

  it('withChatAgent_AnotherAgent_ClearsTheEffort', () => {
    expect(
      withChatAgent({ agent: 'claude', model: 'claude-opus-5-5', effort: 'high' }, 'opencode', [claude, opencode]),
    ).toEqual({
      agent: 'opencode',
      model: 'opencode/big-pickle',
      effort: null,
    })
  })

  it('withChatAgent_SameAgentAgain_KeepsTheEffort', () => {
    const row = withChatAgent(
      { agent: 'Claude', model: 'claude-opus-5-5', effort: 'high' },
      'claude',
      [claude],
    )

    expect(row).toEqual({ agent: 'Claude', model: 'claude-opus-5-5', effort: 'high' })
    expect(Object.keys(row)).toEqual(['agent', 'model', 'effort'])
  })

  it('withChatAgent_NoAgent_ClearsBoth', () => {
    expect(
      withChatAgent({ agent: 'claude', model: 'claude-opus-5-5', effort: 'high' }, '', [claude]),
    ).toEqual({ agent: null, model: null, effort: null })
  })
})

describe('withChatModel', () => {
  it('withChatModel_AModel_KeepsTheAgent', () => {
    expect(withChatModel({ agent: 'claude', model: null, effort: null }, 'claude-opus-5-5')).toEqual({
      agent: 'claude',
      model: 'claude-opus-5-5',
      effort: null,
    })
    expect(withChatModel({ agent: 'claude', model: 'claude-opus-5-5', effort: 'high' }, '')).toEqual({
      agent: 'claude',
      model: null,
      effort: 'high',
    })
    expect(Object.keys(withChatModel({ agent: 'claude', model: null, effort: null }, 'x'))).toEqual([
      'agent',
      'model',
      'effort',
    ])
  })
})

describe('withChatEffort', () => {
  it('withChatEffort_AnEffort_KeepsAgentAndModel', () => {
    expect(withChatEffort({ agent: 'claude', model: 'sonnet', effort: null }, 'high')).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: 'high',
    })
    expect(withChatEffort({ agent: 'claude', model: 'sonnet', effort: 'high' }, '')).toEqual({
      agent: 'claude',
      model: 'sonnet',
      effort: null,
    })
    expect(Object.keys(withChatEffort({ agent: 'claude', model: 'sonnet', effort: null }, 'high'))).toEqual([
      'agent',
      'model',
      'effort',
    ])
  })
})
