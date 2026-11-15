import { contextBridge, ipcRenderer } from 'electron'
import type { ArchiveConfig, DayData, ImportReport } from '../shared/archive'
import type { MirrorReport } from '../main/backup'

export interface GarminBridge {
  status(): Promise<{ archiveRoot: string; archiveAvailable: boolean; watchRoot: string | null; sourceFolder?: string | null; lastImport: ImportReport | null; cloudSyncConfirmed: false; googleBackup: ArchiveConfig['googleBackup'] | null }>
  importNow(): Promise<ImportReport>
  listDays(): Promise<string[]>
  readDay(day: string): Promise<DayData | null>
  readSummary(day: string): Promise<string | null>
  settings(): Promise<ArchiveConfig>
  saveSettings(partial: Partial<ArchiveConfig>): Promise<ArchiveConfig>
  detectGoogleDrive(): Promise<{ mounts: string[] }>
  mirrorToGoogle(): Promise<MirrorReport>
}
const api: GarminBridge = {
  status: () => ipcRenderer.invoke('garmin:status'), importNow: () => ipcRenderer.invoke('garmin:importNow'),
  listDays: () => ipcRenderer.invoke('garmin:listDays'), readDay: day => ipcRenderer.invoke('garmin:readDay', day),
  readSummary: day => ipcRenderer.invoke('garmin:readSummary', day),
  settings: () => ipcRenderer.invoke('garmin:settings'), saveSettings: partial => ipcRenderer.invoke('garmin:saveSettings', partial),
  mirrorToGoogle: () => ipcRenderer.invoke('garmin:mirrorToGoogle'),
  detectGoogleDrive: () => ipcRenderer.invoke('garmin:detectGoogleDrive')
}
contextBridge.exposeInMainWorld('garmin', api)
