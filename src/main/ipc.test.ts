import { afterEach, expect, it } from 'vitest'
import { validateDay, validateSettings } from './ipc'

const dirs: string[] = []
afterEach(async () => { const { rm } = await import('node:fs/promises'); for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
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
it('validates Hevy settings: rejects a pasted key or relative CSV folder, accepts a variable name and absolute folder', async () => {
  const { validateHevySettings } = await import('./ipc')
  expect(validateHevySettings({ keyRef: 'HEVY_API_KEY' })).toEqual({ keyRef: 'HEVY_API_KEY', csvFolder: undefined })
  expect(validateHevySettings({ csvFolder: '/home/user/HevyExports' })).toEqual({ keyRef: undefined, csvFolder: '/home/user/HevyExports' })
  expect(validateHevySettings({})).toBeUndefined()
  expect(validateHevySettings({ keyRef: '' })).toBeUndefined()
  expect(() => validateHevySettings({ keyRef: 'abcdef12-3456-7890-abcd-ef1234567890' })).toThrow(/looks like an API key/)
  expect(() => validateHevySettings({ keyRef: 'hevy_api_key' })).toThrow(/capital letters/)
  expect(() => validateHevySettings({ csvFolder: 'relative/folder' })).toThrow(/absolute path/)
  expect(() => validateHevySettings({ bogus: 'x' } as never)).toThrow(/Invalid Hevy settings/)
  expect(validateSettings({ hevy: { keyRef: 'HEVY_API_KEY' } }).hevy).toEqual({ keyRef: 'HEVY_API_KEY', csvFolder: undefined })
})
it('rejects a model display name in place of a model ID', async () => {
  const { validateAiSettings } = await import('./ipc')
  const base = { endpoint: 'https://openrouter.ai/api/v1/chat/completions', keyRef: 'OPENROUTER_API' }
  expect(() => validateAiSettings({ ...base, model: 'NVIDIA: Nemotron 3 Ultra (free)' })).toThrow(/display name/)
  expect(() => validateAiSettings({ ...base, model: 'gpt4' })).toThrow(/display name/)
  expect(validateAiSettings({ ...base, model: 'vendor/model:free' }).model).toBe('vendor/model:free')
  expect(validateAiSettings({ endpoint: 'https://api.openai.com/v1/chat/completions', keyRef: 'OPENAI_KEY', model: 'gpt-4o-mini' }).model).toBe('gpt-4o-mini')
})
it('reports an import in progress while importNow runs, so the desktop app can show a loading indicator', async () => {
  const { mkdtemp, mkdir, writeFile } = await import('node:fs/promises')
  const { tmpdir } = await import('node:os')
  const { join } = await import('node:path')
  const { createBridgeHandlers } = await import('./ipc')
  const dir = await mkdtemp(join(tmpdir(), 'garmin-importing-')); dirs.push(dir)
  const device = join(dir, 'device'); await mkdir(device, { recursive: true })
  await writeFile(join(dir, 'settings.json'), JSON.stringify({ archiveRoot: join(dir, 'archive'), sourceFolder: device, timeZone: 'Africa/Johannesburg' }))
  let importing = false
  const seen: boolean[] = []
  const handlers = createBridgeHandlers(dir, async () => null, () => null, () => {}, undefined, async () => null, () => importing, value => { importing = value; seen.push(value) })
  expect((await handlers.status()).importing).toBe(false)
  await handlers.importNow()
  expect(seen).toEqual([true, false])
  expect((await handlers.status()).importing).toBe(false)
})
