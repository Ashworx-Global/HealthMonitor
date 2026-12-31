import { readFile, readdir, writeFile, stat } from 'node:fs/promises'
import { join } from 'node:path'
import { homedir, userInfo } from 'node:os'
import type { ArchiveConfig } from '../shared/archive'
import { validateNutritionLibrary } from '../shared/nutrition'

/**
 * Where `npm run build` (scripts/build-android.ts) leaves the companion app's APKs when run from this
 * source checkout — release preferred (it's the one meant to be pushed), falling back to debug. Only
 * applies when the setting is empty, so a path the user set explicitly is never second-guessed, and in a
 * packaged build (no android/ folder alongside it) this correctly finds nothing and leaves it to the user.
 */
export async function defaultAndroidApkPath(): Promise<string | undefined> {
  for (const variant of ['release', 'debug']) {
    const candidate = join(__dirname, '..', '..', 'android', 'app', 'build', 'outputs', 'apk', variant, `app-${variant}.apk`)
    if (await stat(candidate).then(s => s.isFile()).catch(() => false)) return candidate
  }
  return undefined
}

function googleDriveCandidates(home: string): string[] {
  if (process.platform === 'win32') {
    const user = userInfo().username
    return [
      'G:\\My Drive',
      'G:\\Google Drive',
      `C:\\Users\\${user}\\My Drive`,
      `C:\\Users\\${user}\\Google Drive`,
    ]
  }
  const candidates = [
    '/Volumes/My Drive',
    '/Volumes/GoogleDrive',
    '/Volumes/Google Drive',
    join(home, 'My Drive'),
    join(home, 'Google Drive'),
    join(home, 'GoogleDrive'),
  ]
  if (process.platform === 'linux') {
    const user = process.env.USER || process.env.SUDO_USER || userInfo().username
    candidates.push(
      `/media/${user}/My Drive`,
      `/media/${user}/GoogleDrive`,
      `/media/${user}/Google Drive`,
      `/run/media/${user}/My Drive`,
      `/run/media/${user}/GoogleDrive`,
      `/run/media/${user}/Google Drive`,
      '/mnt/My Drive',
      '/mnt/GoogleDrive',
      '/mnt/Google Drive',
    )
  }
  return candidates
}

/** Drive for Mac keeps each signed-in account at ~/Library/CloudStorage/GoogleDrive-<account>/My Drive. */
async function macCloudStorageMounts(home: string): Promise<string[]> {
  const root = join(home, 'Library', 'CloudStorage')
  const names = await readdir(root).catch(() => [] as string[])
  return names.filter(name => name.startsWith('GoogleDrive-')).sort().map(name => join(root, name, 'My Drive'))
}

/** Return the Google Drive mount points that currently exist on this machine. */
export async function detectGoogleDriveMounts(home = homedir()): Promise<string[]> {
  const seen = new Set<string>()
  for (const candidate of [...await macCloudStorageMounts(home), ...googleDriveCandidates(home)]) {
    if (seen.has(candidate)) continue
    if (await stat(candidate).then(s => s.isDirectory()).catch(() => false)) seen.add(candidate)
  }
  return [...seen]
}

export async function loadConfig(userData: string): Promise<ArchiveConfig> {
  let settings: Record<string, unknown> = {}
  try { settings = JSON.parse(await readFile(join(userData, 'settings.json'), 'utf8')) }
  catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
  const ai = settings.ai && typeof settings.ai === 'object' ? settings.ai as Record<string, unknown> : undefined
  const g = settings.googleBackup && typeof settings.googleBackup === 'object' ? settings.googleBackup as Record<string, unknown> : undefined
  const config: ArchiveConfig = {
    archiveRoot: typeof settings.archiveRoot === 'string' ? settings.archiveRoot : defaultArchiveRoot(),
    stagingRoot: join(userData, 'staging'),
    timeZone: typeof settings.timeZone === 'string' ? settings.timeZone : Intl.DateTimeFormat().resolvedOptions().timeZone,
    sourceFolder: typeof settings.sourceFolder === 'string' && settings.sourceFolder.trim() ? settings.sourceFolder.trim() : undefined,
    androidApkPath: typeof settings.androidApkPath === 'string' && settings.androidApkPath.trim() ? settings.androidApkPath.trim() : await defaultAndroidApkPath(),
    googleBackup: {
      enabled: g?.enabled === true,
      mode: g?.mode === 'api' ? 'api' : 'mounted',
      root: typeof g?.root === 'string' && g.root.trim() ? g.root.trim() : undefined,
      apiClientId: typeof g?.apiClientId === 'string' && g.apiClientId.trim() ? g.apiClientId.trim() : undefined,
      apiSecretRef: typeof g?.apiSecretRef === 'string' && g.apiSecretRef.trim() ? g.apiSecretRef.trim() : undefined,
    },
  }
  const hevy = settings.hevy && typeof settings.hevy === 'object' ? settings.hevy as Record<string, unknown> : undefined
  const hevyKeyRef = typeof hevy?.keyRef === 'string' && hevy.keyRef.trim() ? hevy.keyRef.trim() : undefined
  const hevyCsvFolder = typeof hevy?.csvFolder === 'string' && hevy.csvFolder.trim() ? hevy.csvFolder.trim() : undefined
  if (hevyKeyRef || hevyCsvFolder) config.hevy = { keyRef: hevyKeyRef, csvFolder: hevyCsvFolder }
  if (settings.nutrition && typeof settings.nutrition === 'object') {
    const lib = validateNutritionLibrary(settings.nutrition)
    if (lib.presets.length || lib.mealTemplates.length) config.nutrition = lib
  }
  if (ai && typeof ai.endpoint === 'string' && typeof ai.model === 'string' && typeof ai.keyRef === 'string')
    config.ai = { endpoint: ai.endpoint, model: ai.model, keyRef: ai.keyRef }
  return config
}

function defaultArchiveRoot(): string {
  if (process.platform === 'win32') return 'G:\\My Drive\\GarminData'
  const home = homedir()
  return join(home, 'GarminData')
}

export async function saveConfig(userData: string, config: ArchiveConfig): Promise<void> {
  const { archiveRoot, timeZone, ai, googleBackup, sourceFolder, androidApkPath, hevy, nutrition } = config
  const payload = {
    archiveRoot, timeZone, ai, sourceFolder, androidApkPath,
    hevy: hevy && (hevy.keyRef || hevy.csvFolder) ? { keyRef: hevy.keyRef, csvFolder: hevy.csvFolder } : undefined,
    googleBackup: googleBackup ? { enabled: googleBackup.enabled, mode: googleBackup.mode, root: googleBackup.root, apiClientId: googleBackup.apiClientId, apiSecretRef: googleBackup.apiSecretRef } : undefined,
    nutrition: nutrition && (nutrition.presets.length || nutrition.mealTemplates.length) ? nutrition : undefined,
  }
  await writeFile(join(userData, 'settings.json'), JSON.stringify(payload, null, 2))
}