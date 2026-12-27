import type { ArchiveConfig, DayData } from '../../shared/archive'
import { summarizeDay } from '../../shared/daily'
import { readEnvVar } from '../env'

export type InsightResult =
  | { ok: true; text: string }
  /** `skipped` means AI is simply not configured, which is not an error. */
  | { ok: false; reason: string; skipped?: boolean }

/** Free and reasoning models on OpenRouter can think for a minute or more before answering. */
const TIMEOUT_MS = 120_000
const SYSTEM_PROMPT = [
  'Write cautious, evidence-based, non-medical commentary about comparable trends in the supplied daily health aggregates.',
  'Rules: write NO digits or numbers at all (describe trends in words such as "higher", "fewer", "steady");',
  'mention no dates that are not in the input; make no diagnoses; make no claims about sleep unless sleep data is present.',
  'Reply with only a JSON object, no code fences: {"commentary":"...","dates":["YYYY-MM-DD"]} where dates lists the input days your commentary relies on.',
].join(' ')

/** The only view of a day that may leave the machine: aggregates, never source files, GPS or identifiers. */
export function safeDay(day: DayData) {
  return {
    day: day.day,
    activities: day.activities.map(a => ({ sport: a.sport, durationSeconds: a.durationSeconds, distanceMeters: a.distanceMeters, avgHeartRateBpm: a.avgHeartRateBpm, calories: a.calories, ascentMeters: a.ascentMeters, ...(a.workout ? { strengthSets: a.workout.totalSets, strengthVolumeKg: a.workout.volumeKg } : {}) })),
    health: summarizeDay(day),
    coverage: day.coverage.map(c => ({ kind: c.kind, state: c.state })),
  }
}

/** Pull a JSON object out of a model reply that may be wrapped in code fences or prose. */
export function extractJsonObject(content: string): unknown {
  const fenced = /```(?:json)?\s*([\s\S]*?)```/i.exec(content)
  const candidate = fenced ? fenced[1] : content
  const start = candidate.indexOf('{'), end = candidate.lastIndexOf('}')
  if (start < 0 || end <= start) throw new Error('no JSON object')
  return JSON.parse(candidate.slice(start, end + 1))
}

/** Accept commentary only when it can be trusted: bounded, free of uncheckable numbers, and citing known days. */
export function checkCommentary(commentary: unknown, dates: unknown, permittedDates: ReadonlySet<string>): { ok: true; text: string } | { ok: false; reason: string } {
  if (typeof commentary !== 'string' || !commentary.trim()) return { ok: false, reason: 'AI reply had no commentary' }
  if (commentary.length > 1200) return { ok: false, reason: 'AI commentary was too long and was discarded' }
  if (/\d/.test(commentary)) return { ok: false, reason: 'AI commentary contained numbers, which are not allowed (they cannot be checked against your data), so it was discarded' }
  if (!Array.isArray(dates) || !dates.length || !dates.every(d => typeof d === 'string' && permittedDates.has(d))) return { ok: false, reason: 'AI commentary cited dates that are not in your data, so it was discarded' }
  return { ok: true, text: `${commentary.trim()}\n\nEvidence dates: ${dates.join(', ')}.` }
}

async function errorDetail(response: Response): Promise<string> {
  const text = await response.text().catch(() => '')
  try {
    const body = JSON.parse(text) as { error?: { message?: unknown } | string; message?: unknown }
    const message = typeof body.error === 'string' ? body.error : body.error?.message ?? body.message
    if (typeof message === 'string' && message.trim()) return message.trim().slice(0, 200)
  } catch { /* not JSON */ }
  return text.trim().slice(0, 200)
}

export type ModelReply = { ok: true; content: string } | { ok: false; reason: string; skipped?: boolean }
/**
 * Shared plumbing for any prompt sent to the configured chat-completions endpoint: checks AI is
 * configured, resolves the API key, sends the request (retrying once without JSON mode, since some
 * providers reject it), and pulls the reply's text out. Callers validate the JSON shape themselves,
 * since what's expected differs between per-day and monthly prompts.
 */
