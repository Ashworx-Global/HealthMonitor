import type { CompanionServer } from './companion/server'
import { stat } from 'node:fs/promises'
import { dirname } from 'node:path'
import type { ArchiveConfig, ArchiveState, HevySettings, ImportReport, MedicalReport, MonthlySummary } from '../shared/archive'
import { validateNutritionLibrary } from '../shared/nutrition'
import { dayFolder, listDays, loadArchive, readDay, readSummary, readTrack } from './archive/read'
import { loadConfig, saveConfig, detectGoogleDriveMounts } from './config'
import { adbStatus, pushApk, readApkVersion, type AdbStatus } from './companion/deploy'
import { deviceRoots, findGarminVolumes } from './device/watch'
import { generateInsights, importDevice, reprocessArchive } from './import/importer'
import { listModels } from './summary/models'
import { buildClaudeExtension } from './claude/extension'
import { mirrorArchive } from './backup'
import { importHevyCsvFile, syncHevy } from './hevy/import'
import { importMedicalReport, listMedicalReports, removeMedicalReport } from './medical/import'
import { markMonthStale, monthlySummary } from './summary/monthly'

/** Ask the user for a Hevy CSV export; returns its path, or null when cancelled. */
export type CsvPicker = () => Promise<string | null>
/** Build the Claude Desktop extension and hand it to Claude Desktop; `opened` is false when nothing on this computer opens it. */
export type ClaudeInstaller = () => Promise<{ path: string; opened: boolean }>
/** Ask the user for a medical report file (PDF/txt/md); returns its path, or null when cancelled. */
export type MedicalFilePicker = () => Promise<string | null>

