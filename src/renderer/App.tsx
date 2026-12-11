import { useCallback, useEffect, useRef, useState } from 'react'
import type { ArchiveConfig, ArchiveState, DayData, ImportReport, ReprocessReport } from '../shared/archive'
import { TitleBar } from './components/TitleBar'
import { ModelPicker } from './components/ModelPicker'
import { CalendarNav } from './components/CalendarNav'
import { DayJournal, type InsightState, type JournalTab } from './components/DayJournal'
import { Trends } from './components/Trends'
import { CompanionSettings } from './components/CompanionSettings'
import { HevySection } from './components/HevySection'
import { NutritionSettings } from './components/NutritionSettings'
import { APP_NAME, BrandMark, Wordmark } from './components/Brand'
import { ThemeSwitcher } from './components/ThemeSwitcher'

interface Status { archiveRoot: string; archiveAvailable: boolean; archiveState?: ArchiveState; watchRoot: string | null; sourceFolder?: string | null; lastImport: ImportReport | null; importing?: boolean; cloudSyncConfirmed: false; googleBackup?: ArchiveConfig['googleBackup'] | null }
export type { InsightState }
interface DashboardProps { days: DayData[]; selected: DayData | null; summary: string | null; status: Status | null; error: string | null; onSelect: (day: string) => void; onImport: () => void; onSettings?: () => void; onGuide?: () => void; insight?: InsightState; onGenerateInsights?: () => void; loading?: boolean; archiveErrors?: string[]; reprocess?: { busy: boolean; report?: ReprocessReport; error?: string }; onReprocess?: () => void; initialTab?: JournalTab }
export function Dashboard({ days, selected, summary, status, error, onSelect, onImport, onSettings, onGuide, insight, onGenerateInsights, loading, archiveErrors, reprocess, onReprocess, initialTab }: DashboardProps) {
  const ai = status?.lastImport?.ai
  const [tab, setTab] = useState<JournalTab>(initialTab ?? 'summary')
  const state: ArchiveState | undefined = status ? status.archiveState ?? (status.archiveAvailable ? 'ready' : 'unreachable') : undefined
  const archivePill = state === 'ready' ? `◇ Archive folder ready${status?.googleBackup?.enabled ? ' · Drive mirror on, cloud sync not verified' : ''}` : state === 'not-created' ? '◇ Archive not created yet' : state === 'unreachable' ? '◇ Archive location unreachable · Cloud sync not verified' : '◇ Checking archive…'
  const canImport = Boolean(status?.watchRoot || status?.sourceFolder)
  return <div className="app-shell">
    <aside className="sidebar">
      <div className="logo"><BrandMark size={36} className="logo-mark" /><Wordmark /></div>
      <div className="sidebar-label">YOUR CALENDAR</div>
      {days.length ? <CalendarNav days={days} selected={selected?.day ?? null} onSelect={onSelect} /> : <p className="sidebar-empty">Days appear here after your first import.</p>}
      <div className="sidebar-foot"><div className="drive-dot"/> OWNED BY YOU <small>Files live in your archive folder.</small></div>
    </aside>
    <main className="content">
      <header className="topbar"><div><div className="eyebrow">PERSONAL HEALTH ARCHIVE / OVERVIEW</div><h1>Your data, your story<span className="accent">.</span></h1><p className="lede">A clearer view of the days you moved, rested, and kept going.</p></div>
        <div className="header-actions"><button className="settings-button" onClick={onSettings}>⚙ Settings</button><button className="settings-button" onClick={onGuide}>❓ Setup guide</button>{onReprocess && state === 'ready' && <button className="settings-button" disabled={reprocess?.busy} onClick={onReprocess} title="Decode the FIT files already saved in your archive again, adding metrics newer versions understand">{reprocess?.busy ? 'Re-processing…' : '↻ Re-process archive'}</button>}<button className="import-button" disabled={status?.importing} onClick={onImport}>{status?.importing ? <><span className="spinner" aria-hidden="true"/> Importing…</> : <>↧ &nbsp; Import watch</>}</button></div></header>
      <div className="status-row"><span className={status?.watchRoot ? 'pill' : 'pill muted'}>{status?.watchRoot ? '● Watch connected' : '○ Watch not connected'}</span><span className="pill muted">{archivePill}</span><span className="archive-path" title={status?.archiveRoot}>⌁ {status?.archiveRoot ?? 'Loading archive…'}</span>{status?.sourceFolder && <span className="pill muted" title={status.sourceFolder}>⇪ Source folder</span>}{status?.importing && <span className="pill importing"><span className="spinner" aria-hidden="true"/> Importing from watch…</span>}</div>
      {loading && !days.length && state === 'ready' && <div className="import-status">Loading archive… network drives can take a while the first time.</div>}
      {reprocess?.report && <div className={reprocess.report.errors.length ? 'ai-status failed' : 'ai-status ok'} role="status">Re-processed {reprocess.report.files} archived FIT {reprocess.report.files === 1 ? 'file' : 'files'} across {reprocess.report.days} days · {reprocess.report.updated} {reprocess.report.updated === 1 ? 'day' : 'days'} gained new data{reprocess.report.errors.length ? ` · ${reprocess.report.errors.length} problems: ${reprocess.report.errors.slice(0, 3).join(' · ')}${reprocess.report.errors.length > 3 ? ' …' : ''}` : '.'}</div>}
      {reprocess?.error && <div className="ai-status failed" role="status">Re-processing failed: {reprocess.error}</div>}
      {archiveErrors && archiveErrors.length > 0 && <div className="ai-status failed" role="status">{archiveErrors.length} archived {archiveErrors.length === 1 ? 'day could' : 'days could'} not be read and {archiveErrors.length === 1 ? 'is' : 'are'} hidden: {archiveErrors.slice(0, 3).join(' · ')}{archiveErrors.length > 3 ? ' …' : ''}</div>}
      {state === 'not-created' && <div className="onboarding" role="status"><div><strong>No archive yet.</strong> {APP_NAME} will create <code>{status?.archiveRoot}</code> on your first import.{' '}{canImport ? 'Press Import watch to start.' : <>To import, plug the watch in with a USB <em>data</em> cable and unlock it, or set a <em>FIT source folder</em> of exported .fit files in Settings.</>}</div><div className="onboarding-actions">{onGuide && <button type="button" className="secondary-button" onClick={onGuide}>How to get FIT files</button>}{onSettings && <button type="button" className="secondary-button" onClick={onSettings}>Open settings</button>}</div></div>}
      {error && <div className="error" role="alert"><span>{error}</span>{onSettings && <button type="button" className="error-action" onClick={onSettings}>Open settings</button>}</div>}
      {status?.lastImport && <div className="import-status">Last import: {status.lastImport.imported} new, {status.lastImport.unchanged} unchanged, {status.lastImport.pending} pending{status.lastImport.errors.length ? ` · ${status.lastImport.errors.length} errors` : ''}.{ai && <> AI commentary written for {ai.written} {ai.written === 1 ? 'day' : 'days'}.</>}</div>}
      {ai && ai.failures.length > 0 && <div className="ai-status failed" role="status"><strong>AI commentary failed:</strong> {ai.failures.join(' · ')}</div>}
      <DayJournal selected={selected} summary={summary} insight={insight} onGenerateInsights={onGenerateInsights} onSettings={onSettings} tab={tab} onTab={setTab} />
      <Trends days={days} />
      <footer>{APP_NAME} · Local-first archive · Not medical advice · Cloud sync is managed by Google Drive for desktop.</footer>
    </main>
  </div>
}

