import type { StrengthExercise, StrengthSet, StrengthWorkout } from '../../shared/archive'
import type { HevyApiWorkout } from './api'

const num = (value: unknown): number | undefined => typeof value === 'number' && Number.isFinite(value) ? value : undefined

/** Set count, rep count and volume (weight × reps, kg) over all sets that record them. */
export function workoutTotals(exercises: StrengthExercise[]): { totalSets: number; totalReps: number; volumeKg: number } {
  let totalSets = 0, totalReps = 0, volumeKg = 0
  for (const exercise of exercises) for (const set of exercise.sets) {
    totalSets++
    if (set.reps !== undefined) totalReps += set.reps
    if (set.reps !== undefined && set.weightKg !== undefined) volumeKg += set.reps * set.weightKg
  }
  return { totalSets, totalReps, volumeKg: Math.round(volumeKg * 10) / 10 }
}

export function strengthSet(input: { index: number; type?: string | null; weightKg?: unknown; reps?: unknown; distanceMeters?: unknown; durationSeconds?: unknown; rpe?: unknown }): StrengthSet {
  const set: StrengthSet = { index: input.index, type: input.type || 'normal' }
  const weightKg = num(input.weightKg), reps = num(input.reps), distanceMeters = num(input.distanceMeters), durationSeconds = num(input.durationSeconds), rpe = num(input.rpe)
  if (weightKg !== undefined) set.weightKg = weightKg
  if (reps !== undefined) set.reps = reps
  if (distanceMeters !== undefined) set.distanceMeters = distanceMeters
  if (durationSeconds !== undefined) set.durationSeconds = durationSeconds
  if (rpe !== undefined) set.rpe = rpe
  return set
}

export function fromApiWorkout(w: HevyApiWorkout, sourceHash: string): StrengthWorkout {
  const exercises: StrengthExercise[] = [...w.exercises].sort((a, b) => a.index - b.index).map(e => {
    const exercise: StrengthExercise = {
      title: e.title,
      sets: [...e.sets].sort((a, b) => a.index - b.index).map(s => strengthSet({ index: s.index, type: s.type, weightKg: s.weight_kg, reps: s.reps, distanceMeters: s.distance_meters, durationSeconds: s.duration_seconds, rpe: s.rpe })),
    }
    if (e.notes) exercise.notes = e.notes
    if (e.exercise_template_id) exercise.templateId = e.exercise_template_id
    if (typeof e.superset_id === 'number') exercise.supersetId = e.superset_id
    return exercise
  })
  const workout: StrengthWorkout = {
    source: 'hevy', workoutId: w.id, origin: 'api', title: w.title || 'Workout',
    startedAt: safeIso(w.start_time), endedAt: safeIso(w.end_time),
    exercises, ...workoutTotals(exercises), sourceHash,
  }
  if (w.description) workout.description = w.description
  if (w.updated_at) workout.updatedAt = safeIso(w.updated_at)
  return workout
}

export const workoutDurationSeconds = (w: StrengthWorkout): number => Math.max(0, Math.round((Date.parse(w.endedAt) - Date.parse(w.startedAt)) / 1000))

/** Normalize to ISO 8601 when parseable; an unparseable timestamp is passed through so callers can report it, not a thrown exception. */
function safeIso(value: string): string {
  const date = new Date(value)
  return Number.isNaN(date.valueOf()) ? value : date.toISOString()
}
