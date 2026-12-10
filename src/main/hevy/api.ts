/**
 * Client for the Hevy public API (Hevy Pro accounts). Spec: https://developers.hevy.com/openapi.json
 * The key goes in the `api-key` header and is never logged or included in error messages.
 */
export const HEVY_API_BASE = 'https://api.hevyapp.com/v1'
/** The API rejects larger pages. */
const PAGE_SIZE = 10
/** Stop a runaway loop if the server keeps reporting more pages. */
const MAX_PAGES = 2000
const TIMEOUT_MS = 30_000

/** Raw workout as the API returns it. Kept loose: the raw JSON is archived as-is. */
export interface HevyApiWorkout {
  id: string; title: string; description?: string | null; routine_id?: string | null
  start_time: string; end_time: string; updated_at?: string; created_at?: string
  exercises: {
    index: number; title: string; notes?: string | null; exercise_template_id?: string; superset_id?: number | null
    sets: { index: number; type: string; weight_kg?: number | null; reps?: number | null; distance_meters?: number | null; duration_seconds?: number | null; rpe?: number | null; custom_metric?: number | null }[]
  }[]
}
export type HevyEvent = { type: 'updated'; workout: HevyApiWorkout } | { type: 'deleted'; id: string; deleted_at?: string }

export class HevyApiError extends Error {
  constructor(message: string, readonly status?: number) { super(message); this.name = 'HevyApiError' }
}

async function getJson(path: string, key: string, http: typeof fetch): Promise<unknown> {
  let response: Response
  try {
    response = await http(`${HEVY_API_BASE}${path}`, { headers: { 'api-key': key, accept: 'application/json' }, signal: AbortSignal.timeout(TIMEOUT_MS) })
  } catch (error) {
    const name = (error as Error)?.name
    if (name === 'TimeoutError' || name === 'AbortError') throw new HevyApiError(`Hevy did not answer within ${TIMEOUT_MS / 1000} seconds`)
    throw new HevyApiError(`Could not reach Hevy: ${(error as Error)?.message ?? String(error)}`)
  }
  if (!response.ok) {
    const hint = response.status === 401 || response.status === 403 ? ' Hevy rejected the API key. The API needs a Hevy Pro account; create a key at hevy.com → Settings → Developer and check the variable name in Settings.'
      : response.status === 429 ? ' Rate limited by Hevy; try again in a few minutes.' : ''
    throw new HevyApiError(`Hevy API returned HTTP ${response.status} for ${path.split('?')[0]}.${hint}`, response.status)
  }
  try { return await response.json() } catch { throw new HevyApiError(`Hevy API sent a reply that is not JSON for ${path.split('?')[0]}`) }
}

function pageInfo(body: unknown, listKey: string): { pageCount: number; items: unknown[] } {
  const value = body as Record<string, unknown> | null
  const items = value?.[listKey]
  if (!value || !Array.isArray(items)) throw new HevyApiError(`Hevy API reply had no ${listKey} list`)
  return { pageCount: typeof value.page_count === 'number' ? value.page_count : 1, items }
}

/** Every page of a paginated endpoint, in order. */
async function allPages(path: string, listKey: string, key: string, http: typeof fetch): Promise<unknown[]> {
  const out: unknown[] = []
  const join = path.includes('?') ? '&' : '?'
  for (let page = 1; page <= MAX_PAGES; page++) {
    let body: unknown
    try { body = await getJson(`${path}${join}page=${page}&pageSize=${PAGE_SIZE}`, key, http) }
    // Hevy answers 404 for a page past the end; treat it as the end once we have at least one page.
    catch (error) { if (error instanceof HevyApiError && error.status === 404 && page > 1) break; throw error }
    const { pageCount, items } = pageInfo(body, listKey)
    out.push(...items)
    if (page >= pageCount || items.length === 0) break
  }
  return out
}

function checkWorkout(value: unknown): HevyApiWorkout {
  const w = value as HevyApiWorkout | null
  if (!w || typeof w.id !== 'string' || typeof w.start_time !== 'string' || typeof w.end_time !== 'string' || !Array.isArray(w.exercises)) throw new HevyApiError('Hevy API sent a workout without id, start_time, end_time or exercises')
  return w
}

/** All workouts on the account (first sync). */
export async function fetchAllWorkouts(key: string, http: typeof fetch = fetch): Promise<HevyApiWorkout[]> {
  return (await allPages('/workouts', 'workouts', key, http)).map(checkWorkout)
}

/** Workouts updated or deleted since an ISO timestamp (incremental sync). */
export async function fetchWorkoutEvents(key: string, since: string, http: typeof fetch = fetch): Promise<HevyEvent[]> {
  if (Number.isNaN(Date.parse(since))) throw new HevyApiError(`Invalid sync cursor: ${since}`)
  const events = await allPages(`/workouts/events?since=${encodeURIComponent(since)}`, 'events', key, http)
  return events.flatMap((event): HevyEvent[] => {
    const e = event as Record<string, unknown>
    if (e?.type === 'updated') return [{ type: 'updated', workout: checkWorkout(e.workout) }]
    if (e?.type === 'deleted' && typeof e.id === 'string') return [{ type: 'deleted', id: e.id, deleted_at: typeof e.deleted_at === 'string' ? e.deleted_at : undefined }]
    return []
  })
}
