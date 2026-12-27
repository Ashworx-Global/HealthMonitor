import { readEnvVar } from '../env'

export interface ModelOption { id: string; name: string; free: boolean; contextLength?: number }
export type ModelListResult = { ok: true; models: ModelOption[]; source: string } | { ok: false; reason: string }

/** The OpenAI-compatible model listing next to a chat-completions endpoint: …/v1/chat/completions → …/v1/models. */
export function modelsUrl(endpoint: string): string {
  const url = new URL(endpoint.trim())
  url.pathname = url.pathname.replace(/\/+$/, '').replace(/\/chat\/completions$/, '') + '/models'
  url.search = ''
  return url.toString()
}

function isFree(entry: Record<string, unknown>, id: string): boolean {
  if (id.endsWith(':free')) return true
  const pricing = entry.pricing as Record<string, unknown> | undefined
  return pricing !== undefined && Number(pricing.prompt) === 0 && Number(pricing.completion) === 0
}

type FetchResult = { ok: true; body: unknown } | { ok: false; reason: string; retry: boolean }

async function fetchList(source: string, key: string | undefined, keyRef: string, http: typeof fetch): Promise<FetchResult> {
  const host = new URL(source).host
  const failed = (error: unknown, action: string): FetchResult => {
    const name = (error as Error)?.name
    if (name === 'TimeoutError' || name === 'AbortError') return { ok: false, retry: false, reason: 'The provider did not list its models within 20 seconds' }
    return { ok: false, retry: true, reason: `${action} ${host}: ${(error as Error)?.message ?? String(error)}` }
  }
  let response: Response
  try { response = await http(source, { headers: key ? { authorization: `Bearer ${key}` } : {}, signal: AbortSignal.timeout(20_000) }) }
  catch (error) { return failed(error, 'Could not reach') }
  if (!response.ok) {
    const hint = response.status === 401 || response.status === 403 ? (key ? ' Check the API key.' : ` Environment variable ${keyRef || '(none)'} is not set for HealthMonitor; this provider needs it to list models.`) : ''
    return { ok: false, retry: false, reason: `Model list request returned HTTP ${response.status}.${hint}` }
  }
  // Read before parsing: a dropped or timed-out download is a different problem from a reply that is not JSON.
  let text: string
  try { text = await response.text() } catch (error) { return failed(error, 'The model list download was cut off by') }
  try { return { ok: true, body: JSON.parse(text) } }
  catch {
    if (/^\s*</.test(text)) return { ok: false, retry: false, reason: `${source} returned a web page, not a model list. Check the AI endpoint URL.` }
    return { ok: false, retry: true, reason: text.trim() ? 'The provider’s model list was incomplete or not valid JSON' : 'The provider returned an empty reply instead of a model list' }
  }
}

/**
 * List the models an OpenAI-compatible provider offers. The API key is read from the named environment
 * variable and sent only to the endpoint's own host; it never reaches the renderer.
 */
export async function listModels(endpoint: string, keyRef: string, http: typeof fetch = fetch, env: NodeJS.ProcessEnv = process.env): Promise<ModelListResult> {
  let source: string
  try {
    source = modelsUrl(endpoint)
    if (!source.startsWith('https://')) return { ok: false, reason: 'AI endpoint must start with https://' }
  } catch { return { ok: false, reason: 'Enter the AI endpoint URL first, e.g. https://openrouter.ai/api/v1/chat/completions' } }
  const key = env === process.env ? await readEnvVar(keyRef) : /^[A-Z_][A-Z_0-9]*$/.test(keyRef) ? env[keyRef] : undefined
  let result = await fetchList(source, key, keyRef, http)
  // A connection cut part-way through this large listing is usually a blip, so try once more before reporting it.
  if (!result.ok && result.retry) result = await fetchList(source, key, keyRef, http)
  if (!result.ok) return { ok: false, reason: result.reason }
  const body = result.body as { data?: unknown } | null
  if (!Array.isArray(body?.data)) return { ok: false, reason: 'The provider did not return a model list in the OpenAI format' }
  const models = body.data
    .filter((entry): entry is Record<string, unknown> => !!entry && typeof entry === 'object' && typeof (entry as Record<string, unknown>).id === 'string')
    .map(entry => {
      const id = entry.id as string
      const contextLength = typeof entry.context_length === 'number' ? entry.context_length : undefined
      return { id, name: typeof entry.name === 'string' && entry.name.trim() ? entry.name.trim() : id, free: isFree(entry, id), ...(contextLength ? { contextLength } : {}) }
    })
    .sort((a, b) => Number(b.free) - Number(a.free) || a.name.localeCompare(b.name))
  if (!models.length) return { ok: false, reason: 'The provider returned an empty model list' }
  return { ok: true, models, source }
}
