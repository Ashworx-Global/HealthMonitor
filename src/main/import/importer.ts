import { createHash, randomUUID } from 'node:crypto'
import { copyFile, mkdir, readFile, readdir, rename, stat, writeFile } from 'node:fs/promises'
import { basename, dirname, join, relative, sep } from 'node:path'
import type { ArchiveConfig, DayData, ImportReport, InsightOutcome, SourceRef } from '../../shared/archive'
import { decodeFit } from '../fit/decode'
import { dayForInstant, daysForFit } from '../fit/day'
import { dayFolder, listDays, readDay, readSummary } from '../archive/read'
import { discoverFitFiles } from './discover'
import { buildFacts } from '../summary/facts'
import { requestInsights } from '../summary/ai'
import { updateManagedSummary } from '../summary/write'

const sha = (bytes: Uint8Array): string => createHash('sha256').update(bytes).digest('hex')
async function atomicWrite(path: string, bytes: string | Uint8Array): Promise<void> {
  const temp = `${path}.${randomUUID()}.tmp`
  await writeFile(temp, bytes)
  try { await rename(temp, path) }
  catch (error) { await import('node:fs/promises').then(fs => fs.rm(temp, { force: true })); throw error }
}

let importQueue: Promise<void> = Promise.resolve()
/** Serialize archive writers (imports, on-demand insights) so they never interleave. */
export function runExclusive<T>(task: () => Promise<T>): Promise<T> {
  const run = importQueue.then(task)
  importQueue = run.then(() => {}, () => {})
  return run
}
export function importDevice(garminRoot: string, config: ArchiveConfig): Promise<ImportReport> {
  return runExclusive(() => importDeviceUnlocked(garminRoot, config))
}

async function historyBefore(config: ArchiveConfig, day: string): Promise<DayData[]> {
  const previousDays = (await listDays(config.archiveRoot)).filter(d => d < day).slice(0, 7)
  return (await Promise.all(previousDays.map(d => readDay(config.archiveRoot, d)))).filter((item): item is DayData => item !== null).sort((a, b) => a.day.localeCompare(b.day))
}

/** Ask the configured AI service for commentary on one archived day and write it into the summary. */
export function generateInsights(config: ArchiveConfig, day: string): Promise<InsightOutcome> {
  return runExclusive(async () => {
    const data = await readDay(config.archiveRoot, day)
    if (!data) return { ok: false, reason: `No archived data for ${day}` }
    const history = await historyBefore(config, day)
    const result = await requestInsights(data, history, config.ai)
    if (!result.ok) return { ok: false, reason: result.skipped ? 'AI is not configured. Add an endpoint, model and key variable in Settings.' : result.reason }
    const summary = updateManagedSummary(await readSummary(config.archiveRoot, day), buildFacts(data, history), result.text)
    await atomicWrite(join(dayFolder(config.archiveRoot, day), 'summary.md'), summary)
    return { ok: true, summary }
  })
}

