import { expect, it } from 'vitest'
import { summarizeDay } from './daily'
import type { DayData, HealthMetric } from './archive'

const metric = (kind: string, timestamp: string, value: number, extra: Partial<HealthMetric> = {}): HealthMetric => ({ kind, timestamp, value, unit: '', sourceHash: 'a', ...extra })
const day = (health: HealthMetric[]): DayData => ({ schemaVersion: 1, day: '2026-11-07', activities: [], health, sources: [], coverage: [] })

it('adds the peak running total of each activity type for steps', () => {
  const summary = summarizeDay(day([
    metric('steps', '2026-11-07T06:00:00Z', 1000, { activityType: 'walking' }),
    metric('steps', '2026-11-07T09:00:00Z', 4200, { activityType: 'walking' }),
    metric('steps', '2026-11-07T07:00:00Z', 3000, { activityType: 'running' }),
  ]))
  expect(summary.steps).toBe(7200)
})
it('summarizes heart rate and ignores duplicate readings from overlapping files', () => {
  const summary = summarizeDay(day([
    metric('heart_rate', '2026-11-07T06:00:00Z', 60),
    metric('heart_rate', '2026-11-07T06:00:00Z', 60, { sourceHash: 'b' }),
    metric('heart_rate', '2026-11-07T06:01:00Z', 90),
  ]))
  expect(summary.heartRate).toEqual({ average: 75, min: 60, max: 90, samples: 2 })
})
it('counts vigorous intensity minutes double and uses the latest resting heart rate', () => {
  const summary = summarizeDay(day([
    metric('moderate_intensity_minutes', '2026-11-07T06:00:00Z', 10),
    metric('vigorous_intensity_minutes', '2026-11-07T06:15:00Z', 5),
    metric('resting_heart_rate', '2026-11-07T01:00:00Z', 55),
    metric('resting_heart_rate', '2026-11-07T20:00:00Z', 52),
  ]))
  expect(summary.intensityMinutes).toEqual({ moderate: 10, vigorous: 5, total: 20 })
  expect(summary.restingHeartRate).toBe(52)
})
it('leaves missing metrics undefined instead of zero', () => {
  expect(summarizeDay(day([]))).toEqual({})
})
