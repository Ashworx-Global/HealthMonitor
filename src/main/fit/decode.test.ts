import { expect, it } from 'vitest'
import { Encoder, Profile } from '@garmin/fitsdk'
import { decodeFit } from './decode'
import type { SourceRef } from '../../shared/archive'

const source: SourceRef = { sha256: 'abc', sourcePath: 'Activity/test.fit', originalName: 'test.fit', kind: 'Activity' }
function fixture(messages: { num: number; fields: Record<string, unknown> }[]): Uint8Array {
  const encoder = new Encoder()
  encoder.onMesg(Profile.MesgNum.FILE_ID, { manufacturer: 'development', product: 1, type: 'activity', timeCreated: new Date('2026-11-07T06:00:00Z') } as never)
  for (const { num, fields } of messages) encoder.onMesg(num, fields as never)
  return encoder.close()
}

it('extracts a cycling session with source provenance', () => {
  const bytes = fixture([{ num: Profile.MesgNum.SESSION, fields: { sport: 'cycling', startTime: new Date('2026-11-07T06:15:29Z'), totalTimerTime: 3769, totalDistance: 13317.11, avgHeartRate: 152, totalCalories: 746 } }])
  const result = decodeFit(bytes, source)
  expect(result.activities[0]).toMatchObject({ sport: 'cycling', distanceMeters: 13317.11, avgHeartRateBpm: 152, calories: 746, sourceHash: 'abc' })
  expect(result.coverage).toContainEqual({ kind: 'activity', state: 'available' })
})

it('marks sleep as unsupported instead of fabricating zero sleep', () => {
  const result = decodeFit(fixture([]), { ...source, kind: 'Sleep' })
  expect(result.health).toEqual([])
  expect(result.coverage).toEqual(expect.arrayContaining([expect.objectContaining({ kind: 'sleep', state: 'unsupported' })]))
})

