import { app, BrowserWindow, Menu, Tray, nativeImage, session } from 'electron'
import { join } from 'node:path'
import { startDeviceWatcher } from './device/watch'
import { importDevice } from './import/importer'
import { loadConfig } from './config'
import { registerIpc } from './ipc'
import { startHevyCsvWatcher } from './hevy/import'
import { buildCspPolicy } from './csp'
import type { ImportReport } from '../shared/archive'

function applyContentSecurityPolicy(): void {
  const policy = buildCspPolicy(Boolean(process.env.ELECTRON_RENDERER_URL))
  session.defaultSession.webRequest.onHeadersReceived((details, callback) => {
    callback({ responseHeaders: { ...details.responseHeaders, 'Content-Security-Policy': [policy] } })
  })
}

let window: BrowserWindow | null = null
let tray: Tray | null = null
let quitting = false
let lastReport: ImportReport | null = null
function createWindow(): void {
  window = new BrowserWindow({ width: 1280, height: 860, minWidth: 980, minHeight: 640, frame: false, autoHideMenuBar: true, webPreferences: { preload: join(__dirname, '../preload/index.mjs'), contextIsolation: true, nodeIntegration: false, sandbox: false } })
  const sendMaximized = (value: boolean): void => { window?.webContents.send('window:maximized-changed', value) }
  window.on('maximize', () => sendMaximized(true))
  window.on('unmaximize', () => sendMaximized(false))
  if (process.env.ELECTRON_RENDERER_URL) void window.loadURL(process.env.ELECTRON_RENDERER_URL)
  else void window.loadFile(join(__dirname, '../renderer/index.html'))
  window.on('close', event => { if (!quitting && tray) { event.preventDefault(); window?.hide() } })
  window.webContents.on('console-message', event => {
    console.log(`[renderer] ${event.message}`)
  })
  window.webContents.on('render-process-gone', (_event, details) => {
    console.error('[renderer] gone', details.reason, details.exitCode)
  })
  window.webContents.on('unresponsive', () => {
    console.error('[renderer] unresponsive')
  })
}
void app.whenReady().then(async () => {
  Menu.setApplicationMenu(null)
  applyContentSecurityPolicy()
  const { ipcMain } = await import('electron')
  ipcMain.handle('window:minimize', () => { window?.minimize() })
  ipcMain.handle('window:toggle-maximize', () => { if (window?.isMaximized()) window.unmaximize(); else window?.maximize() })
  ipcMain.handle('window:close', () => { window?.close() })
  ipcMain.handle('window:quit', () => { quitting = true; app.quit() })
  ipcMain.handle('window:is-maximized', () => window?.isMaximized() ?? false)
  await registerIpc(app.getPath('userData'), () => lastReport, report => { lastReport = report })
  createWindow()
  const icon = nativeImage.createFromDataURL('data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4////fwAJ+wP+4/kv1QAAAABJRU5ErkJggg==')
  tray = new Tray(icon)
  tray.setToolTip('GarminData — watch archive')
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: 'Open GarminData', click: () => { window?.show(); window?.focus() } },
    { label: 'Launch at login', type: 'checkbox', checked: app.getLoginItemSettings().openAtLogin, click: item => app.setLoginItemSettings({ openAtLogin: item.checked }) },
    { label: 'Quit', click: () => { quitting = true; app.quit() } },
  ]))
  const stop = startDeviceWatcher(async root => {
    lastReport = await importDevice(root, await loadConfig(app.getPath('userData')))
    if (lastReport.pending) throw new Error('Import awaiting Drive')
  })
  // The renderer re-reads the archive every 30 s, so new Hevy days appear without a signal.
  const stopHevy = startHevyCsvWatcher(() => loadConfig(app.getPath('userData')), report => {
    console.log(`[hevy] CSV folder: ${report.imported} new, ${report.updated} updated, ${report.unchanged} unchanged, ${report.errors.length} errors`)
  })
  app.on('before-quit', () => { quitting = true; stop(); stopHevy() })
})
