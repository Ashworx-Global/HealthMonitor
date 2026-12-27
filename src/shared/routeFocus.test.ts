import { expect, it } from 'vitest'
import type { TrackPoint } from './archive'
import { cumulativeMeters, findFocusAreas } from './routeFocus'

/** An 8 km ride north, one point every 20 m; `at` gives the speed, heart rate and gradient at each distance. */
function ride(at: (m: number) => [speed: number, heart: number | null, grade: number], stopAt?: number): TrackPoint[] {
  const points: TrackPoint[] = []
  let elapsed = 0, altitude = 50
  for (let m = 0; m <= 8000; m += 20) {
    const [speed, heart, grade] = at(m)
    if (m) { elapsed += 20 / speed; altitude += 20 * grade }
    points.push([51.5 + m / 111195, -0.16, elapsed, heart, altitude])
    if (m === stopAt) points.push([51.5 + m / 111195, -0.16, elapsed += 90, heart, altitude])
  }
  return points
}
const varied = (m: number): [number, number, number] => m > 1000 && m <= 1600 ? [4, 150, 0.06] : m > 3000 && m <= 3500 ? [4.5, 120, 0] : m > 5000 && m <= 5500 ? [5, 165, 0] : [8, 135, 0]

it('finds the hill, the easy slow stretch, the hard slow stretch and the stop, in route order', () => {
  const areas = findFocusAreas(ride(varied, 7000), 'cycling')
  expect(areas.map(a => [a.kind, Math.round(a.startMeters / 500) / 2])).toEqual([['climb', 1], ['lost-pace', 3], ['high-effort-low-speed', 5], ['stop', 7]])
  expect(areas[0].metrics).toEqual(['600 m', expect.stringMatching(/^\+3\d m at 5\.\d%$/), expect.stringContaining('km/h'), expect.stringContaining('bpm')])
  expect(areas[3].metrics).toEqual(['1 min 30 s standing still'])
})
it('calls out nothing on a steady ride or a very short track', () => {
  expect(findFocusAreas(ride(() => [8, 135, 0]), 'cycling')).toEqual([])
  expect(findFocusAreas(ride(varied).slice(0, 9), 'cycling')).toEqual([])
})
it('works without heart rate or altitude, and gives pace for runs', () => {
  const points = ride(m => [varied(m)[0], null, 0]).map(p => [p[0], p[1], p[2], null, null] as TrackPoint)
  const areas = findFocusAreas(points, 'running')
  expect(areas.map(a => a.kind)).toEqual(['lost-pace', 'lost-pace'])
  expect(areas[0].metrics.at(-1)).toMatch(/^\d:\d\d \/km$/)
})
it('measures distance along the route', () => {
  expect(cumulativeMeters(ride(varied)).at(-1)).toBeCloseTo(8000, -1)
})
