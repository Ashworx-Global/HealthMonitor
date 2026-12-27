import type { CompanionStatus } from '../main/companion/server'
import type { AdbStatus } from '../main/companion/deploy'
import { contextBridge, ipcRenderer } from 'electron'
import type { ActivityTrack, ArchiveConfig, ArchiveState, DayData, HevySyncReport, ImportReport, InsightOutcome, MedicalReport, MonthlySummary, ReprocessReport } from '../shared/archive'
import type { MirrorReport } from '../main/backup'
import type { ModelListResult } from '../main/summary/models'
import type { ThemeChoice } from '../shared/appearance'

export interface GarminBridge {
  status(): Promise<{ archiveRoot: string; archiveAvailable: boolean; archiveState: ArchiveState; watchRoot: string | null; sourceFolder?: string | null; lastImport: ImportReport | null; importing: boolean; cloudSyncConfirmed: false; googleBackup: ArchiveConfig['googleBackup'] | null }>
  importNow(): Promise<ImportReport>
  listDays(): Promise<string[]>
  loadArchive(): Promise<{ days: DayData[]; errors: string[] }>
  reprocessArchive(): Promise<ReprocessReport>
  listModels(endpoint: string, keyRef: string): Promise<ModelListResult>
  /** Build the Claude Desktop extension and open it for installing. */
  installClaudeExtension(): Promise<{ path: string; opened: boolean }>
  readDay(day: string): Promise<DayData | null>
  readSummary(day: string): Promise<string | null>
  readTrack(day: string, activityId: string): Promise<ActivityTrack | null>
  companionStatus(): Promise<CompanionStatus>
  companionSetEnabled(enabled: boolean): Promise<CompanionStatus>
  companionStartPairing(): Promise<CompanionStatus>
  companionCancelPairing(): Promise<CompanionStatus>
  companionRemoveDevice(id: string): Promise<CompanionStatus>
  companionAdbStatus(): Promise<AdbStatus>
  companionPushApk(): Promise<{ serial: string; model?: string }>
  companionApkInfo(): Promise<{ path: string | null; exists: boolean; versionCode?: number; versionName?: string }>
  companionPushUpdate(): Promise<CompanionStatus>
  companionClearPushedUpdate(): Promise<CompanionStatus>
  generateInsights(day: string): Promise<InsightOutcome>
  settings(): Promise<ArchiveConfig>
  saveSettings(partial: Partial<ArchiveConfig>): Promise<ArchiveConfig>
  detectGoogleDrive(): Promise<{ mounts: string[] }>
  /** Pull workouts from the Hevy API and the watched CSV folder. */
  syncHevy(): Promise<HevySyncReport>
  /** Open a file picker for a Hevy CSV export and import it; null when cancelled. */
  importHevyCsv(): Promise<HevySyncReport | null>
  mirrorToGoogle(): Promise<MirrorReport>
  getTheme(): Promise<ThemeChoice>
  setTheme(choice: ThemeChoice): Promise<ThemeChoice>
  /** Open a file picker for a medical report (PDF/txt/md) and import it; null when cancelled. */
  importMedicalReport(): Promise<MedicalReport | null>
  listMedicalReports(): Promise<MedicalReport[]>
  removeMedicalReport(id: string): Promise<void>
  monthlySummary(month: string): Promise<MonthlySummary | { ok: false; reason: string; skipped?: boolean }>
  regenerateMonthlySummary(month: string): Promise<MonthlySummary | { ok: false; reason: string; skipped?: boolean }>
}
export interface WindowControlsBridge {
  minimize(): Promise<void>
  toggleMaximize(): Promise<void>
  close(): Promise<void>
  quit(): Promise<void>
  isMaximized(): Promise<boolean>
  onMaximized(callback: (maximized: boolean) => void): () => void
}
const windowControls: WindowControlsBridge = {
  minimize: () => ipcRenderer.invoke('window:minimize'),
  toggleMaximize: () => ipcRenderer.invoke('window:toggle-maximize'),
  close: () => ipcRenderer.invoke('window:close'),
  quit: () => ipcRenderer.invoke('window:quit'),
  isMaximized: () => ipcRenderer.invoke('window:is-maximized'),
  onMaximized: callback => {
    const listener = (_event: Electron.IpcRendererEvent, maximized: boolean) => callback(maximized)
    ipcRenderer.on('window:maximized-changed', listener)
    return () => ipcRenderer.removeListener('window:maximized-changed', listener)
  }
}
const api: GarminBridge = {
  status: () => ipcRenderer.invoke('garmin:status'), importNow: () => ipcRenderer.invoke('garmin:importNow'),
  listDays: () => ipcRenderer.invoke('garmin:listDays'),
  loadArchive: () => ipcRenderer.invoke('garmin:loadArchive'), reprocessArchive: () => ipcRenderer.invoke('garmin:reprocessArchive'),
  listModels: (endpoint, keyRef) => ipcRenderer.invoke('garmin:listModels', endpoint, keyRef), readDay: day => ipcRenderer.invoke('garmin:readDay', day),
  installClaudeExtension: () => ipcRenderer.invoke('garmin:installClaudeExtension'),
  readSummary: day => ipcRenderer.invoke('garmin:readSummary', day),
  readTrack: (day, activityId) => ipcRenderer.invoke('garmin:readTrack', day, activityId),
  companionStatus: () => ipcRenderer.invoke('garmin:companionStatus'),
  companionSetEnabled: enabled => ipcRenderer.invoke('garmin:companionSetEnabled', enabled),
  companionStartPairing: () => ipcRenderer.invoke('garmin:companionStartPairing'),
  companionCancelPairing: () => ipcRenderer.invoke('garmin:companionCancelPairing'),
  companionRemoveDevice: id => ipcRenderer.invoke('garmin:companionRemoveDevice', id),
  companionAdbStatus: () => ipcRenderer.invoke('garmin:companionAdbStatus'),
  companionPushApk: () => ipcRenderer.invoke('garmin:companionPushApk'),
  companionApkInfo: () => ipcRenderer.invoke('garmin:companionApkInfo'),
  companionPushUpdate: () => ipcRenderer.invoke('garmin:companionPushUpdate'),
  companionClearPushedUpdate: () => ipcRenderer.invoke('garmin:companionClearPushedUpdate'),
  generateInsights: day => ipcRenderer.invoke('garmin:generateInsights', day),
  settings: () => ipcRenderer.invoke('garmin:settings'), saveSettings: partial => ipcRenderer.invoke('garmin:saveSettings', partial),
  mirrorToGoogle: () => ipcRenderer.invoke('garmin:mirrorToGoogle'),
  detectGoogleDrive: () => ipcRenderer.invoke('garmin:detectGoogleDrive'),
  syncHevy: () => ipcRenderer.invoke('garmin:syncHevy'),
  importHevyCsv: () => ipcRenderer.invoke('garmin:importHevyCsv'),
  getTheme: () => ipcRenderer.invoke('appearance:get'),
  setTheme: choice => ipcRenderer.invoke('appearance:set', choice),
  importMedicalReport: () => ipcRenderer.invoke('garmin:importMedicalReport'),
  listMedicalReports: () => ipcRenderer.invoke('garmin:listMedicalReports'),
  removeMedicalReport: id => ipcRenderer.invoke('garmin:removeMedicalReport', id),
  monthlySummary: month => ipcRenderer.invoke('garmin:monthlySummary', month),
  regenerateMonthlySummary: month => ipcRenderer.invoke('garmin:regenerateMonthlySummary', month),
}
contextBridge.exposeInMainWorld('garmin', api)
contextBridge.exposeInMainWorld('garminWindow', windowControls)
