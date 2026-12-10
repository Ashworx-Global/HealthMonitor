import { expect, it } from 'vitest'
import type { StrengthWorkout } from './archive'
import { summarizeDayWorkouts, workoutsOfDay } from './hevy'

function workout(title: string, exercises: StrengthWorkout['exercises']): StrengthWorkout {
  return { source: 'hevy', workoutId: title, origin: 'api', title, startedAt: '2026-01-15T07:00:00Z', endedAt: '2026-01-15T08:00:00Z', exercises, totalSets: 0, totalReps: 0, volumeKg: 0, sourceHash: 'h' }
}

it('groups one exercise appearing once into a single summary row', () => {
  const w = workout('Push Day', [{ title: 'Bench Press', sets: [{ index: 0, type: 'normal', weightKg: 60, reps: 10 }, { index: 1, type: 'normal', weightKg: 65, reps: 8 }] }])
  const result = summarizeDayWorkouts([w])
  expect(result.exercises).toHaveLength(1)
  expect(result.exercises[0]).toMatchObject({ title: 'Bench Press', sets: 2, reps: 18, maxWeightKg: 65, volumeKg: 60 * 10 + 65 * 8 })
  expect(result.workouts).toBe(1)
  expect(result.totalSets).toBe(2)
  expect(result.totalReps).toBe(18)
})

it('merges the same exercise done twice in one workout, or across two workouts the same day', () => {
  const morning = workout('AM', [{ title: 'Squat', sets: [{ index: 0, type: 'normal', weightKg: 80, reps: 5 }] }, { title: 'Squat', sets: [{ index: 0, type: 'normal', weightKg: 90, reps: 3 }] }])
  const evening = workout('PM', [{ title: 'squat', sets: [{ index: 0, type: 'normal', weightKg: 100, reps: 1 }] }])
  const result = summarizeDayWorkouts([morning, evening])
  expect(result.workouts).toBe(2)
  expect(result.exercises).toHaveLength(1)
  expect(result.exercises[0]).toMatchObject({ title: 'Squat', sets: 3, reps: 9, maxWeightKg: 100, volumeKg: 80 * 5 + 90 * 3 + 100 * 1 })
})

it('keeps the first-seen casing of an exercise name when later occurrences differ in case', () => {
  const w1 = workout('AM', [{ title: 'deadlift', sets: [{ index: 0, type: 'normal', reps: 5 }] }])
  const w2 = workout('PM', [{ title: 'Deadlift', sets: [{ index: 0, type: 'normal', reps: 3 }] }])
  expect(summarizeDayWorkouts([w1, w2]).exercises[0].title).toBe('deadlift')
})

it('counts reps from a bodyweight set without a logged weight, but no volume', () => {
  const w = workout('Day', [{ title: 'Pull-up', sets: [{ index: 0, type: 'normal', reps: 8 }] }])
  const result = summarizeDayWorkouts([w])
  expect(result.exercises[0]).toMatchObject({ sets: 1, reps: 8, volumeKg: 0 })
  expect(result.exercises[0].maxWeightKg).toBeUndefined()
})

it('returns an empty summary for no workouts', () => {
  expect(summarizeDayWorkouts([])).toEqual({ workouts: 0, exercises: [], totalSets: 0, totalReps: 0, volumeKg: 0 })
})

it('reads the workouts attached to a day\'s activities', () => {
  const w = workout('Day', [])
  const activities = [{ id: 'g1', sport: 'running', startedAt: '2026-01-15T05:00:00Z', durationSeconds: 1800 }, { id: 'g2', sport: 'strength', startedAt: '2026-01-15T07:00:00Z', durationSeconds: 3600, workout: w }]
  expect(workoutsOfDay({ activities })).toEqual([w])
})
