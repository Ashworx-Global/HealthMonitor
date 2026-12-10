import type { Activity, DayData, StrengthWorkout } from '../../shared/archive'
import { workoutDurationSeconds } from './normalize'

/** Garmin sports a gym visit can be recorded as (the FR55 has no dedicated strength profile, so cardio/other count). */
const GYM_SPORT = /train|strength|fitness|cardio|gym|hiit|generic|unknown|other|elliptical|stair|row|indoor/i
/** A CSV export has minute resolution, so a CSV and an API copy of one workout start within a minute of each other. */
const SAME_WORKOUT_MS = 90_000

const end = (startedAt: string, seconds: number): number => Date.parse(startedAt) + seconds * 1000
export function overlapSeconds(a: { startedAt: string; durationSeconds: number }, b: { startedAt: string; durationSeconds: number }): number {
  const from = Math.max(Date.parse(a.startedAt), Date.parse(b.startedAt))
  const to = Math.min(end(a.startedAt, a.durationSeconds), end(b.startedAt, b.durationSeconds))
  return Math.max(0, (to - from) / 1000)
}
/** Same gym visit: the shorter recording overlaps the other by at least half its length (or 10 minutes). */
export function sameSession(garmin: Activity, workout: StrengthWorkout): boolean {
  if (!GYM_SPORT.test(garmin.sport)) return false
  const hevy = { startedAt: workout.startedAt, durationSeconds: workoutDurationSeconds(workout) }
  const overlap = overlapSeconds(garmin, hevy)
  return overlap > 0 && overlap >= Math.min(600, 0.5 * Math.min(garmin.durationSeconds, hevy.durationSeconds))
}

/** Hevy workouts stored on this day, whether attached to a watch session or standing alone. */
export function workoutsOf(data: DayData): StrengthWorkout[] {
  return data.activities.flatMap(a => a.workout ? [a.workout] : [])
}

/** Drop duplicates: one workout ID once (latest wins), and a CSV copy of a workout the API also delivered. */
function distinct(workouts: StrengthWorkout[]): StrengthWorkout[] {
  const byId = new Map<string, StrengthWorkout>()
  for (const w of workouts) byId.set(w.workoutId, w)
  const list = [...byId.values()]
  return list.filter(w => w.origin !== 'csv' || !list.some(o => o.origin === 'api' && o.title.trim().toLowerCase() === w.title.trim().toLowerCase() && Math.abs(Date.parse(o.startedAt) - Date.parse(w.startedAt)) < SAME_WORKOUT_MS))
}

/**
 * Rebuild the day's activity list from its watch activities plus `workouts` (default: the Hevy workouts it already has).
 * Each workout is attached to the watch session it overlaps most, so a gym visit is one entry with heart rate
 * from the watch and sets from Hevy; workouts with no matching session become their own "strength" activity.
 * Idempotent. Returns true when the activity list changed.
 */
export function reconcileWorkouts(data: DayData, workouts: StrengthWorkout[] = workoutsOf(data)): boolean {
  const before = JSON.stringify(data.activities)
  const watch: Activity[] = data.activities.filter(a => a.source !== 'hevy').map(a => { const { workout: _drop, ...rest } = a; return rest })
  const standalone: Activity[] = []
  const taken = new Set<string>()
  for (const workout of distinct(workouts).sort((a, b) => a.startedAt.localeCompare(b.startedAt))) {
    const hevy = { startedAt: workout.startedAt, durationSeconds: workoutDurationSeconds(workout) }
    const match = watch.filter(a => !taken.has(a.id) && sameSession(a, workout)).sort((a, b) => overlapSeconds(b, hevy) - overlapSeconds(a, hevy))[0]
    if (match) { match.workout = workout; taken.add(match.id); continue }
    standalone.push({ id: `hevy-${workout.workoutId}`, sport: 'strength', startedAt: workout.startedAt, durationSeconds: hevy.durationSeconds, source: 'hevy', sourceHash: workout.sourceHash, workout })
  }
  // Days without Hevy data keep the watch's own order untouched.
  data.activities = workouts.length ? [...watch, ...standalone].sort((a, b) => a.startedAt.localeCompare(b.startedAt)) : watch
  return JSON.stringify(data.activities) !== before
}