export async function callModel(messages: { role: string; content: string }[], settings: ArchiveConfig['ai'], http: typeof fetch, env: NodeJS.ProcessEnv): Promise<ModelReply> {
  if (!settings?.endpoint) return { ok: false, skipped: true, reason: 'AI is not configured' }
  // Tests pass their own env; the real app also checks the login shell (see readEnvVar).
  const key = env === process.env ? await readEnvVar(settings.keyRef) : env[settings.keyRef]
  if (!key) return { ok: false, reason: `Environment variable ${settings.keyRef} is not set for HealthMonitor or in your login shell profile (e.g. ~/.profile). Check the name in Settings matches exactly.` }
  const send = (jsonMode: boolean): Promise<Response> => http(settings.endpoint, {
    method: 'POST', headers: { 'content-type': 'application/json', authorization: `Bearer ${key}` },
    signal: AbortSignal.timeout(TIMEOUT_MS),
    body: JSON.stringify({ model: settings.model, temperature: 0.2, messages, ...(jsonMode ? { response_format: { type: 'json_object' } } : {}) }),
  })

  let response: Response
  try {
    response = await send(true)
    // Some providers and models reject JSON mode; the prompt alone asks for JSON, so retry without it.
    if (response.status === 400) response = await send(false)
  } catch (error) {
    const name = (error as Error)?.name
    if (name === 'TimeoutError' || name === 'AbortError') return { ok: false, reason: `AI service did not answer within ${TIMEOUT_MS / 1000} seconds` }
    return { ok: false, reason: `Could not reach AI service: ${(error as Error)?.message ?? String(error)}` }
  }
  if (!response.ok) {
    const detail = await errorDetail(response)
    const hint = response.status === 401 || response.status === 403 ? ' Check the API key.' : response.status === 404 ? ' Check the endpoint URL and model name.' : response.status === 429 ? ' Rate limited or out of credit.' : ''
    return { ok: false, reason: `AI service returned HTTP ${response.status}${detail ? `: ${detail}` : ''}.${hint}` }
  }

  let content: string | undefined
  try {
    const body = await response.json() as { choices?: { message?: { content?: unknown } }[] }
    const raw = body.choices?.[0]?.message?.content
    content = typeof raw === 'string' ? raw : undefined
  } catch (error) {
    // The time limit also covers reading the body, so a slow model can run out of time here.
    const name = (error as Error)?.name
    if (name === 'TimeoutError' || name === 'AbortError') return { ok: false, reason: `AI service did not finish answering within ${TIMEOUT_MS / 1000} seconds. Slow free models can take this long; try again or pick a faster model.` }
    return { ok: false, reason: 'AI service response was not valid JSON (is the endpoint OpenAI-compatible chat completions?)' }
  }
  if (!content?.trim()) return { ok: false, reason: 'AI reply was empty' }
  return { ok: true, content }
}

export async function requestInsights(day: DayData, history: DayData[], settings: ArchiveConfig['ai'], http: typeof fetch = fetch, env: NodeJS.ProcessEnv = process.env): Promise<InsightResult> {
  const recent = history.slice(-7)
  const permittedDates = new Set([day.day, ...recent.map(h => h.day)])
  const messages = [
    { role: 'system', content: SYSTEM_PROMPT },
    { role: 'user', content: JSON.stringify({ day: safeDay(day), history: recent.map(safeDay) }) },
  ]
  const reply = await callModel(messages, settings, http, env)
  if (!reply.ok) return reply

  let result: { commentary?: unknown; dates?: unknown }
  try { result = extractJsonObject(reply.content) as typeof result }
  catch { return { ok: false, reason: 'AI reply did not contain the requested JSON object' } }
  return checkCommentary(result.commentary, result.dates, permittedDates)
}
