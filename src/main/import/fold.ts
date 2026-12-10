import type { Activity, DayData } from '../../shared/archive'

export const WORKOUT_PREFIX = 'workout-'
export const isPhoneWorkout = (activity: Activity): boolean => activity.id.startsWith(WORKOUT_PREFIX)

/** True when two sessions are the same gym visit: they overlap for half the shorter one, or start within 10 minutes. */
export function sameSession(a: Activity, b: Activity): boolean {
  const s1 = Date.parse(a.startedAt), e1 = s1 + a.durationSeconds * 1000
  const s2 = Date.parse(b.startedAt), e2 = s2 + b.durationSeconds * 1000
  const overlap = Math.min(e1, e2) - Math.max(s1, s2)
  return Math.abs(s1 - s2) <= 10 * 60_000 || (overlap > 0 && overlap >= 0.5 * Math.min(e1 - s1, e2 - s2))
}

/**
 * A workout logged on the phone and a strength session recorded by the watch at the same time are one visit:
 * keep the watch's activity (it has heart rate and calories) and attach the phone's sets to it.
 */
export function foldWorkouts(data: DayData): boolean {
  let changed = false
  for (const phone of data.activities.filter(isPhoneWorkout)) {
    const watch = data.activities.find(a => !isPhoneWorkout(a) && !a.strength && sameSession(a, phone))
    if (!watch || !phone.strength) continue
    watch.strength = phone.strength
    data.activities = data.activities.filter(a => a !== phone)
    changed = true
  }
  return changed
}
