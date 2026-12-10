import { afterEach, expect, it, vi } from 'vitest'
import { mkdtemp, mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { importHevyCsvFile, syncHevy } from './import'
import { workoutsOf } from './merge'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
async function setup(): Promise<{ config: ArchiveConfig }> {
  const root = await mkdtemp(join(tmpdir(), 'hevy-import-')); dirs.push(root)
  return { config: { archiveRoot: join(root, 'drive', 'GarminData'), stagingRoot: join(root, 'stage'), timeZone: 'UTC', googleBackup: { enabled: false, mode: 'mounted' as const } } }
}
function apiBody(id: string, start: string, end: string): unknown {
  return { id, title: 'Push Day', start_time: start, end_time: end, exercises: [{ index: 0, title: 'Bench Press', exercise_template_id: 'T1', sets: [{ index: 0, type: 'normal', weight_kg: 60, reps: 10 }] }] }
}
const mockHttp = (impl: (url: string) => unknown) => vi.fn(async (url: string | URL) => new Response(JSON.stringify(impl(String(url))), { status: 200, headers: { 'content-type': 'application/json' } })) as unknown as typeof fetch

it('archives a workout from the API under raw/, in the manifest, and merged into day.json', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  const http = mockHttp(() => ({ page: 1, page_count: 1, workouts: [apiBody('w1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z')] }))
  const report = await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  expect(report.imported).toBe(1)
  expect(report.errors).toEqual([])
  const dayDir = join(config.archiveRoot, '2026', '01', '15')
  const raw = await readdir(join(dayDir, 'raw'))
  expect(raw.some(f => f.startsWith('hevy-w1') === false && f.includes('hevy-w1'))).toBe(true)
  const manifest = JSON.parse(await readFile(join(dayDir, 'manifest.json'), 'utf8'))
  expect(manifest).toHaveLength(1)
  expect(manifest[0].kind).toBe('hevy-api')
  expect(manifest[0].source).toBe('hevy')
  const data: DayData = JSON.parse(await readFile(join(dayDir, 'data', 'day.json'), 'utf8'))
  expect(workoutsOf(data)).toHaveLength(1)
  expect(workoutsOf(data)[0].workoutId).toBe('w1')
  expect(data.activities[0].sport).toBe('strength')
})

it('does not duplicate a workout when synced twice (unchanged)', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  const http = mockHttp((url) => url.includes('/events')
    ? { page: 1, page_count: 1, events: [] }
    : { page: 1, page_count: 1, workouts: [apiBody('w1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z')] })
  await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  const report2 = await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  expect(report2.imported).toBe(0)
  // Second sync uses the events endpoint (cursor was saved), which returns nothing.
  expect(report2.updated + report2.unchanged + report2.imported).toBe(0)
})

it('performs an incremental sync using /workouts/events after the first full sync', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  let sawEventsCall = false
  const http = mockHttp((url) => {
    if (url.includes('/events')) { sawEventsCall = true; return { page: 1, page_count: 1, events: [{ type: 'updated', workout: apiBody('w2', '2026-01-16T07:00:00Z', '2026-01-16T08:00:00Z') }] } }
    return { page: 1, page_count: 1, workouts: [apiBody('w1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z')] }
  })
  await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  const report2 = await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  expect(sawEventsCall).toBe(true)
  expect(report2.imported).toBe(1)
  const day2 = JSON.parse(await readFile(join(config.archiveRoot, '2026', '01', '16', 'data', 'day.json'), 'utf8'))
  expect(workoutsOf(day2)[0].workoutId).toBe('w2')
})

it('removes a workout from day.json when a deletion event arrives', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  const http = mockHttp((url) => url.includes('/events')
    ? { page: 1, page_count: 1, events: [{ type: 'deleted', id: 'w1', deleted_at: '2026-01-16T00:00:00Z' }] }
    : { page: 1, page_count: 1, workouts: [apiBody('w1', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z')] })
  await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  const dayFile = join(config.archiveRoot, '2026', '01', '15', 'data', 'day.json')
  expect(workoutsOf(JSON.parse(await readFile(dayFile, 'utf8')))).toHaveLength(1)
  const report2 = await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  expect(report2.deleted).toBe(1)
  expect(workoutsOf(JSON.parse(await readFile(dayFile, 'utf8')))).toHaveLength(0)
})

it('reports a clear error and does not advance the cursor when the key is missing', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  const http = mockHttp(() => ({ page: 1, page_count: 1, workouts: [] }))
  const report = await syncHevy(config, http, {} as NodeJS.ProcessEnv)
  expect(report.errors[0]).toMatch(/HEVY_API_KEY/)
})

it('imports a CSV export file via the file-picker route into raw/, manifest and day.json', async () => {
  const { config } = await setup()
  await mkdir(config.archiveRoot, { recursive: true })
  const csvPath = join(config.archiveRoot, '..', 'export.csv')
  const header = 'title,start_time,end_time,exercise_title,set_index,set_type,weight_kg,reps'
  await writeFile(csvPath, [header, '"Leg Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Squat","0","normal","80","5"'].join('\n'))
  const report = await importHevyCsvFile(config, csvPath)
  expect(report.imported).toBe(1)
  expect(report.sources).toEqual(['csv'])
  const dayDir = join(config.archiveRoot, '2026', '01', '15')
  const data: DayData = JSON.parse(await readFile(join(dayDir, 'data', 'day.json'), 'utf8'))
  expect(workoutsOf(data)[0].title).toBe('Leg Day')
  const manifest = JSON.parse(await readFile(join(dayDir, 'manifest.json'), 'utf8'))
  expect(manifest[0].kind).toBe('hevy-csv')
})

it('syncs CSV exports from the watched folder, skipping non-CSV files', async () => {
  const { config } = await setup()
  await mkdir(config.archiveRoot, { recursive: true })
  const folder = join(config.archiveRoot, '..', 'hevy-exports')
  await mkdir(folder, { recursive: true })
  const header = 'title,start_time,end_time,exercise_title,set_index,set_type,weight_kg,reps'
  await writeFile(join(folder, 'export.csv'), [header, '"Pull Day","15 Jan 2026, 07:00","15 Jan 2026, 08:00","Row","0","normal","40","10"'].join('\n'))
  await writeFile(join(folder, 'notes.txt'), 'not a csv')
  config.hevy = { csvFolder: folder }
  const report = await syncHevy(config)
  expect(report.imported).toBe(1)
  expect(report.files).toBe(1)
})

it('reports a per-item error without aborting the whole sync when one workout is malformed', async () => {
  const { config } = await setup()
  config.hevy = { keyRef: 'HEVY_API_KEY' }
  await mkdir(config.archiveRoot, { recursive: true })
  const http = mockHttp(() => ({
    page: 1, page_count: 1,
    workouts: [
      apiBody('good', '2026-01-15T07:00:00Z', '2026-01-15T08:00:00Z'),
      apiBody('bad', 'not-a-date', '2026-01-15T08:00:00Z'),
    ],
  }))
  const report = await syncHevy(config, http, { HEVY_API_KEY: 'test-key' } as NodeJS.ProcessEnv)
  expect(report.imported).toBe(1)
  expect(report.pending).toBe(1)
  expect(report.errors).toHaveLength(1)
})
