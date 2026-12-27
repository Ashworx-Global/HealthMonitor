import { expect, it } from 'vitest'
import { stackBoxes } from './focusCallouts'

it('leaves boxes where they want to be when there is room', () => {
  expect(stackBoxes([50, 200], [40, 40], 10, 400)).toEqual([50, 200])
})
it('spreads clashing boxes evenly around where they want to be, in order', () => {
  expect(stackBoxes([100, 100], [40, 40], 10, 400)).toEqual([76, 124])
})
it('keeps every box inside the map', () => {
  expect(stackBoxes([-30, -30], [40, 40], 10, 400)).toEqual([10, 58])
  expect(stackBoxes([390, 395], [40, 40], 10, 400)).toEqual([312, 360])
  expect(stackBoxes([], [], 10, 400)).toEqual([])
})
