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
