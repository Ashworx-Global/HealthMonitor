import { expect, it } from 'vitest'
import { activitySeries, healthSeries, heartSeries, intensitySeries, stepSeries } from './metrics'
import type { DayData } from '../shared/archive'
const base: DayData = { schemaVersion: 1, day: '2026-11-07', activities: [{ id: 'ride', sport: 'cycling', startedAt: '2026-11-07T06:15:29Z', durationSeconds: 3000, distanceMeters: 13317.11 }], health: [], coverage: [{ kind: 'sleep_duration', state: 'unsupported' }], sources: [] }
it('sorts distance by day in km', () => {
  expect(activitySeries([{ ...base, day: '2026-11-08', activities: [{ ...base.activities[0], startedAt: '2026-11-08T06:15:29Z', distanceMeters: 20000 }] }, base]).map(p => [p.day, p.value])).toEqual([['2026-11-07', 13.32], ['2026-11-08', 20]])
})
it('represents unavailable sleep as a gap, not zero', () => {
  expect(healthSeries([base], 'sleep_duration')[0].value).toBeNull()
})
it('does not count the same overnight activity twice in distance trend', () => {
  const next = { ...base, day: '2026-11-08' }
  expect(activitySeries([base, next]).map(point => point.value)).toEqual([13.32, 0])
})
it('builds daily step, heart and intensity series with gaps for missing days', () => {
  const withHealth: DayData = { ...base, day: '2026-11-08', health: [
    { kind: 'steps', timestamp: '2026-11-08T09:00:00Z', value: 5000, unit: 'steps', sourceHash: 'a', activityType: 'walking' },
    { kind: 'heart_rate', timestamp: '2026-11-08T09:00:00Z', value: 70, unit: 'bpm', sourceHash: 'a' },
    { kind: 'vigorous_intensity_minutes', timestamp: '2026-11-08T09:00:00Z', value: 4, unit: 'minutes', sourceHash: 'a' },
  ] }
  expect(stepSeries([withHealth, base]).map(p => p.value)).toEqual([null, 5000])
  expect(heartSeries([withHealth, base])[1]).toEqual({ day: '2026-11-08', average: 70, resting: null })
  expect(intensitySeries([withHealth, base]).map(p => [p.moderate, p.vigorous])).toEqual([[null, null], [0, 8]])
})
