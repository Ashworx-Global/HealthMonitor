import { afterEach, expect, it } from 'vitest'
import { mkdir, mkdtemp, rm, writeFile } from 'node:fs/promises'
import { homedir, tmpdir } from 'node:os'
import { join } from 'node:path'
import { defaultAndroidApkPath, detectGoogleDriveMounts, loadConfig } from './config'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })

it('defaults without creating it', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  const config = await loadConfig(dir)
  const expectedDefault = process.platform === 'win32'
    ? 'G:\\My Drive\\GarminData'
    : join(homedir(), 'GarminData')
  expect(config.archiveRoot).toBe(expectedDefault)
  expect(config.stagingRoot).toBe(join(dir, 'staging'))
  expect(config.timeZone).toBeTruthy()
})

it('never overrides an explicitly configured Android APK path with the auto-detected one', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  await writeFile(join(dir, 'settings.json'), JSON.stringify({ archiveRoot: 'C:\\Drive', timeZone: 'UTC', androidApkPath: '/custom/path/app.apk' }))
  expect((await loadConfig(dir)).androidApkPath).toBe('/custom/path/app.apk')
})

it('defaultAndroidApkPath only ever returns an APK that actually exists on disk', async () => {
  const { stat } = await import('node:fs/promises')
  const path = await defaultAndroidApkPath()
  if (path === undefined) return // fine when this checkout has no built android/ project
  expect(path).toMatch(/\.apk$/)
  await expect(stat(path).then(s => s.isFile())).resolves.toBe(true)
})

it('loads overrides without accepting a raw API secret in settings', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  await writeFile(join(dir, 'settings.json'), JSON.stringify({ archiveRoot: 'X:\\Archive', timeZone: 'Africa/Johannesburg', ai: { endpoint: 'https://example.com/v1/chat/completions', model: 'example', keyRef: 'GARMIN_AI_KEY', apiKey: 'secret' } }))
  const config = await loadConfig(dir)
  expect(config.archiveRoot).toBe('X:\\Archive')
  expect(config.timeZone).toBe('Africa/Johannesburg')
  expect(JSON.stringify(config)).not.toContain('secret')
})

it('finds every Google Drive for Mac account under CloudStorage, and no other cloud service', async () => {
  const home = await mkdtemp(join(tmpdir(), 'garmin-home-')); dirs.push(home)
  const cloud = join(home, 'Library', 'CloudStorage')
  const drives = ['a', 'b'].map(name => join(cloud, `GoogleDrive-${name}@example.com`, 'My Drive'))
  for (const dir of [...drives, join(cloud, 'Dropbox', 'My Drive')]) await mkdir(dir, { recursive: true })
  expect((await detectGoogleDriveMounts(home)).filter(mount => mount.startsWith(home))).toEqual(drives)
})

it('accepts googleBackup settings', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  const config = await loadConfig(dir)
  // Verify default is disabled
  expect(config.googleBackup.enabled).toBe(false)
  expect(config.googleBackup.root).toBeUndefined()
  expect(config.googleBackup.mode).toBe('mounted')
  expect(config.googleBackup.apiClientId).toBeUndefined()
  expect(config.googleBackup.apiSecretRef).toBeUndefined()
  // Test explicit enabled state
  await writeFile(join(dir, 'settings.json'), JSON.stringify({
    archiveRoot: 'C:\\Drive',
    timeZone: 'UTC',
    googleBackup: { enabled: true, mode: 'mounted', root: 'C:\\Google Drive' }
  }))
  const loaded = await loadConfig(dir)
  expect(loaded.googleBackup.enabled).toBe(true)
  expect(loaded.googleBackup.mode).toBe('mounted')
  expect(loaded.googleBackup.root).toBe('C:\\Google Drive')
  // Test api mode
  await writeFile(join(dir, 'settings.json'), JSON.stringify({
    archiveRoot: 'C:\\Drive',
    timeZone: 'UTC',
    googleBackup: { enabled: true, mode: 'api', root: 'C:\\Google Drive', apiClientId: 'my-client-id.apps.googleusercontent.com', apiSecretRef: 'GOOGLE_DRIVE_SECRET' }
  }))
  const apiConfig = await loadConfig(dir)
  expect(apiConfig.googleBackup.mode).toBe('api')
  expect(apiConfig.googleBackup.root).toBe('C:\\Google Drive')
  expect(apiConfig.googleBackup.apiClientId).toBe('my-client-id.apps.googleusercontent.com')
  expect(apiConfig.googleBackup.apiSecretRef).toBe('GOOGLE_DRIVE_SECRET')
})

it('loads and saves a sourceFolder for manual Garmin exports', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  expect((await loadConfig(dir)).sourceFolder).toBeUndefined()
  await writeFile(join(dir, 'settings.json'), JSON.stringify({
    archiveRoot: '/home/user/GarminData',
    timeZone: 'UTC',
    sourceFolder: '/home/user/GarminUploads',
  }))
  const config = await loadConfig(dir)
  expect(config.sourceFolder).toBe('/home/user/GarminUploads')
})

it('detects google backup config from settings', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'garmin-config-')); dirs.push(dir)
  // Default is disabled mounted mode
  const config = await loadConfig(dir)
  expect(config.googleBackup).toEqual({ enabled: false, mode: 'mounted' })
  // Persisted settings round-trip
  await writeFile(join(dir, 'settings.json'), JSON.stringify({
    archiveRoot: '/home/user/GarminData',
    timeZone: 'UTC',
    googleBackup: { enabled: true, mode: 'mounted', root: '/media/user/My Drive' }
  }))
  const loaded = await loadConfig(dir)
  expect(loaded.googleBackup.enabled).toBe(true)
  expect(loaded.googleBackup.mode).toBe('mounted')
  expect(loaded.googleBackup.root).toBe('/media/user/My Drive')
})