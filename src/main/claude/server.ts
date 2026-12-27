import { stat } from 'node:fs/promises'
import { join } from 'node:path'
import type { ArchiveConfig, DayData } from '../../shared/archive'
import { atomicWrite } from '../archive/atomic'
import { dayFolder, loadArchive, readSummary } from '../archive/read'
import { checkCommentary, safeDay } from '../summary/ai'
import { buildFacts } from '../summary/facts'
import { updateManagedSummary } from '../summary/write'

/** MCP revisions this server speaks, newest first. */
const PROTOCOLS = ['2025-06-18', '2025-03-26', '2024-11-05']
const MAX_DAYS = 31
const DAY = { type: 'string', pattern: '^\\d{4}-\\d{2}-\\d{2}$', description: 'Day as YYYY-MM-DD' }

export const TOOLS = [
  {
    name: 'list_days', title: 'List archived days',
    description: 'List the days in the HealthMonitor archive, newest first. Call this first to see which days have data.',
    inputSchema: { type: 'object', properties: { from: DAY, to: DAY }, additionalProperties: false },
    annotations: { readOnlyHint: true, openWorldHint: false },
  },
  {
    name: 'get_days', title: 'Read daily health aggregates',
    description: `Read daily aggregates (steps, heart rate, stress, intensity minutes, activity totals) for up to ${MAX_DAYS} days, oldest first. A missing metric means it was not recorded; it is not zero. Never infer sleep duration or a diagnosis from this data.`,
    inputSchema: { type: 'object', properties: { from: DAY, to: DAY }, required: ['from', 'to'], additionalProperties: false },
    annotations: { readOnlyHint: true, openWorldHint: false },
  },
  {
    name: 'save_commentary', title: 'Save commentary to a day',
    description: 'Save AI commentary into one day’s HealthMonitor summary, replacing any AI commentary already there. Use only when the user asks for it to be saved. Write cautious, non-medical prose of at most 1200 characters with NO digits (say "higher", "fewer", "steady"). List in `dates` the days it relies on: the day itself or the seven archived days before it.',
    inputSchema: { type: 'object', properties: { day: DAY, commentary: { type: 'string', maxLength: 1200 }, dates: { type: 'array', items: DAY, minItems: 1 } }, required: ['day', 'commentary', 'dates'], additionalProperties: false },
    annotations: { readOnlyHint: false, destructiveHint: true, idempotentHint: true, openWorldHint: false },
  },
]

function dayArg(args: Record<string, unknown>, name: string): string | undefined {
  const value = args[name]
  if (value === undefined) return undefined
  if (typeof value !== 'string') throw new Error(`${name} must be a day as YYYY-MM-DD`)
  try { dayFolder('.', value) } catch { throw new Error(`${name} must be a day as YYYY-MM-DD`) }
  return value
}
const inRange = (days: DayData[], from?: string, to?: string): DayData[] => days.filter(d => (!from || d.day >= from) && (!to || d.day <= to))

export async function callTool(name: string, args: Record<string, unknown>, config: ArchiveConfig): Promise<unknown> {
  const root = config.archiveRoot
  if (!await stat(root).then(s => s.isDirectory()).catch(() => false)) throw new Error(`The HealthMonitor archive folder is not available: ${root}`)
  const { days, errors } = await loadArchive(root)
  const from = dayArg(args, 'from'), to = dayArg(args, 'to')
  if (name === 'list_days') {
    const found = inRange(days, from, to).map(d => d.day)
    return { count: found.length, days: found, ...(errors.length ? { unreadableDays: errors.length } : {}) }
  }
  if (name === 'get_days') {
    if (!from || !to) throw new Error('from and to are required')
    const found = inRange(days, from, to)
    if (found.length > MAX_DAYS) throw new Error(`That range has ${found.length} days; ask for at most ${MAX_DAYS} at a time`)
    return { days: found.reverse().map(safeDay) }
  }
  if (name === 'save_commentary') {
    const day = dayArg(args, 'day')
    const data = days.find(d => d.day === day)
    if (!day || !data) throw new Error(`No archived data for ${day ?? 'that day'}`)
    const history = days.filter(d => d.day < day).slice(0, 7).reverse()
    const checked = checkCommentary(args.commentary, args.dates, new Set([day, ...history.map(d => d.day)]))
    if (!checked.ok) throw new Error(checked.reason)
    const summary = updateManagedSummary(await readSummary(root, day), buildFacts(data, history), checked.text)
    await atomicWrite(join(dayFolder(root, day), 'summary.md'), summary)
    return { saved: day }
  }
  throw new Error(`Unknown tool: ${name}`)
}

interface Request { jsonrpc?: string; id?: string | number | null; method?: string; params?: Record<string, unknown> }
const isObject = (value: unknown): value is Record<string, unknown> => !!value && typeof value === 'object' && !Array.isArray(value)

/** Answer one JSON-RPC line, or return null when it needs no reply (a notification). */
export async function handleLine(line: string, version: string, getConfig: () => Promise<ArchiveConfig>): Promise<object | null> {
  const fail = (id: Request['id'], code: number, message: string): object => ({ jsonrpc: '2.0', id: id ?? null, error: { code, message } })
  let parsed: unknown
  try { parsed = JSON.parse(line) } catch { return fail(null, -32700, 'Parse error') }
  if (!isObject(parsed)) return fail(null, -32600, 'Invalid request')
  const request: Request = parsed
  const { id, method } = request
  if (id === undefined || id === null) return null
  if (typeof method !== 'string') return fail(id, -32600, 'Invalid request')
  const reply = (result: unknown): object => ({ jsonrpc: '2.0', id, result })
  const params = isObject(request.params) ? request.params : {}
  switch (method) {
    case 'initialize': {
      const asked = params.protocolVersion
      return reply({ protocolVersion: typeof asked === 'string' && PROTOCOLS.includes(asked) ? asked : PROTOCOLS[0], capabilities: { tools: {} }, serverInfo: { name: 'healthmonitor', title: 'HealthMonitor', version } })
    }
    case 'ping': return reply({})
    case 'tools/list': return reply({ tools: TOOLS })
    case 'tools/call': {
      if (!TOOLS.some(t => t.name === params.name)) return fail(id, -32602, `Unknown tool: ${String(params.name)}`)
      // Tool failures go back as results, so Claude can read the reason and correct itself.
      try { return reply({ content: [{ type: 'text', text: JSON.stringify(await callTool(params.name as string, isObject(params.arguments) ? params.arguments : {}, await getConfig())) }] }) }
      catch (error) { return reply({ isError: true, content: [{ type: 'text', text: (error as Error)?.message ?? String(error) }] }) }
    }
    default: return fail(id, -32601, `Method not found: ${method}`)
  }
}
