import { afterEach, expect, it } from 'vitest'
import { mkdtemp, mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { Encoder, Profile } from '@garmin/fitsdk'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { validateWorkout } from '../../shared/workout'
import { sampleWorkout } from '../../shared/workout.fixture'
import { importWorkout } from './workouts'
import { importDevice } from './importer'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
async function setup(): Promise<ArchiveConfig> {
  const root = await mkdtemp(join(tmpdir(), 'workout-import-')); dirs.push(root)
  await mkdir(join(root, 'drive'), { recursive: true })
  return { archiveRoot: join(root, 'drive', 'GarminData'), stagingRoot: join(root, 'stage'), timeZone: 'Africa/Johannesburg', googleBackup: { enabled: false, mode: 'mounted' } }
}
const dayDir = (config: ArchiveConfig) => join(config.archiveRoot, '2026', '12', '08')
const readDayJson = async (config: ArchiveConfig): Promise<DayData> => JSON.parse(await readFile(join(dayDir(config), 'data', 'day.json'), 'utf8'))

it('archives the raw workout with a manifest entry, a strength activity and summary lines', async () => {
  const config = await setup()
  expect(await importWorkout(config, validateWorkout(sampleWorkout()))).toBe('imported')
  const raw = await readdir(join(dayDir(config), 'raw'))
  expect(raw).toHaveLength(1)
  expect(raw[0]).toMatch(/^[a-f0-9]{64}-workout-3f2b8c1e-.*\.json$/)
  expect(JSON.parse(await readFile(join(dayDir(config), 'manifest.json'), 'utf8'))[0]).toMatchObject({ kind: 'Workout' })
  const day = await readDayJson(config)
  expect(day.activities).toHaveLength(1)
  expect(day.activities[0]).toMatchObject({ sport: 'strength', durationSeconds: 3420, strength: { name: 'Push day', totalSets: 4 } })
  const summary = await readFile(join(dayDir(config), 'summary.md'), 'utf8')
  expect(summary).toContain('Push day: 3 exercises · 4 working sets · 35 reps · 900 kg volume')
  expect(summary).toContain('Bench Press (Barbell): 40 kg × 10 (warm-up), 60 kg × 8, 60 kg × 7')
  expect(await importWorkout(config, validateWorkout(sampleWorkout()))).toBe('unchanged')
})

it('replaces the shown sets when an edited workout is re-sent, keeping both raw copies', async () => {
  const config = await setup()
  await importWorkout(config, validateWorkout(sampleWorkout()))
  expect(await importWorkout(config, validateWorkout(sampleWorkout({ name: 'Push day (edited)' })))).toBe('updated')
  const day = await readDayJson(config)
  expect(day.activities).toHaveLength(1)
  expect(day.activities[0].strength?.name).toBe('Push day (edited)')
  expect(await readdir(join(dayDir(config), 'raw'))).toHaveLength(2)
})

it('merges a phone workout with the watch strength session recorded at the same time, in either order', async () => {
  const putWatch = async (device: string) => {
    const encoder = new Encoder()
    const start = new Date('2026-12-08T14:03:00Z')
    encoder.onMesg(Profile.MesgNum.FILE_ID, { manufacturer: 'development', product: 1, type: 'activity', timeCreated: start } as never)
    encoder.onMesg(Profile.MesgNum.SESSION, { sport: 'training', startTime: start, totalTimerTime: 3500, avgHeartRate: 118 } as never)
    await mkdir(join(device, 'GARMIN', 'Activity'), { recursive: true })
    await writeFile(join(device, 'GARMIN', 'Activity', 'gym.fit'), encoder.close())
  }
  for (const order of ['phone-first', 'watch-first']) {
    const config = await setup()
    const device = join(config.stagingRoot, '..', 'device')
    await putWatch(device)
    if (order === 'watch-first') await importDevice(device, config)
    await importWorkout(config, validateWorkout(sampleWorkout()))
    if (order === 'phone-first') await importDevice(device, config)
    const day = await readDayJson(config)
    expect(day.activities, order).toHaveLength(1)
    expect(day.activities[0], order).toMatchObject({ sport: 'training', avgHeartRateBpm: 118, strength: { name: 'Push day' } })
  }
})

it('refuses to write when the archive location is unreachable', async () => {
  const config = await setup()
  await expect(importWorkout({ ...config, archiveRoot: '/nonexistent-drive/GarminData' }, validateWorkout(sampleWorkout()))).rejects.toThrow(/unreachable/)
})
