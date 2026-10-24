import { describe, expect, it } from 'vitest'
import { projectName } from './settings'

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
