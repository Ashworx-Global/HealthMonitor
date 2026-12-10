import { useState } from 'react'
import type { HevySettings, HevySyncReport } from '../../shared/archive'

export function hevyReportText(report: HevySyncReport): string {
  const from = report.sources.map(s => s === 'api' ? 'Hevy API' : `${report.files} CSV ${report.files === 1 ? 'file' : 'files'}`).join(' + ') || 'Hevy'
  const counts = `${report.imported} new, ${report.updated} updated, ${report.unchanged} unchanged${report.deleted ? `, ${report.deleted} removed` : ''}${report.pending ? `, ${report.pending} pending` : ''}`
  return `${from}: ${counts}${report.errors.length ? ` · ${report.errors.length} ${report.errors.length === 1 ? 'problem' : 'problems'}: ${report.errors.slice(0, 2).join(' · ')}${report.errors.length > 2 ? ' …' : ''}` : '.'}`
}

interface Props {
  value: HevySettings | undefined
  onChange: (next: HevySettings) => void
  /** Save the current Hevy settings before syncing, so Sync now uses what is on screen. */
  onSave: () => Promise<void>
  onImported?: () => void
}

/** Settings → Hevy: the API-key variable name (Pro), a watched CSV folder (free accounts), Sync now and Import CSV. */
export function HevySection({ value, onChange, onSave, onImported }: Props) {
  const [busy, setBusy] = useState(false)
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null)
  const run = async (task: () => Promise<HevySyncReport | null>): Promise<void> => {
    setBusy(true); setResult(null)
    try {
      const report = await task()
      if (report) { setResult({ ok: !report.errors.length, text: hevyReportText(report) }); onImported?.() }
    } catch (cause) { setResult({ ok: false, text: String(cause).replace(/^Error: (Error invoking remote method '[^']+': )?(Error: )?/, '') }) }
    finally { setBusy(false) }
  }
  return <div className="settings-divider" aria-label="Hevy">
    <h3>Hevy gym log</h3>
    <p className="hint">Back up workouts logged in the Hevy app beside your watch data. Sessions recorded on the watch at the same time are shown once, with heart rate from the watch and sets from Hevy.</p>
    <label>API key environment variable name <small>(Hevy Pro · the variable’s name, not the key)</small>
      <input placeholder="HEVY_API_KEY" value={value?.keyRef ?? ''} onChange={e => onChange({ ...value, keyRef: e.target.value })} /></label>
    <label>CSV export folder <small>(free accounts · watched for Hevy “Export workouts” files)</small>
      <input placeholder="/home/user/HevyExports" value={value?.csvFolder ?? ''} onChange={e => onChange({ ...value, csvFolder: e.target.value })} /></label>
    <div className="hevy-actions">
      <button type="button" className="secondary-button" disabled={busy} onClick={() => { void run(async () => { await onSave(); return window.garmin.syncHevy() }) }}>{busy ? 'Working…' : '↻ Sync Hevy now'}</button>
      <button type="button" className="secondary-button" disabled={busy} onClick={() => { void run(() => window.garmin.importHevyCsv()) }}>Import CSV…</button>
    </div>
    {result && <div className={result.ok ? 'ai-status ok' : 'ai-status failed'} role="status">{result.text}</div>}
  </div>
}
