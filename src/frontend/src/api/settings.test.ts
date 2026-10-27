import { describe, expect, it } from 'vitest'
import { projectName, settled, type ToolSettings } from './settings'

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
})
