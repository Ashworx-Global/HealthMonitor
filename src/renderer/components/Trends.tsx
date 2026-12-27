import { useState } from 'react'
import type { DayData } from '../../shared/archive'
import { activityRows, activitySeries, healthSeries, weeklyDistanceSeries, heartSeries, intensitySeries, stepSeries } from '../metrics'
import { ActivityChart } from './ActivityChart'
import { HeartRateChart, IntensityChart, StepsChart } from './DailyCharts'
import { HealthChart } from './HealthChart'
import { SportIcon } from './SportIcon'

type Drill = 'days' | 'activities' | 'distance'
const fmtDuration = (s: number | null) => s ? `${Math.floor(s / 3600) ? `${Math.floor(s / 3600)}h ` : ''}${Math.round((s % 3600) / 60)}m` : '—'

/** What the totals cards open: the rows behind each number, each jumping to that day. */
function DrillDown({ kind, days, onPick }: { kind: Drill; days: DayData[]; onPick: (day: string) => void }) {
  if (kind === 'days') {
    const rows = [...days].sort((a, b) => b.day.localeCompare(a.day))
    return <ul className="drill-list" aria-label="Archived days">{rows.map(d => <li key={d.day}><button type="button" className="drill-row" onClick={() => onPick(d.day)}><strong>{d.day}</strong><span>{d.activities.length ? `${d.activities.length} ${d.activities.length === 1 ? 'activity' : 'activities'}` : 'health data only'}</span></button></li>)}</ul>
  }
  const rows = activityRows(days).filter(r => kind === 'activities' || r.distanceKm)
  if (!rows.length) return <p className="coverage-note">Nothing to list yet.</p>
  return <ul className="drill-list" aria-label={kind === 'distance' ? 'Activities with distance' : 'All activities'}>{rows.map(r => <li key={`${r.sport}|${r.startedAt}`}><button type="button" className="drill-row" onClick={() => onPick(r.day)}><strong>{r.day}</strong><span className="drill-sport"><SportIcon sport={r.sport} size={14} /> {r.sport}</span><span>{fmtDuration(r.durationSeconds)}</span><span>{r.distanceKm ? `${r.distanceKm} km` : '—'}</span></button></li>)}</ul>
}

/** Archive-wide totals and trend charts. */
export function Trends({ days, onSelectDay }: { days: DayData[]; onSelectDay?: (day: string) => void }) {
  const [drill, setDrill] = useState<Drill | null>(null)
  const jump = (day: string) => { onSelectDay?.(day); document.querySelector('.content')?.scrollTo({ top: 0, behavior: 'smooth' }) }
  const distance = activitySeries(days).reduce((sum, point) => sum + (point.value ?? 0), 0)
  const activities = new Set(days.flatMap(day => day.activities.map(activity => `${activity.sport}|${activity.startedAt}`))).size
  const weeklyDistance = weeklyDistanceSeries(days)
  const stress = healthSeries(days, 'stress')
  const steps = stepSeries(days)
  const heartRate = heartSeries(days)
  const intensity = intensitySeries(days)
  const latest = days[0]?.day
  return <section className="trends" aria-label="Trends">
    <div className="section-title"><span className="section-kicker">YOUR ARCHIVE</span><h2>Trends</h2></div>
    <div className="metrics-grid" aria-label="Archive highlights">
      <button type="button" className={`metric-card metric-action${drill === 'days' ? ' open' : ''}`} aria-expanded={drill === 'days'} onClick={() => setDrill(drill === 'days' ? null : 'days')}><span>ARCHIVED DAYS</span><strong>{days.length}</strong><small>Days in your archive · tap to list</small></button>
      <button type="button" className={`metric-card metric-action${drill === 'activities' ? ' open' : ''}`} aria-expanded={drill === 'activities'} onClick={() => setDrill(drill === 'activities' ? null : 'activities')}><span>TOTAL ACTIVITIES</span><strong>{activities}</strong><small>Recorded sessions · tap to list</small></button>
      <button type="button" className={`metric-card metric-action${drill === 'distance' ? ' open' : ''}`} aria-expanded={drill === 'distance'} onClick={() => setDrill(drill === 'distance' ? null : 'distance')}><span>DISTANCE RECORDED</span><strong>{distance.toFixed(1)} <em>km</em></strong><small>Across archived activities · tap to list</small></button>
      <button type="button" className="metric-card metric-action" disabled={!latest} onClick={() => latest && jump(latest)}><span>MOST RECENT</span><strong className="metric-date">{latest?.slice(5) ?? '—'}</strong><small>{latest ? `${latest} · open this day` : 'No archive data yet'}</small></button>
    </div>
    {drill && <section className="panel drill-panel" aria-live="polite"><div className="panel-head"><div><span className="section-kicker">YOUR ARCHIVE</span><h2>{drill === 'days' ? 'Archived days' : drill === 'activities' ? 'All activities' : 'Activities with distance'}</h2></div><button type="button" className="settings-button" onClick={() => setDrill(null)}>Close</button></div><DrillDown kind={drill} days={days} onPick={jump} /></section>}
    <div className="two-column">
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">ACTIVITY / TRENDS</span><h2>Distance over time</h2></div><span className="panel-unit">kilometers per week</span></div>
        {weeklyDistance.length ? <ActivityChart data={weeklyDistance} /> : <div className="empty-chart">{days.length ? 'No distance recorded yet. Rides, runs and swims with GPS appear here; strength sessions have no distance.' : 'Import your watch to see your activity trend.'}</div>}</section>
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">HEALTH / COVERAGE</span><h2>Stress readings</h2></div><span className="panel-unit">available data only</span></div>
        {stress.some(p => p.value !== null) ? <HealthChart data={stress} label="Stress reading" /> : <div className="empty-chart">No verified stress values in this archive yet. Missing values are not zero.</div>}
        <p className="coverage-note">Sleep and health data appear only when the FIT files contain metrics we can verify.</p></section>
    </div>
    <div className="three-column">
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">DAILY / MOVEMENT</span><h2>Steps</h2></div><span className="panel-unit">per day</span></div>
        {steps.some(p => p.value !== null) ? <StepsChart data={steps} /> : <div className="empty-chart">No step counts in this archive yet. Steps come from the watch’s Monitor files.</div>}</section>
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">DAILY / HEART</span><h2>Heart rate</h2></div><span className="panel-unit">bpm</span></div>
        {heartRate.some(p => p.average !== null || p.resting !== null) ? <HeartRateChart data={heartRate} /> : <div className="empty-chart">No all-day heart rate in this archive yet. Missing values are not zero.</div>}</section>
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">DAILY / EFFORT</span><h2>Intensity minutes</h2></div><span className="panel-unit">vigorous counts double</span></div>
        {intensity.some(p => p.moderate !== null) ? <IntensityChart data={intensity} /> : <div className="empty-chart">No intensity minutes in this archive yet.</div>}</section>
    </div>
  </section>
}
