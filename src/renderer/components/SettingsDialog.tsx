import { useState } from 'react'
import type { Dispatch, SetStateAction } from 'react'
import type { ArchiveConfig } from '../../shared/archive'
import { ClaudeDesktopSection } from './ClaudeDesktopSection'
import { ModelPicker } from './ModelPicker'
import { ThemeSwitcher } from './ThemeSwitcher'
import { CompanionSettings } from './CompanionSettings'
import { HevySection } from './HevySection'
import { NutritionSettings } from './NutritionSettings'

type Tab = 'general' | 'ai' | 'drive' | 'phone' | 'hevy' | 'nutrition'
const TABS: { id: Tab; label: string }[] = [
  { id: 'general', label: 'General' },
  { id: 'ai', label: 'AI commentary' },
  { id: 'drive', label: 'Google Drive' },
  { id: 'phone', label: 'Phone companion' },
  { id: 'hevy', label: 'Hevy' },
  { id: 'nutrition', label: 'Nutrition' },
]

interface MirrorResult { mirrored: number; skipped: number; errors: string[]; destination: string | null }

export function SettingsDialog({ settings, setSettings, onClose, onSave, onError, onReload }: {
  settings: ArchiveConfig
  setSettings: Dispatch<SetStateAction<ArchiveConfig | null>>
  onClose: () => void
  onSave: () => void
  onError: (message: string) => void
  onReload: () => void
}) {
  const [tab, setTab] = useState<Tab>('general')
  const [mirrorResult, setMirrorResult] = useState<MirrorResult | null>(null)
  const updateGoogleBackup = (patch: Partial<NonNullable<ArchiveConfig['googleBackup']>>) =>
    setSettings(prev => { if (!prev) return prev; const current = prev.googleBackup ?? { enabled: false, mode: 'mounted' as const }; return { ...prev, googleBackup: { ...current, ...patch } } })

  return <div className="modal-backdrop" role="presentation">
    <section className="settings-dialog" role="dialog" aria-label="Settings">
      <h2>Settings</h2>
      <div className="settings-body">
        <div className="settings-tabs" role="tablist" aria-label="Settings sections">
          {TABS.map(t => <button key={t.id} type="button" role="tab" aria-selected={tab === t.id} className={tab === t.id ? 'settings-tab active' : 'settings-tab'} onClick={() => setTab(t.id)}>{t.label}</button>)}
        </div>
        <div className="settings-panel">
          {tab === 'general' && <>
            <ThemeSwitcher onError={onError} />
            <div className="settings-divider"><h3>Archive</h3><p>Your FIT and JSON files remain in the folder you choose. AI is optional.</p></div>
            <label>Archive folder<input value={settings.archiveRoot} onChange={e => setSettings({ ...settings, archiveRoot: e.target.value })}/></label>
            <label>FIT source folder <small>(optional — import from here when the watch is unreachable, e.g. Garmin Connect exports)</small>
              <input value={settings.sourceFolder ?? ''} onChange={e => setSettings({ ...settings, sourceFolder: e.target.value })} placeholder="/home/user/GarminUploads" /></label>
            <label>Device-local timezone (IANA)<input value={settings.timeZone} onChange={e => setSettings({ ...settings, timeZone: e.target.value })}/></label>
          </>}

          {tab === 'ai' && <>
            <div className="settings-divider"><h3>AI commentary</h3><p>Optional cautious commentary on archived trends. Off by default — nothing is sent anywhere unless you set an endpoint or connect Claude Desktop below.</p></div>
            <label>AI endpoint (HTTPS, optional)<input placeholder="https://openrouter.ai/api/v1/chat/completions" value={settings.ai?.endpoint ?? ''} onChange={e => setSettings({ ...settings, ai: { endpoint: e.target.value, model: settings.ai?.model ?? '', keyRef: settings.ai?.keyRef ?? '' } })}/></label>
            <ModelPicker endpoint={settings.ai?.endpoint ?? ''} keyRef={settings.ai?.keyRef ?? ''} value={settings.ai?.model ?? ''} onChange={model => setSettings(prev => prev && { ...prev, ai: { endpoint: prev.ai?.endpoint ?? '', model, keyRef: prev.ai?.keyRef ?? '' } })}/>
            <label>API key environment variable name <small>(the variable’s name, not the key)</small>
              <input placeholder="OPENROUTER_API_KEY" value={settings.ai?.keyRef ?? ''} onChange={e => setSettings({ ...settings, ai: { endpoint: settings.ai?.endpoint ?? '', model: settings.ai?.model ?? '', keyRef: e.target.value } })}/></label>
            <small className="hint">Set the key as an environment variable; never paste it into this app.</small>
            <ClaudeDesktopSection />
          </>}

          {tab === 'drive' && <>
            <div className="settings-divider"><h3>Google Drive backup</h3>
              <label className="check-row"><input type="checkbox" checked={settings.googleBackup?.enabled ?? false} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: e.target.checked })}/> Enable Google Drive mirror backup</label>
              <button type="button" className="secondary-button" onClick={() => { void window.garmin.detectGoogleDrive().then(({ mounts }) => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? true, root: mounts[0] ?? settings.googleBackup?.root })).catch(cause => onError(String(cause))) }}>Detect Google Drive mounts</button>
              <label>Google Drive folder<input value={settings.googleBackup?.root ?? ''} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? false, root: e.target.value })} placeholder="/home/user/gdrive-backup"/></label>
              <label>Backup mode<select value={settings.googleBackup?.mode ?? 'mounted'} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? false, mode: e.target.value as 'mounted' | 'api' })}>
                <option value="mounted">Mounted Drive (write to detected Google Drive folder)</option>
                <option value="api">Google Drive API (direct upload)</option>
              </select></label>
              {settings.googleBackup?.mode === 'api' && <>
                <label>OAuth client ID<br/><small>from console.cloud.google.com → Credentials (Desktop app)</small>
                  <input value={settings.googleBackup?.apiClientId ?? ''} onChange={e => updateGoogleBackup({ enabled: settings.googleBackup?.enabled ?? true, mode: 'api', root: settings.googleBackup?.root, apiClientId: e.target.value })} placeholder="xxxx-xxxx.apps.googleusercontent.com" /></label>
                <label>Client secret environment variable name<br/><small>the secret itself stays on your machine, never in this app</small>
                  <input value={settings.googleBackup?.apiSecretRef ?? ''} onChange={e => updateGoogleBackup({ enabled: settings.googleBackup?.enabled ?? true, mode: 'api', root: settings.googleBackup?.root, apiSecretRef: e.target.value })} placeholder="GDRIVE_SECRET" /></label>
              </>}
              <button type="button" className="secondary-button" onClick={() => { void window.garmin.mirrorToGoogle().then(r => setMirrorResult(r)).catch(cause => onError(String(cause))) }}>Mirror to Google Drive now</button>
              {mirrorResult && <div className="import-status">Mirror complete: {mirrorResult.mirrored} copied, {mirrorResult.skipped} already present{mirrorResult.errors.length ? ` · ${mirrorResult.errors.length} errors` : ''}.</div>}
              <small className="hint">Mounted Drive writes do not verify cloud sync. Google Drive must be installed and signed in.</small>
            </div>
          </>}

          {tab === 'phone' && <>
            <div className="settings-divider"><h3>Android companion app</h3>
              <label>Android companion APK <small>(built locally from the android/ project — pushed to a phone instead of through the Play Store)</small>
                <input value={settings.androidApkPath ?? ''} onChange={e => setSettings({ ...settings, androidApkPath: e.target.value })} placeholder="/home/user/HealthMonitor/android/app/build/outputs/apk/release/app-release.apk" /></label>
            </div>
            <CompanionSettings onError={onError} apkPath={settings.androidApkPath} />
          </>}

          {tab === 'hevy' && <HevySection value={settings.hevy} onChange={hevy => setSettings(prev => prev && { ...prev, hevy })} onSave={async () => { await window.garmin.saveSettings({ hevy: settings.hevy ?? {} }) }} onImported={onReload} />}

          {tab === 'nutrition' && <NutritionSettings value={settings.nutrition} onChange={nutrition => setSettings(prev => prev && { ...prev, nutrition })} />}
        </div>
      </div>
      <div className="dialog-actions"><button onClick={onClose}>Cancel</button><button onClick={onSave}>Save settings</button></div>
    </section>
  </div>
}
