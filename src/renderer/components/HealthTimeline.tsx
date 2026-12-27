import { useMemo, useState } from 'react'
import { Bar, CartesianGrid, ComposedChart, Line, ReferenceLine, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { DayData } from '../../shared/archive'
import { addDays, findMarkers, timelinePoints, type Area, type Marker, type Severity, type TimelinePoint } from '../insights'

const RANGES = [['30', '30 days'], ['90', '90 days'], ['365', 'Year'], ['all', 'All']] as const
type Range = (typeof RANGES)[number][0]
const AREA_LABEL: Record<Area, string> = { training: 'Training', recovery: 'Recovery', stress: 'Stress', heart: 'Heart' }
const SEVERITY_COLOR: Record<Severity, string> = { improve: 'var(--hm-borderline)', good: 'var(--hm-in-range)', info: 'var(--hm-subtle)' }
const SYNC = 'health-timeline'
const margin = { top: 6, right: 12, left: 0, bottom: 0 }
const tooltipStyle = { background: 'var(--hm-surface)', border: '1px solid var(--hm-line-strong)', color: 'var(--hm-text)', fontSize: 12 }
const axisTick = { fontSize: 10 }
const longDay = (day: string): string => new Date(`${day}T00:00:00Z`).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })

interface Track { key: keyof TimelinePoint; label: string; unit: string; kind: 'bar' | 'line'; color: string; second?: { key: keyof TimelinePoint; label: string; color: string } }
const TRACKS: Track[] = [
  { key: 'activityMinutes', label: 'Activity', unit: 'min', kind: 'bar', color: 'var(--hm-vital)' },
  { key: 'heartAvg', label: 'Heart rate', unit: 'bpm', kind: 'line', color: 'var(--hm-out-of-range)', second: { key: 'restingHr', label: 'Resting', color: 'var(--hm-borderline)' } },
  { key: 'stress', label: 'Stress', unit: '', kind: 'line', color: 'var(--hm-insight)' },
  { key: 'steps', label: 'Steps', unit: 'steps', kind: 'bar', color: 'var(--hm-vital)' },
  { key: 'intensity', label: 'Intensity', unit: 'min', kind: 'bar', color: 'var(--hm-borderline)' },
]

/** Strongest marker on a day decides the dot colour. */
const rank: Record<Severity, number> = { improve: 0, good: 1, info: 2 }
const topSeverity = (markers: Marker[]): Severity => markers.reduce((best, m) => rank[m.severity] < rank[best] ? m.severity : best, markers[0].severity)

/**
 * All the data on one time axis, with the days worth a look marked on it. Tracks with no readings in the
 * period say so instead of drawing zeros. Clicking a dot or a list item focuses that day on every track.
 */
