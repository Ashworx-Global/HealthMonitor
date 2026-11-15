import { createHash, randomUUID } from 'node:crypto'
import { copyFile, mkdir, readFile, readdir, rename, rm, stat } from 'node:fs/promises'
import { join, relative, resolve, sep } from 'node:path'
import type { ArchiveConfig } from '../shared/archive'

const sha = (bytes: Uint8Array): string => createHash('sha256').update(bytes).digest('hex')

export interface MirrorReport {
  mirrored: number
  skipped: number
  errors: string[]
  destination: string | null
}

async function listFiles(root: string): Promise<string[]> {
  const files: string[] = []
  for (const entry of await readdir(root, { withFileTypes: true })) {
    const full = join(root, entry.name)
    if (entry.isDirectory()) files.push(...await listFiles(full))
    else if (entry.isFile()) files.push(full)
  }
  return files
}

async function filesMatch(a: string, b: string): Promise<boolean> {
  const [aStat, bStat] = await Promise.all([
    stat(a).catch(() => null),
    stat(b).catch(() => null),
  ])
  if (!aStat || !bStat || aStat.size !== bStat.size) return false
  const [aHash, bHash] = await Promise.all([sha(await readFile(a)), sha(await readFile(b))])
  return aHash === bHash
}

/**
 * Copy every file from the local archive into the configured Google Drive
 * folder, verifying each copy by SHA-256. Files already present with matching
 * content are skipped. Nothing is ever removed from either side.
 */
export async function mirrorArchive(config: ArchiveConfig): Promise<MirrorReport> {
  const report: MirrorReport = { mirrored: 0, skipped: 0, errors: [], destination: null }
  const backup = config.googleBackup
  if (!backup?.enabled || !backup.root) return report
  const destination = backup.root
  report.destination = destination
  if (!(await stat(destination).then(s => s.isDirectory()).catch(() => false))) {
    report.errors.push(`Google Drive destination is not available: ${destination}`)
    return report
  }
  const archive = config.archiveRoot
  if (!(await stat(archive).then(s => s.isDirectory()).catch(() => false))) {
    report.errors.push(`Local archive is not available: ${archive}`)
    return report
  }
  if (resolve(archive) === resolve(destination) || resolve(archive).startsWith(resolve(destination) + sep)) {
    report.errors.push(`Archive is already inside the Google Drive destination: ${archive}`)
    return report
  }
  let files: string[] = []
  try { files = await listFiles(archive) }
  catch (error) { report.errors.push(`Could not read archive: ${String(error)}`); return report }
  for (const source of files) {
    const rel = relative(archive, source)
    if (rel.startsWith('..')) throw new Error(`Archive file outside root: ${source}`)
    const target = join(destination, 'GarminData', rel)
    try {
      if (await filesMatch(source, target)) { report.skipped++; continue }
      await mkdir(join(target, '..'), { recursive: true })
      const temp = `${target}.${randomUUID()}.tmp`
      await copyFile(source, temp)
      const expected = sha(await readFile(source))
      if (sha(await readFile(temp)) !== expected) throw new Error('Mirror copy failed verification')
      await rename(temp, target)
      report.mirrored++
    } catch (error) {
      await rm(`${target}.${randomUUID()}.tmp`, { force: true }).catch(() => {})
      report.errors.push(`${source}: ${String(error)}`)
    }
  }
  return report
}