import { afterEach, expect, it } from 'vitest'
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { writeDay } from '../import/importer'
import { importMedicalReport } from '../medical/import'
import { markMonthStale, monthlySummary } from './monthly'
import { dayFolder } from '../archive/read'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })

const settings = { endpoint: 'https://openrouter.ai/api/v1/chat/completions', model: 'test/model', keyRef: 'GARMIN_MONTHLY_TEST_KEY' }
const env = { GARMIN_MONTHLY_TEST_KEY: 'token' }
const reply = (content: string, status = 200): Response => new Response(JSON.stringify({ choices: [{ message: { content } }] }), { status })

async function setup(): Promise<ArchiveConfig> {
  const root = await mkdtemp(join(tmpdir(), 'garmin-monthly-')); dirs.push(root)
  return { archiveRoot: join(root, 'archive'), stagingRoot: join(root, 'stage'), timeZone: 'UTC', googleBackup: { enabled: false, mode: 'mounted' }, ai: settings }
}
const emptyDay = (day: string): DayData => ({ schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [] })
async function putDay(config: ArchiveConfig, day: string): Promise<void> {
  await mkdir(join(dayFolder(config.archiveRoot, day), 'data'), { recursive: true })
  await writeDay(config, emptyDay(day))
}

it('reports AI is not configured instead of failing, and marks the month stale until it is generated', async () => {
  const config = await setup()
  await putDay({ ...config, ai: undefined }, '2026-03-05')
  const result = await monthlySummary({ ...config, ai: undefined }, '2026-03')
  expect(result).toMatchObject({ ok: false, skipped: true })
})
it('gathers the month\'s days, asks the model and caches a valid reply', async () => {
  const config = await setup()
  await putDay(config, '2026-03-05')
  await putDay(config, '2026-03-12')
  await putDay(config, '2026-02-20')
  let payload = ''
  const fake = async (_url: string, init?: RequestInit): Promise<Response> => { payload = String(init?.body); return reply('{"summary":"A steady month overall.","suggestions":["Keep rides consistent."],"days":["2026-03-05","2026-03-12"],"reports":[]}') }
  const result = await monthlySummary(config, '2026-03', false, fake as typeof fetch, env)
  expect(result).toMatchObject({ month: '2026-03', summary: 'A steady month overall.', suggestions: ['Keep rides consistent.'], basedOnDays: ['2026-03-05', '2026-03-12'], stale: false })
  expect(payload).toContain('2026-03-05')
  expect(payload).not.toContain('2026-02-20')
  const cached = JSON.parse(await readFile(join(config.archiveRoot, 'data', 'monthly', '2026-03.json'), 'utf8'))
  expect(cached.stale).toBe(false)
})
it('rejects a reply that cites a day or report not in the data, or that contains numbers', async () => {
  const config = await setup()
  await putDay(config, '2026-04-01')
  const badDay = async () => reply('{"summary":"Fine.","suggestions":[],"days":["2026-01-01"],"reports":[]}')
  expect(await monthlySummary(config, '2026-04', true, badDay as typeof fetch, env)).toMatchObject({ ok: false, reason: expect.stringContaining('days') })
  const badReport = async () => reply('{"summary":"Fine.","suggestions":[],"days":["2026-04-01"],"reports":["not-a-real-report"]}')
  expect(await monthlySummary(config, '2026-04', true, badReport as typeof fetch, env)).toMatchObject({ ok: false, reason: expect.stringContaining('report') })
  const numbers = async () => reply('{"summary":"You rode 42 km.","suggestions":[],"days":["2026-04-01"],"reports":[]}')
  expect(await monthlySummary(config, '2026-04', true, numbers as typeof fetch, env)).toMatchObject({ ok: false, reason: expect.stringContaining('numbers') })
})
it('returns the cached copy without calling the model again when not stale', async () => {
  const config = await setup()
  await putDay(config, '2026-05-01')
  const once = async () => reply('{"summary":"Steady.","suggestions":[],"days":["2026-05-01"],"reports":[]}')
  await monthlySummary(config, '2026-05', false, once as typeof fetch, env)
  const throws = async () => { throw new Error('should not be called') }
  const result = await monthlySummary(config, '2026-05', false, throws as typeof fetch, env)
  expect(result).toMatchObject({ summary: 'Steady.' })
})
it('markMonthStale flips a cached summary stale so the next request regenerates it', async () => {
  const config = await setup()
  await putDay(config, '2026-06-01')
  const once = async () => reply('{"summary":"Steady.","suggestions":[],"days":["2026-06-01"],"reports":[]}')
  await monthlySummary(config, '2026-06', false, once as typeof fetch, env)
  await markMonthStale(config, '2026-06-02')
  const cached = JSON.parse(await readFile(join(config.archiveRoot, 'data', 'monthly', '2026-06.json'), 'utf8'))
  expect(cached.stale).toBe(true)
  const regenerated = async () => reply('{"summary":"Updated.","suggestions":[],"days":["2026-06-01"],"reports":[]}')
  const result = await monthlySummary(config, '2026-06', false, regenerated as typeof fetch, env)
  expect(result).toMatchObject({ summary: 'Updated.' })
})
it('includes a medical report dated in the month in what is sent to the model', async () => {
  const config = await setup()
  await putDay(config, '2026-07-10')
  await mkdir(join(config.archiveRoot, '..', 'uploads'), { recursive: true })
  const path = join(config.archiveRoot, '..', 'uploads', 'labs.txt')
  await writeFile(path, 'Collected: 2026-07-09\nCholesterol: 210 mg/dL')
  const report = await importMedicalReport(config, path)
  let payload = ''
  const fake = async (_url: string, init?: RequestInit): Promise<Response> => { payload = String(init?.body); return reply(`{"summary":"Fine.","suggestions":[],"days":["2026-07-10"],"reports":["${report.id}"]}`) }
  const result = await monthlySummary(config, '2026-07', false, fake as typeof fetch, env)
  expect(payload).toContain('Cholesterol')
  expect(result).toMatchObject({ basedOnReports: [report.id] })
})
