import { expect, it } from 'vitest'
import { parseCsv, parseHevyCsv, parseHevyTime } from './csv'

const HEADER = 'title,start_time,end_time,description,exercise_title,superset_id,exercise_notes,set_index,set_type,weight_kg,reps,distance_km,duration_seconds,rpe'

it('parses quoted fields, embedded commas, escaped quotes and CRLF line endings', () => {
  const text = 'a,b,c\r\n"1,2","say ""hi""",3\r\n'
  expect(parseCsv(text)).toEqual([['a', 'b', 'c'], ['1,2', 'say "hi"', '3']])
})

it('ignores a trailing blank line and strips a leading BOM', () => {
  const text = '﻿a,b\n1,2\n\n'
  expect(parseCsv(text)).toEqual([['a', 'b'], ['1', '2']])
})

it('throws on an unterminated quoted field', () => {
  expect(() => parseCsv('a,"b\n')).toThrow(/unterminated|quoted/i)
})

it('reads Hevy\'s "DD Mon YYYY, HH:MM" export format in a given time zone', () => {
  const date = parseHevyTime('15 Jan 2026, 07:30', 'Africa/Johannesburg') // UTC+2, no DST
  expect(date.toISOString()).toBe('2026-01-15T05:30:00.000Z')
})

it('reads Hevy\'s current "Mon D, YYYY, H:MM AM/PM" export format', () => {
  expect(parseHevyTime('Nov 17, 2026, 6:19 AM', 'UTC').toISOString()).toBe('2026-11-17T06:19:00.000Z')
  expect(parseHevyTime('Aug 1, 2026, 3:59 PM', 'UTC').toISOString()).toBe('2026-08-01T15:59:00.000Z')
})

it('handles 12 AM (midnight) and 12 PM (noon) correctly', () => {
  expect(parseHevyTime('Jan 1, 2026, 12:00 AM', 'UTC').toISOString()).toBe('2026-01-01T00:00:00.000Z')
  expect(parseHevyTime('Jan 1, 2026, 12:00 PM', 'UTC').toISOString()).toBe('2026-01-01T12:00:00.000Z')
})

it('respects the time zone for the AM/PM export format too', () => {
  const date = parseHevyTime('Nov 17, 2026, 6:19 AM', 'Africa/Johannesburg') // UTC+2, no DST
  expect(date.toISOString()).toBe('2026-11-17T04:19:00.000Z')
})

it('reads an ISO 8601 timestamp with an explicit zone as-is', () => {
  expect(parseHevyTime('2026-01-15T05:30:00Z', 'Africa/Johannesburg').toISOString()).toBe('2026-01-15T05:30:00.000Z')
})

it('rejects an unrecognised time format', () => {
  expect(() => parseHevyTime('not a date', 'UTC')).toThrow()
})

it('groups rows into workouts by title and start/end time, building exercises and sets', () => {
  const rows = [
    HEADER,
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Felt good","Bench Press (Barbell)",,,"0","normal","60","10",,,"8"',
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Felt good","Bench Press (Barbell)",,,"1","normal","60","8",,,"9"',
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Felt good","Overhead Press (Dumbbell)",,,"0","warmup","20","12",,,',
  ].join('\n')
  const [result] = parseHevyCsv(rows, 'UTC')
  expect(result.workout.title).toBe('Push Day')
  expect(result.workout.description).toBe('Felt good')
  expect(result.workout.exercises).toHaveLength(2)
  expect(result.workout.exercises[0].title).toBe('Bench Press (Barbell)')
  expect(result.workout.exercises[0].sets).toHaveLength(2)
  expect(result.workout.exercises[0].sets[0]).toMatchObject({ weightKg: 60, reps: 10, rpe: 8 })
  expect(result.workout.exercises[1].sets[0]).toMatchObject({ type: 'warmup', weightKg: 20, reps: 12 })
  expect(result.workout.totalSets).toBe(3)
  expect(result.workout.totalReps).toBe(30)
  expect(result.workout.volumeKg).toBeCloseTo(60 * 10 + 60 * 8 + 20 * 12)
  expect(result.workout.workoutId).toMatch(/^csv-/)
  expect(result.rawCsv).toContain('Push Day')
})

it('converts lbs and miles to kg and meters when metric columns are absent', () => {
  const header = 'title,start_time,end_time,exercise_title,set_index,set_type,weight_lbs,reps,distance_miles'
  const rows = [header, '"Run","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Treadmill","0","normal","220","1","3.1"'].join('\n')
  const [result] = parseHevyCsv(rows, 'UTC')
  const set = result.workout.exercises[0].sets[0]
  expect(set.weightKg).toBeCloseTo(220 * 0.45359237, 2)
  expect(set.distanceMeters).toBeCloseTo(3.1 * 1609.344, 0)
})

it('separates two distinct workouts and splits a repeated exercise back into its own group', () => {
  const rows = [
    HEADER,
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00",,"Bench Press",,,"0","normal","60","10",,,',
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00",,"Row",,,"0","normal","40","10",,,',
    '"Push Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00",,"Bench Press",,,"0","normal","65","8",,,',
    '"Pull Day","16 Jan 2026, 07:00","16 Jan 2026, 08:00",,"Pull-up",,,"0","normal",,"8",,,',
  ].join('\n')
  const results = parseHevyCsv(rows, 'UTC')
  expect(results).toHaveLength(2)
  expect(results[0].workout.title).toBe('Push Day')
  // Bench Press appears, then Row, then Bench Press again (set_index resets to 0) -> 3 exercise groups.
  expect(results[0].workout.exercises.map(e => e.title)).toEqual(['Bench Press', 'Row', 'Bench Press'])
  expect(results[1].workout.title).toBe('Pull Day')
})

it('throws a clear error for a file that is not a Hevy export', () => {
  expect(() => parseHevyCsv('a,b,c\n1,2,3\n', 'UTC')).toThrow(/Hevy workout export/)
})

it('returns an empty list for an empty file', () => {
  expect(parseHevyCsv('', 'UTC')).toEqual([])
})
