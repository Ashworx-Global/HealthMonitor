import { mkdir, readFile, readdir, rename, stat } from 'node:fs/promises'
import { basename, dirname, join } from 'node:path'
import type { ArchiveConfig, DayData, HevySyncReport, SourceRef, StrengthWorkout } from '../../shared/archive'
import { dayFolder, readDay } from '../archive/read'
import { dayForInstant } from '../fit/day'
import { readEnvVar } from '../env'
import { atomicWrite, runExclusive, sha, writeDay } from '../import/importer'
import { fetchAllWorkouts, fetchWorkoutEvents, type HevyApiWorkout } from './api'
import { parseHevyCsv } from './csv'
import { reconcileWorkouts, workoutsOf } from './merge'
import { fromApiWorkout } from './normalize'

/** One workout to archive: its normalized form plus the raw payload kept immutably under raw/. */
export interface HevyItem {
  workout: Omit<StrengthWorkout, 'sourceHash'>
  raw: Uint8Array
  /** File name inside raw/ after the SHA-256 prefix, e.g. hevy-<id>.json. */
  originalName: string
  kind: 'hevy-api' | 'hevy-csv'
  /** Where it came from: the API path or the CSV file name. */
  sourcePath: string
}

/** Sync cursor and which day each Hevy workout is filed under (so edits that move a workout, and deletions, find it). */
interface HevyState { schemaVersion: 1; since?: string; locations: Record<string, string> }
const STATE_FILE = 'hevy-sync.json'
async function readState(root: string): Promise<HevyState> {
  try {
    const state = JSON.parse(await readFile(join(root, STATE_FILE), 'utf8')) as HevyState
    if (state?.schemaVersion === 1 && state.locations && typeof state.locations === 'object') return state
  } catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT' && !(error instanceof SyntaxError)) throw error }
  return { schemaVersion: 1, locations: {} }
}
const writeState = (root: string, state: HevyState): Promise<void> => atomicWrite(join(root, STATE_FILE), JSON.stringify(state, null, 2))

export const emptyReport = (): HevySyncReport => ({ imported: 0, updated: 0, unchanged: 0, deleted: 0, pending: 0, errors: [], sources: [], files: 0 })
const newDay = (day: string): DayData => ({ schemaVersion: 1, day, activities: [], health: [], sources: [], coverage: [], observations: [] })

async function readManifest(dir: string): Promise<SourceRef[]> {
  try { const manifest = JSON.parse(await readFile(join(dir, 'manifest.json'), 'utf8')); if (!Array.isArray(manifest)) throw new Error('Malformed manifest'); return manifest }
  catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return []; throw error }
}

/** Write raw bytes once under their content hash; an existing file must match. */
async function storeRaw(path: string, bytes: Uint8Array, hash: string): Promise<void> {
  if (await stat(path).then(() => true).catch(() => false)) {
    if (sha(await readFile(path)) !== hash) throw new Error(`Raw filename collision: ${path}`)
    return
  }
  await atomicWrite(`${path}.tmp`, bytes)
  if (sha(await readFile(`${path}.tmp`)) !== hash) throw new Error('Archive copy failed verification')
  await rename(`${path}.tmp`, path)
}

async function removeFromDay(config: ArchiveConfig, day: string, workoutId: string): Promise<boolean> {
  const data = await readDay(config.archiveRoot, day)
  if (!data) return false
  const remaining = workoutsOf(data).filter(w => w.workoutId !== workoutId)
  if (!reconcileWorkouts(data, remaining)) return false
  await writeDay(config, data)
  return true
}

/**
 * File Hevy workouts into the archive: raw payload under raw/ with a manifest entry (never overwritten; an edited
 * workout adds a new raw file), and the workout merged into day.json. Deleted IDs are removed from day.json only;
 * their raw files stay. Call inside runExclusive.
 */
