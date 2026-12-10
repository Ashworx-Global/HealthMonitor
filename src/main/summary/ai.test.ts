import { expect, it } from 'vitest'
import { extractJsonObject, requestInsights } from './ai'
import type { DayData } from '../../shared/archive'

const data: DayData = { schemaVersion: 1, day: '2026-11-07', activities: [{ id: 'x', sport: 'cycling', startedAt: '2026-11-07T06:15:29Z', durationSeconds: 100, distanceMeters: 1000 }], health: [], coverage: [], sources: [{ sha256: 'secret-serial', sourcePath: 'GPS: 50.123, 20.123', originalName: 'private.fit', kind: 'Activity' }] }
const settings = { endpoint: 'https://openrouter.ai/api/v1/chat/completions', model: 'test/model', keyRef: 'GARMIN_AI_KEY' }
const env = { GARMIN_AI_KEY: 'token' }
const reply = (content: string, status = 200): Response => new Response(JSON.stringify({ choices: [{ message: { content } }] }), { status })
const good = '{"commentary":"A steady ride across comparable days.","dates":["2026-11-07"]}'

it('sends only bounded aggregates, never source paths or identifiers', async () => {
  let payload = ''
  const fake = async (_url: string, init?: RequestInit): Promise<Response> => { payload = String(init?.body); return reply(good) }
  const result = await requestInsights(data, [], settings, fake as typeof fetch, env)
  expect(result).toMatchObject({ ok: true, text: expect.stringContaining('steady ride') })
  expect(payload).not.toContain('secret-serial')
  expect(payload).not.toContain('50.123')
  expect(payload).not.toContain('private.fit')
})
it('accepts replies wrapped in code fences or surrounding prose', async () => {
  for (const content of ['```json\n' + good + '\n```', `Here you go:\n${good}\nHope that helps.`]) {
    const result = await requestInsights(data, [], settings, (async () => reply(content)) as typeof fetch, env)
    expect(result.ok).toBe(true)
  }
  expect(extractJsonObject('```\n{"a":1}\n```')).toEqual({ a: 1 })
})
it('explains why ungrounded commentary was discarded', async () => {
  const numbers = await requestInsights(data, [], settings, (async () => reply('{"commentary":"Your pulse reached 9999 bpm.","dates":["2026-11-07"]}')) as typeof fetch, env)
  expect(numbers).toMatchObject({ ok: false, reason: expect.stringContaining('numbers') })
  const dates = await requestInsights(data, [], settings, (async () => reply('{"commentary":"Steady.","dates":["2030-01-01"]}')) as typeof fetch, env)
  expect(dates).toMatchObject({ ok: false, reason: expect.stringContaining('dates') })
  const prose = await requestInsights(data, [], settings, (async () => reply('Sorry, I cannot help.')) as typeof fetch, env)
  expect(prose).toMatchObject({ ok: false, reason: expect.stringContaining('JSON') })
})
it('reports configuration problems instead of failing silently', async () => {
  expect(await requestInsights(data, [], undefined, fetch, env)).toMatchObject({ ok: false, skipped: true })
  expect(await requestInsights(data, [], settings, fetch, {})).toMatchObject({ ok: false, reason: expect.stringContaining('GARMIN_AI_KEY is not set') })
  const unauthorized = async (): Promise<Response> => new Response(JSON.stringify({ error: { message: 'No auth credentials found', code: 401 } }), { status: 401 })
  const result = await requestInsights(data, [], settings, unauthorized as typeof fetch, env)
  expect(result).toMatchObject({ ok: false, reason: expect.stringMatching(/HTTP 401: No auth credentials found.*API key/) })
  const offline = async (): Promise<Response> => { throw new TypeError('fetch failed') }
  expect(await requestInsights(data, [], settings, offline as typeof fetch, env)).toMatchObject({ ok: false, reason: 'Could not reach AI service: fetch failed' })
  const slow = async (): Promise<Response> => { throw new DOMException('timed out', 'TimeoutError') }
  expect(await requestInsights(data, [], settings, slow as typeof fetch, env)).toMatchObject({ ok: false, reason: expect.stringContaining('did not answer') })
})
it('retries without JSON mode when the provider rejects it', async () => {
  const bodies: string[] = []
  const fake = async (_url: string, init?: RequestInit): Promise<Response> => {
    bodies.push(String(init?.body))
    return bodies.length === 1 ? new Response(JSON.stringify({ error: { message: 'response_format not supported' } }), { status: 400 }) : reply(good)
  }
  expect((await requestInsights(data, [], settings, fake as typeof fetch, env)).ok).toBe(true)
  expect(bodies[0]).toContain('response_format')
  expect(bodies[1]).not.toContain('response_format')
})
it('reports a timeout while the reply body is still arriving as a timeout, not bad JSON', async () => {
  const slowBody = async (): Promise<Response> => ({ ok: true, status: 200, json: async () => { throw new DOMException('signal timed out', 'TimeoutError') } }) as unknown as Response
  expect(await requestInsights(data, [], settings, slowBody as typeof fetch, env)).toMatchObject({ ok: false, reason: expect.stringContaining('did not finish answering within 120 seconds') })
})
