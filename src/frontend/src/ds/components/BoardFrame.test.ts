import { describe, expect, it } from 'vitest'
import { MoveListed } from './BoardFrame'

describe('BoardFrame', () => {
  it.each([
    [0, 2, ['b', 'c', 'a']],
    [2, 0, ['c', 'a', 'b']],
    [1, 2, ['a', 'c', 'b']],
  ])('MoveListed_From%iTo%i_PutsTheItemThere', (from, to, expected) => {
    expect(MoveListed(['a', 'b', 'c'], from, to)).toEqual(expected)
  })

  it.each([
    [0, -1],
    [2, 3],
    [1, 1],
  ])('MoveListed_From%iTo%iOutsideOrSame_ReturnsTheSameList', (from, to) => {
    const list = ['a', 'b', 'c']
    expect(MoveListed(list, from, to)).toBe(list)
  })
})
