import { randomUUID } from 'node:crypto'
import { copyFile, mkdir, readFile, readdir, rm } from 'node:fs/promises'
import { basename, extname, join } from 'node:path'
import type { ArchiveConfig, MedicalReport } from '../../shared/archive'
import { atomicWrite, runExclusive, sha } from '../io'
import { remove as removeVector, upsert as upsertVector } from '../vector/store'
import { extractDataPoints, extractPdfText, findReportDate } from './extract'

const medicalRoot = (archiveRoot: string): string => join(archiveRoot, 'data', 'medical')
const reportDir = (archiveRoot: string, id: string): string => join(medicalRoot(archiveRoot), id)
const reportFile = (archiveRoot: string, id: string): string => join(reportDir(archiveRoot, id), 'report.json')

const TEXT_EXTENSIONS = new Set(['.txt', '.md'])

async function extractText(bytes: Uint8Array, ext: string): Promise<string> {
  if (ext === '.pdf') return extractPdfText(bytes)
  if (TEXT_EXTENSIONS.has(ext)) return Buffer.from(bytes).toString('utf8')
  return ''
}

/**
 * Copy an uploaded medical report into the archive (backed up the same way everything else is),
 * extract what text it has, pull out any "label: number unit" lines as unverified data points, and
 * index the text for the monthly summary to retrieve. Runs inside the same exclusive queue as imports
 * so it never races a FIT/Hevy write.
 */
export function importMedicalReport(config: ArchiveConfig, sourcePath: string): Promise<MedicalReport> {
  return runExclusive(async () => {
    const bytes = new Uint8Array(await readFile(sourcePath))
    const hash = sha(bytes)
    const ext = extname(sourcePath).toLowerCase()
    const id = randomUUID()
    const dir = reportDir(config.archiveRoot, id)
    await mkdir(dir, { recursive: true })
    await copyFile(sourcePath, join(dir, `source${ext}`))

    let extractedText = ''
    let parse: MedicalReport['parse'] = 'ok'
    let error: string | undefined
    try { extractedText = (await extractText(bytes, ext)).trim() }
    catch (cause) { parse = 'error'; error = String(cause) }
    if (parse === 'ok' && !extractedText) parse = 'no-text'

    const report: MedicalReport = {
      schemaVersion: 1, id, originalName: basename(sourcePath), sha256: hash, uploadedAt: new Date().toISOString(),
      reportDate: extractedText ? findReportDate(extractedText) : undefined,
      extractedText: extractedText || undefined,
      dataPoints: extractedText ? extractDataPoints(extractedText) : [],
      parse, error,
    }
    await atomicWrite(reportFile(config.archiveRoot, id), JSON.stringify(report, null, 2))
    if (extractedText) await upsertVector(config.archiveRoot, `medical:${id}`, extractedText, { kind: 'medical', id, reportDate: report.reportDate })
    return report
  })
}

export async function listMedicalReports(archiveRoot: string): Promise<MedicalReport[]> {
  let ids: string[]
  try { ids = (await readdir(medicalRoot(archiveRoot), { withFileTypes: true })).filter(e => e.isDirectory()).map(e => e.name) }
  catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return []; throw error }
  const reports = await Promise.all(ids.map(id => readMedicalReport(archiveRoot, id)))
  return reports.filter((r): r is MedicalReport => r !== null).sort((a, b) => b.uploadedAt.localeCompare(a.uploadedAt))
}

export async function readMedicalReport(archiveRoot: string, id: string): Promise<MedicalReport | null> {
  try {
    const report = JSON.parse(await readFile(reportFile(archiveRoot, id), 'utf8')) as MedicalReport
    if (report.schemaVersion !== 1 || report.id !== id) throw new Error(`Malformed medical report: ${id}`)
    return report
  } catch (error) { if ((error as NodeJS.ErrnoException).code === 'ENOENT') return null; throw error }
}

export function removeMedicalReport(config: ArchiveConfig, id: string): Promise<void> {
  return runExclusive(async () => {
    if (!/^[0-9a-f-]{36}$/.test(id)) throw new Error('Invalid report id')
    await removeVector(config.archiveRoot, `medical:${id}`)
    await rm(reportDir(config.archiveRoot, id), { recursive: true, force: true })
  })
}

