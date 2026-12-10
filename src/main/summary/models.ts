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
  let response: Response
  try {
    response = await http(source, { headers: key ? { authorization: `Bearer ${key}` } : {}, signal: AbortSignal.timeout(20_000) })
  } catch (error) {
    const name = (error as Error)?.name
    return { ok: false, reason: name === 'TimeoutError' || name === 'AbortError' ? 'The provider did not list its models within 20 seconds' : `Could not reach ${new URL(source).host}: ${(error as Error)?.message ?? String(error)}` }
  }
  if (!response.ok) {
    const hint = response.status === 401 || response.status === 403 ? (key ? ' Check the API key.' : ` Environment variable ${keyRef || '(none)'} is not set for HealthMonitor; this provider needs it to list models.`) : ''
    return { ok: false, reason: `Model list request returned HTTP ${response.status}.${hint}` }
  }
  let body: { data?: unknown }
  try { body = await response.json() as { data?: unknown } } catch { return { ok: false, reason: 'The provider’s model list was not valid JSON' } }
  if (!Array.isArray(body.data)) return { ok: false, reason: 'The provider did not return a model list in the OpenAI format' }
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