function SetupGuide({ onClose }: { onClose: () => void }) {
  return <div className="modal-backdrop" role="presentation"><section className="settings-dialog" role="dialog" aria-label="Setup guide"><h2>Setup guide — get your data in, safely</h2>
<ol style={{margin:0,paddingLeft:'18px',lineHeight:1.6}}>
<li><strong>Where the FIT files come from</strong><br/>Your Garmin watch stores original .fit files on its internal storage. Connect the watch with a USB cable and the app scans it automatically (the watch appears as an external drive on Windows/macOS/Linux). Files are read from the watch&apos;s <code>GARMIN</code> folders: Activity, Sleep, Monitor, Metrics, SUMMARY, Totals, Records and HSA. The app copies the files — it never writes to or deletes anything on the watch.</li>
<li><strong>Watch unreachable? Get files manually</strong><br/>1) Reconnect the watch, unlock it, and confirm your computer shows a new drive (Forerunner 55 uses Mass Storage mode). 2) Or sync with the Garmin Connect app/website and export your activities as <code>.fit</code> files (Garmin Connect → Activity → gear icon → &quot;Export Original&quot;). 3) Or use Garmin Express on a Windows/Mac computer to sync. 4) Put exported .fit files into any folder — e.g. <code>~/GarminUploads</code> — and set <strong>FIT source folder</strong> in Settings; the next import reads from it. 5) Check the USB cable and port — charging-only cables look identical to data cables.</li>
<li><strong>Where to put the files</strong><br/>The <strong>archive folder</strong> (Settings → Archive folder) is your permanent, organized copy. Each day gets <code>GarminData/YYYY/MM/DD/</code> containing <code>raw/&lt;sha256&gt;-&lt;name&gt;.fit</code> (original files, never modified), <code>data/day.json</code> (converted metrics for the dashboard), <code>manifest.json</code>, and <code>summary.md</code>. You can pick any absolute path — local disk, external drive, or a mounted Google Drive folder. The app converts FIT → JSON on import and writes the dashboard summary from those facts, so the archive stays consistent.</li>
<li><strong>Google Drive backup</strong><br/>Two modes, chosen in Settings → Google Drive backup:<br/><u>Mounted Drive (recommended)</u>: install Google Drive for desktop, sign in, and the app detects the mount automatically (G:\My Drive on Windows; /Volumes/My Drive on macOS; /media/&lt;user&gt;/My Drive or /run/media/&lt;user&gt;/My Drive on Linux). The folder is verified by SHA-256 on copy and never deletes anything. Cloud sync itself is Drive&apos;s job — the app does not claim to verify it.<br/><u>Google Drive API (advanced)</u>: requires an OAuth 2.0 client, not a plain API key. To get one: go to console.cloud.google.com → create a project → enable the Google Drive API → Credentials → Create Credentials → OAuth client ID → Application type &quot;Desktop app&quot; → name it → copy the Client ID (it ends with <code>.apps.googleusercontent.com</code>). The Client Secret must NOT be pasted into this app or into settings — keep it in an environment variable on your machine (see below) and enter only the variable&apos;s <em>name</em> in Settings (e.g. <code>GDRIVE_SECRET</code>). This mode is stored for a future release and does not upload files yet — use Mounted Drive for now.<br/>Note: Google account API keys (the <code>AIza...</code> kind) cannot upload files to Drive — you need the OAuth flow above.</li>
<li><strong>AI commentary (optional)</strong><br/>Optional cautious commentary on archived trends. You need: 1) an HTTPS OpenAI-compatible chat-completions endpoint (e.g. OpenAI API, Azure OpenAI, Together, or a local Ollama), 2) the model name, 3) the API key — set the key as an environment variable on your machine (e.g. <code>GARMIN_AI_KEY</code>), never paste it into the app. Enter only the variable&apos;s <em>name</em> in Settings. If you skip AI, factual Markdown summaries are generated locally and no data leaves the computer.</li>
<li><strong>What stays private</strong><br/>Original FIT files and day.json stay in your archive folder. No GPS coordinates, FIT, serial numbers, or secrets are sent to any AI service. AI is opt-in and off by default.</li>
</ol>
<p style={{fontSize:'13px',color:'var(--hm-muted)',marginTop:'12px'}}>Environment variables are read by the Electron main process — restart the app after setting them. Examples: Windows PowerShell: <code>setx GARMIN_AI_KEY &quot;sk-...&quot;</code> then restart. Linux/macOS: add <code>export GARMIN_AI_KEY=&quot;sk-...&quot;</code> to your shell profile, or launch from a terminal with it set.</p>
<small>Full details: see README.md in this repository — &quot;Google Drive backup&quot; and &quot;AI and analysis&quot; sections.</small>
<div className="dialog-actions"><button onClick={onClose}>Close guide</button></div>
</section></div>}

