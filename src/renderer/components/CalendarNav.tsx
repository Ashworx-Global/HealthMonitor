import { useEffect, useMemo, useState } from 'react'
import type { Activity, DayData } from '../../shared/archive'
import { SportIcon } from './SportIcon'

/** Sport used for an activity's icon: Hevy workouts are strength training. */
export const iconSport = (activity: Activity): string => activity.workout ? 'strength' : activity.sport
const WEEKDAYS = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su']
const monthKey = (day: string): string => day.slice(0, 7)
function shiftMonth(key: string, by: number): string {
  const [y, m] = key.split('-').map(Number)
  const date = new Date(Date.UTC(y, m - 1 + by, 1))
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`
}

/** Month calendar of the archive: activity days show their sport icon, health-only days a dot. */
export function CalendarNav({ days, selected, onSelect }: { days: DayData[]; selected: string | null; onSelect: (day: string) => void }) {
  const byDay = useMemo(() => new Map(days.map(d => [d.day, d])), [days])
  const latest = days[0]?.day ?? new Date().toISOString().slice(0, 10)
  const [month, setMonth] = useState(monthKey(selected ?? latest))
  // Follow the selection when it moves to another month (e.g. after an import).
  useEffect(() => { if (selected) setMonth(monthKey(selected)) }, [selected])

  const [year, mon] = month.split('-').map(Number)
  const first = new Date(Date.UTC(year, mon - 1, 1))
  const lead = (first.getUTCDay() + 6) % 7 // Monday-first
  const count = new Date(Date.UTC(year, mon, 0)).getUTCDate()
  const cells: (string | null)[] = [...Array(lead).fill(null), ...Array.from({ length: count }, (_, i) => `${month}-${String(i + 1).padStart(2, '0')}`)]
  const earliest = days[days.length - 1]?.day
  const activeDays = [...byDay.values()].filter(d => monthKey(d.day) === month && d.activities.length).length
  const label = first.toLocaleDateString(undefined, { month: 'long', year: 'numeric', timeZone: 'UTC' })

  return <div className="calendar" aria-label="Archive calendar">
    <div className="calendar-head">
      <button type="button" className="calendar-nav" aria-label="Previous month" disabled={!!earliest && month <= monthKey(earliest)} onClick={() => setMonth(shiftMonth(month, -1))}>‹</button>
      <div><strong>{label}</strong><small>{activeDays ? `${activeDays} active ${activeDays === 1 ? 'day' : 'days'}` : 'No activities'}</small></div>
      <button type="button" className="calendar-nav" aria-label="Next month" disabled={month >= monthKey(latest)} onClick={() => setMonth(shiftMonth(month, 1))}>›</button>
    </div>
    <div className="calendar-grid">
      {WEEKDAYS.map(w => <span key={w} className="calendar-weekday">{w}</span>)}
      {cells.map((day, i) => {
        if (!day) return <span key={`pad-${i}`} />
        const data = byDay.get(day)
        const n = Number(day.slice(8))
        if (!data) return <button type="button" key={day} title={`${day}: no data`} className={`calendar-day empty${selected === day ? ' selected' : ''}`} onClick={() => onSelect(day)}><span className="calendar-date">{n}</span></button>
        // A gym visit logged in Hevy shows the strength icon even when the watch recorded it as cardio or "generic".
        const sports = [...new Set(data.activities.map(iconSport))]
        const title = data.activities.length ? `${day}: ${data.activities.map(a => a.workout ? `${a.workout.title} (Hevy)` : a.sport).join(', ')}` : `${day}: health data`
        return <button type="button" key={day} title={title} className={`calendar-day has-data${data.activities.length ? ' has-activity' : ''}${selected === day ? ' selected' : ''}`} onClick={() => onSelect(day)}>
          <span className="calendar-date">{n}</span>
          {sports.length ? <span className="calendar-icons"><SportIcon sport={sports[0]} size={13} />{data.activities.length > 1 && <span className="calendar-more">{data.activities.length}</span>}</span> : <span className="calendar-dot" />}
        </button>
      })}
    </div>
    <div className="calendar-legend"><span><SportIcon sport="cycling" size={11} /> activity</span><span><SportIcon sport="strength" size={11} /> gym (Hevy)</span><span><span className="calendar-dot" /> health data</span></div>
  </div>
}
