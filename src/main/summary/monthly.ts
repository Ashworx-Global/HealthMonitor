import { mkdir, readFile } from 'node:fs/promises'
import { join } from 'node:path'
import type { ArchiveConfig, DayData, MedicalReport, MonthlySummary } from '../../shared/archive'
import { summarizeDay } from '../../shared/daily'
import { loadArchive } from '../archive/read'
import { atomicWrite, runExclusive } from '../io'
import { listMedicalReports } from '../medical/import'
import { search as searchVectors } from '../vector/store'
import { callModel, extractJsonObject } from './ai'

const monthOf = (day: string): string => day.slice(0, 7)
const monthFile = (archiveRoot: string, month: string): string => join(archiveRoot, 'data', 'monthly', `${month}.json`)
const MAX_RELATED_REPORTS = 8

async function readCached(archiveRoot: string, month: string): Promise<MonthlySummary | null> {
  try {
    const cached = JSON.parse(await readFile(monthFile(archiveRoot, month), 'utf8')) as MonthlySummary
    if (cached.schemaVersion === 1 && cached.month === month) return cached
  } catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
  return null
}
async function writeCached(archiveRoot: string, summary: MonthlySummary): Promise<void> {
  await mkdir(join(archiveRoot, 'data', 'monthly'), { recursive: true })
  await atomicWrite(monthFile(archiveRoot, summary.month), JSON.stringify(summary, null, 2))
}

/**
 * Mark the month a day falls in as needing a fresh summary next time it's requested. Called from
 * inside the import/sync/upload paths that already run inside `runExclusive` — never wraps its own,
 * so it never nests inside (and deadlocks against) the queue that called it.
 */
export async function markMonthStale(config: ArchiveConfig, day: string): Promise<void> {
  const month = monthOf(day)
  const existing = await readCached(config.archiveRoot, month)
  if (existing) { if (!existing.stale) await writeCached(config.archiveRoot, { ...existing, stale: true }); return }
  await writeCached(config.archiveRoot, { schemaVersion: 1, month, generatedAt: new Date(0).toISOString(), basedOnDays: [], basedOnReports: [], summary: '', suggestions: [], stale: true })
}

function dayLine(day: DayData): string {
  const parts = day.activities.map(a => `${a.sport} ${(a.durationSeconds / 60).toFixed(0)}min${a.distanceMeters ? ` ${(a.distanceMeters / 1000).toFixed(1)}km` : ''}${a.avgHeartRateBpm ? ` ${a.avgHeartRateBpm}bpm` : ''}`)
  const daily = summarizeDay(day)
  if (daily.steps !== undefined) parts.push(`${daily.steps} steps`)
  if (daily.stressAverage !== undefined) parts.push(`stress ${daily.stressAverage}`)
  return `- ${day.day}: ${parts.length ? parts.join(', ') : 'no recorded activity'}`
}
function reportLine(report: MedicalReport): string {
  const points = report.dataPoints.slice(0, 6).map(p => `${p.metric} ${p.value}${p.unit ?? ''}`).join(', ')
  return `- ${report.id} (${report.reportDate ?? report.uploadedAt.slice(0, 10)}): ${points || 'no automatically-extracted values'}`
}

const SYSTEM_PROMPT = [
  'Write a cautious, non-medical monthly summary of the supplied health aggregates and suggestions for areas to improve.',
  'Rules: write NO digits or numbers at all (describe trends in words such as "higher", "fewer", "steady");',
  'mention no days or reports that are not in the input; make no diagnoses; treat uploaded-report values as unverified, not lab-confirmed facts.',
  'Reply with only a JSON object, no code fences: {"summary":"...","suggestions":["...","..."],"days":["YYYY-MM-DD"],"reports":["report-id"]}',
  'where days and reports list what your summary and suggestions rely on (reports may be empty).',
].join(' ')

/**
 * Gather a calendar month's days and any relevant medical reports, ask the configured AI for a summary
 * and improvement suggestions (same anti-hallucination rules as per-day insights), and cache the result.
 * Returns the cached copy unchanged when it isn't stale, so this is cheap to call often.
 */
export function monthlySummary(config: ArchiveConfig, month: string, force = false, http: typeof fetch = fetch, env: NodeJS.ProcessEnv = process.env): Promise<MonthlySummary | { ok: false; reason: string; skipped?: boolean }> {
  return runExclusive(async () => {
    const cached = await readCached(config.archiveRoot, month)
    if (cached && !cached.stale && !force) return cached

    const { days: allDays } = await loadArchive(config.archiveRoot)
    const days = allDays.filter(d => monthOf(d.day) === month).sort((a, b) => a.day.localeCompare(b.day))
    const allReports = await listMedicalReports(config.archiveRoot)
    const dated = allReports.filter(r => monthOf(r.reportDate ?? r.uploadedAt.slice(0, 10)) === month)
    const queryText = days.map(dayLine).join('\n') || `Health archive for ${month}`
    const related = (await searchVectors(config.archiveRoot, queryText, MAX_RELATED_REPORTS))
      .map(hit => allReports.find(r => `medical:${r.id}` === hit.id))
      .filter((r): r is MedicalReport => r !== undefined)
    const reports = [...new Map([...dated, ...related].map(r => [r.id, r])).values()].slice(0, MAX_RELATED_REPORTS)

    const permittedDays = new Set(days.map(d => d.day))
    const permittedReports = new Set(reports.map(r => r.id))
    const messages = [
      { role: 'system', content: SYSTEM_PROMPT },
      { role: 'user', content: `# Days\n${days.map(dayLine).join('\n') || 'No archived days this month.'}\n\n# Medical reports\n${reports.map(reportLine).join('\n') || 'None.'}` },
    ]
    const reply = await callModel(messages, config.ai, http, env)
    if (!reply.ok) return reply

    let result: { summary?: unknown; suggestions?: unknown; days?: unknown; reports?: unknown }
    try { result = extractJsonObject(reply.content) as typeof result }
    catch { return { ok: false, reason: 'AI reply did not contain the requested JSON object' } }
    if (typeof result.summary !== 'string' || !result.summary.trim()) return { ok: false, reason: 'AI reply had no summary' }
    if (/\d/.test(result.summary)) return { ok: false, reason: 'AI summary contained numbers, which are not allowed, so it was discarded' }
    if (!Array.isArray(result.suggestions) || !result.suggestions.every(s => typeof s === 'string')) return { ok: false, reason: 'AI reply had no valid suggestions list' }
    if (result.suggestions.some(s => /\d/.test(s))) return { ok: false, reason: 'AI suggestions contained numbers, which are not allowed, so they were discarded' }
    if (!Array.isArray(result.days) || !result.days.every(d => typeof d === 'string' && permittedDays.has(d))) return { ok: false, reason: 'AI summary cited days that are not in your data, so it was discarded' }
    if (!Array.isArray(result.reports) || !result.reports.every(r => typeof r === 'string' && permittedReports.has(r))) return { ok: false, reason: 'AI summary cited a report that is not in your data, so it was discarded' }

    const summary: MonthlySummary = {
      schemaVersion: 1, month, generatedAt: new Date().toISOString(),
      basedOnDays: result.days, basedOnReports: result.reports,
      summary: result.summary.trim(), suggestions: result.suggestions.map(s => s.trim()).filter(Boolean), stale: false,
    }
    await writeCached(config.archiveRoot, summary)
    return summary
  })
}
