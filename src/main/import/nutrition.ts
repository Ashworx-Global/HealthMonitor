import { mkdir, readFile, rename, stat, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import type { ArchiveConfig, DayData, SourceRef } from '../../shared/archive'
import type { NutritionEntry } from '../../shared/nutrition'
import { dayForInstant } from '../fit/day'
import { dayFolder, readDay } from '../archive/read'
import { atomicWrite, runExclusive, sha, writeDay } from './importer'

export type NutritionResult = 'imported' | 'updated' | 'unchanged'

/**
 * Archive one food/drink entry from the phone companion, the same way a workout is archived: the raw JSON is
 * kept under raw/ with a manifest entry, and the day gains (or replaces) the matching nutrition entry.
 */
export function importNutrition(config: ArchiveConfig, entry: NutritionEntry): Promise<NutritionResult> {
  return runExclusive(async () => {
    if (!await stat(dirname(config.archiveRoot)).then(s => s.isDirectory()).catch(() => false)) throw new Error('Archive folder is unreachable')
    const bytes = Buffer.from(`${JSON.stringify(entry, null, 2)}\n`)
    const hash = sha(bytes)
    const day = dayForInstant(entry.loggedAt, config.timeZone)
    const dir = dayFolder(config.archiveRoot, day)
    await mkdir(join(dir, 'raw'), { recursive: true }); await mkdir(join(dir, 'data'), { recursive: true })
    const manifestPath = join(dir, 'manifest.json')
    let manifest: SourceRef[] = []
    try { manifest = JSON.parse(await readFile(manifestPath, 'utf8')); if (!Array.isArray(manifest)) throw new Error('Malformed manifest') }
    catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
    if (manifest.some(item => item.sha256 === hash)) return 'unchanged'

    const name = `nutrition-${entry.id}.json`
    const rawPath = join(dir, 'raw', `${hash}-${name}`)
    await writeFile(`${rawPath}.tmp`, bytes)
    if (sha(await readFile(`${rawPath}.tmp`)) !== hash) throw new Error('Archive copy failed verification')
    await rename(`${rawPath}.tmp`, rawPath)
    const source: SourceRef = { sha256: hash, sourcePath: `companion/${entry.device ?? 'phone'}/${name}`, originalName: name, kind: 'Nutrition' }

    const data: DayData = await readDay(config.archiveRoot, day) ?? { schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [], observations: [] }
    const nutrition = data.nutrition ?? []
    const before = nutrition.some(n => n.id === entry.id)
    // An edited/re-sent entry replaces its earlier version.
    data.nutrition = [...nutrition.filter(n => n.id !== entry.id), entry]
    if (!data.coverage.some(c => c.kind === 'nutrition')) data.coverage.push({ kind: 'nutrition', state: 'available' })
    data.sources.push(source)
    await writeDay(config, data)
    await atomicWrite(manifestPath, JSON.stringify([...manifest, source], null, 2))
    return before ? 'updated' : 'imported'
  })
}
