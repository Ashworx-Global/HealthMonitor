import { afterEach, describe, expect, test } from 'vitest'
import { explainAdbFailure, fingerprintApk, readApkVersion } from './deploy'

describe('fingerprintApk', () => {
  const dirs: string[] = []
  afterEach(async () => { const { rm } = await import('node:fs/promises'); for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
  test('hashes the file content and reports its size', async () => {
    const { mkdtemp, writeFile } = await import('node:fs/promises')
    const { tmpdir } = await import('node:os')
    const { join } = await import('node:path')
    const dir = await mkdtemp(join(tmpdir(), 'garmin-apk-')); dirs.push(dir)
    const apk = join(dir, 'app.apk')
    await writeFile(apk, 'fake apk bytes')
    const result = await fingerprintApk(apk)
    expect(result.size).toBe('fake apk bytes'.length)
    expect(result.sha256).toMatch(/^[a-f0-9]{64}$/)
    await writeFile(apk, 'fake apk bytes')
    expect((await fingerprintApk(apk)).sha256).toBe(result.sha256)
  })
  test('rejects a missing file', async () => {
    await expect(fingerprintApk('/does/not/exist.apk')).rejects.toThrow()
  })
})

describe('readApkVersion', () => {
  const dirs: string[] = []
  afterEach(async () => { const { rm } = await import('node:fs/promises'); for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })
  test('reads the version Gradle recorded alongside the APK', async () => {
    const { mkdtemp, writeFile } = await import('node:fs/promises')
    const { tmpdir } = await import('node:os')
    const { join } = await import('node:path')
    const dir = await mkdtemp(join(tmpdir(), 'garmin-apk-')); dirs.push(dir)
    const apk = join(dir, 'app-release.apk')
    await writeFile(apk, 'fake apk bytes')
    await writeFile(join(dir, 'output-metadata.json'), JSON.stringify({ elements: [{ outputFile: 'app-release.apk', versionCode: 42, versionName: '0.1.0+42.abc1234' }] }))
    expect(await readApkVersion(apk)).toEqual({ versionCode: 42, versionName: '0.1.0+42.abc1234' })
  })
  test('returns null when there is no metadata file, e.g. a manually supplied APK', async () => {
    expect(await readApkVersion('/does/not/exist.apk')).toBeNull()
  })
})

describe('explainAdbFailure', () => {
  test('tells the user to approve the USB debugging prompt', () => {
    expect(explainAdbFailure(new Error('Error: device unauthorized.'))).toMatch(/approve|Allow/)
  })
  test('tells the user no phone is connected', () => {
    expect(explainAdbFailure(new Error('error: no devices/emulators found'))).toMatch(/No phone is connected/)
  })
  test('explains a version/signature mismatch', () => {
    expect(explainAdbFailure(new Error('Failure [INSTALL_FAILED_VERSION_DOWNGRADE]'))).toMatch(/Uninstall the app/)
  })
  test('falls back to the raw adb message otherwise', () => {
    expect(explainAdbFailure(new Error('something odd'))).toContain('something odd')
  })
})
