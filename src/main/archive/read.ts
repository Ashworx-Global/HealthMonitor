import { readFile, readdir, stat } from 'node:fs/promises'
import { join } from 'node:path'
import { trackFileName, type ActivityTrack, type DayData } from '../../shared/archive'

export function dayFolder(root: string, day: string): string {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(day) || Number.isNaN(Date.parse(`${day}T00:00:00Z`))) throw new Error('Invalid day')
  const [year, month, date] = day.split('-')
  return join(root, year, month, date)
}
export async function readDay(root: string, day: string): Promise<DayData | null> {
  try {
    const content = JSON.parse(await readFile(join(dayFolder(root, day), 'data', 'day.json'), 'utf8')) as DayData
    if (content.schemaVersion !== 1 || content.day !== day || !Array.isArray(content.activities) || !Array.isArray(content.health)) throw new Error(`Malformed day data: ${day}`)
    return content
  } catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return null; throw error }
}
export async function readSummary(root: string, day: string): Promise<string | null> {
  try { return await readFile(join(dayFolder(root, day), 'summary.md'), 'utf8') }
  catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return null; throw error }
}
/** Run `task` over `items` with at most `limit` in flight; network-mounted drives are slow per file but fine in parallel. */
export async function mapLimit<T, R>(items: T[], limit: number, task: (item: T) => Promise<R>): Promise<R[]> {
  const results = new Array<R>(items.length)
  let next = 0
  const worker = async (): Promise<void> => { while (next < items.length) { const index = next++; results[index] = await task(items[index]) } }
  await Promise.all(Array.from({ length: Math.min(limit, items.length) }, worker))
  return results
}

async function subdirs(path: string, pattern: RegExp): Promise<string[]> {
  try { return (await readdir(path, { withFileTypes: true })).filter(e => e.isDirectory() && pattern.test(e.name)).map(e => e.name) }
  catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return []; throw error }
}
/** Candidate day names (YYYY-MM-DD) from the folder layout, without reading any day files. */
async function dayCandidates(root: string): Promise<string[]> {
  const years = await subdirs(root, /^\d{4}$/)
  const months = (await Promise.all(years.map(async y => (await subdirs(join(root, y), /^\d{2}$/)).map(m => [y, m] as const)))).flat()
  const days = await Promise.all(months.map(async ([y, m]) => (await subdirs(join(root, y, m), /^\d{2}$/)).map(d => `${y}-${m}-${d}`)))
  return days.flat().filter(day => { try { dayFolder(root, day); return true } catch { return false } })
}

const cache = new Map<string, { mtimeMs: number; size: number; data: DayData }>()
export interface ArchiveLoad { days: DayData[]; errors: string[] }
/**
 * Read every archived day in parallel, newest first. Unchanged files are served from memory,
 * and a malformed day is reported in `errors` instead of hiding the whole archive.
 */
export async function loadArchive(root: string): Promise<ArchiveLoad> {
  const errors: string[] = []
  const loaded = await mapLimit(await dayCandidates(root), 16, async day => {
    const file = join(dayFolder(root, day), 'data', 'day.json')
    const key = `${root}|${day}`
    try {
      const info = await stat(file)
      const hit = cache.get(key)
      if (hit && hit.mtimeMs === info.mtimeMs && hit.size === info.size) return hit.data
      const data = await readDay(root, day)
      if (data) cache.set(key, { mtimeMs: info.mtimeMs, size: info.size, data })
      return data
    } catch (error) {
      cache.delete(key)
      if ((error as NodeJS.ErrnoException).code !== 'ENOENT') errors.push(`${day}: ${(error as Error).message ?? String(error)}`)
      return null
    }
  })
  return { days: loaded.filter((d): d is DayData => d !== null).sort((a, b) => b.day.localeCompare(a.day)), errors }
}
export async function listDays(root: string): Promise<string[]> {
  return (await loadArchive(root)).days.map(day => day.day)
}
export async function readTrack(root: string, day: string, activityId: string): Promise<ActivityTrack | null> {
  try {
    const track = JSON.parse(await readFile(join(dayFolder(root, day), 'data', 'tracks', trackFileName(activityId)), 'utf8')) as ActivityTrack
    if (track.schemaVersion !== 1 || track.activityId !== activityId || !Array.isArray(track.points)) throw new Error(`Malformed route file for ${activityId}`)
    return track
  } catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return null; throw error }
}
