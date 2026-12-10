import { stat } from 'node:fs/promises'
import type { ArchiveConfig, ImportReport } from '../shared/archive'
import { dayFolder, listDays, readDay, readSummary } from './archive/read'
import { loadConfig, saveConfig, detectGoogleDriveMounts } from './config'
import { deviceRoots, findGarminVolumes } from './device/watch'
import { generateInsights, importDevice } from './import/importer'
import { mirrorArchive } from './backup'

export function validateDay(input: unknown): string {
  if (typeof input !== 'string') throw new Error('Invalid day')
  dayFolder('.', input)
  return input
}
function isAbs(path: string): boolean {
  return /^(?:[a-zA-Z]:[\\/]|\/|\\\\)/.test(path)
}
export function validateSettings(partial: unknown): Partial<ArchiveConfig> {
  if (!partial || typeof partial !== 'object' || Array.isArray(partial)) throw new Error('Invalid settings')
  const value = partial as Record<string, unknown>
  if (Object.keys(value).some(k => !['archiveRoot', 'timeZone', 'ai', 'googleBackup', 'sourceFolder'].includes(k))) throw new Error('Unknown setting')
  if ('archiveRoot' in value && (typeof value.archiveRoot !== 'string' || !isAbs(value.archiveRoot) || !value.archiveRoot.trim())) throw new Error('Archive path must be absolute')
  if ('sourceFolder' in value && value.sourceFolder !== undefined && value.sourceFolder !== '' && (typeof value.sourceFolder !== 'string' || !isAbs(value.sourceFolder) || !value.sourceFolder.trim())) throw new Error('Source folder must be absolute')
  if ('timeZone' in value) {
    if (typeof value.timeZone !== 'string') throw new Error('Invalid timezone')
    new Intl.DateTimeFormat('en-US', { timeZone: value.timeZone })
  }
  if ('ai' in value && value.ai !== undefined) {
    const ai = value.ai as Record<string, unknown>
    if (!ai || Object.keys(ai).some(k => !['endpoint', 'model', 'keyRef'].includes(k))) throw new Error('Invalid AI settings')
    if (typeof ai.endpoint !== 'string' || !/^https:\/\//i.test(ai.endpoint) || typeof ai.model !== 'string' || !ai.model.trim() || typeof ai.keyRef !== 'string' || !/^[A-Z_][A-Z_0-9]*$/.test(ai.keyRef)) throw new Error('Invalid AI settings')
  }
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

export function createBridgeHandlers(userData: string, getWatchRoot: () => Promise<string | null>, getLastReport: () => ImportReport | null, setLastReport: (report: ImportReport) => void = () => {}) {
  return {
    async status() { const config = await loadConfig(userData); return { archiveRoot: config.archiveRoot, archiveAvailable: await stat(config.archiveRoot).then(s => s.isDirectory()).catch(() => false), watchRoot: await getWatchRoot(), sourceFolder: config.sourceFolder ?? null, lastImport: getLastReport(), cloudSyncConfirmed: false, googleBackup: config.googleBackup ?? null } },
    async importNow() { const config = await loadConfig(userData); const root = await getWatchRoot() ?? config.sourceFolder; if (!root) throw new Error('Garmin watch not connected and no FIT source folder configured'); const report = await importDevice(root, config); setLastReport(report); return report },
    async generateInsights(day: unknown) { return generateInsights(await loadConfig(userData), validateDay(day)) },
    async listDays() { return listDays((await loadConfig(userData)).archiveRoot) },
    async readDay(day: unknown) { return readDay((await loadConfig(userData)).archiveRoot, validateDay(day)) },
    async readSummary(day: unknown) { return readSummary((await loadConfig(userData)).archiveRoot, validateDay(day)) },
    async settings() { return loadConfig(userData) },
    async saveSettings(partial: unknown) { const current = await loadConfig(userData); await saveConfig(userData, { ...current, ...validateSettings(partial) }); return loadConfig(userData) },
    async detectGoogleDrive() { return { mounts: await detectGoogleDriveMounts() } },
    async mirrorToGoogle() { const report = await mirrorArchive(await loadConfig(userData)); return { ...report, googleBackupMode: (await loadConfig(userData)).googleBackup?.mode ?? 'mounted' } },
  }
}

export async function registerIpc(userData: string, getReport: () => ImportReport | null, setReport: (report: ImportReport) => void): Promise<void> {
  const { ipcMain } = await import('electron')
  const getRoot = async (): Promise<string | null> => (await findGarminVolumes(await deviceRoots()))[0] ?? null
  const handlers = createBridgeHandlers(userData, getRoot, getReport, setReport)
  for (const [name, handler] of Object.entries(handlers)) ipcMain.handle(`garmin:${name}`, (_event, ...args: unknown[]) => (handler as (...args: unknown[]) => unknown)(...args))
}