export function validateDay(input: unknown): string {
  if (typeof input !== 'string') throw new Error('Invalid day')
  dayFolder('.', input)
  return input
}
function isAbs(path: string): boolean {
  return /^(?:[a-zA-Z]:[\\/]|\/|\\\\)/.test(path)
}
/** Check AI settings field by field so the user is told exactly what to fix. */
export function validateAiSettings(ai: Record<string, unknown>): { endpoint: string; model: string; keyRef: string } {
  let endpoint = typeof ai.endpoint === 'string' ? ai.endpoint.trim() : ''
  const model = typeof ai.model === 'string' ? ai.model.trim() : ''
  const keyRef = typeof ai.keyRef === 'string' ? ai.keyRef.trim() : ''
  let url: URL
  try { url = new URL(endpoint) } catch { throw new Error('AI endpoint must be a full URL, e.g. https://openrouter.ai/api/v1/chat/completions') }
  if (url.protocol !== 'https:') throw new Error('AI endpoint must start with https://')
  // People often paste the API base URL; the app needs the chat-completions endpoint.
  if (/\/v\d+\/?$/.test(url.pathname)) endpoint = `${endpoint.replace(/\/+$/, '')}/chat/completions`
  if (!model) throw new Error('AI model is required, e.g. openai/gpt-4o-mini on OpenRouter')
  if (/\s/.test(model) || (/openrouter\.ai$/i.test(url.hostname) && !model.includes('/'))) throw new Error(`"${model}" looks like a display name. Use the model ID shown under the name on the provider's model page, e.g. openai/gpt-4o-mini or vendor/model:free`)
  if (!keyRef) throw new Error('Enter the NAME of the environment variable that holds your API key, e.g. OPENROUTER_API_KEY')
  if (/^(sk-|sk_|AIza)/.test(keyRef) || keyRef.length > 40) throw new Error('That looks like an API key. Do not paste the key here: put it in an environment variable and enter only the variable name, e.g. OPENROUTER_API_KEY')
  if (!/^[A-Z_][A-Z_0-9]*$/.test(keyRef)) throw new Error('Key variable name may only use capital letters, digits and underscores, e.g. OPENROUTER_API_KEY')
  return { endpoint, model, keyRef }
}
/** Check Hevy settings: only the NAME of the API-key variable (never the key) and an absolute CSV folder. Empty fields switch that route off. */
export function validateHevySettings(hevy: Record<string, unknown>): HevySettings | undefined {
  if (!hevy || typeof hevy !== 'object' || Array.isArray(hevy) || Object.keys(hevy).some(k => !['keyRef', 'csvFolder'].includes(k))) throw new Error('Invalid Hevy settings')
  if (hevy.keyRef !== undefined && typeof hevy.keyRef !== 'string') throw new Error('Hevy key variable name must be text')
  if (hevy.csvFolder !== undefined && typeof hevy.csvFolder !== 'string') throw new Error('Hevy CSV folder must be text')
  const keyRef = (hevy.keyRef as string | undefined)?.trim() ?? ''
  const csvFolder = (hevy.csvFolder as string | undefined)?.trim() ?? ''
  if (keyRef) {
    // Hevy API keys are UUIDs; catch one pasted here by mistake.
    if (/[0-9a-f]{8}-[0-9a-f]{4}-/i.test(keyRef) || /^(sk-|sk_|AIza)/.test(keyRef) || keyRef.length > 40) throw new Error('That looks like an API key. Do not paste the key here: put it in an environment variable and enter only the variable name, e.g. HEVY_API_KEY')
    if (!/^[A-Z_][A-Z_0-9]*$/.test(keyRef)) throw new Error('Hevy key variable name may only use capital letters, digits and underscores, e.g. HEVY_API_KEY')
  }
  if (csvFolder && !isAbs(csvFolder)) throw new Error('Hevy CSV folder must be an absolute path')
  if (!keyRef && !csvFolder) return undefined
  return { keyRef: keyRef || undefined, csvFolder: csvFolder || undefined }
}
export function validateSettings(partial: unknown): Partial<ArchiveConfig> {
  if (!partial || typeof partial !== 'object' || Array.isArray(partial)) throw new Error('Invalid settings')
  const value = partial as Record<string, unknown>
  if (Object.keys(value).some(k => !['archiveRoot', 'timeZone', 'ai', 'googleBackup', 'sourceFolder', 'androidApkPath', 'hevy', 'nutrition'].includes(k))) throw new Error('Unknown setting')
  if ('archiveRoot' in value && (typeof value.archiveRoot !== 'string' || !isAbs(value.archiveRoot) || !value.archiveRoot.trim())) throw new Error('Archive path must be absolute')
  if ('sourceFolder' in value && value.sourceFolder !== undefined && value.sourceFolder !== '' && (typeof value.sourceFolder !== 'string' || !isAbs(value.sourceFolder) || !value.sourceFolder.trim())) throw new Error('Source folder must be absolute')
  if ('androidApkPath' in value && value.androidApkPath !== undefined && value.androidApkPath !== '' && (typeof value.androidApkPath !== 'string' || !isAbs(value.androidApkPath) || !/\.apk$/i.test(value.androidApkPath))) throw new Error('Android APK path must be an absolute path to a .apk file')
  if ('timeZone' in value) {
    if (typeof value.timeZone !== 'string') throw new Error('Invalid timezone')
    new Intl.DateTimeFormat('en-US', { timeZone: value.timeZone })
  }
  if ('ai' in value && value.ai !== undefined) {
    const ai = value.ai as Record<string, unknown>
    if (!ai || typeof ai !== 'object' || Object.keys(ai).some(k => !['endpoint', 'model', 'keyRef'].includes(k))) throw new Error('Invalid AI settings')
    value.ai = validateAiSettings(ai)
  }
  if ('hevy' in value && value.hevy !== undefined) value.hevy = validateHevySettings(value.hevy as Record<string, unknown>)
  if ('nutrition' in value && value.nutrition !== undefined) value.nutrition = validateNutritionLibrary(value.nutrition)
  if ('googleBackup' in value && value.googleBackup !== undefined) {
    const gb = value.googleBackup as ArchiveConfig['googleBackup']
    if (gb && typeof gb === 'object') {
      if ('enabled' in gb && gb.enabled) {
        if (gb.mode === 'mounted' && (typeof gb.root !== 'string' || !isAbs(gb.root))) throw new Error('Google Drive destination root must be an absolute path')
        if (gb.mode === 'api') {
          if (typeof gb.apiClientId !== 'string' || !gb.apiClientId.trim()) throw new Error('Google Drive API mode requires a client ID')
          if (typeof gb.apiSecretRef !== 'string' || !/^[A-Z_][A-Z_0-9]*$/.test(gb.apiSecretRef)) throw new Error('Google Drive API mode requires the name of an environment variable holding the client secret')
        }
      }
      if ('apiSecretRef' in gb && gb.apiSecretRef !== undefined && typeof gb.apiSecretRef === 'string' && !/^[A-Z_][A-Z_0-9]*$/.test(gb.apiSecretRef)) throw new Error('Invalid Google Drive API secret reference')
    }
  }
  return value as Partial<ArchiveConfig>
}

const isDir = (path: string): Promise<boolean> => stat(path).then(s => s.isDirectory()).catch(() => false)
/** ready: folder exists · not-created: will be created on first import · unreachable: its parent (e.g. an unmounted drive) is missing. */
export async function archiveState(root: string): Promise<ArchiveState> {
  if (await isDir(root)) return 'ready'
  return await isDir(dirname(root)) ? 'not-created' : 'unreachable'
}

