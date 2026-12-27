import { useState } from 'react'
import type { DayData, StrengthSet, StrengthWorkout } from '../../shared/archive'
import { summarizeDayWorkouts, workoutsOfDay, type DayWorkoutSummary } from '../../shared/hevy'
import { iconSport } from './CalendarNav'
import { existingInsights } from '../../shared/summary'
import { RouteMap } from './RouteMap'
import { SportIcon } from './SportIcon'
import { SummaryMarkdown } from './SummaryMarkdown'
import { describeSets } from '../../shared/workout'
import { describeAmount } from '../../shared/nutrition'

export type JournalTab = 'summary' | 'details' | 'map'
export interface InsightState { busy: boolean; ok?: boolean; message?: string }
interface Props {
  selected: DayData | null; summary: string | null
  /** The day that was clicked in the calendar, even when it has no archived data, so the empty state can name it. */
  day?: string | null
  insight?: InsightState; onGenerateInsights?: () => void; onSettings?: () => void
  tab?: JournalTab; onTab?: (tab: JournalTab) => void
}

const TABS: { id: JournalTab; label: string }[] = [
  { id: 'summary', label: 'Summary' },
  { id: 'details', label: 'Activities & data' },
  { id: 'map', label: 'Map & AI insights' },
]

function longDate(day: string): string {
  return new Date(`${day}T12:00:00Z`).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' })
}

function setLabel(set: StrengthSet): string {
  const parts: string[] = []
  if (set.weightKg !== undefined) parts.push(`${set.weightKg} kg`)
  if (set.reps !== undefined) parts.push(`${set.weightKg !== undefined ? '× ' : ''}${set.reps}${set.weightKg === undefined ? ' reps' : ''}`)
  if (set.durationSeconds !== undefined) parts.push(`${set.durationSeconds} s`)
  if (set.distanceMeters !== undefined) parts.push(`${set.distanceMeters} m`)
  return parts.join(' ') || '—'
}
/** Exercises and sets of a Hevy workout. */
export function WorkoutDetail({ workout }: { workout: StrengthWorkout }) {
  return <div className="workout-detail">
    <div className="workout-head"><strong>{workout.title}</strong><small>{workout.exercises.length} exercises · {workout.totalSets} sets · {workout.totalReps} reps · {workout.volumeKg.toLocaleString()} kg volume</small></div>
    {workout.description && <p className="subtle">{workout.description}</p>}
    <table className="workout-table"><thead><tr><th scope="col">Exercise</th><th scope="col">Sets</th></tr></thead><tbody>
      {workout.exercises.map((exercise, i) => <tr key={`${exercise.title}-${i}`}>
        <th scope="row">{exercise.title}{exercise.notes && <small>{exercise.notes}</small>}</th>
        <td>{exercise.sets.map((set, j) => <span key={j} className={`set-chip set-${set.type}`} title={set.type + (set.rpe !== undefined ? ` · RPE ${set.rpe}` : '')}>{setLabel(set)}</span>)}</td>
      </tr>)}
    </tbody></table>
  </div>
}

/** Every exercise done on the day, grouped across all of its Hevy workouts, with sets/reps/volume totalled. */
function DayWorkoutsCard({ summary }: { summary: DayWorkoutSummary }) {
  return <div className="workout-day-summary" aria-label="Today's strength training">
    <div className="workout-head"><strong>Today's lifting</strong><small>{summary.workouts} {summary.workouts === 1 ? 'workout' : 'workouts'} · {summary.exercises.length} {summary.exercises.length === 1 ? 'exercise' : 'exercises'} · {summary.totalSets} sets · {summary.totalReps} reps · {summary.volumeKg.toLocaleString()} kg volume</small></div>
    <table className="workout-table workout-summary-table"><thead><tr><th scope="col">Exercise</th><th scope="col">Sets</th><th scope="col">Reps</th><th scope="col">Top set</th><th scope="col">Volume</th></tr></thead><tbody>
      {summary.exercises.map(e => <tr key={e.title}>
        <th scope="row">{e.title}</th>
        <td>{e.sets}</td>
        <td>{e.reps || '—'}</td>
        <td>{e.maxWeightKg !== undefined ? `${e.maxWeightKg} kg` : '—'}</td>
        <td>{e.volumeKg ? `${e.volumeKg.toLocaleString()} kg` : '—'}</td>
      </tr>)}
    </tbody></table>
  </div>
}

