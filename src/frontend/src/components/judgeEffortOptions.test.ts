import { describe, expect, it } from 'vitest'
import type { AgentEntry } from '../api/agents'
import type { JudgeSettings } from '../api/settings'
import { judgeEffortOptions } from './judgeEffortOptions'

const judge = (over: Partial<JudgeSettings> = {}): JudgeSettings => ({
  agent: 'claude',
  model: null,
  effort: null,
  timeLimitMinutes: 15,
  ...over,
})

const entry = (over: Partial<AgentEntry> = {}): AgentEntry => ({
  name: 'claude',
  available: true,
  unavailableReason: null,
  models: ['sonnet'],
  defaultModel: 'sonnet',
  efforts: ['low', 'high', 'xhigh', 'max'],
  defaultEffort: 'xhigh',
  ...over,
})

describe('judgeEffortOptions', () => {
  it('judgeEffortOptions_AgentOff_ShowsNothing', () => {
    expect(judgeEffortOptions(judge({ agent: '', effort: 'high' }), judge({ agent: '' }), [entry()])).toBeNull()
  })

  it('judgeEffortOptions_AgentOffWhileTheAgentsAreNotRead_ShowsNothing', () => {
    expect(
      judgeEffortOptions(judge({ agent: '', effort: 'high' }), judge({ agent: '', effort: 'max' }), null),
    ).toBeNull()
  })

  it('judgeEffortOptions_AgentsRead_StartsWithTheConfiguredEffortAndMarksTheDefault', () => {
    const options = judgeEffortOptions(judge({ effort: '' }), judge({ effort: '' }), [entry()])

    expect(options).toEqual([
      { value: '', label: "The agent's configured effort" },
      { value: 'low', label: 'low' },
      { value: 'high', label: 'high' },
      { value: 'xhigh', label: 'xhigh (default)' },
      { value: 'max', label: 'max' },
    ])
  })

  it('judgeEffortOptions_ASavedEffortTheAgentDoesNotList_IsKeptWhileItsAgentIsPicked', () => {
    const options = judgeEffortOptions(
      judge({ agent: 'claude', effort: '' }),
      judge({ agent: 'claude', effort: 'ultra' }),
      [entry()],
    )

    expect(options).toContainEqual({
      value: 'ultra',
      label: 'ultra (not listed by claude, so the judge ignores it)',
    })
  })

  it('judgeEffortOptions_ASavedEffortThatDiffersOnlyInCase_IsLabelledAlone', () => {
    const options = judgeEffortOptions(
      judge({ agent: 'claude', effort: '' }),
      judge({ agent: 'claude', effort: 'High' }),
      [entry()],
    )

    expect(options).toContainEqual({ value: 'High', label: 'High' })
  })

  it('judgeEffortOptions_AnotherAgentPicked_DropsTheSavedEffort', () => {
    const other = entry({ name: 'other' })
    const options = judgeEffortOptions(
      judge({ agent: 'other', effort: '' }),
      judge({ agent: 'claude', effort: 'ultra' }),
      [entry(), other],
    )

    expect(options?.some((option) => option.value === 'ultra')).toBe(false)
  })

  it('judgeEffortOptions_AgentsNotRead_ShowsOnlyTheConfiguredAndKeptEfforts', () => {
    const options = judgeEffortOptions(
      judge({ agent: 'claude', effort: 'high' }),
      judge({ agent: 'claude', effort: 'max' }),
      null,
    )

    expect(options).toEqual([
      { value: '', label: "The agent's configured effort" },
      { value: 'high', label: 'high' },
      { value: 'max', label: 'max' },
    ])
  })

  it('judgeEffortOptions_AgentsNotReadAndNothingKept_ShowsNothing', () => {
    expect(
      judgeEffortOptions(judge({ agent: 'claude', effort: '' }), judge({ agent: 'claude', effort: '' }), null),
    ).toBeNull()
  })

  it('judgeEffortOptions_AnAgentWithNoEfforts_ShowsNothing', () => {
    expect(
      judgeEffortOptions(judge({ agent: 'opencode', effort: 'high' }), judge({ agent: 'opencode', effort: '' }), [
        entry({ name: 'opencode', efforts: [], defaultEffort: '' }),
      ]),
    ).toBeNull()
  })
})
