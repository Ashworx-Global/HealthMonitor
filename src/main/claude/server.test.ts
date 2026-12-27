import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterEach, beforeEach, expect, it } from 'vitest'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { handleLine } from './server'

let root: string
const makeDay = (day: string): DayData => ({ schemaVersion: 1, day, activities: [{ id: 'secret-id', sport: 'cycling', startedAt: `${day}T06:15:29Z`, durationSeconds: 100, distanceMeters: 1000 }], health: [], coverage: [], sources: [{ sha256: 'secret-hash', sourcePath: '/secret/path', originalName: 'private.fit', kind: 'Activity' }] })
beforeEach(async () => {
  root = await mkdtemp(join(tmpdir(), 'claude-server-'))
  for (const day of ['2026-11-06', '2026-11-07']) {
    const dir = join(root, ...day.split('-'), 'data')
    await mkdir(dir, { recursive: true })
    await writeFile(join(dir, 'day.json'), JSON.stringify(makeDay(day)))
  }
})
afterEach(() => rm(root, { recursive: true, force: true }))

const send = (method: string, params?: object, id: number | undefined = 1) => handleLine(JSON.stringify({ jsonrpc: '2.0', id, method, params }), '1.2.3', async () => ({ archiveRoot: root }) as ArchiveConfig) as Promise<any>
const call = async (name: string, args: object): Promise<{ error?: boolean; text: string }> => { const { result } = await send('tools/call', { name, arguments: args }); return { error: result.isError, text: result.content[0].text } }

it('speaks the MCP handshake and ignores notifications', async () => {
  expect((await send('initialize', { protocolVersion: '2025-03-26' })).result).toMatchObject({ protocolVersion: '2025-03-26', serverInfo: { name: 'healthmonitor', version: '1.2.3' } })
  expect((await send('initialize', { protocolVersion: '1999-01-01' })).result.protocolVersion).toBe('2025-06-18')
  expect(await handleLine('{"jsonrpc":"2.0","method":"notifications/initialized"}', '1', async () => ({}) as ArchiveConfig)).toBeNull()
  expect(await handleLine('nope', '1', async () => ({}) as ArchiveConfig)).toMatchObject({ error: { code: -32700 } })
  expect((await send('resources/list')).error.code).toBe(-32601)
})
it('lists days and returns aggregates without identifiers or paths', async () => {
  expect(JSON.parse((await call('list_days', {})).text)).toEqual({ count: 2, days: ['2026-11-07', '2026-11-06'] })
  const { text } = await call('get_days', { from: '2026-11-01', to: '2026-11-30' })
  expect(JSON.parse(text).days.map((d: { day: string }) => d.day)).toEqual(['2026-11-06', '2026-11-07'])
  expect(text).not.toMatch(/secret|private/)
})
it('saves commentary under the same rules as the AI endpoint', async () => {
  const file = join(root, '2026', '11', '07', 'summary.md')
  await writeFile(file, 'My own note\n')
  expect(await call('save_commentary', { day: '2026-11-07', commentary: 'A steady ride.', dates: ['2026-11-06', '2026-11-07'] })).toMatchObject({ text: '{"saved":"2026-11-07"}' })
  const saved = await readFile(file, 'utf8')
  expect(saved).toContain('A steady ride.')
  expect(saved).toContain('My own note')
  expect(await call('save_commentary', { day: '2026-11-07', commentary: 'Rode 20 km.', dates: ['2026-11-07'] })).toMatchObject({ error: true, text: expect.stringContaining('numbers') })
  expect(await call('save_commentary', { day: '2026-11-06', commentary: 'Fine.', dates: ['2026-11-07'] })).toMatchObject({ error: true })
  expect(await call('save_commentary', { day: '../../etc', commentary: 'Fine.', dates: ['2026-11-07'] })).toMatchObject({ error: true, text: expect.stringContaining('YYYY-MM-DD') })
  expect(await readFile(file, 'utf8')).toBe(saved)
})
it('says when the archive folder is unavailable instead of reporting no data', async () => {
  await rm(root, { recursive: true })
  expect(await call('list_days', {})).toMatchObject({ error: true, text: expect.stringContaining('not available') })
})
