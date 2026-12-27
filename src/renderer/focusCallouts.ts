import type * as Leaflet from 'leaflet'
import type { TrackPoint } from '../shared/archive'
import { cumulativeMeters, type FocusArea } from '../shared/routeFocus'

const EDGE = 10, GAP = 8, STUB = 16
/** Room kept free at the bottom for the map's attribution line. */
const BOTTOM = 24

/**
 * Stack a column of boxes between `top` and `bottom`, each as near as possible to where it wants to be.
 * Boxes that would overlap are merged into a block centred on the average of their wishes.
 */
export function stackBoxes(wanted: number[], heights: number[], top: number, bottom: number): number[] {
  const blocks: { first: number; count: number; offsets: number; height: number }[] = []
  wanted.forEach((want, i) => {
    let block = { first: i, count: 1, offsets: want, height: heights[i] }
    for (let above = blocks.at(-1); above && above.offsets / above.count + above.height + GAP > block.offsets / block.count; above = blocks.at(-1)) {
      blocks.pop()
      block = { first: above.first, count: above.count + block.count, offsets: above.offsets + block.offsets - block.count * (above.height + GAP), height: above.height + GAP + block.height }
    }
    blocks.push(block)
  })
  const tops: number[] = []
  for (const b of blocks) for (let n = 0; n < b.count; n++) tops.push(n ? tops[tops.length - 1] + heights[tops.length - 1] + GAP : b.offsets / b.count)
  for (let i = 0; i < tops.length; i++) tops[i] = Math.max(tops[i], i ? tops[i - 1] + heights[i - 1] + GAP : top)
  for (let i = tops.length - 1; i >= 0; i--) tops[i] = Math.min(tops[i], (i === tops.length - 1 ? bottom : tops[i + 1] - GAP) - heights[i])
  return tops
}

const svg = <K extends keyof SVGElementTagNameMap>(tag: K): SVGElementTagNameMap[K] => document.createElementNS('http://www.w3.org/2000/svg', tag)
function element(tag: string, className: string, text: string): HTMLElement {
  const node = document.createElement(tag)
  node.className = className; node.textContent = text
  return node
}

export interface FocusOverlay { /** Fit part of the route into the space between the boxes. */ fit(start: number, end: number, animate?: boolean): void; clear(): void; remove(): void }

/** Highlight focus areas on the route and join each to a numbered fly-out box in the left or right margin. */
export function addFocusOverlay(L: typeof Leaflet, map: Leaflet.Map, points: TrackPoint[], areas: FocusArea[]): FocusOverlay {
  const line = points.map(p => L.latLng(p[0], p[1]))
  const distance = cumulativeMeters(points)
  const host = map.getContainer()
  const layer = document.createElement('div')
  layer.className = 'focus-overlay'
  const lines = svg('svg')
  layer.append(lines)
  host.append(layer)

  // Sides are settled once, from the route's shape, so boxes do not jump about while panning.
  const placed = areas.map((area, i) => {
    const middle = (distance[area.start] + distance[area.end]) / 2
    let at = area.start
    while (at < area.end && distance[at] < middle) at++
    return { area, number: i + 1, anchor: line[at] }
  }).sort((a, b) => a.anchor.lng - b.anchor.lng)
  const callouts = placed.map((item, i) => {
    const box = document.createElement('button')
    box.type = 'button'; box.className = 'focus-box'
    const { area, number } = item
    const metrics = element('span', 'focus-metrics', '')
    for (const text of [`At ${(area.startMeters / 1000).toFixed(1)} km`, ...area.metrics]) metrics.append(element('span', '', text), ' ')
    const title = element('span', 'focus-title', '')
    title.append(element('span', 'focus-badge', String(number)), element('strong', '', area.title))
    box.append(title, metrics, element('span', 'focus-advice', area.advice))
    const leader = svg('polyline'), casing = svg('polyline')
    leader.setAttribute('class', 'focus-leader'); casing.setAttribute('class', 'focus-leader-casing')
    const badge = element('span', 'focus-badge focus-marker', String(number))
    badge.setAttribute('aria-hidden', 'true')
    lines.append(casing, leader); layer.append(badge, box)
    L.DomEvent.disableClickPropagation(box)
    box.addEventListener('click', () => {
      if (box.classList.contains('active')) { overlay.clear(); overlay.fit(0, points.length - 1); return }
      overlay.clear()
      box.classList.add('active')
      overlay.fit(area.start, area.end)
    })
    return { ...item, left: i < Math.ceil(placed.length / 2), box, leader, casing, badge }
  }).sort((a, b) => b.anchor.lat - a.anchor.lat)

  const boxWidth = (): number => Math.min(220, Math.max(130, host.clientWidth * 0.25))
  const layout = (): void => {
    const width = host.clientWidth, height = host.clientHeight
    for (const c of callouts) c.box.style.width = `${boxWidth()}px`
    for (const left of [true, false]) {
      const column = callouts.filter(c => c.left === left)
      const heights = column.map(c => c.box.offsetHeight)
      const tops = stackBoxes(column.map((c, i) => map.latLngToContainerPoint(c.anchor).y - heights[i] / 2), heights, EDGE, height - BOTTOM)
      column.forEach((c, i) => {
        const at = map.latLngToContainerPoint(c.anchor)
        // Nothing to point at once the stretch has been scrolled out of sight.
        const seen = at.x >= 0 && at.y >= 0 && at.x <= width && at.y <= height
        const x = left ? EDGE : width - EDGE - boxWidth()
        c.box.style.transform = `translate(${x}px, ${tops[i]}px)`
        c.badge.style.transform = `translate(${at.x}px, ${at.y}px) translate(-50%, -50%)`
        const from = left ? x + boxWidth() : x, y = tops[i] + heights[i] / 2
        for (const l of [c.leader, c.casing]) l.setAttribute('points', `${from},${y} ${from + (left ? STUB : -STUB)},${y} ${at.x},${at.y}`)
        for (const node of [c.leader, c.casing, c.badge]) node.style.display = seen ? '' : 'none'
      })
    }
  }
  // Leaflet moves the map with a CSS transition while zooming, so the lines cannot follow until it ends.
  const hide = (): void => { layer.classList.add('zooming') }
  const show = (): void => { layer.classList.remove('zooming'); layout() }
  map.on('move viewreset resize', layout).on('zoomstart', hide).on('zoomend', show)

  const overlay: FocusOverlay = {
    fit(start, end, animate = true) {
      const margin = (left: boolean): number => callouts.some(c => c.left === left) ? boxWidth() + EDGE + 34 : 30
      map.fitBounds(L.latLngBounds(line.slice(start, end + 1)), { paddingTopLeft: [margin(true), 35], paddingBottomRight: [margin(false), 35], maxZoom: 17, animate })
      if (!layer.classList.contains('zooming')) layout()
    },
    clear() { for (const c of callouts) c.box.classList.remove('active') },
    remove() { map.off('move viewreset resize', layout).off('zoomstart', hide).off('zoomend', show); layer.remove() },
  }
  return overlay
}
