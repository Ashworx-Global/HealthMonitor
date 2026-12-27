import type * as Leaflet from 'leaflet'
import type { TrackPoint } from '../shared/archive'

export interface Arrow { x: number; y: number; /** Direction of travel in degrees, clockwise from right. */ angle: number }
type XY = { x: number; y: number }

/** Pixels between arrows, distance from the line, and how far either side to look for the direction (which smooths GPS jitter). */
const SPACING = 60, OFFSET = 13, REACH = 8
/** Arrows closer than this to another arrow or a marker are left out. */
const CLEAR = 17

/**
 * Evenly spaced arrows along a line of screen points. They sit just left of the direction of travel, so
 * going out and coming back along one road gives two separate rows instead of arrows on top of each other.
 * dotnet/HealthMonitor.Desktop/RouteMapCanvas.cs draws the same arrows.
 */
export function arrowsAlong(points: XY[], visible: (p: XY) => boolean, avoid: XY[] = []): Arrow[] {
  const along = [0]
  for (let i = 1; i < points.length; i++) along.push(along[i - 1] + Math.hypot(points[i].x - points[i - 1].x, points[i].y - points[i - 1].y))
  const total = along[along.length - 1]
  const arrows: Arrow[] = []
  let segment = 1
  const at = (distance: number): XY => {
    while (segment < points.length - 1 && along[segment] < distance) segment++
    while (segment > 1 && along[segment - 1] > distance) segment--
    const a = points[segment - 1], b = points[segment], length = along[segment] - along[segment - 1]
    const f = length ? (distance - along[segment - 1]) / length : 0
    return { x: a.x + (b.x - a.x) * f, y: a.y + (b.y - a.y) * f }
  }
  for (let d = SPACING / 2; d < total; d += SPACING) {
    if (!visible(at(d))) continue
    const from = at(Math.max(0, d - REACH)), middle = at(d), to = at(Math.min(total, d + REACH))
    const dx = to.x - from.x, dy = to.y - from.y, length = Math.hypot(dx, dy)
    if (length < REACH) continue // doubling back on itself: no clear direction here
    const x = middle.x + dy / length * OFFSET, y = middle.y - dx / length * OFFSET
    if ([...avoid, ...arrows].some(p => Math.hypot(p.x - x, p.y - y) < CLEAR)) continue
    arrows.push({ x, y, angle: Math.atan2(dy, dx) * 180 / Math.PI })
  }
  return arrows
}

/** Draw direction arrows beside the route, kept at an even spacing at every zoom. Returns a function that removes them. */
export function addDirectionArrows(L: typeof Leaflet, map: Leaflet.Map, points: TrackPoint[], markers: Leaflet.LatLng[]): () => void {
  const line = points.map(p => L.latLng(p[0], p[1]))
  const layer = document.createElementNS('http://www.w3.org/2000/svg', 'svg')
  layer.setAttribute('class', 'route-arrows')
  layer.setAttribute('aria-hidden', 'true')
  map.getContainer().append(layer)
  const draw = (): void => {
    const size = map.getSize(), toScreen = (at: Leaflet.LatLng): XY => map.latLngToContainerPoint(at)
    const visible = (p: XY): boolean => p.x > -20 && p.y > -20 && p.x < size.x + 20 && p.y < size.y + 20
    layer.replaceChildren(...arrowsAlong(line.map(toScreen), visible, markers.map(toScreen)).map(a => {
      const arrow = document.createElementNS('http://www.w3.org/2000/svg', 'path')
      arrow.setAttribute('d', 'M7 0L-5 -5.5L-2 0L-5 5.5Z')
      arrow.setAttribute('transform', `translate(${a.x.toFixed(1)} ${a.y.toFixed(1)}) rotate(${a.angle.toFixed(1)})`)
      return arrow
    }))
  }
  const hide = (): void => { layer.style.visibility = 'hidden' }
  const show = (): void => { layer.style.visibility = ''; draw() }
  map.on('move viewreset resize', draw).on('zoomstart', hide).on('zoomend', show)
  return () => { map.off('move viewreset resize', draw).off('zoomstart', hide).off('zoomend', show); layer.remove() }
}
