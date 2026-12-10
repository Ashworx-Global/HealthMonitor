import { expect, it } from 'vitest'
import { mkdtemp, mkdir, writeFile, rm } from 'node:fs/promises'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
import { listDays, readDay } from './read'
it('lists only valid days and rejects path traversal', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-read-'))
  try {
    const day = join(root, '2026', '11', '07', 'data'); await mkdir(day, { recursive: true })
    await writeFile(join(day, 'day.json'), JSON.stringify({ schemaVersion: 1, day: '2026-11-07', activities: [], health: [], sources: [], coverage: [] }))
    expect(await listDays(root)).toEqual(['2026-11-07'])
    expect((await readDay(root, '2026-11-07'))?.day).toBe('2026-11-07')
    await expect(readDay(root, '../../x')).rejects.toThrow()
  } finally { await rm(root, { recursive: true, force: true }) }
})
it('loads all days in one call, newest first, and reports a malformed day without hiding the rest', async () => {
  const { loadArchive } = await import('./read')
  const root = await mkdtemp(join(tmpdir(), 'garmin-load-'))
  try {
    for (const day of ['2026-11-06', '2026-11-07']) {
      const dir = join(root, ...day.split('-'), 'data'); await mkdir(dir, { recursive: true })
      await writeFile(join(dir, 'day.json'), JSON.stringify({ schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [] }))
    }
    const broken = join(root, '2026', '11', '08', 'data'); await mkdir(broken, { recursive: true })
    await writeFile(join(broken, 'day.json'), '{ not json')
    await mkdir(join(root, '2026', '11', '09'), { recursive: true })
    const result = await loadArchive(root)
    expect(result.days.map(d => d.day)).toEqual(['2026-11-07', '2026-11-06'])
    expect(result.errors).toEqual([expect.stringContaining('2026-11-08')])
    const changed = join(root, '2026', '11', '06', 'data', 'day.json')
    await writeFile(changed, JSON.stringify({ schemaVersion: 1, day: '2026-11-06', activities: [{ id: 'a', sport: 'running', startedAt: '2026-11-06T06:00:00Z', durationSeconds: 60 }], health: [], sources: [], coverage: [] }))
    expect((await loadArchive(root)).days[1].activities).toHaveLength(1)
    expect(await loadArchive(join(root, 'missing'))).toEqual({ days: [], errors: [] })
  } finally { await rm(root, { recursive: true, force: true }) }
})
