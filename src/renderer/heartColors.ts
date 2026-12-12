import type { TrackPoint } from '../shared/archive'

/** Blue (low) → cyan → yellow → orange → red (high). */
export const HEART_STOPS = ['#3b82f6', '#22d3ee', '#facc15', '#f97316', '#ef4444']
export const NO_HEART = '#7f968d'

function hex(color: string): [number, number, number] { return [1, 3, 5].map(i => parseInt(color.slice(i, i + 2), 16)) as [number, number, number] }
/** Colour for t in [0, 1] along HEART_STOPS. */
export function heartColor(t: number): string {
  const x = Math.min(1, Math.max(0, t)) * (HEART_STOPS.length - 1)
  const i = Math.min(HEART_STOPS.length - 2, Math.floor(x)), f = x - i
  const a = hex(HEART_STOPS[i]), b = hex(HEART_STOPS[i + 1])
  return `#${a.map((v, k) => Math.round(v + (b[k] - v) * f).toString(16).padStart(2, '0')).join('')}`
}

function percentile(sorted: number[], p: number): number {
  const at = (sorted.length - 1) * p, lo = Math.floor(at), hi = Math.ceil(at)
  return sorted[lo] + (sorted[hi] - sorted[lo]) * (at - lo)
}

/** The ride's own low/high, using the 5th–95th percentile so one spike or dropout does not flatten the colours. */
export function heartRange(points: TrackPoint[]): { low: number; high: number } | null {
  const values = points.map(p => p[3]).filter((v): v is number => v !== null).sort((a, b) => a - b)
  if (values.length < 2) return null
  const low = Math.round(percentile(values, 0.05)), high = Math.round(percentile(values, 0.95))
  return high > low ? { low, high } : { low: low - 1, high: high + 1 }
}

/** Colour for a single reading, on the same low/high scale as heartRuns. */
export function heartPointColor(bpm: number | null, range: { low: number; high: number }): string {
  if (bpm === null) return NO_HEART
  return heartColor((bpm - range.low) / (range.high - range.low))
}

export interface HeartRun { color: string; bpm: number | null; line: [number, number][] }
const BUCKETS = 12
/**
 * Split a route into runs of similar heart rate. Each segment takes the average of its two end points;
 * neighbouring segments in the same colour band are merged so the map draws dozens of lines, not hundreds.
 */
export function heartRuns(points: TrackPoint[], range: { low: number; high: number }): HeartRun[] {
  const runs: HeartRun[] = []
  for (let i = 1; i < points.length; i++) {
    const a = points[i - 1], b = points[i]
    const values = [a[3], b[3]].filter((v): v is number => v !== null)
    const bpm = values.length ? values.reduce((s, v) => s + v, 0) / values.length : null
    const bucket = bpm === null ? -1 : Math.round(Math.min(1, Math.max(0, (bpm - range.low) / (range.high - range.low))) * BUCKETS)
    const color = bucket < 0 ? NO_HEART : heartColor(bucket / BUCKETS)
    const last = runs[runs.length - 1]
    if (last && last.color === color) { last.line.push([b[0], b[1]]); if (bpm !== null) last.bpm = last.bpm === null ? bpm : (last.bpm + bpm) / 2 }
    else runs.push({ color, bpm, line: [[a[0], a[1]], [b[0], b[1]]] })
  }
  return runs
}
