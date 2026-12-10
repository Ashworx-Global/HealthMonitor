import { expect, it } from 'vitest'
import { validateDay, validateSettings } from './ipc'
it('rejects path traversal and invalid setting paths', () => {
  expect(() => validateDay('../../private')).toThrow()
  expect(() => validateSettings({ archiveRoot: '' })).toThrow()
  expect(() => validateSettings({ ai: { endpoint: 'file:///secret', model: 'x', keyRef: 'KEY' } })).toThrow()
  expect(() => validateSettings({ sourceFolder: 'relative/path' })).toThrow()
  expect(() => validateSettings({ googleBackup: { enabled: true, mode: 'api' } })).toThrow()
  expect(() => validateSettings({ googleBackup: { enabled: true, mode: 'api', apiClientId: 'id', apiSecretRef: 'lower-case' } })).toThrow()
})
it('permits a day, configured mount folder, source folder and API-mode credentials', () => {
  expect(validateDay('2026-11-07')).toBe('2026-11-07')
  expect(validateSettings({ archiveRoot: 'G:\\My Drive\\GarminData' }).archiveRoot).toBe('G:\\My Drive\\GarminData')
  expect(validateSettings({ sourceFolder: '/home/user/garmin-exports' }).sourceFolder).toBe('/home/user/garmin-exports')
  expect(validateSettings({ sourceFolder: '' }).sourceFolder).toBe('')
  const api = validateSettings({ googleBackup: { enabled: true, mode: 'api', apiClientId: 'x.apps.googleusercontent.com', apiSecretRef: 'GDRIVE_SECRET' } })
  expect(api.googleBackup?.apiSecretRef).toBe('GDRIVE_SECRET')
})
it('distinguishes an archive that is ready, not yet created, or on a missing drive', async () => {
  const { mkdtemp, mkdir, rm } = await import('node:fs/promises')
  const { tmpdir } = await import('node:os')
  const { join } = await import('node:path')
  const { archiveState } = await import('./ipc')
  const root = await mkdtemp(join(tmpdir(), 'garmin-state-'))
  try {
    expect(await archiveState(join(root, 'GarminData'))).toBe('not-created')
    expect(await archiveState(join(root, 'unmounted-drive', 'GarminData'))).toBe('unreachable')
    await mkdir(join(root, 'GarminData'))
    expect(await archiveState(join(root, 'GarminData'))).toBe('ready')
  } finally { await rm(root, { recursive: true, force: true }) }
})
it('explains exactly which AI setting is wrong and accepts the base API URL', async () => {
  const { validateAiSettings } = await import('./ipc')
  const ok = { endpoint: 'https://openrouter.ai/api/v1/chat/completions', model: 'openai/gpt-4o-mini', keyRef: 'OPENROUTER_API_KEY' }
  expect(validateAiSettings(ok)).toEqual(ok)
  expect(validateAiSettings({ ...ok, endpoint: 'https://openrouter.ai/api/v1/' }).endpoint).toBe('https://openrouter.ai/api/v1/chat/completions')
  expect(() => validateAiSettings({ ...ok, endpoint: 'openrouter.ai' })).toThrow(/full URL/)
  expect(() => validateAiSettings({ ...ok, endpoint: 'http://openrouter.ai/api/v1/chat/completions' })).toThrow(/https/)
  expect(() => validateAiSettings({ ...ok, model: ' ' })).toThrow(/model is required/)
  expect(() => validateAiSettings({ ...ok, keyRef: 'sk-or-v1-abcdef' })).toThrow(/looks like an API key/)
  expect(() => validateAiSettings({ ...ok, keyRef: 'openrouter_key' })).toThrow(/capital letters/)
  expect(() => validateAiSettings({ ...ok, keyRef: '' })).toThrow(/NAME of the environment variable/)
  const saved = validateSettings({ ai: { ...ok, endpoint: ' https://openrouter.ai/api/v1 ' } })
  expect(saved.ai?.endpoint).toBe('https://openrouter.ai/api/v1/chat/completions')
})
it('rejects a model display name in place of a model ID', async () => {
  const { validateAiSettings } = await import('./ipc')
  const base = { endpoint: 'https://openrouter.ai/api/v1/chat/completions', keyRef: 'OPENROUTER_API' }
  expect(() => validateAiSettings({ ...base, model: 'NVIDIA: Nemotron 3 Ultra (free)' })).toThrow(/display name/)
  expect(() => validateAiSettings({ ...base, model: 'gpt4' })).toThrow(/display name/)
  expect(validateAiSettings({ ...base, model: 'vendor/model:free' }).model).toBe('vendor/model:free')
  expect(validateAiSettings({ endpoint: 'https://api.openai.com/v1/chat/completions', keyRef: 'OPENAI_KEY', model: 'gpt-4o-mini' }).model).toBe('gpt-4o-mini')
})
