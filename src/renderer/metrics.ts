import type { DayData } from '../shared/archive'
import { summarizeDay } from '../shared/daily'
export interface ChartPoint { day: string; value: number | null }
export function activitySeries(days: DayData[]): ChartPoint[] {
  const seen = new Set<string>()
  return [...days].sort((a, b) => a.day.localeCompare(b.day)).map(day => {
    const distance = day.activities.reduce((sum, activity) => {
      const key = `${activity.sport}|${activity.startedAt}`
      if (seen.has(key)) return sum
      seen.add(key)
      return sum + (activity.distanceMeters ?? 0)
    }, 0)
    return { day: day.day, value: Math.round(distance / 10) / 100 }
  })
}
/** Monday (UTC) of the week containing a YYYY-MM-DD day. */
export function weekStart(day: string): string {
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() - ((date.getUTCDay() + 6) % 7))
  return date.toISOString().slice(0, 10)
}
/**
 * Distance per calendar week, from the first week with any distance to the last archived day.
 * One bar per day was unreadable on a sparse archive (a few rides among months of zeros); weeks keep the
 * trend visible. A week with no archived day is null (unknown), not 0 km. Empty when nothing has distance.
 */
export function weeklyDistanceSeries(days: DayData[]): ChartPoint[] {
  const daily = activitySeries(days)
  const first = daily.find(point => (point.value ?? 0) > 0)
  if (!first) return []
  const totals = new Map<string, number>()
  for (const point of daily) {
    const week = weekStart(point.day)
    totals.set(week, (totals.get(week) ?? 0) + (point.value ?? 0))
  }
  const result: ChartPoint[] = []
  const last = weekStart(daily[daily.length - 1].day)
  for (let week = weekStart(first.day); week <= last; ) {
    const total = totals.get(week)
    result.push({ day: week, value: total === undefined ? null : Math.round(total * 100) / 100 })
    const next = new Date(`${week}T00:00:00Z`)
    next.setUTCDate(next.getUTCDate() + 7)
    week = next.toISOString().slice(0, 10)
  }
  return result
}
export function healthSeries(days: DayData[], metric: string): ChartPoint[] {
  return [...days].sort((a, b) => a.day.localeCompare(b.day)).map(day => {
    const values = day.health.filter(item => item.kind === metric).map(item => item.value)
    return { day: day.day, value: values.length ? Math.round(values.reduce((sum, value) => sum + value, 0) / values.length * 10) / 10 : null }
  })
}
export interface HeartPoint { day: string; average: number | null; resting: number | null }
export interface IntensityPoint { day: string; moderate: number | null; vigorous: number | null }
const byDay = (days: DayData[]): DayData[] => [...days].sort((a, b) => a.day.localeCompare(b.day))
export function stepSeries(days: DayData[]): ChartPoint[] {
  return byDay(days).map(day => ({ day: day.day, value: summarizeDay(day).steps ?? null }))
}
export function heartSeries(days: DayData[]): HeartPoint[] {
  return byDay(days).map(day => { const s = summarizeDay(day); return { day: day.day, average: s.heartRate?.average ?? null, resting: s.restingHeartRate ?? null } })
}
/** Vigorous minutes are doubled so the stacked bar matches Garmin's intensity-minute total. */
export function intensitySeries(days: DayData[]): IntensityPoint[] {
  return byDay(days).map(day => { const i = summarizeDay(day).intensityMinutes; return { day: day.day, moderate: i ? i.moderate : null, vigorous: i ? i.vigorous * 2 : null } })
}

export interface ActivityRow { day: string; sport: string; startedAt: string; durationSeconds: number | null; distanceKm: number | null }
/** Every distinct activity, newest first. Uses the same de-duplication as the totals (an overnight session is listed once). */
export function activityRows(days: DayData[]): ActivityRow[] {
  const seen = new Set<string>()
  const rows: ActivityRow[] = []
  for (const day of [...days].sort((a, b) => a.day.localeCompare(b.day))) {
    for (const activity of day.activities) {
      const key = `${activity.sport}|${activity.startedAt}`
      if (seen.has(key)) continue
      seen.add(key)
      rows.push({ day: day.day, sport: activity.sport, startedAt: activity.startedAt, durationSeconds: activity.durationSeconds ?? null, distanceKm: activity.distanceMeters ? Math.round(activity.distanceMeters / 10) / 100 : null })
    }
  }
  return rows.sort((a, b) => b.startedAt.localeCompare(a.startedAt))
}
