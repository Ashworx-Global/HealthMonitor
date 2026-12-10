import { expect, it, vi } from 'vitest'
import { fetchAllWorkouts, fetchWorkoutEvents, HevyApiError, HEVY_API_BASE } from './api'

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
}

function workout(id: string, start: string): unknown {
  return { id, title: `Workout ${id}`, start_time: start, end_time: start, exercises: [] }
}

it('sends the api-key header and paginates until page_count is reached', async () => {
  const calls: string[] = []
  const http = vi.fn(async (url: string | URL, init?: RequestInit) => {
    calls.push(String(url))
    expect((init?.headers as Record<string, string>)['api-key']).toBe('test-key')
    const page = Number(new URL(String(url)).searchParams.get('page'))
    return jsonResponse({ page, page_count: 2, workouts: [workout(`w${page}`, '2026-01-01T00:00:00Z')] })
  })
  const workouts = await fetchAllWorkouts('test-key', http as unknown as typeof fetch)
  expect(workouts).toHaveLength(2)
  expect(workouts.map(w => w.id)).toEqual(['w1', 'w2'])
  expect(calls[0]).toContain(`${HEVY_API_BASE}/workouts?page=1&pageSize=10`)
  expect(calls[1]).toContain('page=2')
})

it('stops pagination once a short final page is returned', async () => {
  const http = vi.fn(async () => jsonResponse({ page: 1, page_count: 1, workouts: [workout('only', '2026-01-01T00:00:00Z')] }))
  const workouts = await fetchAllWorkouts('k', http as unknown as typeof fetch)
  expect(workouts).toHaveLength(1)
  expect(http).toHaveBeenCalledTimes(1)
})

it('surfaces a helpful message on 401/403 without leaking the key', async () => {
  const http = vi.fn(async () => jsonResponse({ error: 'bad key' }, 401))
  await expect(fetchAllWorkouts('secret-key-value', http as unknown as typeof fetch)).rejects.toSatisfy((error: unknown) => {
    expect(error).toBeInstanceOf(HevyApiError)
    expect((error as Error).message).not.toContain('secret-key-value')
    expect((error as Error).message).toMatch(/Hevy Pro|API key/i)
    return true
  })
})

it('rejects a workout missing required fields', async () => {
  const http = vi.fn(async () => jsonResponse({ page: 1, page_count: 1, workouts: [{ id: 'x' }] }))
  await expect(fetchAllWorkouts('k', http as unknown as typeof fetch)).rejects.toThrow(/exercises/)
})

it('parses incremental sync events, splitting updated and deleted', async () => {
  const http = vi.fn(async (url: string | URL) => {
    expect(String(url)).toContain('since=2026-01-01')
    return jsonResponse({ page: 1, page_count: 1, events: [{ type: 'updated', workout: workout('u1', '2026-01-02T00:00:00Z') }, { type: 'deleted', id: 'd1', deleted_at: '2026-01-02T00:00:00Z' }] })
  })
  const events = await fetchWorkoutEvents('k', '2026-01-01T00:00:00Z', http as unknown as typeof fetch)
  expect(events).toEqual([
    { type: 'updated', workout: expect.objectContaining({ id: 'u1' }) },
    { type: 'deleted', id: 'd1', deleted_at: '2026-01-02T00:00:00Z' },
  ])
})

it('treats a 404 on a later page as end of data', async () => {
  const http = vi.fn(async (url: string | URL) => {
    const page = Number(new URL(String(url)).searchParams.get('page'))
    if (page > 1) return new Response('', { status: 404 })
    return jsonResponse({ page: 1, page_count: 5, workouts: [workout('w1', '2026-01-01T00:00:00Z')] })
  })
  const workouts = await fetchAllWorkouts('k', http as unknown as typeof fetch)
  expect(workouts).toHaveLength(1)
})

it('rejects an invalid since cursor without making a request', async () => {
  const http = vi.fn()
  await expect(fetchWorkoutEvents('k', 'not-a-date', http as unknown as typeof fetch)).rejects.toThrow(/Invalid sync cursor/)
  expect(http).not.toHaveBeenCalled()
})
