import type { DayData } from '../../shared/archive'
import { activitySeries, healthSeries, heartSeries, intensitySeries, stepSeries } from '../metrics'
import { ActivityChart } from './ActivityChart'
import { HeartRateChart, IntensityChart, StepsChart } from './DailyCharts'
import { HealthChart } from './HealthChart'

/** Archive-wide totals and trend charts. */
export function Trends({ days }: { days: DayData[] }) {
  const distance = activitySeries(days).reduce((sum, point) => sum + (point.value ?? 0), 0)
  const activities = new Set(days.flatMap(day => day.activities.map(activity => `${activity.sport}|${activity.startedAt}`))).size
  const stress = healthSeries(days, 'stress')
  const steps = stepSeries(days)
  const heartRate = heartSeries(days)
  const intensity = intensitySeries(days)
  const latest = days[0]?.day
  return <section className="trends" aria-label="Trends">
    <div className="section-title"><span className="section-kicker">YOUR ARCHIVE</span><h2>Trends</h2></div>
    <div className="metrics-grid" aria-label="Archive highlights">
      <div className="metric-card"><span>ARCHIVED DAYS</span><strong>{days.length}</strong><small>Days in your archive</small></div>
      <div className="metric-card"><span>TOTAL ACTIVITIES</span><strong>{activities}</strong><small>Recorded sessions</small></div>
      <div className="metric-card"><span>DISTANCE RECORDED</span><strong>{distance.toFixed(1)} <em>km</em></strong><small>Across archived activities</small></div>
      <div className="metric-card"><span>MOST RECENT</span><strong className="metric-date">{latest?.slice(5) ?? '—'}</strong><small>{latest ?? 'No archive data yet'}</small></div>
    </div>
    <div className="two-column">
      <section className="panel"><div className="panel-head"><div><span className="section-kicker">ACTIVITY / TRENDS</span><h2>Distance over time</h2></div><span className="panel-unit">kilometers</span></div>
        {days.length ? <ActivityChart data={activitySeries(days)} /> : <div className="empty-chart">Import your watch to see your activity trend.</div>}</section>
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
