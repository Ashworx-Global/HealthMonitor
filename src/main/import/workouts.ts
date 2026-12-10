import { mkdir, readFile, rename, stat, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import type { ArchiveConfig, DayData, SourceRef } from '../../shared/archive'
import { strengthDetail, type Workout } from '../../shared/workout'
import { dayForInstant } from '../fit/day'
import { dayFolder, readDay } from '../archive/read'
import { atomicWrite, runExclusive, sha, writeDay } from './importer'
import { WORKOUT_PREFIX } from './fold'

export type WorkoutResult = 'imported' | 'updated' | 'unchanged'

/**
 * Archive one workout from the phone companion: the exact JSON is kept in raw/ with a manifest entry
 * (like a FIT file), and the day's data gains a strength activity, or the watch's matching session gains the sets.
 * Re-sending an edited workout keeps the earlier raw copy and replaces the sets shown for that day.
 */
export function importWorkout(config: ArchiveConfig, workout: Workout): Promise<WorkoutResult> {
  return runExclusive(async () => {
    if (!await stat(dirname(config.archiveRoot)).then(s => s.isDirectory()).catch(() => false)) throw new Error('Archive folder is unreachable')
    const bytes = Buffer.from(`${JSON.stringify(workout, null, 2)}\n`)
    const hash = sha(bytes)
    const day = dayForInstant(workout.startedAt, config.timeZone)
    const dir = dayFolder(config.archiveRoot, day)
    await mkdir(join(dir, 'raw'), { recursive: true }); await mkdir(join(dir, 'data'), { recursive: true })
    const manifestPath = join(dir, 'manifest.json')
    let manifest: SourceRef[] = []
    try { manifest = JSON.parse(await readFile(manifestPath, 'utf8')); if (!Array.isArray(manifest)) throw new Error('Malformed manifest') }
    catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
    if (manifest.some(item => item.sha256 === hash)) return 'unchanged'

    const name = `workout-${workout.id}.json`
    const rawPath = join(dir, 'raw', `${hash}-${name}`)
    await writeFile(`${rawPath}.tmp`, bytes)
    if (sha(await readFile(`${rawPath}.tmp`)) !== hash) throw new Error('Archive copy failed verification')
    await rename(`${rawPath}.tmp`, rawPath)
    const source: SourceRef = { sha256: hash, sourcePath: `companion/${workout.device ?? 'phone'}/${name}`, originalName: name, kind: 'Workout' }

    const data: DayData = await readDay(config.archiveRoot, day) ?? { schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [], observations: [] }
    const before = data.activities.some(a => a.strength?.workoutId === workout.id)
    // An edited workout replaces the sets shown from its earlier version.
    data.activities = data.activities.filter(a => a.id !== `${WORKOUT_PREFIX}${workout.id}`)
    for (const a of data.activities) if (a.strength?.workoutId === workout.id) delete a.strength
    data.activities.push({
      id: `${WORKOUT_PREFIX}${workout.id}`, sport: 'strength', startedAt: workout.startedAt,
      durationSeconds: Math.round((Date.parse(workout.endedAt) - Date.parse(workout.startedAt)) / 1000),
      sourceHash: hash, strength: strengthDetail(workout),
    })
    if (!data.coverage.some(c => c.kind === 'strength_sets')) data.coverage.push({ kind: 'strength_sets', state: 'available' })
    data.sources.push(source)
    await writeDay(config, data)
    await atomicWrite(manifestPath, JSON.stringify([...manifest, source], null, 2))
    return before ? 'updated' : 'imported'
  })
}
