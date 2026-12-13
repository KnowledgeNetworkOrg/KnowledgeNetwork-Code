import { describe, expect, it } from 'vitest'
import { compactionName, harnessKeyFor, harnessPointFor, projectName, settled, type ToolSettings } from './settings'

describe('compactionName', () => {
  it('compactionName_Zero_IsAuto', () => {
    expect(compactionName(0)).toBe('Auto')
  })

  it('compactionName_AWholeThousand_IsShort', () => {
    expect(compactionName(200_000)).toBe('200k')
    expect(compactionName(1_000_000)).toBe('1M')
    expect(compactionName(300_000)).toBe('300k')
  })
})

describe('harnessPointFor', () => {
  it('harnessPointFor_NameInAnotherCase_GivesThePoint', () => {
    expect(harnessPointFor({ Claude: 200_000 }, 'claude')).toBe(200_000)
  })

  it('harnessPointFor_NoSavedPoint_IsAuto', () => {
    expect(harnessPointFor({ opencode: 400_000 }, 'claude')).toBe(0)
  })

  it('harnessKeyFor_NameInAnotherCase_KeepsTheStoredSpelling', () => {
    expect(harnessKeyFor({ Claude: 200_000 }, 'claude')).toBe('Claude')
  })
})

describe('projectName', () => {
  it('projectName_ATitle_UsesTheOwnerTitleAndNumber', () => {
    expect(projectName('KnowledgeNetworkOrg', 5, 'Knowledge Network - Code')).toBe(
      'KnowledgeNetworkOrg / Knowledge Network - Code (#5)',
    )
  })

  it('projectName_NoTitle_FallsBackToOwnerAndNumber', () => {
    expect(projectName('KnowledgeNetworkOrg', 5, null)).toBe('KnowledgeNetworkOrg #5')
    expect(projectName('KnowledgeNetworkOrg', 5, '   ')).toBe('KnowledgeNetworkOrg #5')
  })
})

describe('settled', () => {
  it('settled_MissingHarnesses_GivesAnEmptyMap', () => {
    // A server from before the Harnesses section still gives the page a usable shape.
    const settings = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0 },
      judge: { timeLimitMinutes: 1 },
    } as unknown as ToolSettings

    expect(settled(settings).harnesses.compactAt).toEqual({})
  })

  it('settled_ChatWithBlankValues_ReadsThemAsUnset', () => {
    const settings = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0, releaseEndedRunsAfterDays: 0 },
      judge: { timeLimitMinutes: 1 },
      harnesses: { compactAt: {} },
      chat: { agent: ' claude ', model: '', effort: ' ' },
    } as ToolSettings

    expect(settled(settings).chat).toEqual({ agent: 'claude', model: null, effort: null })
  })

  it('settled_ChatTrimmed_KeepsTheAgentBeforeTheModel', () => {
    const settings = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0, releaseEndedRunsAfterDays: 0 },
      judge: { timeLimitMinutes: 1 },
      harnesses: { compactAt: {} },
      chat: { agent: 'claude', model: 'sonnet', effort: 'high' },
    } as ToolSettings

    expect(Object.keys(settled(settings).chat)).toEqual(['agent', 'model', 'effort'])
  })

  it('settled_ChatEffortBlankOrSpaced_ReadsItTrimmedOrUnset', () => {
    const shape = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0, releaseEndedRunsAfterDays: 0 },
      judge: { timeLimitMinutes: 1 },
      harnesses: { compactAt: {} },
    }

    expect(
      settled({ ...shape, chat: { agent: 'claude', model: 'sonnet', effort: ' high ' } } as ToolSettings)
        .chat.effort,
    ).toBe('high')
    expect(
      settled({ ...shape, chat: { agent: 'claude', model: 'sonnet', effort: '' } } as ToolSettings).chat
        .effort,
    ).toBeNull()
    expect(
      settled({ ...shape, chat: { agent: 'claude', model: 'sonnet', effort: '  ' } } as ToolSettings).chat
        .effort,
    ).toBeNull()
  })

  it('settled_ChatWithoutEffortKey_GivesANullEffort', () => {
    const settings = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0, releaseEndedRunsAfterDays: 0 },
      judge: { timeLimitMinutes: 1 },
      harnesses: { compactAt: {} },
      chat: { agent: 'claude', model: 'sonnet' },
    } as unknown as ToolSettings

    expect(settled(settings).chat).toEqual({ agent: 'claude', model: 'sonnet', effort: null })
  })

  it('settled_MissingChat_GivesAnUnsetChat', () => {
    const settings = {
      computer: { name: '', homeRepositories: [], pickedBranches: [] },
      runs: { runsAtOnce: 1, silenceNoteMinutes: 0, silenceStopMinutes: 0, releaseEndedRunsAfterDays: 0 },
      judge: { timeLimitMinutes: 1 },
      harnesses: { compactAt: {} },
    } as unknown as ToolSettings

    expect(settled(settings).chat).toEqual({ agent: null, model: null, effort: null })
  })
})
