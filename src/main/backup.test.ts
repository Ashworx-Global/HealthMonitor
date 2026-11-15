import { afterEach, expect, it } from 'vitest'
import { mkdtemp, mkdir, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { mirrorArchive } from './backup'
import type { ArchiveConfig } from '../shared/archive'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })

async function setup(dir: string): Promise<ArchiveConfig> {
  const archive = join(dir, 'archive')
  const destination = join(dir, 'GoogleDrive')
  await mkdir(archive, { recursive: true })
  await mkdir(destination, { recursive: true })
  await mkdir(join(archive, '2026', '11', '07', 'raw'), { recursive: true })
  await mkdir(join(archive, '2026', '11', '07', 'data'), { recursive: true })
  await writeFile(join(archive, '2026', '11', '07', 'data', 'day.json'), JSON.stringify({ schemaVersion: 1, day: '2026-11-07', activities: [], health: [], sources: [], coverage: [] }))
  await writeFile(join(archive, '2026', '11', '07', 'manifest.json'), '{}')
  await writeFile(join(archive, '2026', '11', '07', 'summary.md'), '# Summary')
  await writeFile(join(archive, '2026', '11', '07', 'raw', 'abc-def.fit'), 'fit bytes')
  return { archiveRoot: archive, stagingRoot: join(dir, 'staging'), timeZone: 'UTC', googleBackup: { enabled: true, mode: 'mounted', root: destination } }
}

it('mirrors new files to the Google destination and verifies by hash', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-backup-')); dirs.push(dir)
  const config = await setup(dir)
  const report = await mirrorArchive(config)
  expect(report.destination).toBe(join(dir, 'GoogleDrive'))
  expect(report.errors).toEqual([])
  expect(report.mirrored).toBeGreaterThan(0)
  expect(report.skipped).toBe(0)
  const mirrored = await readFile(join(dir, 'GoogleDrive', 'GarminData', '2026', '11', '07', 'data', 'day.json'), 'utf8')
  expect(JSON.parse(mirrored).day).toBe('2026-11-07')
  const raw = await readFile(join(dir, 'GoogleDrive', 'GarminData', '2026', '11', '07', 'raw', 'abc-def.fit'), 'utf8')
  expect(raw).toBe('fit bytes')
})

it('skips files already present with identical content', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-backup-')); dirs.push(dir)
  const config = await setup(dir)
  await mirrorArchive(config)
  const report = await mirrorArchive(config)
  expect(report.mirrored).toBe(0)
  expect(report.skipped).toBeGreaterThan(0)
  expect(report.errors).toEqual([])
})

it('reports an error when the Google destination is unavailable', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-backup-')); dirs.push(dir)
  const config = await setup(dir)
  await rm(config.googleBackup!.root!, { recursive: true, force: true })
  const report = await mirrorArchive(config)
  expect(report.errors.length).toBeGreaterThan(0)
  expect(report.destination).toBe(config.googleBackup!.root)
})

it('does nothing when backup is disabled', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-backup-')); dirs.push(dir)
  const config = await setup(dir)
  config.googleBackup!.enabled = false
  const report = await mirrorArchive(config)
  expect(report.mirrored).toBe(0)
  expect(report.skipped).toBe(0)
  expect(report.errors).toEqual([])
  expect(report.destination).toBeNull()
})

it('refuses to mirror an archive that lives inside the Google destination', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-backup-')); dirs.push(dir)
  const config = await setup(dir)
  // Point the Drive destination at the archive parent so the archive is nested inside it
  config.googleBackup!.root = join(dir, 'GoogleDrive')
  await mkdir(join(dir, 'GoogleDrive', 'GarminData'), { recursive: true })
  config.archiveRoot = join(dir, 'GoogleDrive', 'GarminData')
  const report = await mirrorArchive(config)
  expect(report.errors.length).toBeGreaterThan(0)
  expect(report.errors[0]).toContain('already inside')
})
