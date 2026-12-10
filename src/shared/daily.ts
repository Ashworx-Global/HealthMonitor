import type { DayData, HealthMetric } from './archive'

export interface HeartRateSummary { average: number; min: number; max: number; samples: number }
export interface IntensitySummary { moderate: number; vigorous: number; /** Garmin convention: vigorous minutes count double. */ total: number }
export interface DailyHealthSummary {
  steps?: number
  heartRate?: HeartRateSummary
  restingHeartRate?: number
  stressAverage?: number
  intensityMinutes?: IntensitySummary
}

/** Readings of one kind, with duplicates from overlapping source files removed. */
function readings(day: DayData, kind: string): HealthMetric[] {
  const seen = new Set<string>()
  return day.health.filter(item => {
    if (item.kind !== kind) return false
    const key = `${item.activityType ?? ''}|${item.timestamp}`
    if (seen.has(key)) return false
    seen.add(key)
    return true
  })
}
const round = (value: number, places = 0): number => Math.round(value * 10 ** places) / 10 ** places
const sum = (values: number[]): number => values.reduce((total, value) => total + value, 0)

/** Daily aggregates. Absent data stays undefined; it is never reported as zero. */
export function summarizeDay(day: DayData): DailyHealthSummary {
  const summary: DailyHealthSummary = {}

  // Steps are running daily totals per activity type, so take each type's peak and add them.
  const stepPeaks = new Map<string, number>()
  for (const item of readings(day, 'steps')) {
    const type = item.activityType ?? 'unknown'
    stepPeaks.set(type, Math.max(stepPeaks.get(type) ?? 0, item.value))
  }
  if (stepPeaks.size) summary.steps = sum([...stepPeaks.values()])

  const heart = readings(day, 'heart_rate').map(item => item.value)
  if (heart.length) summary.heartRate = { average: round(sum(heart) / heart.length), min: Math.min(...heart), max: Math.max(...heart), samples: heart.length }

  const resting = [...readings(day, 'resting_heart_rate'), ...readings(day, 'current_day_resting_heart_rate')]
    .sort((a, b) => a.timestamp.localeCompare(b.timestamp))
  if (resting.length) summary.restingHeartRate = resting[resting.length - 1].value

  const stress = readings(day, 'stress').map(item => item.value)
  if (stress.length) summary.stressAverage = round(sum(stress) / stress.length, 1)

  const moderate = readings(day, 'moderate_intensity_minutes').map(item => item.value)
  const vigorous = readings(day, 'vigorous_intensity_minutes').map(item => item.value)
  if (moderate.length || vigorous.length) {
    const m = sum(moderate), v = sum(vigorous)
    summary.intensityMinutes = { moderate: m, vigorous: v, total: m + 2 * v }
  }
  return summary
}

/** Kinds that summarizeDay already condenses into daily figures. */
export const SUMMARIZED_KINDS = new Set(['steps', 'heart_rate', 'resting_heart_rate', 'current_day_resting_heart_rate', 'stress', 'moderate_intensity_minutes', 'vigorous_intensity_minutes'])