export function validateMonth(input: unknown): string {
  if (typeof input !== 'string' || !/^\d{4}-\d{2}$/.test(input)) throw new Error('Invalid month')
  return input
}

export function createBridgeHandlers(userData: string, getWatchRoot: () => Promise<string | null>, getLastReport: () => ImportReport | null, setLastReport: (report: ImportReport) => void = () => {}, companion?: CompanionServer, pickCsv: CsvPicker = async () => null, getImporting: () => boolean = () => false, setImporting: (importing: boolean) => void = () => {}, installClaude: ClaudeInstaller = async () => { throw new Error('Claude Desktop setup is not available') }, pickMedicalFile: MedicalFilePicker = async () => null) {
  const phone = (): CompanionServer => { if (!companion) throw new Error('Phone companion is not available'); return companion }
  return {
    async companionStatus() { return phone().status() },
    async companionSetEnabled(enabled: unknown) { if (typeof enabled !== 'boolean') throw new Error('Invalid value'); return phone().setEnabled(enabled) },
    async companionStartPairing() { return phone().startPairing() },
    async companionCancelPairing() { phone().cancelPairing(); return phone().status() },
    async companionRemoveDevice(id: unknown) { if (typeof id !== 'string' || !/^[a-f0-9-]{36}$/.test(id)) throw new Error('Invalid device id'); return phone().removeDevice(id) },
    async companionAdbStatus(): Promise<AdbStatus> { return adbStatus() },
    /** The APK Settings is currently pointed at, whether or not it's been pushed yet, so the UI can show what it would push. */
    async companionApkInfo(): Promise<{ path: string | null; exists: boolean; versionCode?: number; versionName?: string }> {
      const apkPath = (await loadConfig(userData)).androidApkPath
      if (!apkPath) return { path: null, exists: false }
      const exists = await stat(apkPath).then(s => s.isFile()).catch(() => false)
      if (!exists) return { path: apkPath, exists: false }
      return { path: apkPath, exists: true, ...(await readApkVersion(apkPath) ?? {}) }
    },
    async companionPushUpdate() { return phone().pushUpdate() },
    async companionClearPushedUpdate() { return phone().clearPushedUpdate() },
    async companionPushApk(): Promise<{ serial: string; model?: string }> {
      const apkPath = (await loadConfig(userData)).androidApkPath
      if (!apkPath) throw new Error('Set the Android APK path in Settings first')
      const { adbPath, devices } = await adbStatus()
      if (!adbPath) throw new Error('adb was not found. Install Android platform-tools or set ANDROID_HOME.')
      const ready = devices.filter(d => d.state === 'device')
      if (ready.length === 0) throw new Error(devices.some(d => d.state === 'unauthorized') ? 'Unlock the phone and tap "Allow" on the USB debugging prompt, then try again.' : 'No phone is connected via USB.')
      if (ready.length > 1) throw new Error('More than one phone is connected over USB. Disconnect all but one and try again.')
      await pushApk(adbPath, ready[0].serial, apkPath)
      return ready[0]
    },
    async status() { const config = await loadConfig(userData); const state = await archiveState(config.archiveRoot); return { archiveRoot: config.archiveRoot, archiveAvailable: state === 'ready', archiveState: state, watchRoot: await getWatchRoot(), sourceFolder: config.sourceFolder ?? null, lastImport: getLastReport(), importing: getImporting(), cloudSyncConfirmed: false, googleBackup: config.googleBackup ?? null } },
    async importNow() {
      const config = await loadConfig(userData); const root = await getWatchRoot() ?? config.sourceFolder
      if (!root) throw new Error('Garmin watch not connected and no FIT source folder configured')
      setImporting(true)
      try { const report = await importDevice(root, config); setLastReport(report); return report }
      finally { setImporting(false) }
    },
    async generateInsights(day: unknown) { return generateInsights(await loadConfig(userData), validateDay(day)) },
    async listDays() { return listDays((await loadConfig(userData)).archiveRoot) },
    async loadArchive() { return loadArchive((await loadConfig(userData)).archiveRoot) },
    async listModels(endpoint: unknown, keyRef: unknown) { return listModels(typeof endpoint === 'string' ? endpoint : '', typeof keyRef === 'string' ? keyRef.trim() : '') },
    async installClaudeExtension() { return installClaude() },
    async reprocessArchive() { return reprocessArchive(await loadConfig(userData)) },
    async readDay(day: unknown) { return readDay((await loadConfig(userData)).archiveRoot, validateDay(day)) },
    async readTrack(day: unknown, activityId: unknown) { if (typeof activityId !== 'string') throw new Error('Invalid activity id'); return readTrack((await loadConfig(userData)).archiveRoot, validateDay(day), activityId) },
    async readSummary(day: unknown) { return readSummary((await loadConfig(userData)).archiveRoot, validateDay(day)) },
    async settings() { return loadConfig(userData) },
    async saveSettings(partial: unknown) { const current = await loadConfig(userData); await saveConfig(userData, { ...current, ...validateSettings(partial) }); return loadConfig(userData) },
    async syncHevy() { const config = await loadConfig(userData); if (!config.hevy?.keyRef && !config.hevy?.csvFolder) throw new Error('Hevy is not set up. Enter an API key variable name or a CSV folder in Settings → Hevy.'); return syncHevy(config) },
    /** The path comes from the main-process file dialog, never from the renderer. */
    async importHevyCsv() { const path = await pickCsv(); if (!path) return null; return importHevyCsvFile(await loadConfig(userData), path) },
    async detectGoogleDrive() { return { mounts: await detectGoogleDriveMounts() } },
    async mirrorToGoogle() { const report = await mirrorArchive(await loadConfig(userData)); return { ...report, googleBackupMode: (await loadConfig(userData)).googleBackup?.mode ?? 'mounted' } },
    /** The path comes from the main-process file dialog, never from the renderer. */
    async importMedicalReport(): Promise<MedicalReport | null> {
      const path = await pickMedicalFile()
      if (!path) return null
      const config = await loadConfig(userData)
      const report = await importMedicalReport(config, path)
      await markMonthStale(config, report.reportDate ?? report.uploadedAt.slice(0, 10))
      return report
    },
    async listMedicalReports() { return listMedicalReports((await loadConfig(userData)).archiveRoot) },
    async removeMedicalReport(id: unknown) { if (typeof id !== 'string') throw new Error('Invalid report id'); return removeMedicalReport(await loadConfig(userData), id) },
    async monthlySummary(month: unknown): Promise<MonthlySummary | { ok: false; reason: string; skipped?: boolean }> { return monthlySummary(await loadConfig(userData), validateMonth(month)) },
    async regenerateMonthlySummary(month: unknown): Promise<MonthlySummary | { ok: false; reason: string; skipped?: boolean }> { return monthlySummary(await loadConfig(userData), validateMonth(month), true) },
  }
}