export function HealthTimeline({ days, onSelectDay }: { days: DayData[]; onSelectDay?: (day: string) => void }) {
  const [range, setRange] = useState<Range>('90')
  const [focus, setFocus] = useState<string | null>(null)
  const [showAll, setShowAll] = useState(false)
  const markers = useMemo(() => findMarkers(days), [days])
  const { points, visible } = useMemo(() => {
    if (!days.length) return { points: [] as TimelinePoint[], visible: [] as Marker[] }
    const sorted = days.map(d => d.day).sort()
    const last = sorted[sorted.length - 1]
    const from = range === 'all' ? sorted[0] : [sorted[0], addDays(last, -(Number(range) - 1))].sort().pop() as string
    return { points: timelinePoints(days, from, last), visible: markers.filter(m => m.day >= from && m.day <= last) }
  }, [days, markers, range])

  if (!days.length) return null
  const byDay = new Map<string, Marker[]>()
  for (const m of visible) byDay.set(m.day, [...(byDay.get(m.day) ?? []), m])
  const improve = visible.filter(m => m.severity === 'improve')
  const good = visible.filter(m => m.severity === 'good')
  const areaCounts = (Object.keys(AREA_LABEL) as Area[]).map(area => [area, improve.filter(m => m.area === area).length] as const).filter(([, n]) => n > 0)
  const withData = TRACKS.filter(t => points.some(p => p[t.key] !== null))
  const lastTrack = withData[withData.length - 1]
  const limit = showAll ? Infinity : 6
  const pick = (day: string) => setFocus(current => current === day ? null : day)
  const improveDays = [...new Set(improve.map(m => m.day))]
  const focusMarkers = focus ? byDay.get(focus) ?? [] : []

  const lines = (axisLabels: boolean) => <>
    {improveDays.map(day => <ReferenceLine key={day} x={day} stroke="var(--hm-borderline)" strokeOpacity={0.35} strokeDasharray="3 3" />)}
    {focus && <ReferenceLine x={focus} stroke="var(--hm-text)" strokeOpacity={0.8} />}
    <XAxis dataKey="day" scale="band" hide={!axisLabels} tickFormatter={(s: string) => s.slice(5)} minTickGap={32} tick={axisTick} stroke="var(--hm-subtle)" tickLine={false} />
  </>

  return <section className="panel timeline-panel" aria-label="Health timeline">
    <div className="panel-head"><div><span className="section-kicker">PATTERNS / TIMELINE</span><h2>Health timeline</h2></div>
      <div className="seg" role="group" aria-label="Time range">{RANGES.map(([value, label]) => <button key={value} type="button" className={range === value ? 'on' : ''} aria-pressed={range === value} onClick={() => setRange(value)}>{label}</button>)}</div></div>
    <p className="timeline-lede">Everything we have on one time axis. Dots mark days worth a look: <span className="dot improve" /> to work on, <span className="dot good" /> going well. Click a dot to focus it across every track.</p>

    <div className="timeline-summary" aria-label="Summary">
      <span className="chip improve"><strong>{improve.length}</strong> to work on</span>
      <span className="chip good"><strong>{good.length}</strong> going well</span>
      {areaCounts.map(([area, n]) => <span key={area} className="chip"><strong>{n}</strong> {AREA_LABEL[area].toLowerCase()}</span>)}
    </div>

    <div className="timeline-track">
      <div className="track-label">Markers</div>
      {/* Plot area = chart width minus the 44px axis on the left and the 12px right margin, so dots sit on the same days as the bars. */}
      <div className="marker-lane" role="group" aria-label="Days worth a look">
        {[...byDay].map(([day, here]) => {
          const index = points.findIndex(p => p.day === day)
          if (index < 0) return null
          const severity = topSeverity(here)
          return <button key={day} type="button" className={`lane-dot ${severity}${day === focus ? ' on' : ''}`} style={{ left: `${(index + 0.5) / points.length * 100}%` }}
            aria-pressed={day === focus} aria-label={`${longDay(day)}: ${here.map(m => m.title).join('; ')}`} title={`${longDay(day)}\n${here.map(m => m.title).join('\n')}`} onClick={() => pick(day)} />
        })}
      </div>
    </div>

    {focusMarkers.length > 0 && <div className="timeline-focus" role="status">
      <div><strong>{longDay(focus as string)}</strong>{focusMarkers.map(m => <p key={m.id}><span className={`chip ${m.severity}`}>{AREA_LABEL[m.area]}</span> <strong>{m.title}.</strong> {m.detail}</p>)}</div>
      {onSelectDay && <button type="button" className="settings-button" onClick={() => { onSelectDay(focus as string); document.querySelector('.content')?.scrollTo({ top: 0, behavior: 'smooth' }) }}>Open this day</button>}
    </div>}

    {TRACKS.map(track => {
      if (!withData.includes(track)) return <div key={track.key} className="timeline-track muted"><div className="track-label">{track.label}</div><div className="track-empty">No readings in this period. Gaps are shown as gaps, never as zero.</div></div>
      const isLast = track === lastTrack
      const Series = track.kind === 'bar'
        ? <Bar name={track.label} dataKey={track.key} fill={track.color} radius={[3, 3, 0, 0]} isAnimationActive={false} />
        : <Line name={track.label} type="monotone" dataKey={track.key} stroke={track.color} strokeWidth={2} dot={{ r: 2.5 }} connectNulls={false} isAnimationActive={false} />
      return <div key={track.key} className="timeline-track">
        <div className="track-label">{track.label}{track.unit && <small> {track.unit}</small>}</div>
        <div className="chart" role="img" aria-label={`${track.label} by day, gaps represent unavailable data`}>
          <ResponsiveContainer width="100%" height={isLast ? 118 : 92}>
            <ComposedChart data={points} margin={margin} syncId={SYNC}>
              <CartesianGrid stroke="var(--hm-line)" strokeDasharray="3 5" vertical={false} />
              <YAxis width={44} tick={axisTick} stroke="var(--hm-subtle)" tickLine={false} allowDecimals={false} domain={track.kind === 'line' ? ['dataMin - 5', 'dataMax + 5'] : [0, 'auto']} />
              {lines(isLast)}
              <Tooltip cursor={{ fill: 'var(--hm-cursor)' }} contentStyle={tooltipStyle} labelFormatter={label => longDay(String(label))} formatter={(value, name) => [`${value}${track.unit ? ` ${track.unit}` : ''}`, name]} />
              {Series}
              {track.second && <Line name={track.second.label} type="monotone" dataKey={track.second.key} stroke={track.second.color} strokeWidth={2} strokeDasharray="5 4" dot={{ r: 2 }} connectNulls={false} isAnimationActive={false} />}
            </ComposedChart>
          </ResponsiveContainer>
        </div>
      </div>
    })}

    <div className="timeline-lists">
      <MarkerList title="Areas to work on" empty="Nothing flagged in this period." markers={improve.slice(0, limit)} total={improve.length} focus={focus} onPick={pick} />
      <MarkerList title="Going well" empty="Nothing to celebrate in this period yet." markers={good.slice(0, limit)} total={good.length} focus={focus} onPick={pick} />
    </div>
    {(improve.length > 6 || good.length > 6) && <button type="button" className="settings-button timeline-more" onClick={() => setShowAll(v => !v)}>{showAll ? 'Show fewer' : 'Show all'}</button>}
    <p className="coverage-note">Markers come from your recorded activities and verified watch readings only, and they are prompts for attention rather than medical advice. Days that were never imported are unknown, not rest days.</p>
  </section>
}

function MarkerList({ title, empty, markers, total, focus, onPick }: { title: string; empty: string; markers: Marker[]; total: number; focus: string | null; onPick: (day: string) => void }) {
  return <div className="marker-list"><h3>{title} <small>{total}</small></h3>
    {markers.length === 0 ? <p className="coverage-note">{empty}</p> : <ul>{markers.map(m => <li key={m.id}>
      <button type="button" className={`marker-row${focus === m.day ? ' on' : ''}`} aria-pressed={focus === m.day} onClick={() => onPick(m.day)}>
        <span className={`dot ${m.severity}`} /><span className="marker-body"><strong>{m.title}</strong><small>{longDay(m.day)} · {AREA_LABEL[m.area]}</small></span>
      </button></li>)}</ul>}
  </div>
}
