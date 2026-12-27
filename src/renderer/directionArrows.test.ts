import { expect, it } from 'vitest'
import { arrowsAlong } from './directionArrows'

const all = (): boolean => true
it('spaces arrows evenly and points them the way of travel, left of the line', () => {
  expect(arrowsAlong([{ x: 0, y: 0 }, { x: 180, y: 0 }], all)).toEqual([30, 90, 150].map(x => ({ x, y: -13, angle: 0 })))
  const down = arrowsAlong([{ x: 0, y: 0 }, { x: 0, y: 70 }], all)
  expect(down).toEqual([{ x: 13, y: 30, angle: 90 }])
})
it('keeps the way out and the way back on separate sides of the same road', () => {
  const arrows = arrowsAlong([{ x: 0, y: 0 }, { x: 180, y: 0 }, { x: 0, y: 0 }], all)
  expect(arrows.filter(a => a.angle === 0).every(a => a.y < 0)).toBe(true)
  const back = arrows.filter(a => Math.abs(a.angle) === 180)
  expect(back).toHaveLength(3)
  expect(back.every(a => a.y > 0)).toBe(true)
})
it('leaves out arrows that would clash with a marker, a repeated lap, or are off screen', () => {
  const line = [{ x: 0, y: 0 }, { x: 180, y: 0 }]
  expect(arrowsAlong(line, all, [{ x: 90, y: -5 }]).map(a => a.x)).toEqual([30, 150])
  expect(arrowsAlong(line, p => p.x < 100).map(a => a.x)).toEqual([30, 90])
  expect(arrowsAlong([{ x: 5, y: 5 }, { x: 5, y: 5 }], all)).toEqual([])
})
