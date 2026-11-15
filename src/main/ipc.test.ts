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
