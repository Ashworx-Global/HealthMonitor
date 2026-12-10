/** A gym session logged on the phone companion app, exactly as it is sent and archived. */
export type SetKind = 'warmup' | 'normal' | 'drop' | 'failure'
export interface WorkoutSet { kind: SetKind; weightKg?: number; reps?: number; durationSeconds?: number; completedAt?: string }
export interface WorkoutExercise { name: string; muscle?: string; notes?: string; sets: WorkoutSet[] }
export interface Workout {
  schemaVersion: 1; id: string; name: string; startedAt: string; endedAt: string
  notes?: string; device?: string; exercises: WorkoutExercise[]
}

/** What the archive keeps on the day's activity for a logged workout. */
export interface StrengthDetail {
  workoutId: string; name: string; exercises: WorkoutExercise[]
  totalSets: number; totalReps: number; totalVolumeKg: number
}

const ID = /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/
const KINDS: SetKind[] = ['warmup', 'normal', 'drop', 'failure']
const text = (value: unknown, field: string, max: number, required = true): string | undefined => {
  if (value === undefined || value === null || value === '') { if (required) throw new Error(`${field} is required`); return undefined }
  if (typeof value !== 'string') throw new Error(`${field} must be text`)
  const clean = value.replace(/[\u0000-\u001f\u007f]/g, ' ').trim()
  if (required && !clean) throw new Error(`${field} is required`)
  if (clean.length > max) throw new Error(`${field} is longer than ${max} characters`)
  return clean || undefined
}
const instant = (value: unknown, field: string): string => {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,9})?)?(Z|[+-]\d{2}:\d{2})$/.test(value) || Number.isNaN(Date.parse(value))) throw new Error(`${field} must be an ISO date-time with a time zone`)
  return new Date(value).toISOString()
}
const num = (value: unknown, field: string, max: number): number | undefined => {
  if (value === undefined || value === null) return undefined
  if (typeof value !== 'number' || !Number.isFinite(value) || value < 0 || value > max) throw new Error(`${field} must be a number between 0 and ${max}`)
  return Math.round(value * 100) / 100
}

/** Strictly check a workout from the network; throws a readable error for anything malformed. */
export function validateWorkout(input: unknown): Workout {
  if (!input || typeof input !== 'object') throw new Error('Workout must be an object')
  const w = input as Record<string, unknown>
  if (w.schemaVersion !== 1) throw new Error('Unsupported workout schemaVersion')
  if (typeof w.id !== 'string' || !ID.test(w.id)) throw new Error('Workout id must be a lowercase UUID')
  const startedAt = instant(w.startedAt, 'startedAt'), endedAt = instant(w.endedAt, 'endedAt')
  const length = Date.parse(endedAt) - Date.parse(startedAt)
  if (length < 0 || length > 24 * 3600_000) throw new Error('Workout must end after it starts and last under 24 hours')
  if (Date.parse(startedAt) > Date.now() + 24 * 3600_000) throw new Error('Workout starts in the future')
  if (!Array.isArray(w.exercises) || w.exercises.length > 100) throw new Error('exercises must be a list of up to 100')
  const exercises = w.exercises.map((raw, i): WorkoutExercise => {
    if (!raw || typeof raw !== 'object') throw new Error(`Exercise ${i + 1} is malformed`)
    const e = raw as Record<string, unknown>
    if (!Array.isArray(e.sets) || e.sets.length > 100) throw new Error(`Exercise ${i + 1}: sets must be a list of up to 100`)
    return {
      name: text(e.name, `Exercise ${i + 1} name`, 80)!,
      ...(text(e.muscle, 'muscle', 40, false) ? { muscle: text(e.muscle, 'muscle', 40, false) } : {}),
      ...(text(e.notes, 'notes', 500, false) ? { notes: text(e.notes, 'notes', 500, false) } : {}),
      sets: e.sets.map((rawSet, j): WorkoutSet => {
        if (!rawSet || typeof rawSet !== 'object') throw new Error(`Exercise ${i + 1} set ${j + 1} is malformed`)
        const s = rawSet as Record<string, unknown>
        const kind = (s.kind ?? 'normal') as SetKind
        if (!KINDS.includes(kind)) throw new Error(`Exercise ${i + 1} set ${j + 1}: unknown kind`)
        const set: WorkoutSet = { kind }
        const weightKg = num(s.weightKg, 'weightKg', 1000), reps = num(s.reps, 'reps', 1000), durationSeconds = num(s.durationSeconds, 'durationSeconds', 86400)
        if (weightKg !== undefined) set.weightKg = weightKg
        if (reps !== undefined) set.reps = Math.round(reps)
        if (durationSeconds !== undefined) set.durationSeconds = Math.round(durationSeconds)
        if (s.completedAt !== undefined && s.completedAt !== null) set.completedAt = instant(s.completedAt, 'completedAt')
        return set
      }),
    }
  })
  return {
    schemaVersion: 1, id: w.id, name: text(w.name, 'name', 80) ?? 'Workout', startedAt, endedAt, exercises,
    ...(text(w.notes, 'notes', 2000, false) ? { notes: text(w.notes, 'notes', 2000, false) } : {}),
    ...(text(w.device, 'device', 80, false) ? { device: text(w.device, 'device', 80, false) } : {}),
  }
}

/** Totals over working sets (warm-ups are excluded from volume, as is usual in lifting logs). */
export function strengthDetail(workout: Workout): StrengthDetail {
  let totalSets = 0, totalReps = 0, totalVolumeKg = 0
  for (const exercise of workout.exercises) for (const set of exercise.sets) {
    if (set.kind === 'warmup') continue
    totalSets++
    totalReps += set.reps ?? 0
    totalVolumeKg += (set.weightKg ?? 0) * (set.reps ?? 0)
  }
  return { workoutId: workout.id, name: workout.name, exercises: workout.exercises, totalSets, totalReps, totalVolumeKg: Math.round(totalVolumeKg * 10) / 10 }
}

/** "60 kg × 8, 60 kg × 8, 50 kg × 10 (drop)" — warm-ups are marked, empty sets skipped. */
export function describeSets(sets: WorkoutSet[]): string {
  const parts = sets.map(set => {
    const load = set.weightKg !== undefined && set.weightKg > 0 ? `${set.weightKg} kg` : set.reps !== undefined ? 'bodyweight' : ''
    const amount = set.reps !== undefined ? `${load} × ${set.reps}` : set.durationSeconds !== undefined ? `${load ? `${load} · ` : ''}${set.durationSeconds} s` : load
    return amount ? `${amount}${set.kind === 'normal' ? '' : ` (${set.kind === 'warmup' ? 'warm-up' : set.kind})`}` : ''
  }).filter(Boolean)
  return parts.length ? parts.join(', ') : 'no sets recorded'
}
