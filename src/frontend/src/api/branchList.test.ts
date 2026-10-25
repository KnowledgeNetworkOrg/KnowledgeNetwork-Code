import { describe, expect, it } from 'vitest'
import { afterBranchKey, branchList } from './branchList'

describe('branchList', () => {
  it('puts the default branch first', () => {
    expect(branchList('', 'main', ['dev', 'main', 'release'])).toEqual([
      'main',
      'dev',
      'release',
    ])
  })

  it('shows only the names that contain the text, ignoring case', () => {
    expect(branchList('FE', 'main', ['feature/one', 'fix/two', 'Main'])).toEqual(['feature/one'])
  })

  it('lists no name twice', () => {
    expect(branchList('', 'main', ['main', 'main', 'dev'])).toEqual(['main', 'dev'])
  })

  it('keeps the default branch first even when GitHub put it last', () => {
    expect(branchList('', 'main', ['a', 'b', 'main'])).toEqual(['main', 'a', 'b'])
  })
})

describe('afterBranchKey', () => {
  it('moves down and stops at the end', () => {
    expect(afterBranchKey(0, 'ArrowDown', 3)).toBe(1)
    expect(afterBranchKey(2, 'ArrowDown', 3)).toBe(2)
  })

  it('moves up and stops at the top', () => {
    expect(afterBranchKey(2, 'ArrowUp', 3)).toBe(1)
    expect(afterBranchKey(0, 'ArrowUp', 3)).toBe(0)
  })

  it('starts at the first row when nothing is highlighted', () => {
    expect(afterBranchKey(-1, 'ArrowDown', 3)).toBe(0)
  })

  it('has nowhere to go in an empty list', () => {
    expect(afterBranchKey(-1, 'ArrowDown', 0)).toBe(-1)
    expect(afterBranchKey(0, 'ArrowUp', 0)).toBe(-1)
  })

  it('leaves the highlight alone for any other key', () => {
    expect(afterBranchKey(1, 'a', 3)).toBe(1)
  })
})
