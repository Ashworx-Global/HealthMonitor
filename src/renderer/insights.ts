import type { DayData } from '../shared/archive'
import { summarizeDay } from '../shared/daily'
import { activityRows, weekStart } from './metrics'

/**
 * Patterns and "areas of interest" found in the archive. Everything here uses only verified readings:
 * a day or night without data is a gap, never a zero, and no rule makes a medical claim.
 */
export type Severity = 'improve' | 'good' | 'info'
export type Area = 'training' | 'recovery' | 'stress' | 'heart'
export interface Marker { id: string; day: string; severity: Severity; area: Area; title: string; detail: string }

export interface TimelinePoint {
  day: string; archived: boolean
  activityMinutes: number | null; distanceKm: number | null; sports: string[]
  steps: number | null; heartAvg: number | null; restingHr: number | null; stress: number | null; intensity: number | null
}

/** Guideline most health bodies use as a weekly baseline: 150 minutes of moderate activity. */
export const WEEKLY_MINUTES_TARGET = 150

export function addDays(day: string, n: number): string {
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() + n)
  return date.toISOString().slice(0, 10)
}
export const daysBetween = (a: string, b: string): number => Math.round((Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86_400_000)

const round = (value: number, places = 0): number => Math.round(value * 10 ** places) / 10 ** places
const median = (values: number[]): number => { const s = [...values].sort((a, b) => a - b); const m = s.length >> 1; return s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2 }

/** One point per calendar day from..to, so the time axis is true time. Days that are not archived are unknown (null), not 0. */
export function timelinePoints(days: DayData[], from: string, to: string): TimelinePoint[] {
  const byDay = new Map(days.map(d => [d.day, d]))
  const rows = activityRows(days)
  const points: TimelinePoint[] = []
  for (let day = from; day <= to; day = addDays(day, 1)) {
    const data = byDay.get(day)
    if (!data) { points.push({ day, archived: false, activityMinutes: null, distanceKm: null, sports: [], steps: null, heartAvg: null, restingHr: null, stress: null, intensity: null }); continue }
    const dayRows = rows.filter(r => r.day === day)
    const minutes = dayRows.reduce((sum, r) => sum + (r.durationSeconds ?? 0), 0) / 60
    const km = dayRows.reduce((sum, r) => sum + (r.distanceKm ?? 0), 0)
    const summary = summarizeDay(data)
    points.push({
      day, archived: true, activityMinutes: round(minutes), distanceKm: km ? round(km, 2) : null, sports: [...new Set(dayRows.map(r => r.sport))],
      steps: summary.steps ?? null, heartAvg: summary.heartRate?.average ?? null, restingHr: summary.restingHeartRate ?? null,
      stress: summary.stressAverage ?? null, intensity: summary.intensityMinutes?.total ?? null,
    })
  }
  return points
}

/** All markers for the archive, newest first. */
export function findMarkers(days: DayData[]): Marker[] {
  if (!days.length) return []
  const markers: Marker[] = []
  const add = (m: Omit<Marker, 'id'>) => markers.push({ ...m, id: `${m.area}:${m.day}:${m.title}` })
  const rows = activityRows(days)
  const minutesByDay = new Map<string, number>()
  for (const r of rows) minutesByDay.set(r.day, (minutesByDay.get(r.day) ?? 0) + (r.durationSeconds ?? 0) / 60)
  const activeDays = [...minutesByDay].filter(([, m]) => m > 0).map(([d]) => d).sort()
  const lastDay = [...days].map(d => d.day).sort().pop() as string

  // Long breaks between recorded activity.
  for (let i = 1; i < activeDays.length; i++) {
    const gap = daysBetween(activeDays[i - 1], activeDays[i]) - 1
    if (gap >= 7) add({ day: activeDays[i], severity: 'improve', area: 'training', title: `${gap} days with no recorded activity`, detail: `Nothing recorded from ${addDays(activeDays[i - 1], 1)} to ${addDays(activeDays[i], -1)}. If you did train, the watch may not have been imported for those days.` })
  }
  // Runs of days with no rest day.
  let run = 1
  for (let i = 0; i < activeDays.length; i++) {
    const continues = i + 1 < activeDays.length && daysBetween(activeDays[i], activeDays[i + 1]) === 1
    if (continues) { run++; continue }
    if (run >= 5) add({ day: activeDays[i], severity: 'improve', area: 'recovery', title: `${run} days in a row without a rest day`, detail: 'Back-to-back sessions leave little time to recover. Plan an easy or rest day before the next hard one.' })
    run = 1
  }
  // Weekly activity minutes against the baseline, and sudden jumps in load. Only complete weeks count.
  const weekMinutes = new Map<string, number>()
  for (const [day, minutes] of minutesByDay) weekMinutes.set(weekStart(day), (weekMinutes.get(weekStart(day)) ?? 0) + minutes)
  const currentWeek = weekStart(lastDay)
  let streakAtTarget = 0
  for (const week of [...weekMinutes.keys()].sort()) {
    if (week >= currentWeek) continue
    const minutes = weekMinutes.get(week) ?? 0
    const day = addDays(week, 6)
    if (minutes <= 0) { streakAtTarget = 0; continue }
    if (minutes < WEEKLY_MINUTES_TARGET) {
      streakAtTarget = 0
      add({ day, severity: 'improve', area: 'training', title: `${Math.round(minutes)} min of activity this week`, detail: `That is ${Math.round(WEEKLY_MINUTES_TARGET - minutes)} min short of the ${WEEKLY_MINUTES_TARGET} min weekly baseline. A couple of extra short sessions would close the gap.` })
    } else if (++streakAtTarget >= 2) {
      add({ day, severity: 'good', area: 'training', title: `${streakAtTarget} weeks in a row above ${WEEKLY_MINUTES_TARGET} min`, detail: `${Math.round(minutes)} min of activity this week. Consistency like this is what builds fitness.` })
    }
    const prior = [1, 2, 3].map(n => weekMinutes.get(addDays(week, -7 * n)) ?? 0)
    const average = prior.reduce((a, b) => a + b, 0) / 3
    if (average >= 60 && minutes > 1.5 * average) add({ day, severity: 'improve', area: 'recovery', title: `Training load jumped ${Math.round((minutes / average - 1) * 100)}%`, detail: `${Math.round(minutes)} min this week against a 3-week average of ${Math.round(average)} min. Big jumps are when overuse injuries tend to appear; ease in.` })
  }
  // New longest session for a sport.
  const best = new Map<string, number>()
  for (const r of [...rows].reverse()) {
    if (!r.distanceKm) continue
    const previous = best.get(r.sport)
    if (previous !== undefined && r.distanceKm > previous && r.distanceKm >= 5) add({ day: r.day, severity: 'good', area: 'training', title: `Longest ${r.sport} yet: ${r.distanceKm} km`, detail: `Up from ${previous} km, your previous longest.` })
    if (previous === undefined || r.distanceKm > previous) best.set(r.sport, r.distanceKm)
  }
  // Stress and resting heart rate, from days that have verified readings.
  const resting = days.map(d => ({ day: d.day, value: summarizeDay(d).restingHeartRate })).filter((x): x is { day: string; value: number } => x.value !== undefined)
  const usual = resting.length >= 3 ? median(resting.map(x => x.value)) : null
  for (const d of days) {
    const stress = d.health.filter(h => h.kind === 'stress')
    if (stress.length >= 10) {
      const average = stress.reduce((s, h) => s + h.value, 0) / stress.length
      if (average >= 50) add({ day: d.day, severity: 'improve', area: 'stress', title: `High stress day (average ${Math.round(average)})`, detail: 'Garmin rates 51 and above as medium to high stress. Look at what filled this day and where a break could fit.' })
    }
  }
  if (usual !== null) for (const x of resting) if (x.value >= usual + 5) add({ day: x.day, severity: 'improve', area: 'heart', title: `Resting heart rate ${x.value} bpm`, detail: `${x.value - usual} bpm above your usual ${usual} bpm. A raised resting rate can follow poor sleep, illness, stress or hard training.` })
  return markers.sort((a, b) => b.day.localeCompare(a.day) || a.id.localeCompare(b.id))
}

export interface Night {
  /** The evening date the night started on. */
  night: string; samples: number
  lowestHr: number | null; avgHr: number | null; avgRespiration: number | null; avgStress: number | null
  awakeEvents: number; unmeasurableEvents: number
}
/** Night window, local time: 22:00 to 06:00. Morning activity after that must not pollute "overnight". */
export const NIGHT_START_HOUR = 22
export const NIGHT_END_HOUR = 6
interface TimeOptions { /** Read timestamps as UTC instead of the computer's time zone (tests). */ utc?: boolean }
function localParts(iso: string, opts: TimeOptions): { date: string; hour: number } {
  const t = new Date(iso)
  if (opts.utc) return { date: t.toISOString().slice(0, 10), hour: t.getUTCHours() }
  const p = (n: number) => String(n).padStart(2, '0')
  return { date: `${t.getFullYear()}-${p(t.getMonth() + 1)}-${p(t.getDate())}`, hour: t.getHours() }
}
const nightOf = (iso: string, opts: TimeOptions): string | null => {
  const { date, hour } = localParts(iso, opts)
  if (hour >= NIGHT_START_HOUR) return date
  if (hour < NIGHT_END_HOUR) return addDays(date, -1)
  return null
}

/** Nights with at least 10 overnight heart rate, respiration or stress readings, newest first. */
export function overnightNights(days: DayData[], opts: TimeOptions = {}): Night[] {
  const seen = new Set<string>()
  const buckets = new Map<string, { hr: number[]; resp: number[]; stress: number[]; awake: number; unmeasurable: number }>()
  const bucket = (night: string) => { let b = buckets.get(night); if (!b) buckets.set(night, b = { hr: [], resp: [], stress: [], awake: 0, unmeasurable: 0 }); return b }
  for (const day of days) {
    for (const h of day.health) {
      if (h.kind !== 'heart_rate' && h.kind !== 'respiration_rate' && h.kind !== 'stress') continue
      const key = `${h.kind}|${h.timestamp}`
      if (seen.has(key)) continue
      seen.add(key)
      const night = nightOf(h.timestamp, opts)
      if (!night) continue
      bucket(night)[h.kind === 'heart_rate' ? 'hr' : h.kind === 'stress' ? 'stress' : 'resp'].push(h.value)
    }
    for (const o of day.observations ?? []) {
      if (!o.kind.startsWith('sleep_level:')) continue
      const key = `${o.kind}|${o.timestamp}`
      if (seen.has(key)) continue
      seen.add(key)
      const night = nightOf(o.timestamp, opts)
      if (!night) continue
      if (o.kind === 'sleep_level:awake') bucket(night).awake++
      if (o.kind === 'sleep_level:unmeasurable') bucket(night).unmeasurable++
    }
  }
  const avg = (v: number[], places = 0) => v.length ? round(v.reduce((a, b) => a + b, 0) / v.length, places) : null
  return [...buckets].map(([night, b]) => ({
    night, samples: b.hr.length + b.resp.length + b.stress.length,
    lowestHr: b.hr.length ? Math.min(...b.hr) : null, avgHr: avg(b.hr), avgRespiration: avg(b.resp, 1), avgStress: avg(b.stress),
    awakeEvents: b.awake, unmeasurableEvents: b.unmeasurable,
  })).filter(n => n.samples >= 10).sort((a, b) => b.night.localeCompare(a.night))
}

export interface Timing { total: number; byHour: number[]; /** Starting at or after 20:00. */ evening: number; /** Starting before 10:00. */ morning: number; /** Starting before 06:00: an early alarm. */ early: number; activeDays: number; archivedDays: number }
/** When recorded activities start (local time), and how many of the last 28 archived days had no activity. */
export function activityTiming(days: DayData[], opts: TimeOptions = {}): Timing {
  const rows = activityRows(days)
  const byHour = Array<number>(24).fill(0)
  for (const r of rows) byHour[localParts(r.startedAt, opts).hour]++
  const latest = days.map(d => d.day).sort().pop()
  const recent = latest ? days.filter(d => daysBetween(d.day, latest) < 28) : []
  const activeDays = recent.filter(d => rows.some(r => r.day === d.day)).length
  return { total: rows.length, byHour, evening: byHour.slice(20).reduce((a, b) => a + b, 0), morning: byHour.slice(0, 10).reduce((a, b) => a + b, 0), early: byHour.slice(0, NIGHT_END_HOUR).reduce((a, b) => a + b, 0), activeDays, archivedDays: recent.length }
}

export interface SleepCoverage {
  /** Days that have a sleep file from the watch. */
  filesDays: number; levelEvents: number; awake: number; unmeasurable: number
  /** Days where a verified sleep duration exists. Zero today: the watch files carry none. */
  durationDays: number
}
/** What the archive really holds about sleep, so the widget can say what is and is not measurable. */
export function sleepCoverage(days: DayData[]): SleepCoverage {
  const result: SleepCoverage = { filesDays: 0, levelEvents: 0, awake: 0, unmeasurable: 0, durationDays: 0 }
  const seen = new Set<string>()
  for (const day of days) {
    if (day.coverage.some(c => c.kind === 'sleep_levels' || c.kind === 'sleep')) result.filesDays++
    if (day.coverage.some(c => c.kind === 'sleep_duration' && c.state === 'available')) result.durationDays++
    for (const o of day.observations ?? []) {
      if (!o.kind.startsWith('sleep_level:')) continue
      const key = `${o.kind}|${o.timestamp}`
      if (seen.has(key)) continue
      seen.add(key)
      result.levelEvents++
      if (o.kind === 'sleep_level:awake') result.awake++
      if (o.kind === 'sleep_level:unmeasurable') result.unmeasurable++
    }
  }
  return result
}
