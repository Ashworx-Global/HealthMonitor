import { useCallback, useEffect, useRef, useState } from 'react'
import type { ArchiveConfig, ArchiveState, DayData, ImportReport, MedicalReport, MonthlySummary as MonthlySummaryData, ReprocessReport } from '../shared/archive'
import { TitleBar } from './components/TitleBar'
import { CalendarNav } from './components/CalendarNav'
import { DayJournal, type InsightState, type JournalTab } from './components/DayJournal'
import { Trends } from './components/Trends'
import { HealthTimeline } from './components/HealthTimeline'
import { SleepPatterns } from './components/SleepPatterns'
import { APP_NAME, BrandMark, Wordmark } from './components/Brand'
import { SettingsDialog } from './components/SettingsDialog'
import { MedicalRecords } from './components/MedicalRecords'
import { MonthlySummary } from './components/MonthlySummary'

interface Status { archiveRoot: string; archiveAvailable: boolean; archiveState?: ArchiveState; watchRoot: string | null; sourceFolder?: string | null; lastImport: ImportReport | null; importing?: boolean; cloudSyncConfirmed: false; googleBackup?: ArchiveConfig['googleBackup'] | null }
export type { InsightState }
type MonthlyResult = MonthlySummaryData | { ok: false; reason: string; skipped?: boolean } | null
interface DashboardProps { days: DayData[]; selected: DayData | null; selectedDay?: string | null; summary: string | null; status: Status | null; error: string | null; onSelect: (day: string) => void; onImport: () => void; onSettings?: () => void; onGuide?: () => void; insight?: InsightState; onGenerateInsights?: () => void; loading?: boolean; archiveErrors?: string[]; reprocess?: { busy: boolean; report?: ReprocessReport; error?: string }; onReprocess?: () => void; initialTab?: JournalTab
  medicalReports?: MedicalReport[]; onUploadMedical?: () => void; onRemoveMedical?: (id: string) => void; uploadingMedical?: boolean; medicalError?: string | null
  currentMonth?: string; monthlyResult?: MonthlyResult; monthlyBusy?: boolean; onRegenerateMonth?: () => void
}
export function Dashboard({ days, selected, selectedDay, summary, status, error, onSelect, onImport, onSettings, onGuide, insight, onGenerateInsights, loading, archiveErrors, reprocess, onReprocess, initialTab, medicalReports = [], onUploadMedical = () => {}, onRemoveMedical = () => {}, uploadingMedical = false, medicalError, currentMonth = new Date().toISOString().slice(0, 7), monthlyResult = null, monthlyBusy = false, onRegenerateMonth = () => {} }: DashboardProps) {
  const ai = status?.lastImport?.ai
  const [tab, setTab] = useState<JournalTab>(initialTab ?? 'summary')
  const state: ArchiveState | undefined = status ? status.archiveState ?? (status.archiveAvailable ? 'ready' : 'unreachable') : undefined
  const archivePill = state === 'ready' ? `◇ Archive folder ready${status?.googleBackup?.enabled ? ' · Drive mirror on, cloud sync not verified' : ''}` : state === 'not-created' ? '◇ Archive not created yet' : state === 'unreachable' ? '◇ Archive location unreachable · Cloud sync not verified' : '◇ Checking archive…'
  const canImport = Boolean(status?.watchRoot || status?.sourceFolder)
  return <div className="app-shell">
    <aside className="sidebar">
      <div className="logo"><BrandMark size={36} className="logo-mark" /><Wordmark /></div>
      <div className="sidebar-label">YOUR CALENDAR</div>
      {days.length ? <CalendarNav days={days} selected={selectedDay ?? selected?.day ?? null} onSelect={onSelect} /> : <p className="sidebar-empty">Days appear here after your first import.</p>}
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
      <DayJournal selected={selected} day={selectedDay} summary={summary} insight={insight} onGenerateInsights={onGenerateInsights} onSettings={onSettings} tab={tab} onTab={setTab} />
      <MonthlySummary month={currentMonth} result={monthlyResult} busy={monthlyBusy} onRegenerate={onRegenerateMonth} onSettings={onSettings} />
      <MedicalRecords reports={medicalReports} onUpload={onUploadMedical} onRemove={onRemoveMedical} uploading={uploadingMedical} error={medicalError} />
      <HealthTimeline days={days} onSelectDay={onSelect} />
      <SleepPatterns days={days} />
      <Trends days={days} onSelectDay={onSelect} />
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
  const [selectedDayId, setSelectedDayId] = useState<string | null>(null)
  const [summary, setSummary] = useState<string | null>(null)
  const [status, setStatus] = useState<Status | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [settings, setSettings] = useState<ArchiveConfig | null>(null)
  const [showGuide, setShowGuide] = useState(false)
  const [insight, setInsight] = useState<InsightState>({ busy: false })
  const [loading, setLoading] = useState(false)
  const [archiveErrors, setArchiveErrors] = useState<string[]>([])
  const [reprocess, setReprocess] = useState<{ busy: boolean; report?: ReprocessReport; error?: string }>({ busy: false })
  const [medicalReports, setMedicalReports] = useState<MedicalReport[]>([])
  const [uploadingMedical, setUploadingMedical] = useState(false)
  const [medicalError, setMedicalError] = useState<string | null>(null)
  const [monthlyResult, setMonthlyResult] = useState<MonthlyResult>(null)
  const [monthlyBusy, setMonthlyBusy] = useState(false)
  const currentMonth = new Date().toISOString().slice(0, 7)
  const selectedDay = useRef<string | null>(null)
  const reloading = useRef(false)
  const reload = useCallback(async (requestedDay?: string) => {
    if (requestedDay) selectedDay.current = requestedDay
    if (reloading.current) return
    reloading.current = true; setLoading(true)
    try {
      const current = await window.garmin.status(); setStatus(current)
      const state = current.archiveState ?? (current.archiveAvailable ? 'ready' : 'unreachable')
      if (state === 'not-created') { setDays([]); setSelected(null); setSelectedDayId(null); setSummary(null); return }
      if (state === 'unreachable') { setError(`Archive location unreachable: the folder containing ${current.archiveRoot} does not exist. If it is on an external or Google Drive, connect it; otherwise choose another archive folder in Settings.`); setDays([]); setSelected(null); setSelectedDayId(null); setSummary(null); return }
      const archive = await window.garmin.loadArchive()
      const items = archive.days
      setDays(items); setArchiveErrors(archive.errors)
      // Keep whatever day is already selected across a reload, even if it has no archived data; only
      // default to the most recent day the first time, before anything has been picked.
      const day = selectedDay.current ?? items[0]?.day
      selectedDay.current = day ?? null
      setSelectedDayId(day ?? null)
      setSelected(items.find(d => d.day === day) ?? null)
      setSummary(day ? await window.garmin.readSummary(day) : null)
      setError(null)
    } catch (cause) { setError(`Could not read the archive: ${String(cause)}`); setDays([]); setSelected(null); setSelectedDayId(null); setSummary(null) }
    finally { reloading.current = false; setLoading(false) }
  }, [])
  const selectDay = async (day: string) => {
    selectedDay.current = day; setSelectedDayId(day)
    const found = days.find(d => d.day === day) ?? null
    setSelected(found)
    try { setSummary(found ? await window.garmin.readSummary(day) : null) } catch (cause) { setError(`Could not read the summary: ${String(cause)}`) }
  }
  const onReprocess = async () => {
    setReprocess({ busy: true })
    try { const report = await window.garmin.reprocessArchive(); setReprocess({ busy: false, report }); await reload() }
    catch (cause) { setReprocess({ busy: false, error: String(cause) }) }
  }
  const reloadMedical = useCallback(async () => {
    try { setMedicalReports(await window.garmin.listMedicalReports()) } catch (cause) { setMedicalError(String(cause)) }
  }, [])
  const onUploadMedical = async () => {
    setUploadingMedical(true); setMedicalError(null)
    try { const report = await window.garmin.importMedicalReport(); if (report) await reloadMedical() }
    catch (cause) { setMedicalError(String(cause)) }
    finally { setUploadingMedical(false) }
  }
  const onRemoveMedical = async (id: string) => {
    try { await window.garmin.removeMedicalReport(id); await reloadMedical() }
    catch (cause) { setMedicalError(String(cause)) }
  }
  const onRegenerateMonth = async () => {
    setMonthlyBusy(true)
    try { setMonthlyResult(await window.garmin.regenerateMonthlySummary(currentMonth)) }
    catch (cause) { setMonthlyResult({ ok: false, reason: String(cause) }) }
    finally { setMonthlyBusy(false) }
  }
  useEffect(() => { void reload(); const timer = setInterval(() => void reload(), 30000); return () => clearInterval(timer) }, [reload])
  useEffect(() => {
    void reloadMedical()
    void window.garmin.monthlySummary(currentMonth).then(setMonthlyResult).catch(cause => setMonthlyResult({ ok: false, reason: String(cause) }))
  }, [reloadMedical, currentMonth])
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
    <Dashboard days={days} selected={selected} selectedDay={selectedDayId} summary={summary} status={status} error={error} onSelect={day => { setInsight({ busy: false }); void selectDay(day) }} insight={insight} onGenerateInsights={() => { void onGenerateInsights() }} loading={loading} archiveErrors={archiveErrors} reprocess={reprocess} onReprocess={() => { void onReprocess() }} onImport={() => { void onImport() }} onSettings={openSettings} onGuide={() => setShowGuide(true)}
      medicalReports={medicalReports} onUploadMedical={() => { void onUploadMedical() }} onRemoveMedical={id => { void onRemoveMedical(id) }} uploadingMedical={uploadingMedical} medicalError={medicalError}
      currentMonth={currentMonth} monthlyResult={monthlyResult} monthlyBusy={monthlyBusy} onRegenerateMonth={() => { void onRegenerateMonth() }} />
    {settings && <SettingsDialog settings={settings} setSettings={setSettings} onClose={() => setSettings(null)} onSave={() => { void save() }} onError={setError} onReload={() => { void reload() }} />}
    {showGuide && <SetupGuide onClose={() => setShowGuide(false)} />}

  </div>
}
