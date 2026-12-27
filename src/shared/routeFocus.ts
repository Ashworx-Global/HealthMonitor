import type { TrackPoint } from './archive'

export type FocusKind = 'climb' | 'high-effort-low-speed' | 'lost-pace' | 'peak-effort' | 'stop'
/** A stretch of a route worth working on. Indexes refer to the track's points. */
export interface FocusArea { kind: FocusKind; title: string; metrics: string[]; advice: string; start: number; end: number; startMeters: number }

const STOPPED_MPS = 0.6, MIN_STOP_SECONDS = 60, MIN_SECONDS_LOST = 10, MAX_AREAS = 6

interface Bin { start: number; end: number; meters: number; seconds: number; heart: number | null; grade: number }
const speedOf = (bin: Bin): number => bin.meters / bin.seconds
const total = <T>(items: T[], value: (item: T) => number): number => items.reduce((sum, item) => sum + value(item), 0)

function metersBetween(a: TrackPoint, b: TrackPoint): number {
  const rad = Math.PI / 180
  const h = Math.sin((b[0] - a[0]) * rad / 2) ** 2 + Math.cos(a[0] * rad) * Math.cos(b[0] * rad) * Math.sin((b[1] - a[1]) * rad / 2) ** 2
  return 2 * 6371000 * Math.asin(Math.min(1, Math.sqrt(h)))
}
/** Distance from the start to each point, in metres. */
export function cumulativeMeters(points: TrackPoint[]): number[] {
  const result = [0]
  for (let i = 1; i < points.length; i++) result.push(result[i - 1] + metersBetween(points[i - 1], points[i]))
  return result
}
function percentile(values: number[], p: number): number {
  const sorted = [...values].sort((a, b) => a - b), at = (sorted.length - 1) * p, low = Math.floor(at)
  return low + 1 < sorted.length ? sorted[low] + (sorted[low + 1] - sorted[low]) * (at - low) : sorted[low]
}
function stopped(points: TrackPoint[], distance: number[], i: number): boolean {
  const seconds = points[i][2] - points[i - 1][2]
  return seconds > 0 && (distance[i] - distance[i - 1]) / seconds < STOPPED_MPS
}

/** Average altitude within 50 m either side, or null when the route has gaps in its altitude. */
function smoothedAltitude(points: TrackPoint[], distance: number[]): number[] | null {
  if (points.some(p => p[4] === null)) return null
  let from = 0, to = 0, sum = 0
  return points.map((_, i) => {
    while (to < points.length && distance[to] <= distance[i] + 50) sum += points[to++][4]!
    while (distance[from] < distance[i] - 50) sum -= points[from++][4]!
    return sum / (to - from)
  })
}

/** Cut the route into stretches of about 100 m or more, which smooths out GPS jitter. Standing still is left out. */
function makeBins(points: TrackPoint[], distance: number[]): Bin[] {
  const target = Math.max(100, distance[distance.length - 1] / 80)
  const altitude = smoothedAltitude(points, distance)
  const bins: Bin[] = []
  for (let start = 0, end = 0; start < points.length - 1; start = end) {
    let meters = 0, seconds = 0, heartSeconds = 0, heartSum = 0
    while (end < points.length - 1 && meters < target) {
      end++
      const dt = points[end][2] - points[end - 1][2]
      if (dt <= 0 || stopped(points, distance, end)) continue
      meters += distance[end] - distance[end - 1]
      seconds += dt
      const bpm = points[end][3]
      if (bpm !== null) { heartSum += bpm * dt; heartSeconds += dt }
    }
    // A short leftover at the finish is too small to judge.
    if (meters < target / 2 || seconds <= 0) continue
    const grade = altitude ? (altitude[end] - altitude[start]) / meters : 0
    bins.push({ start, end, meters, seconds, heart: heartSeconds > 0 ? heartSum / heartSeconds : null, grade: Math.min(0.4, Math.max(-0.4, grade)) })
  }
  return bins
}

/** Runs of neighbouring bins that all match. */
function groupsOf(bins: Bin[], match: (bin: Bin) => boolean): Bin[][] {
  const groups: Bin[][] = []
  let open = false
  for (const bin of bins) {
    if (!match(bin)) { open = false; continue }
    if (open) groups[groups.length - 1].push(bin); else groups.push([bin])
    open = true
  }
  return groups
}

function longestStop(points: TrackPoint[], distance: number[]): { start: number; end: number; seconds: number } | null {
  let best: { start: number; end: number; seconds: number } | null = null
  for (let i = 1; i < points.length; i++) {
    if (!stopped(points, distance, i)) continue
    const start = i - 1
    while (i + 1 < points.length && stopped(points, distance, i + 1)) i++
    const seconds = points[i][2] - points[start][2]
    if (seconds >= MIN_STOP_SECONDS && seconds > (best?.seconds ?? 0)) best = { start, end: i, seconds }
  }
  return best
}