it('extracts recognized monitoring metrics only', () => {
  const bytes = fixture([{ num: Profile.MesgNum.MONITORING, fields: { timestamp: new Date('2026-11-07T06:00:00Z'), activeCalories: 14, cycles: 22 } }])
  const result = decodeFit(bytes, { ...source, kind: 'Monitor' })
  expect(result.health).toEqual(expect.arrayContaining([expect.objectContaining({ kind: 'active_calories', value: 14, unit: 'kcal' })]))
  expect(result.health.find(m => m.kind === 'sleep_minutes')).toBeUndefined()
})
it('excludes Garmin negative stress sentinel values from health charts', () => {
  const bytes = fixture([
    { num: Profile.MesgNum.STRESS_LEVEL, fields: { stressLevelTime: new Date('2026-11-07T06:00:00Z'), stressLevelValue: -2 } },
    { num: Profile.MesgNum.STRESS_LEVEL, fields: { stressLevelTime: new Date('2026-11-07T06:01:00Z'), stressLevelValue: 45 } },
  ])
  expect(decodeFit(bytes, { ...source, kind: 'Monitor' }).health.filter(h => h.kind === 'stress').map(h => h.value)).toEqual([45])
})
it('extracts valid resting heart rate and respiration while excluding negative sentinels', () => {
  const bytes = fixture([
    { num: Profile.MesgNum.MONITORING_HR_DATA, fields: { timestamp: new Date('2026-11-07T06:00:00Z'), restingHeartRate: 54, currentDayRestingHeartRate: 58 } },
    { num: Profile.MesgNum.RESPIRATION_RATE, fields: { timestamp: new Date('2026-11-07T06:01:00Z'), respirationRate: -1 } },
    { num: Profile.MesgNum.RESPIRATION_RATE, fields: { timestamp: new Date('2026-11-07T06:02:00Z'), respirationRate: 15 } },
  ])
  const health = decodeFit(bytes, { ...source, kind: 'Monitor' }).health
  expect(health).toEqual(expect.arrayContaining([
    expect.objectContaining({ kind: 'resting_heart_rate', value: 54, unit: 'bpm' }),
    expect.objectContaining({ kind: 'current_day_resting_heart_rate', value: 58, unit: 'bpm' }),
    expect.objectContaining({ kind: 'respiration_rate', value: 15, unit: 'breaths/min' }),
  ]))
  expect(health.filter(h => h.kind === 'respiration_rate').map(h => h.value)).toEqual([15])
})
it('extracts steps per activity type, all-day heart rate and intensity minutes', () => {
  const bytes = fixture([
    { num: Profile.MesgNum.MONITORING, fields: { timestamp: new Date('2026-11-07T06:00:00Z'), activityType: 'walking', cycles: 600, moderateActivityMinutes: 3, vigorousActivityMinutes: 0 } },
    { num: Profile.MesgNum.MONITORING, fields: { timestamp: new Date('2026-11-07T06:05:00Z'), activityType: 'running', cycles: 250, vigorousActivityMinutes: 2, heartRate: 142 } },
  ])
  const health = decodeFit(bytes, { ...source, kind: 'Monitor' }).health
  expect(health).toEqual(expect.arrayContaining([
    expect.objectContaining({ kind: 'steps', value: 1200, activityType: 'walking', timestamp: '2026-11-07T06:00:00.000Z' }),
    expect.objectContaining({ kind: 'steps', value: 500, activityType: 'running' }),
    expect.objectContaining({ kind: 'heart_rate', value: 142, unit: 'bpm' }),
    expect.objectContaining({ kind: 'moderate_intensity_minutes', value: 3 }),
    expect.objectContaining({ kind: 'vigorous_intensity_minutes', value: 2 }),
  ]))
  expect(health.filter(h => h.kind === 'vigorous_intensity_minutes')).toHaveLength(1)
})
it('resolves compressed timestamp16 readings across a 16-bit rollover', () => {
  const base = new Date('2026-11-07T06:00:00Z')
  const fitSeconds = (base.getTime() - Date.UTC(1989, 11, 31)) / 1000
  const bytes = fixture([
    { num: Profile.MesgNum.MONITORING, fields: { timestamp: base, activeCalories: 5 } },
    { num: Profile.MesgNum.MONITORING, fields: { timestamp16: (fitSeconds + 60) & 0xffff, heartRate: 61 } },
    { num: Profile.MesgNum.MONITORING, fields: { timestamp16: (fitSeconds + 40000) & 0xffff, heartRate: 63 } },
    { num: Profile.MesgNum.MONITORING, fields: { timestamp16: (fitSeconds + 70000) & 0xffff, heartRate: 64 } },
  ])
  const heart = decodeFit(bytes, { ...source, kind: 'Monitor' }).health.filter(h => h.kind === 'heart_rate')
  expect(heart.map(h => [h.timestamp, h.value])).toEqual([
    ['2026-11-07T06:01:00.000Z', 61],
    [new Date(base.getTime() + 40000 * 1000).toISOString(), 63],
    [new Date(base.getTime() + 70000 * 1000).toISOString(), 64], // past the 16-bit rollover
  ])
})
it('drops timestamp16 readings that have no full timestamp to anchor them', () => {
  const bytes = fixture([{ num: Profile.MesgNum.MONITORING, fields: { timestamp16: 1234, heartRate: 61 } }])
  expect(decodeFit(bytes, { ...source, kind: 'Monitor' }).health).toEqual([])
})
const toSemicircles = (deg: number): number => Math.round(deg * 2 ** 31 / 180)
it('extracts a GPS route in degrees with time, heart rate and altitude, skipping fixes without position', () => {
  const start = new Date('2026-11-07T06:00:00Z')
  const bytes = fixture([
    { num: Profile.MesgNum.SESSION, fields: { sport: 'cycling', startTime: start, totalTimerTime: 600, totalElapsedTime: 600 } },
    { num: Profile.MesgNum.RECORD, fields: { timestamp: start, positionLat: toSemicircles(-33.9249), positionLong: toSemicircles(18.4241), heartRate: 120, enhancedAltitude: 12.4 } },
    { num: Profile.MesgNum.RECORD, fields: { timestamp: new Date(start.getTime() + 5000), heartRate: 125 } },
    { num: Profile.MesgNum.RECORD, fields: { timestamp: new Date(start.getTime() + 10000), positionLat: toSemicircles(-33.9255), positionLong: toSemicircles(18.4262), heartRate: 131 } },
  ])
  const result = decodeFit(bytes, source)
  expect(result.tracks).toHaveLength(1)
  const track = result.tracks[0]
  expect(track.activityId).toBe('abc:0')
  expect(track.points).toHaveLength(2)
  expect(track.points[0][0]).toBeCloseTo(-33.9249, 5)
  expect(track.points[0][1]).toBeCloseTo(18.4241, 5)
  expect(track.points[0].slice(2)).toEqual([0, 120, 12.4]) // FIT stores altitude in 0.2 m steps
  expect(track.points[1].slice(2)).toEqual([10, 131, null])
  expect(track.bounds[0][0]).toBeCloseTo(-33.9255, 5)
  expect(result.activities[0].trackPoints).toBe(2)
})
it('gives indoor or pool sessions no route', () => {
  const bytes = fixture([
    { num: Profile.MesgNum.SESSION, fields: { sport: 'swimming', subSport: 'lapSwimming', startTime: new Date('2026-11-07T06:00:00Z'), totalTimerTime: 1800 } },
    { num: Profile.MesgNum.RECORD, fields: { timestamp: new Date('2026-11-07T06:00:10Z'), heartRate: 110 } },
  ])
  const result = decodeFit(bytes, source)
  expect(result.tracks).toEqual([])
  expect(result.activities[0].trackPoints).toBeUndefined()
})
