import { expect, it } from 'vitest'
import { HEART_STOPS, heartColor, heartRange, heartRuns } from './heartColors'
import type { TrackPoint } from '../shared/archive'

const pt = (i: number, hr: number | null): TrackPoint => [-33.9 + i / 1000, 18.4, i * 5, hr, null]
it('runs from blue at the low end to red at the high end', () => {
  expect(heartColor(0)).toBe(HEART_STOPS[0])
  expect(heartColor(1)).toBe(HEART_STOPS[HEART_STOPS.length - 1])
  expect(heartColor(-3)).toBe(HEART_STOPS[0])
})
it('uses the ride’s own range, ignoring single spikes', () => {
  const values = [...Array.from({ length: 98 }, (_, i) => 120 + (i % 40)), 230, 40]
  const range = heartRange(values.map((v, i) => pt(i, v)))!
  expect(range.low).toBeGreaterThanOrEqual(115)
  expect(range.high).toBeLessThanOrEqual(165)
  expect(heartRange([pt(0, null), pt(1, 120)])).toBeNull()
})
it('colours easy stretches blue, hard stretches red, and merges neighbours of the same band', () => {
  const points = [pt(0, 100), pt(1, 100), pt(2, 100), pt(3, 180), pt(4, 180), pt(5, null), pt(6, null)]
  const runs = heartRuns(points, { low: 100, high: 180 })
  expect(runs[0]).toMatchObject({ color: HEART_STOPS[0], bpm: 100 })
  expect(runs[0].line).toHaveLength(3)
  expect(runs.find(r => r.bpm === 180)?.color).toBe(HEART_STOPS[HEART_STOPS.length - 1])
  expect(runs[runs.length - 1].bpm).toBeNull()
  expect(runs.reduce((n, r) => n + r.line.length - 1, 0)).toBe(points.length - 1)
})
