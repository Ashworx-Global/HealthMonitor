import { expect, it } from 'vitest'
import { describeSets, strengthDetail, validateWorkout } from './workout'
import { sampleWorkout } from './workout.fixture'


it('accepts a well-formed workout and normalises times to UTC', () => {
  const w = validateWorkout(sampleWorkout())
  expect(w.startedAt).toBe('2026-12-08T14:05:00.000Z')
  expect(w.exercises[0].sets).toHaveLength(3)
})
it('rejects malformed workouts with readable reasons', () => {
  expect(() => validateWorkout(sampleWorkout({ id: '../../etc' }))).toThrow(/UUID/)
  expect(() => validateWorkout(sampleWorkout({ endedAt: '2026-12-08T15:00:00+02:00' }))).toThrow(/end after/)
  expect(() => validateWorkout(sampleWorkout({ startedAt: 'yesterday' }))).toThrow(/ISO/)
  expect(() => validateWorkout(sampleWorkout({ exercises: [{ name: 'X', sets: [{ kind: 'mega', reps: 1 }] }] }))).toThrow(/kind/)
  expect(() => validateWorkout(sampleWorkout({ exercises: [{ name: 'X', sets: [{ weightKg: -5, reps: 1 }] }] }))).toThrow(/weightKg/)
  expect(() => validateWorkout(sampleWorkout({ exercises: [{ name: '', sets: [] }] }))).toThrow(/name/)
  expect(() => validateWorkout({ ...sampleWorkout(), schemaVersion: 2 })).toThrow(/schemaVersion/)
})
it('totals working sets only and describes sets for the summary', () => {
  const detail = strengthDetail(validateWorkout(sampleWorkout()))
  expect(detail).toMatchObject({ totalSets: 4, totalReps: 35, totalVolumeKg: 900 })
  expect(describeSets(validateWorkout(sampleWorkout()).exercises[0].sets)).toBe('40 kg × 10 (warm-up), 60 kg × 8, 60 kg × 7')
  expect(describeSets([{ kind: 'failure', reps: 20 }])).toBe('bodyweight × 20 (failure)')
  expect(describeSets([{ kind: 'normal', durationSeconds: 60 }])).toBe('60 s')
})
