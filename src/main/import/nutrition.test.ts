import { afterEach, expect, it } from 'vitest'
import { mkdtemp, mkdir, readFile, readdir, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { validateNutritionEntry } from '../../shared/nutrition'
import { importNutrition } from './nutrition'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
async function setup(): Promise<ArchiveConfig> {
  const root = await mkdtemp(join(tmpdir(), 'nutrition-import-')); dirs.push(root)
  await mkdir(join(root, 'drive'), { recursive: true })
  return { archiveRoot: join(root, 'drive', 'GarminData'), stagingRoot: join(root, 'stage'), timeZone: 'Africa/Johannesburg', googleBackup: { enabled: false, mode: 'mounted' } }
}
const dayDir = (config: ArchiveConfig) => join(config.archiveRoot, '2026', '12', '08')
const readDayJson = async (config: ArchiveConfig): Promise<DayData> => JSON.parse(await readFile(join(dayDir(config), 'data', 'day.json'), 'utf8'))
const sample = (overrides: Record<string, unknown> = {}) => validateNutritionEntry({
  schemaVersion: 1, id: '11111111-2222-3333-4444-555555555555', name: 'Coke', category: 'drink',
  loggedAt: '2026-12-08T08:00:00+02:00', volumeMl: 330, ...overrides,
})

it('archives the raw entry with a manifest entry and a day nutrition record', async () => {
  const config = await setup()
  expect(await importNutrition(config, sample())).toBe('imported')
  const raw = await readdir(join(dayDir(config), 'raw'))
  expect(raw).toHaveLength(1)
  expect(JSON.parse(await readFile(join(dayDir(config), 'manifest.json'), 'utf8'))[0]).toMatchObject({ kind: 'Nutrition' })
  const day = await readDayJson(config)
  expect(day.nutrition).toHaveLength(1)
  expect(day.nutrition![0]).toMatchObject({ name: 'Coke', volumeMl: 330 })
  expect(day.coverage).toContainEqual({ kind: 'nutrition', state: 'available' })
  expect(await importNutrition(config, sample())).toBe('unchanged')
})

it('replaces an earlier entry when re-sent edited, keeping both raw copies', async () => {
  const config = await setup()
  await importNutrition(config, sample())
  expect(await importNutrition(config, sample({ name: 'Coke Zero' }))).toBe('updated')
  const day = await readDayJson(config)
  expect(day.nutrition).toHaveLength(1)
  expect(day.nutrition![0].name).toBe('Coke Zero')
  expect(await readdir(join(dayDir(config), 'raw'))).toHaveLength(2)
})

it('refuses to write when the archive location is unreachable', async () => {
  const config = await setup()
  await expect(importNutrition({ ...config, archiveRoot: '/nonexistent-drive/GarminData' }, sample())).rejects.toThrow(/unreachable/)
})
