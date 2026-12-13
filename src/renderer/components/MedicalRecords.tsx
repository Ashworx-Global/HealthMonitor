import type { MedicalReport } from '../../shared/archive'

const PARSE_LABEL: Record<MedicalReport['parse'], string> = {
  ok: 'Parsed',
  'no-text': 'No extractable text',
  error: 'Could not be read',
}

function ReportRow({ report, onRemove, busy }: { report: MedicalReport; onRemove: () => void; busy: boolean }) {
  return <div className="medical-report">
    <div className="medical-report-head">
      <div><strong>{report.originalName}</strong><small>Uploaded {new Date(report.uploadedAt).toLocaleDateString()}{report.reportDate ? ` · dated ${report.reportDate}` : ''}</small></div>
      <div className="medical-report-actions">
        <span className={report.parse === 'ok' ? 'pill muted' : 'pill muted failed'}>{PARSE_LABEL[report.parse]}</span>
        <button type="button" className="secondary-button" disabled={busy} onClick={onRemove}>Remove</button>
      </div>
    </div>
    {report.error && <p className="subtle">{report.error}</p>}
    {report.dataPoints.length > 0 && <table className="workout-table">
      <thead><tr><th scope="col">Value</th><th scope="col">Reading</th></tr></thead>
      <tbody>{report.dataPoints.map((p, i) => <tr key={i}><th scope="row">{p.metric}</th><td>{p.value}{p.unit ?? ''}</td></tr>)}</tbody>
    </table>}
    {report.parse === 'ok' && report.dataPoints.length === 0 && <p className="subtle">Text was extracted but no "label: value unit" lines were recognized automatically.</p>}
    <p className="subtle ai-disclaimer">Extracted automatically, not verified — check against the original file.</p>
  </div>
}

/** Archive-wide: upload medical reports (PDF/txt/md), parsed locally and indexed for the monthly summary. Nothing is sent anywhere. */
export function MedicalRecords({ reports, onUpload, onRemove, uploading, error }: { reports: MedicalReport[]; onUpload: () => void; onRemove: (id: string) => void; uploading: boolean; error?: string | null }) {
  return <section className="panel medical-records" aria-label="Medical records">
    <div className="panel-head">
      <div><span className="section-kicker">YOUR ARCHIVE</span><h2>Medical records</h2></div>
      <button type="button" className="secondary-button" disabled={uploading} onClick={onUpload}>{uploading ? 'Uploading…' : '+ Upload report'}</button>
    </div>
    {error && <div className="ai-status failed" role="status">{error}</div>}
    <p className="subtle">PDF, text or Markdown reports are copied into your archive (backed up with everything else) and parsed on this computer only — nothing is sent anywhere. Scanned/photographed reports with no selectable text are stored but not parsed.</p>
    {reports.length ? <div className="medical-report-list">{reports.map(r => <ReportRow key={r.id} report={r} onRemove={() => onRemove(r.id)} busy={uploading} />)}</div>
      : <div className="empty-chart">No medical reports uploaded yet.</div>}
  </section>
}