export default function App() {
  const [days, setDays] = useState<DayData[]>([])
  const [selected, setSelected] = useState<DayData | null>(null)
  const [summary, setSummary] = useState<string | null>(null)
  const [status, setStatus] = useState<Status | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [settings, setSettings] = useState<ArchiveConfig | null>(null)
  const [googleMirrorResult, setGoogleMirrorResult] = useState<{ mirrored: number; skipped: number; errors: string[]; destination: string | null } | null>(null)
  const [showGuide, setShowGuide] = useState(false)
  const [insight, setInsight] = useState<InsightState>({ busy: false })
  const updateGoogleBackup = (patch: Partial<ArchiveConfig['googleBackup']>) => setSettings(prev => { if (!prev) return prev; const current = prev.googleBackup ?? { enabled: false, mode: 'mounted' as const }; return { ...prev, googleBackup: { ...current, ...patch } } })
  const [loading, setLoading] = useState(false)
  const [archiveErrors, setArchiveErrors] = useState<string[]>([])
  const [reprocess, setReprocess] = useState<{ busy: boolean; report?: ReprocessReport; error?: string }>({ busy: false })
  const selectedDay = useRef<string | null>(null)
  const reloading = useRef(false)
  const reload = useCallback(async (requestedDay?: string) => {
    if (requestedDay) selectedDay.current = requestedDay
    if (reloading.current) return
    reloading.current = true; setLoading(true)
    try {
      const current = await window.garmin.status(); setStatus(current)
      const state = current.archiveState ?? (current.archiveAvailable ? 'ready' : 'unreachable')
      if (state === 'not-created') { setDays([]); setSelected(null); setSummary(null); return }
      if (state === 'unreachable') { setError(`Archive location unreachable: the folder containing ${current.archiveRoot} does not exist. If it is on an external or Google Drive, connect it; otherwise choose another archive folder in Settings.`); setDays([]); setSelected(null); setSummary(null); return }
      const archive = await window.garmin.loadArchive()
      const items = archive.days
      setDays(items); setArchiveErrors(archive.errors)
      const day = items.some(d => d.day === selectedDay.current) ? selectedDay.current! : items[0]?.day
      selectedDay.current = day ?? null
      setSelected(items.find(d => d.day === day) ?? null)
      setSummary(day ? await window.garmin.readSummary(day) : null)
      setError(null)
    } catch (cause) { setError(`Could not read the archive: ${String(cause)}`); setDays([]); setSelected(null); setSummary(null) }
    finally { reloading.current = false; setLoading(false) }
  }, [])
  const selectDay = async (day: string) => {
    const found = days.find(d => d.day === day)
    if (!found) { await reload(day); return }
    selectedDay.current = day; setSelected(found)
    try { setSummary(await window.garmin.readSummary(day)) } catch (cause) { setError(`Could not read the summary: ${String(cause)}`) }
  }
  const onReprocess = async () => {
    setReprocess({ busy: true })
    try { const report = await window.garmin.reprocessArchive(); setReprocess({ busy: false, report }); await reload() }
    catch (cause) { setReprocess({ busy: false, error: String(cause) }) }
  }
  useEffect(() => { void reload(); const timer = setInterval(() => void reload(), 30000); return () => clearInterval(timer) }, [reload])
  // Poll status alone, more often, so the import spinner shows up quickly when the watch starts an import on its own (plugged in, no button click) and clears promptly when it finishes.
  useEffect(() => {
    const timer = setInterval(() => {
      void window.garmin.status().then(current => {
        setStatus(prev => {
          if (!prev) return current
          if (prev.importing && !current.importing) void reload(selectedDay.current ?? undefined)
          return { ...prev, importing: current.importing, watchRoot: current.watchRoot, lastImport: current.lastImport }
        })
      }).catch(() => {})
    }, 2000)
    return () => clearInterval(timer)
  }, [reload])
  const openSettings = useCallback(() => { void window.garmin.settings().then(setSettings).catch(cause => setError(String(cause))) }, [])
  const onImport = async () => {
    setStatus(prev => prev && { ...prev, importing: true })
    try { await window.garmin.importNow(); await reload(selected?.day) }
    catch (cause) { const message = String(cause); setError(message); if (/watch not connected|no FIT source folder/i.test(message)) openSettings() }
    finally { setStatus(prev => prev && { ...prev, importing: false }) }
  }
  const onGenerateInsights = async () => {
    if (!selected) return
    const day = selected.day
    setInsight({ busy: true })
    try {
      const result = await window.garmin.generateInsights(day)
      if (result.ok) { setInsight({ busy: false, ok: true, message: 'AI commentary added to this day’s summary.' }); await reload(day) }
      else setInsight({ busy: false, ok: false, message: result.reason ?? 'AI commentary failed.' })
    } catch (cause) { setInsight({ busy: false, ok: false, message: String(cause) }) }
  }
  const save = async () => { if (!settings) return; try { await window.garmin.saveSettings({ archiveRoot: settings.archiveRoot, sourceFolder: settings.sourceFolder, timeZone: settings.timeZone, ai: settings.ai?.endpoint ? settings.ai : undefined, googleBackup: settings.googleBackup, androidApkPath: settings.androidApkPath, hevy: settings.hevy ?? {}, nutrition: settings.nutrition ?? { presets: [], mealTemplates: [] } }); setSettings(null); await reload() } catch (cause) { setError(String(cause)) } }
  return <div className="window-root"><TitleBar onImport={() => { void onImport() }} onSettings={openSettings} onGuide={() => setShowGuide(true)}/>
    <Dashboard days={days} selected={selected} summary={summary} status={status} error={error} onSelect={day => { setInsight({ busy: false }); void selectDay(day) }} insight={insight} onGenerateInsights={() => { void onGenerateInsights() }} loading={loading} archiveErrors={archiveErrors} reprocess={reprocess} onReprocess={() => { void onReprocess() }} onImport={() => { void onImport() }} onSettings={openSettings} onGuide={() => setShowGuide(true)}/>
    {settings && <div className="modal-backdrop" role="presentation"><section className="settings-dialog" role="dialog" aria-label="Settings"><h2>Settings</h2><ThemeSwitcher onError={setError} /><div className="settings-divider"><h3>Archive</h3><p>Your FIT and JSON files remain in the folder you choose. AI is optional.</p></div><label>Archive folder<input value={settings.archiveRoot} onChange={e => setSettings({ ...settings, archiveRoot: e.target.value })}/></label><label>FIT source folder <small>(optional — import from here when the watch is unreachable, e.g. Garmin Connect exports)</small><input value={settings.sourceFolder ?? ''} onChange={e => setSettings({ ...settings, sourceFolder: e.target.value })} placeholder="/home/user/GarminUploads" /></label><label>Android companion APK <small>(built locally from the android/ project — pushed to a USB-connected phone instead of the Play Store)</small><input value={settings.androidApkPath ?? ''} onChange={e => setSettings({ ...settings, androidApkPath: e.target.value })} placeholder="/home/user/HealthMonitor-companion/android/app/build/outputs/apk/debug/app-debug.apk" /></label><label>Device-local timezone (IANA)<input value={settings.timeZone} onChange={e => setSettings({ ...settings, timeZone: e.target.value })}/></label><label>AI endpoint (HTTPS, optional)<input placeholder="https://openrouter.ai/api/v1/chat/completions" value={settings.ai?.endpoint ?? ''} onChange={e => setSettings({ ...settings, ai: { endpoint: e.target.value, model: settings.ai?.model ?? '', keyRef: settings.ai?.keyRef ?? '' } })}/></label><ModelPicker endpoint={settings.ai?.endpoint ?? ''} keyRef={settings.ai?.keyRef ?? ''} value={settings.ai?.model ?? ''} onChange={model => setSettings(prev => prev && { ...prev, ai: { endpoint: prev.ai?.endpoint ?? '', model, keyRef: prev.ai?.keyRef ?? '' } })}/><label>API key environment variable name <small>(the variable’s name, not the key)</small><input placeholder="OPENROUTER_API_KEY" value={settings.ai?.keyRef ?? ''} onChange={e => setSettings({ ...settings, ai: { endpoint: settings.ai?.endpoint ?? '', model: settings.ai?.model ?? '', keyRef: e.target.value } })}/></label><div className="settings-divider"><h3>Google Drive backup</h3><label className="check-row"><input type="checkbox" checked={settings.googleBackup?.enabled ?? false} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: e.target.checked })}/> Enable Google Drive mirror backup</label><button className="secondary-button" onClick={() => { void window.garmin.detectGoogleDrive().then(({ mounts }) => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? true, root: mounts[0] ?? settings.googleBackup?.root })).catch(cause => setError(String(cause))) }}>Detect Google Drive mounts</button><label>Google Drive folder<input value={settings.googleBackup?.root ?? ''} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? false, root: e.target.value })} placeholder="/home/user/gdrive-backup"/></label><label>Backup mode<select value={settings.googleBackup?.mode ?? 'mounted'} onChange={e => updateGoogleBackup({ ...settings.googleBackup, enabled: settings.googleBackup?.enabled ?? false, mode: e.target.value as 'mounted' | 'api' })}><option value="mounted">Mounted Drive (write to detected Google Drive folder)</option><option value="api">Google Drive API (direct upload)</option></select></label>{settings.googleBackup?.mode === 'api' && <><label>OAuth client ID<br/><small>from console.cloud.google.com → Credentials (Desktop app)</small><input value={settings.googleBackup?.apiClientId ?? ''} onChange={e => updateGoogleBackup({ enabled: settings.googleBackup?.enabled ?? true, mode: 'api', root: settings.googleBackup?.root, apiClientId: e.target.value })} placeholder="xxxx-xxxx.apps.googleusercontent.com" /></label><label>Client secret environment variable name<br/><small>the secret itself stays on your machine, never in this app</small><input value={settings.googleBackup?.apiSecretRef ?? ''} onChange={e => updateGoogleBackup({ enabled: settings.googleBackup?.enabled ?? true, mode: 'api', root: settings.googleBackup?.root, apiSecretRef: e.target.value })} placeholder="GDRIVE_SECRET" /></label></>}<button className="secondary-button" onClick={() => { void window.garmin.mirrorToGoogle().then(r => setGoogleMirrorResult(r)).catch(cause => setError(String(cause))) }}>Mirror to Google Drive now</button>{googleMirrorResult && <div className="import-status">Mirror complete: {googleMirrorResult.mirrored} copied, {googleMirrorResult.skipped} already present{googleMirrorResult.errors.length ? ` · ${googleMirrorResult.errors.length} errors` : ''}.</div>}<small className="hint">Mounted Drive writes do not verify cloud sync. Google Drive must be installed and signed in.</small></div><CompanionSettings onError={setError} apkPath={settings.androidApkPath} />
<HevySection value={settings.hevy} onChange={hevy => setSettings(prev => prev && { ...prev, hevy })} onSave={async () => { await window.garmin.saveSettings({ hevy: settings.hevy ?? {} }) }} onImported={() => { void reload() }} />
<NutritionSettings value={settings.nutrition} onChange={nutrition => setSettings(prev => prev && { ...prev, nutrition })} /><div className="dialog-actions"><button onClick={() => setSettings(null)}>Cancel</button><button onClick={() => { void save() }}>Save settings</button></div><small>Set the key as a Windows environment variable; never paste it into this app. Mounted Drive writes do not verify cloud sync.</small></section></div>}
    {showGuide && <SetupGuide onClose={() => setShowGuide(false)} />}

  </div>
}