export async function registerIpc(userData: string, getReport: () => ImportReport | null, setReport: (report: ImportReport) => void, companion?: CompanionServer, getImporting: () => boolean = () => false, setImporting: (importing: boolean) => void = () => {}): Promise<void> {
  const { ipcMain } = await import('electron')
  const getRoot = async (): Promise<string | null> => (await findGarminVolumes(await deviceRoots()))[0] ?? null
  const pickCsv: CsvPicker = async () => {
    const { dialog } = await import('electron')
    const result = await dialog.showOpenDialog({ title: 'Choose a Hevy workout export', properties: ['openFile'], filters: [{ name: 'Hevy CSV export', extensions: ['csv'] }] })
    return result.canceled ? null : result.filePaths[0] ?? null
  }
  const installClaude: ClaudeInstaller = async () => {
    const { app, shell } = await import('electron')
    const path = await buildClaudeExtension(userData, app.getVersion())
    // On Linux this can wait for the launched program to exit, so stop waiting once an outright failure would have shown.
    const opened = await Promise.race([shell.openPath(path).then(error => error === ''), new Promise<boolean>(resolve => setTimeout(() => resolve(true), 3000))])
    if (!opened) shell.showItemInFolder(path)
    return { path, opened }
  }
  const pickMedicalFile: MedicalFilePicker = async () => {
    const { dialog } = await import('electron')
    const result = await dialog.showOpenDialog({ title: 'Choose a medical report', properties: ['openFile'], filters: [{ name: 'Medical report', extensions: ['pdf', 'txt', 'md'] }] })
    return result.canceled ? null : result.filePaths[0] ?? null
  }
  const handlers = createBridgeHandlers(userData, getRoot, getReport, setReport, companion, pickCsv, getImporting, setImporting, installClaude, pickMedicalFile)
  for (const [name, handler] of Object.entries(handlers)) ipcMain.handle(`garmin:${name}`, (_event, ...args: unknown[]) => (handler as (...args: unknown[]) => unknown)(...args))
}
