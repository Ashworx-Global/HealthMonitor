import { afterEach, expect, it } from 'vitest'
import { mkdir, mkdtemp, rm, stat, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { ArchiveConfig } from '../../shared/archive'
import { search } from '../vector/store'
import { importMedicalReport, listMedicalReports, readMedicalReport, removeMedicalReport } from './import'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })

async function setup(): Promise<{ config: ArchiveConfig; uploads: string }> {
  const root = await mkdtemp(join(tmpdir(), 'garmin-medical-')); dirs.push(root)
  const uploads = join(root, 'uploads')
  await mkdir(uploads, { recursive: true })
  return { config: { archiveRoot: join(root, 'archive'), stagingRoot: join(root, 'stage'), timeZone: 'UTC', googleBackup: { enabled: false, mode: 'mounted' } }, uploads }
}

it('copies a text report into the archive, extracts a date and data points, and indexes it', async () => {
  const { config, uploads } = await setup()
  const path = join(uploads, 'bloodwork.txt')
  await writeFile(path, 'Collected: 2026-03-05\nCholesterol: 210 mg/dL\nGlucose 95 mg/dL\n')
  const report = await importMedicalReport(config, path)
  expect(report.parse).toBe('ok')
  expect(report.reportDate).toBe('2026-03-05')
  expect(report.dataPoints).toEqual([{ metric: 'Cholesterol', value: 210, unit: 'mg/dL' }, { metric: 'Glucose', value: 95, unit: 'mg/dL' }])
  expect(await stat(join(config.archiveRoot, 'data', 'medical', report.id, 'source.txt')).then(s => s.isFile())).toBe(true)
  const stored = await readMedicalReport(config.archiveRoot, report.id)
  expect(stored?.originalName).toBe('bloodwork.txt')
  const hits = await search(config.archiveRoot, 'cholesterol', 5)
  expect(hits[0]?.metadata.id).toBe(report.id)
})
it('flags a file with no extractable text instead of failing', async () => {
  const { config, uploads } = await setup()
  const path = join(uploads, 'empty.txt')
  await writeFile(path, '   \n')
  const report = await importMedicalReport(config, path)
  expect(report.parse).toBe('no-text')
  expect(report.dataPoints).toEqual([])
})
it('lists newest first and removes a report plus its vector entry', async () => {
  const { config, uploads } = await setup()
  await writeFile(join(uploads, 'a.txt'), 'Cholesterol: 200 mg/dL')
  const first = await importMedicalReport(config, join(uploads, 'a.txt'))
  await writeFile(join(uploads, 'b.txt'), 'Cholesterol: 205 mg/dL')
  const second = await importMedicalReport(config, join(uploads, 'b.txt'))
  const list = await listMedicalReports(config.archiveRoot)
  expect(list.map(r => r.id)).toEqual([second.id, first.id])
  await removeMedicalReport(config, first.id)
  expect(await readMedicalReport(config.archiveRoot, first.id)).toBeNull()
  expect((await search(config.archiveRoot, 'cholesterol', 5)).some(h => h.metadata.id === first.id)).toBe(false)
})
it('returns an empty list when nothing has been uploaded yet', async () => {
  const { config } = await setup()
  expect(await listMedicalReports(config.archiveRoot)).toEqual([])
})
it('rejects an invalid report id instead of touching the filesystem', async () => {
  const { config } = await setup()
  await expect(removeMedicalReport(config, '../../etc')).rejects.toThrow(/Invalid report id/)
})
