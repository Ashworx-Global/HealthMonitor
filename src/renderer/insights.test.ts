import { expect, it } from 'vitest'
import { activityTiming, addDays, findMarkers, overnightNights, sleepCoverage, timelinePoints } from './insights'
import type { DayData } from '../shared/archive'

const empty = (day: string, extra: Partial<DayData> = {}): DayData => ({ schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [], ...extra })
const session = (day: string, minutes: number, extra: Record<string, unknown> = {}, hour = 7) => ({ id: `${day}-${hour}`, sport: 'cycling', startedAt: `${day}T${String(hour).padStart(2, '0')}:00:00Z`, durationSeconds: minutes * 60, ...extra })
const withActivities = (day: string, ...activities: ReturnType<typeof session>[]): DayData => empty(day, { activities: activities as DayData['activities'] })
const health = (kind: string, timestamp: string, value: number) => ({ kind, timestamp, value, unit: '', sourceHash: 'h' }) as DayData['health'][number]

// 2026-11-02 is a Monday, so weeks below are 11-02, 11-09, 11-16, 11-23.
it('flags a long break and the day activity resumed', () => {
  const markers = findMarkers([withActivities('2026-11-01', session('2026-11-01', 40)), withActivities('2026-11-12', session('2026-11-12', 40))])
  const gap = markers.find(m => m.title.includes('no recorded activity'))
  expect(gap).toMatchObject({ day: '2026-11-12', severity: 'improve', area: 'training' })
  expect(gap?.title).toBe('10 days with no recorded activity')
})
it('does not flag a short break of under a week', () => {
  const markers = findMarkers([withActivities('2026-11-01', session('2026-11-01', 40)), withActivities('2026-11-07', session('2026-11-07', 40))])
  expect(markers.some(m => m.title.includes('no recorded activity'))).toBe(false)
})
it('flags five or more days in a row without a rest day, on the last day of the run', () => {
  const days = [3, 4, 5, 6, 7].map(d => withActivities(`2026-11-0${d}`, session(`2026-11-0${d}`, 30)))
  const markers = findMarkers([...days, withActivities('2026-11-09', session('2026-11-09', 30))])
  expect(markers.find(m => m.area === 'recovery')).toMatchObject({ day: '2026-11-07', title: '5 days in a row without a rest day' })
  expect(findMarkers(days.slice(0, 4)).some(m => m.area === 'recovery')).toBe(false)
})
it('compares complete weeks with the 150 minute baseline and ignores the current week', () => {
  const markers = findMarkers([withActivities('2026-11-03', session('2026-11-03', 60)), withActivities('2026-11-10', session('2026-11-10', 100), session('2026-11-11', 80)), withActivities('2026-11-18', session('2026-11-18', 30))])
  expect(markers.find(m => m.day === '2026-11-08')).toMatchObject({ severity: 'improve', title: '60 min of activity this week' })
  expect(markers.find(m => m.day === '2026-11-15')).toBeUndefined() // 180 min is on target but only the first such week
  expect(markers.some(m => m.day === '2026-11-22' || m.day === '2026-11-24')).toBe(false) // current week is incomplete
})
it('celebrates consecutive weeks at or above the baseline', () => {
  const markers = findMarkers([withActivities('2026-11-03', session('2026-11-03', 160)), withActivities('2026-11-10', session('2026-11-10', 170)), withActivities('2026-11-24', session('2026-11-24', 30))])
  expect(markers.find(m => m.severity === 'good')).toMatchObject({ day: '2026-11-15', title: '2 weeks in a row above 150 min' })
})
it('warns when weekly load jumps well past the recent average', () => {
  const weeks = ['2026-10-12', '2026-10-19', '2026-10-26'].map(d => withActivities(d, session(d, 100)))
  const markers = findMarkers([...weeks, withActivities('2026-11-03', session('2026-11-03', 200)), withActivities('2026-11-20', session('2026-11-20', 10))])
  expect(markers.find(m => m.title.startsWith('Training load jumped'))).toMatchObject({ day: '2026-11-08', title: 'Training load jumped 100%' })
})
it('marks a new longest distance for a sport but not the first one', () => {
  const markers = findMarkers([withActivities('2026-11-01', session('2026-11-01', 60, { distanceMeters: 20000 })), withActivities('2026-11-03', session('2026-11-03', 90, { distanceMeters: 31000 }))])
  expect(markers.filter(m => m.title.startsWith('Longest'))).toHaveLength(1)
  expect(markers.find(m => m.title.startsWith('Longest'))).toMatchObject({ day: '2026-11-03', severity: 'good', title: 'Longest cycling yet: 31 km' })
})
it('flags high stress days only with enough readings, and raised resting heart rate against your usual', () => {
  const stress = (day: string, value: number, n: number) => Array.from({ length: n }, (_, i) => health('stress', `${day}T0${i % 10}:${String(i).padStart(2, '0')}:00Z`, value))
  const resting = (day: string, value: number) => health('resting_heart_rate', `${day}T08:00:00Z`, value)
  const markers = findMarkers([
    empty('2026-11-01', { health: [resting('2026-11-01', 54), ...stress('2026-11-01', 60, 12)] }),
    empty('2026-11-02', { health: [resting('2026-11-02', 55), ...stress('2026-11-02', 70, 3)] }),
    empty('2026-11-03', { health: [resting('2026-11-03', 54)] }),
    empty('2026-11-04', { health: [resting('2026-11-04', 62)] }),
  ])
  expect(markers.filter(m => m.area === 'stress').map(m => m.day)).toEqual(['2026-11-01'])
  expect(markers.filter(m => m.area === 'heart').map(m => [m.day, m.title])).toEqual([['2026-11-04', 'Resting heart rate 62 bpm']])
  expect(findMarkers([empty('2026-11-04', { health: [resting('2026-11-04', 80)] })]).some(m => m.area === 'heart')).toBe(false) // no baseline yet
})
it('builds one point per calendar day, with unarchived days unknown rather than zero', () => {
  const points = timelinePoints([withActivities('2026-11-01', session('2026-11-01', 45, { distanceMeters: 12000 })), empty('2026-11-03')], '2026-11-01', '2026-11-03')
  expect(points.map(p => [p.day, p.archived, p.activityMinutes, p.distanceKm])).toEqual([['2026-11-01', true, 45, 12], ['2026-11-02', false, null, null], ['2026-11-03', true, 0, null]])
  expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
})
it('summarises overnight readings per night using the 22:00 to 06:00 window', () => {
  const night = (hour: number, minute: number, value: number, kind = 'heart_rate', date = '2026-12-09') => health(kind, `${date}T${String(hour).padStart(2, '0')}:${String(minute).padStart(2, '0')}:00Z`, value)
  const evening = Array.from({ length: 8 }, (_, i) => night(22 + (i >> 2), (i % 4) * 10, 70 + i))
  const small = empty('2026-12-10', { health: [...Array.from({ length: 6 }, (_, i) => night(1, i * 5, 60 - i, 'heart_rate', '2026-12-10')), ...Array.from({ length: 4 }, (_, i) => night(2, i * 5, 14, 'respiration_rate', '2026-12-10')), night(9, 0, 150, 'heart_rate', '2026-12-10')], observations: [{ timestamp: '2026-12-10T03:00:00Z', kind: 'sleep_level:awake', value: 1, unit: 'event' }] })
  const nights = overnightNights([empty('2026-12-09', { health: evening.map(h => ({ ...h })) }), small], { utc: true })
  expect(nights).toHaveLength(1)
  expect(nights[0]).toMatchObject({ night: '2026-12-09', samples: 18, lowestHr: 55, avgRespiration: 14, awakeEvents: 1 })
  expect(nights[0].avgHr).toBe(Math.round((70 + 71 + 72 + 73 + 74 + 75 + 76 + 77 + 60 + 59 + 58 + 57 + 56 + 55) / 14)) // 09:00 reading is morning, not night
})
it('ignores nights with too few readings and does not double count overlapping files', () => {
  const reading = health('heart_rate', '2026-12-10T01:00:00Z', 60)
  expect(overnightNights([empty('2026-12-10', { health: [reading] })], { utc: true })).toEqual([])
  const many = Array.from({ length: 12 }, (_, i) => health('heart_rate', `2026-12-10T01:${String(i).padStart(2, '0')}:00Z`, 60))
  expect(overnightNights([empty('2026-12-10', { health: many }), empty('2026-12-09', { health: many })], { utc: true })[0].samples).toBe(12)
})
it('counts when activities start and how many recent days had any', () => {
  const timing = activityTiming([withActivities('2026-11-01', session('2026-11-01', 30, {}, 7), session('2026-11-01', 30, {}, 21)), empty('2026-11-02'), withActivities('2026-11-03', session('2026-11-03', 30, {}, 19)), empty('2026-08-01')], { utc: true })
  expect(timing).toMatchObject({ total: 3, evening: 1, morning: 1, early: 0, activeDays: 2, archivedDays: 3 })
  expect(activityTiming([withActivities('2026-11-01', session('2026-11-01', 30, {}, 5), session('2026-11-01', 30, {}, 6))], { utc: true }).early).toBe(1) // 05:xx is early, 06:00 is not
  expect(timing.byHour[19]).toBe(1)
})
it('reports what the archive holds about sleep without inventing durations', () => {
  const obs = (kind: string, timestamp: string) => ({ timestamp, kind, value: 1, unit: 'event' })
  const levels = { coverage: [{ kind: 'sleep_levels', state: 'available' }, { kind: 'sleep_duration', state: 'unsupported' }] as DayData['coverage'], observations: [obs('sleep_level:awake', '2026-11-07T07:19:00Z'), obs('sleep_level:unmeasurable', '2026-11-07T08:00:00Z'), obs('sleep_level:awake', '2026-11-07T07:19:00Z')] }
  expect(sleepCoverage([empty('2026-11-07', levels), empty('2026-11-08')])).toEqual({ filesDays: 1, levelEvents: 2, awake: 1, unmeasurable: 1, durationDays: 0 })
  expect(sleepCoverage([empty('2026-11-09', { coverage: [{ kind: 'sleep_duration', state: 'available' }] })]).durationDays).toBe(1)
})
