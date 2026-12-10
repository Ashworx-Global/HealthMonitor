import { expect, it } from 'vitest'
import type { Activity, DayData, StrengthWorkout } from '../../shared/archive'
import { overlapSeconds, reconcileWorkouts, sameSession, workoutsOf } from './merge'

function garminActivity(id: string, sport: string, startedAt: string, durationSeconds: number): Activity {
  return { id, sport, startedAt, durationSeconds, avgHeartRateBpm: 130, sourceHash: 'garmin-hash' }
}
function hevyWorkout(id: string, startedAt: string, endedAt: string, title = 'Push Day'): StrengthWorkout {
  return { source: 'hevy', workoutId: id, origin: 'api', title, startedAt, endedAt, exercises: [], totalSets: 3, totalReps: 24, volumeKg: 500, sourceHash: `hash-${id}` }
}
function day(activities: Activity[]): DayData {
  return { schemaVersion: 1, day: '2026-01-15', activities, health: [], sources: [], coverage: [] }
}

it('computes overlap seconds between two time ranges', () => {
  const a = { startedAt: '2026-01-15T07:00:00Z', durationSeconds: 3600 }
  const b = { startedAt: '2026-01-15T07:30:00Z', durationSeconds: 3600 }
  expect(overlapSeconds(a, b)).toBe(1800)
  expect(overlapSeconds(a, { startedAt: '2026-01-15T09:00:00Z', durationSeconds: 600 })).toBe(0)
})

it('matches a Garmin cardio/strength session to a Hevy workout at the same time, but not a run', () => {
  const garmin = garminActivity('g1', 'strength_training', '2026-01-15T07:00:00Z', 3600)
  const workout = hevyWorkout('h1', '2026-01-15T07:05:00Z', '2026-01-15T08:00:00Z')
  expect(sameSession(garmin, workout)).toBe(true)
  const run = garminActivity('g2', 'running', '2026-01-15T07:00:00Z', 3600)
  expect(sameSession(run, workout)).toBe(false)
})

it('does not match sessions that barely overlap', () => {
  const garmin = garminActivity('g1', 'strength_training', '2026-01-15T07:00:00Z', 3600)
  const workout = hevyWorkout('h1', '2026-01-15T07:55:00Z', '2026-01-15T09:00:00Z')
  expect(sameSession(garmin, workout)).toBe(false)
})

it('attaches a matching Hevy workout to the overlapping watch session instead of duplicating it', () => {
  const garmin = garminActivity('g1', 'strength_training', '2026-01-15T07:00:00Z', 3600)
  const workout = hevyWorkout('h1', '2026-01-15T07:05:00Z', '2026-01-15T08:00:00Z')
  const data = day([garmin])
  const changed = reconcileWorkouts(data, [workout])
  expect(changed).toBe(true)
  expect(data.activities).toHaveLength(1)
  expect(data.activities[0].id).toBe('g1')
  expect(data.activities[0].workout?.workoutId).toBe('h1')
  expect(data.activities[0].avgHeartRateBpm).toBe(130)
})

it('creates a standalone strength activity when no watch session overlaps', () => {
  const data = day([garminActivity('g1', 'running', '2026-01-15T05:00:00Z', 1800)])
  const workout = hevyWorkout('h1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z')
  reconcileWorkouts(data, [workout])
  expect(data.activities).toHaveLength(2)
  const strength = data.activities.find(a => a.source === 'hevy')
  expect(strength?.sport).toBe('strength')
  expect(strength?.workout?.workoutId).toBe('h1')
})

it('is idempotent: calling twice with the same inputs does not duplicate or re-flag a change', () => {
  const data = day([garminActivity('g1', 'strength_training', '2026-01-15T07:00:00Z', 3600)])
  const workout = hevyWorkout('h1', '2026-01-15T07:05:00Z', '2026-01-15T08:00:00Z')
  reconcileWorkouts(data, [workout])
  const snapshot = JSON.stringify(data.activities)
  const changedAgain = reconcileWorkouts(data, [workout])
  expect(changedAgain).toBe(false)
  expect(JSON.stringify(data.activities)).toBe(snapshot)
})

it('keeps only the latest copy of a workout when the same ID appears twice', () => {
  const data = day([])
  const v1 = hevyWorkout('h1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z', 'Old Title')
  const v2 = { ...v1, title: 'New Title' }
  reconcileWorkouts(data, [v1, v2])
  expect(workoutsOf(data)).toHaveLength(1)
  expect(workoutsOf(data)[0].title).toBe('New Title')
})

it('drops a CSV copy of a workout the API already delivered for the same title and time', () => {
  const data = day([])
  const api = hevyWorkout('api-1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z', 'Push Day')
  const csv: StrengthWorkout = { ...hevyWorkout('csv-1', '2026-01-15T07:00:30Z', '2026-01-15T08:00:00Z', 'Push Day'), origin: 'csv' }
  reconcileWorkouts(data, [api, csv])
  expect(workoutsOf(data)).toHaveLength(1)
  expect(workoutsOf(data)[0].workoutId).toBe('api-1')
})

it('keeps a CSV workout when no API copy matches it', () => {
  const data = day([])
  const csv: StrengthWorkout = { ...hevyWorkout('csv-1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z', 'Leg Day'), origin: 'csv' }
  reconcileWorkouts(data, [csv])
  expect(workoutsOf(data)).toHaveLength(1)
})

it('removes a workout and reverts the matched Garmin activity when the workout list no longer includes it', () => {
  const garmin = garminActivity('g1', 'strength_training', '2026-01-15T07:00:00Z', 3600)
  const data = day([garmin])
  const workout = hevyWorkout('h1', '2026-01-15T07:05:00Z', '2026-01-15T08:00:00Z')
  reconcileWorkouts(data, [workout])
  expect(data.activities[0].workout).toBeDefined()
  const changed = reconcileWorkouts(data, [])
  expect(changed).toBe(true)
  expect(data.activities).toHaveLength(1)
  expect(data.activities[0].workout).toBeUndefined()
})