export async function archiveHevyItems(config: ArchiveConfig, items: HevyItem[], deletedIds: string[], report: HevySyncReport): Promise<void> {
  if (!items.length && !deletedIds.length) return
  if (!await stat(dirname(config.archiveRoot)).then(s => s.isDirectory()).catch(() => false)) {
    report.pending += items.length + deletedIds.length
    report.errors.push(`Archive location unreachable: ${config.archiveRoot}`)
    return
  }
  await mkdir(config.archiveRoot, { recursive: true })
  const state = await readState(config.archiveRoot)
  for (const item of items) {
    try {
      const hash = sha(item.raw)
      const workout: StrengthWorkout = { ...item.workout, sourceHash: hash }
      if (Number.isNaN(Date.parse(workout.startedAt)) || Number.isNaN(Date.parse(workout.endedAt))) throw new Error('workout has no valid start or end time')
      const day = dayForInstant(workout.startedAt, config.timeZone)
      const previousDay = state.locations[workout.workoutId]
      if (previousDay && previousDay !== day) await removeFromDay(config, previousDay, workout.workoutId)
      const dir = dayFolder(config.archiveRoot, day)
      await mkdir(join(dir, 'raw'), { recursive: true }); await mkdir(join(dir, 'data'), { recursive: true })
      const source: SourceRef = { sha256: hash, sourcePath: item.sourcePath, originalName: item.originalName, kind: item.kind, source: 'hevy' }
      await storeRaw(join(dir, 'raw', `${hash}-${item.originalName}`), item.raw, hash)
      const manifest = await readManifest(dir)
      if (!manifest.some(s => s.sha256 === hash)) await atomicWrite(join(dir, 'manifest.json'), JSON.stringify([...manifest, source], null, 2))

      const data = await readDay(config.archiveRoot, day) ?? newDay(day)
      const existing = workoutsOf(data).find(w => w.workoutId === workout.workoutId)
      if (!data.sources.some(s => s.sha256 === hash)) data.sources.push(source)
      const list = [...workoutsOf(data).filter(w => w.workoutId !== workout.workoutId), workout]
      const changed = reconcileWorkouts(data, list)
      if (changed || !existing) await writeDay(config, data)
      // A CSV copy of a workout the API already delivered is archived as raw, but not counted twice.
      const kept = workoutsOf(data).some(w => w.workoutId === workout.workoutId)
      if (!kept) report.unchanged++
      else if (!existing && !previousDay) report.imported++
      else if (changed || previousDay !== day) report.updated++
      else report.unchanged++
      state.locations[workout.workoutId] = day
    } catch (error) { report.errors.push(`${item.workout.title} (${item.workout.startedAt}): ${(error as Error).message ?? String(error)}`); report.pending++ }
  }
  for (const id of deletedIds) {
    const day = state.locations[id]
    if (!day) continue
    try { if (await removeFromDay(config, day, id)) report.deleted++; delete state.locations[id] }
    catch (error) { report.errors.push(`Deleting workout ${id}: ${(error as Error).message ?? String(error)}`) }
  }
  await writeState(config.archiveRoot, state)
}

const apiItem = (w: HevyApiWorkout): HevyItem => {
  const raw = new TextEncoder().encode(JSON.stringify(w, null, 2))
  return { workout: fromApiWorkout(w, ''), raw, originalName: `hevy-${w.id.replace(/[^A-Za-z0-9-]/g, '')}.json`, kind: 'hevy-api', sourcePath: `api.hevyapp.com/v1/workouts/${w.id}` }
}
export function csvItems(text: string, fileName: string, timeZone: string): HevyItem[] {
  return parseHevyCsv(text, timeZone).map(({ workout, rawCsv }) => ({ workout, raw: new TextEncoder().encode(rawCsv), originalName: `hevy-${workout.workoutId}.csv`, kind: 'hevy-csv', sourcePath: basename(fileName) }))
}

async function readKey(keyRef: string, env: NodeJS.ProcessEnv): Promise<string | undefined> {
  // Tests pass their own env; the real app also checks the login shell (see readEnvVar).
  return env === process.env ? readEnvVar(keyRef) : env[keyRef]
}

/** Pull new and changed workouts from the Hevy API: everything on first sync, then only events since the last one. */
async function syncApi(config: ArchiveConfig, keyRef: string, report: HevySyncReport, http: typeof fetch, env: NodeJS.ProcessEnv, now: () => Date): Promise<void> {
  report.sources.push('api')
  const key = await readKey(keyRef, env)
  if (!key) { report.errors.push(`Environment variable ${keyRef} is not set for GarminData or in your login shell profile (e.g. ~/.profile). Check the name in Settings matches exactly.`); return }
  const state = await readState(config.archiveRoot)
  const startedAt = now().toISOString()
  let items: HevyItem[], deleted: string[] = []
  try {
    if (state.since) {
      const events = await fetchWorkoutEvents(key, state.since, http)
      items = events.flatMap(e => e.type === 'updated' ? [apiItem(e.workout)] : [])
      deleted = events.flatMap(e => e.type === 'deleted' ? [e.id] : [])
    } else items = (await fetchAllWorkouts(key, http)).map(apiItem)
  } catch (error) { report.errors.push((error as Error).message ?? String(error)); return }
  const before = report.errors.length + report.pending
  await archiveHevyItems(config, items, deleted, report)
  // Only advance the cursor when everything was filed, so failures are retried next time.
  if (report.errors.length + report.pending === before) {
    const latest = await readState(config.archiveRoot)
    await writeState(config.archiveRoot, { ...latest, since: startedAt })
  }
}

