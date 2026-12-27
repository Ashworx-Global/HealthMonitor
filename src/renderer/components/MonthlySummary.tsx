import type { MonthlySummary as MonthlySummaryData } from '../../shared/archive'

type Result = MonthlySummaryData | { ok: false; reason: string; skipped?: boolean } | null

function monthLabel(month: string): string {
  return new Date(`${month}-01T12:00:00Z`).toLocaleDateString(undefined, { month: 'long', year: 'numeric', timeZone: 'UTC' })
}

/** Archive-wide: a cached, regenerate-on-demand AI summary and improvement suggestions for the current month. */
export function MonthlySummary({ month, result, busy, onRegenerate, onSettings }: { month: string; result: Result; busy: boolean; onRegenerate: () => void; onSettings?: () => void }) {
  const failed = result && !('schemaVersion' in result) ? result : null
  const summary = result && 'schemaVersion' in result ? result : null
  return <section className="panel monthly-summary" aria-label="Monthly summary">
    <div className="panel-head">
      <div><span className="section-kicker">YOUR ARCHIVE</span><h2>{monthLabel(month)} summary</h2></div>
      <button type="button" className="secondary-button" disabled={busy} onClick={onRegenerate}>{busy ? 'Asking AI… (can take a minute)' : summary ? '↻ Regenerate' : '✦ Generate summary'}</button>
    </div>
    {failed && <div className={failed.skipped ? 'ai-status' : 'ai-status failed'} role="status">{failed.reason}{!failed.skipped && onSettings && <button type="button" className="error-action" onClick={onSettings}>Open settings</button>}</div>}
    {summary ? <>
      <p className="summary">{summary.summary}</p>
      {summary.suggestions.length > 0 && <>
        <h3>Areas to improve</h3>
        <ul className="set-list">{summary.suggestions.map((s, i) => <li key={i}>{s}</li>)}</ul>
      </>}
      <p className="subtle">Based on {summary.basedOnDays.length} archived {summary.basedOnDays.length === 1 ? 'day' : 'days'}{summary.basedOnReports.length ? ` and ${summary.basedOnReports.length} medical ${summary.basedOnReports.length === 1 ? 'report' : 'reports'}` : ''}. Regenerated whenever new data lands this month.</p>
    </> : !failed && <p className="subtle">No summary generated yet for this month.</p>}
    <p className="subtle ai-disclaimer">AI-written, cautious and non-numeric by design. Not medical advice.</p>
  </section>
}
