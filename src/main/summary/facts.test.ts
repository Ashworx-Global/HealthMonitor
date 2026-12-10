import { expect, it } from 'vitest'
import { buildFacts } from './facts'
import type { DayData, StrengthWorkout } from '../../shared/archive'
const day: DayData = {
  schemaVersion: 1, day: '2026-11-07', activities: [{ id: 'ride', sport: 'cycling', startedAt: '2026-11-07T06:15:29Z', durationSeconds: 3769, distanceMeters: 13317.11, avgHeartRateBpm: 152, sourceHash: 'abc' }],
  health: [], sources: [{ sha256: 'abc', sourcePath: 'GARMIN/Activity/test.fit', originalName: 'test.fit', kind: 'Activity' }],
  coverage: [{ kind: 'sleep_duration', state: 'unsupported', reason: 'No verified duration in source' }],
}
it('summarizes cycling with units and source but no invented sleep duration', () => {
  const result = buildFacts(day, [])
  expect(result).toContain('13.32 km')
  expect(result).toContain('152 bpm')
  expect(result).toContain('test.fit')
  expect(result).toContain('sleep_duration: unsupported')
  expect(result).not.toContain('0 hours')
})
it('compares the current day against available history only', () => {
  const history = Array.from({ length: 6 }, (_, i) => ({ ...day, day: `2026-11-0${i + 1}`, activities: [{ ...day.activities[0], distanceMeters: 10000 }] }))
  expect(buildFacts(day, history)).toContain('10.00 km')
})
it('condenses high-volume readings into daily figures instead of listing each one', () => {
  const health = Array.from({ length: 300 }, (_, i) => ({ kind: 'heart_rate', timestamp: new Date(Date.UTC(2026, 10, 7, 6, i)).toISOString(), value: 60 + (i % 20), unit: 'bpm', sourceHash: 'abc' }))
  health.push({ kind: 'steps', timestamp: '2026-11-07T20:00:00Z', value: 8123, unit: 'steps', sourceHash: 'abc', activityType: 'walking' } as never)
  const result = buildFacts({ ...day, health }, [])
  expect(result).toContain('Steps: 8,123')
  expect(result).toContain('Heart rate: 70 bpm average (range 60–79 bpm, 300 readings)')
  expect(result.split('\n').filter(line => line.includes('heart_rate'))).toHaveLength(0)
})
it('lists Hevy exercises, sets and total volume under a strength training section', () => {
  const workout: StrengthWorkout = {
    source: 'hevy', workoutId: 'w1', origin: 'api', title: 'Push Day',
    startedAt: '2026-11-07T07:00:00Z', endedAt: '2026-11-07T08:00:00Z',
    exercises: [{ title: 'Bench Press', sets: [{ index: 0, type: 'normal', weightKg: 60, reps: 10 }, { index: 1, type: 'warmup', reps: 5 }] }],
    totalSets: 2, totalReps: 15, volumeKg: 600, sourceHash: 'hevy-hash',
  }
  const strengthDay: DayData = { ...day, activities: [{ id: 'hevy-w1', sport: 'strength', startedAt: workout.startedAt, durationSeconds: 3600, source: 'hevy', sourceHash: 'hevy-hash', workout }] }
  const result = buildFacts(strengthDay, [])
  expect(result).toContain('Bench Press')
  expect(result).toContain('600')
  expect(result).toContain('## Strength training')
  expect(result).toContain('logged in Hevy')
})
