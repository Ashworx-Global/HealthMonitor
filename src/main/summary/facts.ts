import { describeSets } from '../../shared/workout'
import type { DayData, StrengthSet, StrengthWorkout } from '../../shared/archive'
import { workoutsOfDay } from '../../shared/hevy'
import { SUMMARIZED_KINDS, summarizeDay } from '../../shared/daily'

const kg = (value: number): string => `${Number.isInteger(value) ? value : value.toFixed(1)} kg`
function setText(set: StrengthSet): string {
  const parts: string[] = []
  if (set.weightKg !== undefined && set.reps !== undefined) parts.push(`${kg(set.weightKg)} × ${set.reps}`)
  else if (set.reps !== undefined) parts.push(`${set.reps} reps`)
  else if (set.weightKg !== undefined) parts.push(kg(set.weightKg))
  if (set.durationSeconds !== undefined) parts.push(`${set.durationSeconds} s`)
  if (set.distanceMeters !== undefined) parts.push(`${set.distanceMeters} m`)
  const text = parts.join(' ') || 'set'
  return set.type && set.type !== 'normal' ? `${text} (${set.type})` : text
}
/** Exercise and volume lines for a Hevy workout, indented under its activity. */
export function workoutLines(workout: StrengthWorkout): string[] {
  const lines = [`  - Hevy "${workout.title}": ${workout.exercises.length} ${workout.exercises.length === 1 ? 'exercise' : 'exercises'}, ${workout.totalSets} sets, ${workout.totalReps} reps, ${workout.volumeKg.toLocaleString('en-US')} kg total volume`]
  for (const exercise of workout.exercises) lines.push(`    - ${exercise.title}: ${exercise.sets.map(setText).join(', ')}`)
  return lines
}

export function buildFacts(day: DayData, history: DayData[]): string {
  const lines = [`# ${day.day}`, '', '## Recorded activity']
  if (!day.activities.length) lines.push('No activity recorded in the backed-up files for this day.')
  for (const activity of day.activities) {
    const detail = [`${activity.sport}`, `${(activity.durationSeconds / 60).toFixed(1)} min`]
    if (activity.distanceMeters !== undefined) detail.push(`${(activity.distanceMeters / 1000).toFixed(2)} km`)
    if (activity.avgHeartRateBpm !== undefined) detail.push(`${activity.avgHeartRateBpm} bpm avg HR`)
    if (activity.calories !== undefined) detail.push(`${activity.calories} kcal`)
    if (activity.ascentMeters !== undefined) detail.push(`${activity.ascentMeters} m ascent`)
    if (activity.workout) detail.push(activity.source === 'hevy' ? 'logged in Hevy' : 'watch session matched with Hevy log')
    lines.push(`- ${detail.join(' · ')}`)
    if (activity.strength) {
      const st = activity.strength
      lines.push(`  - ${st.name}: ${st.exercises.length} exercises · ${st.totalSets} working sets · ${st.totalReps} reps · ${st.totalVolumeKg.toLocaleString('en-US')} kg volume`)
      for (const exercise of st.exercises) lines.push(`    - ${exercise.name}: ${describeSets(exercise.sets)}`)
    }
    if (activity.workout) lines.push(...workoutLines(activity.workout))
  }
  const workouts = workoutsOfDay(day)
  if (workouts.length) {
    const sets = workouts.reduce((n, w) => n + w.totalSets, 0), volume = workouts.reduce((n, w) => n + w.volumeKg, 0)
    lines.push('', '## Strength training', `- ${workouts.length} Hevy ${workouts.length === 1 ? 'workout' : 'workouts'}: ${sets} sets, ${Math.round(volume * 10) / 10 > 0 ? `${(Math.round(volume * 10) / 10).toLocaleString('en-US')} kg total volume (weight × reps)` : 'no weighted sets'}`)
  }
  lines.push('', '## Health and coverage')
  const daily = summarizeDay(day)
  if (daily.steps !== undefined) lines.push(`- Steps: ${daily.steps.toLocaleString('en-US')}`)
  if (daily.heartRate) lines.push(`- Heart rate: ${daily.heartRate.average} bpm average (range ${daily.heartRate.min}–${daily.heartRate.max} bpm, ${daily.heartRate.samples} readings)`)
  if (daily.restingHeartRate !== undefined) lines.push(`- Resting heart rate: ${daily.restingHeartRate} bpm`)
  if (daily.stressAverage !== undefined) lines.push(`- Stress: ${daily.stressAverage} average score`)
  if (daily.intensityMinutes) lines.push(`- Intensity minutes: ${daily.intensityMinutes.total} (${daily.intensityMinutes.moderate} moderate, ${daily.intensityMinutes.vigorous} vigorous counted double)`)
  const otherKinds = new Map<string, { unit: string; values: number[] }>()
  for (const metric of day.health) {
    if (SUMMARIZED_KINDS.has(metric.kind)) continue
    const entry = otherKinds.get(metric.kind) ?? { unit: metric.unit, values: [] }
    entry.values.push(metric.value)
    otherKinds.set(metric.kind, entry)
  }
  for (const [kind, { unit, values }] of otherKinds) lines.push(`- ${kind}: ${values.length} readings, ${Math.min(...values)}–${Math.max(...values)} ${unit}`)
  const sleepEvents = day.observations?.filter(item => item.kind.startsWith('sleep_level:')) ?? []
  if (sleepEvents.length) lines.push(`- ${sleepEvents.length} sleep-level events decoded (not a verified total sleep duration).`)
  for (const item of day.coverage) if (item.state !== 'available') lines.push(`- ${item.kind}: ${item.state}${item.reason ? ` — ${item.reason}` : ''}`)
  if (!day.health.length && !day.coverage.length) lines.push('- No verified health metrics in backed-up files.')
  const previous = history.filter(item => item.day < day.day).slice(-7)
  const distances = previous.flatMap(item => item.activities.filter(a => a.distanceMeters !== undefined && a.sport === 'cycling').map(a => a.distanceMeters!))
  if (distances.length >= 3) lines.push('', `## Recent cycling comparison`, `- Previous ${distances.length} comparable rides averaged ${(distances.reduce((a, b) => a + b, 0) / distances.length / 1000).toFixed(2)} km. This is descriptive, not a training recommendation.`)
  lines.push('', '## Sources')
  for (const source of day.sources) lines.push(`- ${source.originalName} (${source.kind}; SHA-256: ${source.sha256})`)
  return lines.join('\n') + '\n'
}
