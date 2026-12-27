import { useMemo } from 'react'
import type { DayData } from '../../shared/archive'
import { activityTiming, NIGHT_END_HOUR, NIGHT_START_HOUR, overnightNights, sleepCoverage } from '../insights'

const hourLabel = (h: number): string => `${String(h).padStart(2, '0')}:00`
const plural = (n: number, one: string, many = `${one}s`): string => `${n} ${n === 1 ? one : many}`
const nightLabel = (night: string): string => new Date(`${night}T00:00:00Z`).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' })
const dash = (value: number | null, suffix = ''): string => value === null ? '—' : `${value}${suffix}`

function timingNote(t: { total: number; evening: number; morning: number; early: number }): string {
  if (t.total === 0) return 'No sessions recorded yet.'
  const parts: string[] = []
  if (t.early > 0) parts.push(`${t.early} of ${t.total} sessions (${Math.round(t.early / t.total * 100)}%) start before ${String(NIGHT_END_HOUR).padStart(2, '0')}:00, which means an early alarm. ${t.early / t.total > 0.25 ? 'With that rhythm, a steady early bedtime is the biggest sleep lever you have.' : ''}`.trim())
  if (t.evening > 0) parts.push(`${t.evening} start after 20:00${t.evening / t.total > 0.25 ? ': a lot of late training, so try moving some earlier if you wind down slowly.' : '.'}`)
  else parts.push(`None start after 20:00, so late training is not cutting into your wind-down.`)
  return parts.join(' ')
}

/**
 * Sleep and overnight recovery. The watch's sleep files carry only awake/unmeasurable markers (no duration or
 * stages), so this says what is and is not measurable, shows overnight readings when the watch captured any,
 * and adds the rhythm signals that sit around sleep: when you train and how often you rest.
 */
export function SleepPatterns({ days }: { days: DayData[] }) {
  const coverage = useMemo(() => sleepCoverage(days), [days])
  const nights = useMemo(() => overnightNights(days), [days])
  const timing = useMemo(() => activityTiming(days), [days])
  if (!days.length) return null
  const hasDuration = coverage.durationDays > 0
  const peak = Math.max(1, ...timing.byHour)
  const restDays = timing.archivedDays - timing.activeDays
  const isNight = (h: number) => h >= NIGHT_START_HOUR || h < NIGHT_END_HOUR

  return <section className="panel sleep-panel" aria-label="Sleep and recovery">
    <div className="panel-head"><div><span className="section-kicker">PATTERNS / SLEEP</span><h2>Sleep &amp; overnight recovery</h2></div><span className="panel-unit">verified readings only</span></div>

    <div className={`sleep-status ${hasDuration ? 'ok' : 'gap'}`} role="status">
      {hasDuration
        ? <p><strong>Sleep duration is available on {plural(coverage.durationDays, 'day')}.</strong></p>
        : <>
          <p><strong>Sleep length and stages are not in your watch’s files.</strong></p>
          <p>{coverage.filesDays
            ? `Your Forerunner saved sleep files for ${plural(coverage.filesDays, 'day')}, but they hold only ${plural(coverage.levelEvents, 'awake or unmeasurable marker')} (${coverage.awake} awake, ${coverage.unmeasurable} unmeasurable). There is no duration or stage data to decode, so we show nothing rather than guess.`
            : 'No sleep files have been imported yet. Import after a night wearing the watch to bed.'}</p>
        </>}
    </div>

    <div className="sleep-grid">
      <div className="sleep-card">
        <h3>Overnight readings <small>{NIGHT_START_HOUR}:00 to 0{NIGHT_END_HOUR}:00</small></h3>
        {nights.length === 0
          ? <p className="coverage-note">No nights with enough overnight heart rate, breathing or stress readings yet. Wear the watch to bed and import in the morning, and each night will show its lowest heart rate, breathing and stress here.</p>
          : <table className="night-table"><thead><tr><th>Night</th><th>Lowest HR</th><th>Avg HR</th><th>Breathing</th><th>Stress</th><th>Awake</th></tr></thead>
            <tbody>{nights.slice(0, 7).map(n => <tr key={n.night}><td>{nightLabel(n.night)}</td><td>{dash(n.lowestHr, ' bpm')}</td><td>{dash(n.avgHr, ' bpm')}</td><td>{dash(n.avgRespiration, '/min')}</td><td>{dash(n.avgStress)}</td><td>{n.awakeEvents || '—'}</td></tr>)}</tbody></table>}
      </div>

      <div className="sleep-card">
        <h3>When you train <small>start time of {plural(timing.total, 'session')}</small></h3>
        <div className="hour-bars" role="img" aria-label={`Sessions by start hour: ${timing.morning} before 10:00, ${timing.evening} from 20:00`}>
          {timing.byHour.map((count, hour) => <div key={hour} className="hour" title={`${hourLabel(hour)}: ${plural(count, 'session')}`}>
            <div className={`bar${hour >= 20 ? ' late' : isNight(hour) ? ' night' : ''}`} style={{ height: `${Math.max(count ? 4 : 0, Math.round(count / peak * 100))}%` }} />
            <span>{hour % 6 === 0 ? hour : ''}</span>
          </div>)}
        </div>
        <p className="hour-legend"><span className="key night" /> before {String(NIGHT_END_HOUR).padStart(2, '0')}:00 <span className="key late" /> from 20:00</p>
        <p className="coverage-note">{timingNote(timing)}</p>
      </div>

      <div className="sleep-card">
        <h3>Rest rhythm <small>last 28 days</small></h3>
        {timing.archivedDays === 0 ? <p className="coverage-note">No recent days in the archive.</p> : <>
          <p className="big-number">{timing.activeDays}<span> of {timing.archivedDays} archived days had a recorded activity</span></p>
          <p className="coverage-note">{restDays === 0 && timing.archivedDays >= 5 ? 'Every archived day in this window has a session. Make sure at least one day a week is genuinely easy; recovery is where the gains (and the sleep) come from.'
            : `${plural(restDays, 'archived day')} without a session in this window. Days that were never imported are not counted either way.`}</p></>}
      </div>

      <div className="sleep-card">
        <h3>Getting sleep data</h3>
        <ul className="tips">
          <li>Wear the watch to bed and keep sleep tracking switched on in its settings.</li>
          <li>Import first thing in the morning so the overnight monitoring file is captured.</li>
          <li>Heart rate, breathing and stress readings from the night then appear in the table on the left; nights where the watch captured too few readings are skipped.</li>
        </ul>
      </div>
    </div>
    <p className="coverage-note">Not medical advice. Nothing here is a sleep score; it only reports what your watch recorded.</p>
  </section>
}