async function importDeviceUnlocked(garminRoot: string, config: ArchiveConfig): Promise<ImportReport> {
  const report: ImportReport = { imported: 0, unchanged: 0, pending: 0, errors: [] }
  await mkdir(config.stagingRoot, { recursive: true })
  const found = await discoverFitFiles(garminRoot)
  for (const path of found) {
    try {
      const bytes = await readFile(path)
      const hash = sha(bytes)
      const staged = join(config.stagingRoot, `${hash}.fit`)
      try { if (sha(await readFile(staged)) !== hash) throw new Error('Staging hash mismatch') }
      catch (error) {
        if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error
        await atomicWrite(staged, bytes)
      }
      const source: SourceRef = { sha256: hash, sourcePath: relative(garminRoot, path).split(sep).join('/'), originalName: basename(path), kind: basename(join(path, '..')) }
      await atomicWrite(join(config.stagingRoot, `${hash}.json`), JSON.stringify(source))
    } catch (error) { report.errors.push(`${path}: ${String(error)}`) }
  }
  let stageNames: string[] = []
  try { stageNames = (await readdir(config.stagingRoot)).filter(name => /^[a-f0-9]{64}\.json$/.test(name)) }
  catch (error) { report.errors.push(String(error)) }
  for (const name of stageNames) {
    try {
      const source = JSON.parse(await readFile(join(config.stagingRoot, name), 'utf8')) as SourceRef
      const bytes = await readFile(join(config.stagingRoot, `${source.sha256}.fit`))
      if (sha(bytes) !== source.sha256) throw new Error('Staging hash mismatch')
      const decoded = decodeFit(bytes, source)
      const days = daysForFit(decoded, config.timeZone)
      if (days.length === 0) {
        const original = found.find(path => basename(path) === source.originalName)
        if (original) days.push(dayForInstant((await stat(original)).mtime.toISOString(), config.timeZone))
        else throw new Error('No date in FIT; source file unavailable')
      }
      if (!await stat(dirname(config.archiveRoot)).then(s => s.isDirectory()).catch(() => false)) { report.pending++; continue }
      await mkdir(config.archiveRoot, { recursive: true })
      let changed = false
      for (const day of days) {
        const dir = dayFolder(config.archiveRoot, day)
        const rawDir = join(dir, 'raw'), dataDir = join(dir, 'data')
        await mkdir(rawDir, { recursive: true }); await mkdir(dataDir, { recursive: true })
        const rawPath = join(rawDir, `${source.sha256}-${source.originalName}`)
        const previous = await readDay(config.archiveRoot, day)
        const manifestPath = join(dir, 'manifest.json')
        let manifest: SourceRef[] = []
        try { manifest = JSON.parse(await readFile(manifestPath, 'utf8')); if (!Array.isArray(manifest)) throw new Error('Malformed manifest') }
        catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
        const exists = manifest.some(item => item.sha256 === source.sha256)
        if (exists) {
          if (sha(await readFile(rawPath)) !== source.sha256) throw new Error(`Archived source changed: ${rawPath}`)
          if (previous) {
            const valid = previous.health.filter(item => item.kind !== 'stress' || item.value >= 0 && item.value <= 100)
            const knownHealth = new Set(valid.map(item => `${item.sourceHash}|${item.kind}|${item.activityType ?? ''}|${item.timestamp}|${item.value}`))
            const extra = decoded.health.filter(item => dayForInstant(item.timestamp, config.timeZone) === day && !knownHealth.has(`${item.sourceHash}|${item.kind}|${item.activityType ?? ''}|${item.timestamp}|${item.value}`))
            if (valid.length !== previous.health.length || extra.length) {
              previous.health = [...valid, ...extra]
              await atomicWrite(join(dataDir, 'day.json'), JSON.stringify(previous, null, 2))
              await atomicWrite(join(dir, 'summary.md'), updateManagedSummary(await readSummary(config.archiveRoot, day), buildFacts(previous, []), null))
              changed = true
            }
          }
          const missingObservations = decoded.observations.filter(item => dayForInstant(item.timestamp, config.timeZone) === day)
          if (missingObservations.length && previous && !previous.observations?.length) {
            previous.observations = missingObservations
            await atomicWrite(join(dataDir, 'day.json'), JSON.stringify(previous, null, 2))
            await atomicWrite(join(dir, 'summary.md'), updateManagedSummary(await readSummary(config.archiveRoot, day), buildFacts(previous, []), null))
            changed = true
          }
          if (previous && !await readSummary(config.archiveRoot, day)) {
            await atomicWrite(join(dir, 'summary.md'), updateManagedSummary(null, buildFacts(previous, []), null))
            changed = true
          }
          continue
        }
        if (await stat(rawPath).then(() => true).catch(() => false)) {
          if (sha(await readFile(rawPath)) !== source.sha256) throw new Error(`Raw filename collision: ${rawPath}`)
        } else {
          await copyFile(join(config.stagingRoot, `${source.sha256}.fit`), `${rawPath}.tmp`)
          if (sha(await readFile(`${rawPath}.tmp`)) !== source.sha256) throw new Error('Archive copy failed verification')
          await rename(`${rawPath}.tmp`, rawPath)
        }
        const data: DayData = previous ?? { schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [], observations: [] }
        data.activities.push(...decoded.activities.filter(activity => dayForInstant(activity.startedAt, config.timeZone) === day || (Date.parse(activity.startedAt) < Date.parse(`${day}T23:59:59Z`) && Date.parse(activity.startedAt) + activity.durationSeconds * 1000 >= Date.parse(`${day}T00:00:00Z`))))
        data.health.push(...decoded.health.filter(item => dayForInstant(item.timestamp, config.timeZone) === day))
        data.observations ??= []
        data.observations.push(...decoded.observations.filter(item => dayForInstant(item.timestamp, config.timeZone) === day))
        data.coverage.push(...decoded.coverage)
        data.sources.push(source)
        await atomicWrite(join(dataDir, 'day.json'), JSON.stringify(data, null, 2))
        await atomicWrite(manifestPath, JSON.stringify([...manifest, source], null, 2))
        const history = await historyBefore(config, day)
        const facts = buildFacts(data, history)
        const insights = await requestInsights(data, history, config.ai)
        if (insights.ok) report.ai = { written: (report.ai?.written ?? 0) + 1, failures: report.ai?.failures ?? [] }
        else if (!insights.skipped) {
          report.ai ??= { written: 0, failures: [] }
          if (!report.ai.failures.includes(insights.reason)) report.ai.failures.push(insights.reason)
        }
        await atomicWrite(join(dir, 'summary.md'), updateManagedSummary(await readSummary(config.archiveRoot, day), facts, insights.ok ? insights.text : null))
        changed = true
      }
      if (changed) report.imported++; else report.unchanged++
    } catch (error) { report.errors.push(`${name}: ${String(error)}`); report.pending++ }
  }
  return report
}
