import { expect, it } from 'vitest'
import { listModels, modelsUrl } from './models'

it('derives the model listing URL from a chat-completions endpoint', () => {
  expect(modelsUrl('https://openrouter.ai/api/v1/chat/completions')).toBe('https://openrouter.ai/api/v1/models')
  expect(modelsUrl('https://api.openai.com/v1/')).toBe('https://api.openai.com/v1/models')
})
it('lists free models first with display names and sends the key only to the provider', async () => {
  let seen: { url: string; auth?: string } = { url: '' }
  const fake = async (url: string, init?: RequestInit): Promise<Response> => {
    seen = { url, auth: (init?.headers as Record<string, string>).authorization }
    return new Response(JSON.stringify({ data: [
      { id: 'openai/gpt-4o-mini', name: 'OpenAI: GPT-4o-mini', pricing: { prompt: '0.00000015', completion: '0.0000006' }, context_length: 128000 },
      { id: 'nvidia/nemotron-3-ultra-550b-a55b:free', name: 'NVIDIA: Nemotron 3 Ultra (free)', pricing: { prompt: '0', completion: '0' } },
      { id: 'local-model' }, { name: 'no id' },
    ] }), { status: 200 })
  }
  const result = await listModels('https://openrouter.ai/api/v1/chat/completions', 'OPENROUTER_API', fake as typeof fetch, { OPENROUTER_API: 'secret' })
  expect(seen).toEqual({ url: 'https://openrouter.ai/api/v1/models', auth: 'Bearer secret' })
  expect(result).toMatchObject({ ok: true, models: [
    { id: 'nvidia/nemotron-3-ultra-550b-a55b:free', name: 'NVIDIA: Nemotron 3 Ultra (free)', free: true },
    { id: 'local-model', name: 'local-model', free: false },
    { id: 'openai/gpt-4o-mini', name: 'OpenAI: GPT-4o-mini', free: false, contextLength: 128000 },
  ] })
})
it('explains failures', async () => {
  expect(await listModels('', 'KEY')).toMatchObject({ ok: false, reason: expect.stringContaining('endpoint URL first') })
  expect(await listModels('http://example.org/v1/chat/completions', 'KEY')).toMatchObject({ ok: false, reason: expect.stringContaining('https') })
  const denied = async (): Promise<Response> => new Response('{}', { status: 401 })
  expect(await listModels('https://api.openai.com/v1/chat/completions', 'OPENAI_KEY', denied as typeof fetch, {})).toMatchObject({ ok: false, reason: expect.stringContaining('OPENAI_KEY is not set') })
  const odd = async (): Promise<Response> => new Response(JSON.stringify({ models: [] }), { status: 200 })
  expect(await listModels('https://x.example/v1/chat/completions', 'K', odd as typeof fetch, {})).toMatchObject({ ok: false, reason: expect.stringContaining('OpenAI format') })
})
it('retries a download that is cut off, and never calls it invalid JSON', async () => {
  const cut = (): Response => new Response(new ReadableStream({ start(c) { c.enqueue(new TextEncoder().encode('{"data":[')); c.error(new TypeError('terminated')) } }))
  let calls = 0
  const once = async (): Promise<Response> => ++calls === 1 ? cut() : new Response('{"data":[{"id":"a"}]}')
  expect(await listModels('https://x.example/v1', 'K', once as typeof fetch, {})).toMatchObject({ ok: true })
  expect(calls).toBe(2)
  const always = async (): Promise<Response> => cut()
  expect(await listModels('https://x.example/v1', 'K', always as typeof fetch, {})).toMatchObject({ ok: false, reason: 'The model list download was cut off by x.example: terminated' })
})
it('reports a stalled download as a timeout and a web page as a wrong endpoint', async () => {
  let calls = 0
  const stalled = async (): Promise<Response> => { calls++; return new Response(new ReadableStream({ start(c) { c.error(new DOMException('timed out', 'TimeoutError')) } })) }
  expect(await listModels('https://x.example/v1', 'K', stalled as typeof fetch, {})).toMatchObject({ ok: false, reason: expect.stringContaining('20 seconds') })
  expect(calls).toBe(1)
  const page = async (): Promise<Response> => new Response('<!doctype html><title>Hi</title>')
  expect(await listModels('https://x.example/v1', 'K', page as typeof fetch, {})).toMatchObject({ ok: false, reason: expect.stringContaining('web page') })
})