/** The selected day, in tabs: its Markdown summary, what was recorded, and the route map beside the AI commentary. */
export function DayJournal({ selected, summary, day, insight, onGenerateInsights, onSettings, tab: controlled, onTab }: Props) {
  const [own, setOwn] = useState<JournalTab>('summary')
  const tab = controlled ?? own
  const choose = (next: JournalTab): void => { setOwn(next); onTab?.(next) }
  const [routeChoice, setRouteChoice] = useState<string | null>(null)
  const routed = selected?.activities.filter(a => (a.trackPoints ?? 0) > 1) ?? []
  const route = routed.find(a => a.id === routeChoice) ?? routed[0]
  const dayWorkouts = selected ? workoutsOfDay(selected) : []
  const workoutSummary = dayWorkouts.length ? summarizeDayWorkouts(dayWorkouts) : null
  const commentary = existingInsights(summary)

  const generate = selected && onGenerateInsights && <button type="button" className="secondary-button" disabled={insight?.busy} onClick={onGenerateInsights}>{insight?.busy ? 'Asking AI… (can take a minute)' : commentary ? '↻ Regenerate AI insights' : '✦ Generate AI insights'}</button>
  const insightStatus = insight?.message && <div className={insight.ok ? 'ai-status ok' : 'ai-status failed'} role="status">{insight.message}{!insight.ok && onSettings && <button type="button" className="error-action" onClick={onSettings}>Open settings</button>}</div>

  return <section className="panel daily-panel" aria-label="Daily journal">
    <div className="panel-head">
      <div><span className="section-kicker">DAILY JOURNAL</span><h2>{selected ? longDate(selected.day) : day ? longDate(day) : 'Select a day in the calendar'}</h2></div>
      {selected && <div className="day-badges">{selected.activities.map(a => <span key={a.id} className="day-badge" title={a.sport}><SportIcon sport={iconSport(a)} size={13} /> {a.workout ? a.workout.title : a.sport}</span>)}</div>}
    </div>
    {!selected ? <div className="empty-chart">{day ? 'No data recorded for this day.' : 'Pick a day in the calendar to see its readings.'}</div> : <>
      <div className="tabs" role="tablist" aria-label="Day views">
        {TABS.map(t => <button key={t.id} type="button" role="tab" aria-selected={tab === t.id} className={tab === t.id ? 'tab active' : 'tab'} onClick={() => choose(t.id)}>
          {t.label}{t.id === 'map' && (routed.length || workoutSummary?.workouts) ? <span className="tab-count">{routed.length || workoutSummary?.workouts}</span> : null}
        </button>)}
      </div>

      {tab === 'summary' && <div role="tabpanel" className="tab-panel">
        {summary ? <SummaryMarkdown text={summary} /> : <p className="summary empty">No summary saved for this day yet.</p>}
      </div>}

      {tab === 'details' && <div role="tabpanel" className="tab-panel daily-columns">
        <div>
          <h3>Recorded on this day</h3>
          {selected.activities.length ? selected.activities.map(a => <div className="activity-entry" key={a.id}>
            <strong><SportIcon sport={iconSport(a)} size={14} /> {a.sport}{(a.trackPoints ?? 0) > 1 && <span className="route-badge">⌖ route</span>}{a.workout && <span className="route-badge">{a.source === 'hevy' ? 'Hevy' : 'Watch + Hevy'}</span>}</strong>
            {a.strength ? <span>{a.strength.name} · {a.strength.exercises.length} exercises · {a.strength.totalSets} working sets · {a.strength.totalVolumeKg.toLocaleString()} kg volume · {(a.durationSeconds / 60).toFixed(0)} min{a.avgHeartRateBpm !== undefined ? ` · ${a.avgHeartRateBpm} bpm avg` : ''}</span> :
            <span>{a.distanceMeters === undefined ? (a.source === 'hevy' ? 'Logged in Hevy, no watch recording' : 'Distance unavailable') : `${(a.distanceMeters / 1000).toFixed(2)} km`} · {(a.durationSeconds / 60).toFixed(0)} min{a.avgHeartRateBpm !== undefined ? ` · ${a.avgHeartRateBpm} bpm avg` : ''}{a.calories !== undefined ? ` · ${a.calories} kcal` : ''}</span>}
            {a.strength && <ul className="set-list">{a.strength.exercises.map((e, i) => <li key={i}><strong>{e.name}</strong> {describeSets(e.sets)}</li>)}</ul>}
            {a.workout && <WorkoutDetail workout={a.workout} />}
          </div>) : <p className="subtle">No activities in these files.</p>}
          <h3>Food &amp; drink</h3>
          {selected.nutrition?.length ? <>
            <div className="nutrition-totals">
              <div><strong>{selected.nutrition.reduce((sum, n) => sum + (n.volumeMl ?? 0), 0).toLocaleString()} ml</strong><small>Fluids logged</small></div>
              <div><strong>{selected.nutrition.length}</strong><small>{selected.nutrition.length === 1 ? 'item' : 'items'} logged</small></div>
            </div>
            <div className="nutrition-entries">
              {[...selected.nutrition].sort((a, b) => a.loggedAt.localeCompare(b.loggedAt)).map(n => <div className="nutrition-entry" key={n.id}>
                <div><strong>{n.name}</strong><small>{new Date(n.loggedAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })} · {n.category}</small></div>
                <span>{describeAmount(n)}</span>
              </div>)}
            </div>
          </> : <p className="subtle">Nothing logged on the phone's Food tab for this day.</p>}
          <h3>Data coverage</h3>
          {selected.coverage.length ? selected.coverage.map((c, i) => <div className="coverage-entry" key={`${c.kind}-${i}`}>{c.kind.replaceAll('_', ' ')} <span>{c.state}</span></div>) : <p className="subtle">No health records extracted.</p>}
          {!!selected.observations?.filter(o => o.kind.startsWith('sleep_level:')).length && <p className="subtle">{selected.observations.filter(o => o.kind.startsWith('sleep_level:')).length} sleep-level event(s) decoded · not a verified total sleep duration.</p>}
        </div>
        <div>
          <h3>Original backups</h3>
          {selected.sources.map(s => <div className="source-entry" key={s.sha256} title={s.sourcePath}>{s.originalName}<small>{s.source === 'hevy' || s.kind.startsWith('hevy') ? `Hevy ${s.kind === 'hevy-csv' ? 'CSV' : 'API'}` : s.kind} · SHA-256 {s.sha256.slice(0, 12)}…</small></div>)}
        </div>
      </div>}

      {tab === 'map' && <div role="tabpanel" className={route ? 'tab-panel map-and-ai with-route' : 'tab-panel map-and-ai'}>
        <div className="map-column">
          {routed.length > 1 && <div className="route-chooser" role="group" aria-label="Choose a route">{routed.map(a => <button type="button" key={a.id} className={route?.id === a.id ? 'chip active' : 'chip'} onClick={() => setRouteChoice(a.id)}>
            <SportIcon sport={a.sport} size={12} /> {new Date(a.startedAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}{a.distanceMeters !== undefined ? ` · ${(a.distanceMeters / 1000).toFixed(1)} km` : ''}
          </button>)}</div>}
          {route
            ? <RouteMap key={`${selected.day}|${route.id}`} day={selected.day} activity={route} />
            : workoutSummary
              ? <DayWorkoutsCard summary={workoutSummary} />
              : <div className="empty-chart route-empty">No GPS route on this day. Outdoor activities recorded with GPS show their route here; pool swims and indoor sessions have none.</div>}
          {route && workoutSummary && <DayWorkoutsCard summary={workoutSummary} />}
        </div>
        <aside className="ai-column" aria-label="AI insights">
          <div className="ai-column-head"><span className="section-kicker">AI INSIGHTS</span>{generate}</div>
          {insightStatus}
          {commentary ? <div className="summary markdown ai-commentary"><SummaryMarkdown text={commentary} /></div>
            : <p className="subtle">No AI commentary for this day yet. Generate it to read it here beside the route. Only daily totals are sent; the route never leaves your computer.</p>}
          <p className="subtle ai-disclaimer">AI-written, cautious and non-numeric by design. Not medical advice.</p>
        </aside>
      </div>}
    </>}
  </section>
}