const lengthText = (meters: number): string => meters < 1000 ? `${Math.round(meters / 10) * 10} m` : `${(meters / 1000).toFixed(1)} km`
function durationText(seconds: number): string { const s = Math.round(seconds); return s < 60 ? `${s} s` : `${Math.floor(s / 60)} min ${s % 60} s` }
function speedText(mps: number, cycling: boolean): string {
  if (cycling) return `${(mps * 3.6).toFixed(1)} km/h`
  const perKm = Math.round(1000 / mps)
  return `${Math.floor(perKm / 60)}:${String(perKm % 60).padStart(2, '0')} /km`
}

/**
 * Find the stretches of a GPS route where training effort would pay off. Everything is relative to the same
 * activity (its own typical flat speed and heart-rate spread), so no profile or zones are needed. Causes are
 * only suggested: GPS data cannot tell a headwind or traffic from tired legs.
 * dotnet/HealthMonitor.Core/RouteFocus.cs is the same analysis; keep the two in step.
 */
export function findFocusAreas(points: TrackPoint[], sport: string): FocusArea[] {
  if (points.length < 10) return []
  const distance = cumulativeMeters(points)
  if (distance[distance.length - 1] < 500) return []
  const bins = makeBins(points, distance)
  if (bins.length < 5) return []

  const cycling = /cycl|bik/i.test(sport)
  const flat = bins.filter(b => Math.abs(b.grade) < 0.02)
  const typical = percentile((flat.length >= 5 ? flat : bins).map(speedOf), 0.5)
  const hearts = bins.map(b => b.heart).filter((h): h is number => h !== null)
  // Without a real spread in heart rate, "high effort" would only be picking out noise.
  const hasHeart = hearts.length > 0 && hearts.length >= Math.floor(bins.length / 2) && percentile(hearts, 0.9) - percentile(hearts, 0.1) >= 8
  const high = hasHeart ? percentile(hearts, 0.6) : Infinity, peak = hasHeart ? percentile(hearts, 0.9) : Infinity
  const isHigh = (b: Bin): boolean => b.heart !== null && b.heart >= high

  const lost = (g: Bin[]): number => total(g, b => b.seconds) - total(g, b => b.meters) / typical
  const gain = (g: Bin[]): number => total(g, b => b.grade * b.meters)
  const candidates: FocusArea[] = []
  const add = (kind: FocusKind, title: string, advice: string, g: Bin[], extra?: string): void => {
    const meters = total(g, b => b.meters), withHeart = g.filter(b => b.heart !== null)
    const metrics = [lengthText(meters), ...(extra ? [extra] : []), speedText(meters / total(g, b => b.seconds), cycling), ...(withHeart.length ? [`${Math.round(total(withHeart, b => b.heart!) / withHeart.length)} bpm`] : [])]
    candidates.push({ kind, title, metrics, advice, start: g[0].start, end: g[g.length - 1].end, startMeters: distance[g[0].start] })
  }
  const top = (groups: Bin[][], score: (g: Bin[]) => number, least: number, count: number): Bin[][] => groups.filter(g => score(g) >= least).sort((a, b) => score(b) - score(a)).slice(0, count)

  for (const g of top(groupsOf(bins, b => b.grade >= 0.03), gain, 10, 2))
    add('climb', 'Climb', 'Repeat this hill at a steady effort to build climbing strength.', g, `+${Math.round(gain(g))} m at ${(gain(g) / total(g, b => b.meters) * 100).toFixed(1)}%`)
  for (const g of top(groupsOf(bins, b => isHigh(b) && speedOf(b) < typical * 0.9 && Math.abs(b.grade) < 0.03), lost, MIN_SECONDS_LOST, 1))
    add('high-effort-low-speed', 'High effort, low speed', 'Work on pacing: ease off earlier so speed holds here. Wind or surface may play a part.', g, `${durationText(lost(g))} lost`)
  for (const g of top(groupsOf(bins, b => !isHigh(b) && speedOf(b) < typical * 0.85 && Math.abs(b.grade) < 0.02), lost, MIN_SECONDS_LOST, 2))
    add('lost-pace', 'Lost pace', hasHeart ? 'Heart rate had room to spare. Hold your pace here, if traffic and turns allow.' : 'Slower than your typical flat pace. Hold it here, if traffic and turns allow.', g, `${durationText(lost(g))} lost`)
  for (const g of top(groupsOf(bins, b => b.heart !== null && b.heart >= peak), g => total(g, b => b.seconds * (b.heart! - peak + 1)), 0, 1))
    add('peak-effort', 'Hardest effort', 'Your highest sustained heart rate. A good stretch for intervals.', g)
  const stop = longestStop(points, distance)
  if (stop) candidates.push({ kind: 'stop', title: 'Longest stop', metrics: [`${durationText(stop.seconds)} standing still`], advice: 'Avoid breaking your rhythm here, if the stop was a choice.', start: stop.start, end: stop.end, startMeters: distance[stop.start] })

  // Candidates are in priority order; a stretch already called out is not called out twice.
  const chosen: FocusArea[] = []
  for (const c of candidates) {
    const length = Math.max(1, c.end - c.start)
    if (chosen.length < MAX_AREAS && chosen.every(o => Math.min(o.end, c.end) - Math.max(o.start, c.start) <= length * 0.3)) chosen.push(c)
  }
  return chosen.sort((a, b) => a.start - b.start)
}
