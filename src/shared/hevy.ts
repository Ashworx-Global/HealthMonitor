import type { Activity, DayData, StrengthWorkout } from './archive'

/** The Hevy workouts attached to this day's activities (matched to a watch session, or standing alone). */
export const workoutsOfDay = (data: Pick<DayData, 'activities'> | { activities: Activity[] }): StrengthWorkout[] =>
  data.activities.flatMap(a => a.workout ? [a.workout] : [])

export interface ExerciseGroupSummary {
  title: string
  sets: number; reps: number
  /** Heaviest single set, when any set on this exercise logged a weight. */
  maxWeightKg?: number
  /** Sum of weight × reps over sets that record both. */
  volumeKg: number
}
export interface DayWorkoutSummary {
  workouts: number
  exercises: ExerciseGroupSummary[]
  totalSets: number; totalReps: number; volumeKg: number
}

/**
 * Group every exercise across the day's Hevy workouts by name — so two gym sessions on the same day,
 * or the same exercise repeated within one, show up as a single row — with its set count, rep count,
 * heaviest set and total volume. Exercise names are grouped case-insensitively; the first-seen casing
 * is kept for display. Used by the daily journal and could equally summarize a week or month of workouts.
 */
export function summarizeDayWorkouts(workouts: StrengthWorkout[]): DayWorkoutSummary {
  const byKey = new Map<string, ExerciseGroupSummary>()
  for (const workout of workouts) for (const exercise of workout.exercises) {
    const key = exercise.title.trim().toLowerCase()
    const entry = byKey.get(key) ?? { title: exercise.title.trim(), sets: 0, reps: 0, volumeKg: 0 }
    for (const set of exercise.sets) {
      entry.sets++
      if (set.reps !== undefined) entry.reps += set.reps
      if (set.weightKg !== undefined) entry.maxWeightKg = Math.max(entry.maxWeightKg ?? 0, set.weightKg)
      if (set.reps !== undefined && set.weightKg !== undefined) entry.volumeKg += set.reps * set.weightKg
    }
    byKey.set(key, entry)
  }
  const exercises = [...byKey.values()].map(e => ({ ...e, volumeKg: Math.round(e.volumeKg * 10) / 10 }))
  return {
    workouts: workouts.length,
    exercises,
    totalSets: exercises.reduce((n, e) => n + e.sets, 0),
    totalReps: exercises.reduce((n, e) => n + e.reps, 0),
    volumeKg: Math.round(exercises.reduce((n, e) => n + e.volumeKg, 0) * 10) / 10,
  }
}
