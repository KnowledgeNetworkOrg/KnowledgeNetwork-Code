import { describe, expect, it } from 'vitest'
import { otherHolders } from './otherHolders'

describe('otherHolders', () => {
  it('finds nobody on a card with no assignee', () => {
    expect(otherHolders([], 'alice')).toEqual([])
  })

  it('does not count the person themselves, ignoring case', () => {
    expect(otherHolders(['alice'], 'Alice')).toEqual([])
  })

  it('keeps every other holder in the order given', () => {
    expect(otherHolders(['bob', 'alice'], 'alice')).toEqual(['bob'])
  })

  it('keeps a holder when the person is not among them', () => {
    expect(otherHolders(['bob'], 'alice')).toEqual(['bob'])
  })

  it('counts every holder when the login is unknown', () => {
    expect(otherHolders(['bob'], null)).toEqual(['bob'])
  })

  it('finds nobody when the login is unknown and the card is unassigned', () => {
    expect(otherHolders([], null)).toEqual([])
  })
})