async function importCsvText(config: ArchiveConfig, text: string, fileName: string, report: HevySyncReport): Promise<void> {
  report.files++
  let items: HevyItem[]
  try { items = csvItems(text, fileName, config.timeZone) }
  catch (error) { report.errors.push(`${basename(fileName)}: ${(error as Error).message ?? String(error)}`); return }
  await archiveHevyItems(config, items, [], report)
}

async function importCsvFolder(config: ArchiveConfig, folder: string, report: HevySyncReport, only?: (name: string) => boolean): Promise<void> {
  report.sources.push('csv')
  let names: string[] = []
  try { names = (await readdir(folder)).filter(name => /\.csv$/i.test(name) && (!only || only(name))).sort() }
  catch (error) { report.errors.push(`Hevy CSV folder ${folder}: ${(error as Error).message ?? String(error)}`) }
  for (const name of names) {
    const path = join(folder, name)
    try { await importCsvText(config, await readFile(path, 'utf8'), path, report) }
    catch (error) { report.errors.push(`${name}: ${(error as Error).message ?? String(error)}`) }
  }
}

/** Sync now: the API when a key variable is set, and every CSV export in the watched folder. */
export function syncHevy(config: ArchiveConfig, http: typeof fetch = fetch, env: NodeJS.ProcessEnv = process.env, now: () => Date = () => new Date()): Promise<HevySyncReport> {
  return runExclusive(async () => {
    const report = emptyReport()
    if (config.hevy?.keyRef) await syncApi(config, config.hevy.keyRef, report, http, env, now)
    if (config.hevy?.csvFolder) await importCsvFolder(config, config.hevy.csvFolder, report)
    return report
  })
}

/**
 * Poll the configured Hevy CSV folder and import exports that are new or changed since the last look.
 * The config is re-read every time, so changing the folder in Settings takes effect without a restart.
 */
export function startHevyCsvWatcher(getConfig: () => Promise<ArchiveConfig>, onReport: (report: HevySyncReport) => void = () => {}, intervalMs = 60_000): () => void {
  const seen = new Map<string, string>()
  let busy = false
  const tick = async (): Promise<void> => {
    if (busy) return
    busy = true
    try {
      const config = await getConfig()
      const folder = config.hevy?.csvFolder
      if (!folder) return
      const fresh = new Set<string>()
      for (const name of await readdir(folder).catch(() => [] as string[])) {
        if (!/\.csv$/i.test(name)) continue
        const info = await stat(join(folder, name)).catch(() => null)
        // Skip files still being written (changed in the last few seconds).
        if (!info || Date.now() - info.mtimeMs < 3000) continue
        const signature = `${info.size}:${info.mtimeMs}`
        if (seen.get(`${folder}|${name}`) !== signature) { fresh.add(name); seen.set(`${folder}|${name}`, signature) }
      }
      if (!fresh.size) return
      const report = await runExclusive(async () => { const r = emptyReport(); await importCsvFolder(config, folder, r, name => fresh.has(name)); return r })
      onReport(report)
    } catch (error) { console.error('[hevy] CSV folder import failed:', (error as Error).message ?? String(error)) }
    finally { busy = false }
  }
  void tick()
  const timer = setInterval(() => void tick(), intervalMs)
  return () => clearInterval(timer)
}

/** Import one Hevy CSV export chosen in the file picker. */
export function importHevyCsvFile(config: ArchiveConfig, path: string): Promise<HevySyncReport> {
  return runExclusive(async () => {
    const report = emptyReport()
    report.sources.push('csv')
    await importCsvText(config, await readFile(path, 'utf8'), path, report)
    return report
  })
}
