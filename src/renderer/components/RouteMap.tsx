import { useEffect, useMemo, useRef, useState } from 'react'
import type * as Leaflet from 'leaflet'
import 'leaflet/dist/leaflet.css'
import type { Activity, ActivityTrack } from '../../shared/archive'
import { cumulativeMeters, findFocusAreas } from '../../shared/routeFocus'
import { addDirectionArrows } from '../directionArrows'
import { addFocusOverlay, type FocusOverlay } from '../focusCallouts'
import { HEART_STOPS, heartPointColor, heartRange, heartRuns } from '../heartColors'

/** Zoom levels past the route's initial fit before individual readings appear, and how many to show at once. */
const DETAIL_ZOOM_IN = 3
const MAX_DETAIL_POINTS = 300

function storedFlag(key: string): boolean { try { return localStorage.getItem(key) !== 'off' } catch { return true } }
function rememberFlag(key: string, on: boolean): void { try { localStorage.setItem(key, on ? 'on' : 'off') } catch { /* storage unavailable */ } }

function formatDuration(seconds: number): string {
  const h = Math.floor(seconds / 3600), m = Math.round((seconds % 3600) / 60)
  return h ? `${h} h ${m} min` : `${m} min`
}

/**
 * Draws one activity's GPS route, optionally coloured by heart rate (blue = easy, red = hard) so hard
 * stretches can be planned around, and calls out the stretches worth working on. The background map is optional because it loads tiles from the internet.
 */
export function RouteMap({ day, activity }: { day: string; activity: Activity }) {
  const container = useRef<HTMLDivElement>(null)
  const [track, setTrack] = useState<ActivityTrack | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [tiles, setTiles] = useState(() => storedFlag('garmin.mapTiles'))
  const [focus, setFocus] = useState(() => storedFlag('garmin.mapFocus'))
  const controls = useRef<{ map: Leaflet.Map; overlay: FocusOverlay } | null>(null)
  const [byHeart, setByHeart] = useState(() => storedFlag('garmin.mapHeart'))

  useEffect(() => {
    let current = true
    setTrack(null); setError(null)
    window.garmin.readTrack(day, activity.id)
      .then(result => { if (current) { if (result) setTrack(result); else setError('No route file for this activity yet. Use Re-process archive to create it.') } })
      .catch(cause => { if (current) setError(`Could not load the route: ${String(cause)}`) })
    return () => { current = false }
  }, [day, activity.id])

  const range = useMemo(() => track ? heartRange(track.points) : null, [track])
  const areas = useMemo(() => track ? findFocusAreas(track.points, track.sport) : [], [track])
  const showHeart = byHeart && range !== null

  useEffect(() => {
    if (!track || !container.current) return
    const node = container.current
    let map: Leaflet.Map | null = null
    let cancelled = false
    const stopLinks = (event: MouseEvent): void => { if ((event.target as HTMLElement).closest('a[href^="http"]')) event.preventDefault() }
    // Leaflet touches window on import, so load it only when a map is actually drawn.
    void import('leaflet').then(({ default: L }) => {
      if (cancelled) return
      map = L.map(node, { zoomControl: false, attributionControl: true, scrollWheelZoom: false })
      // OpenStreetMap's standard tiles need no API key; CSS darkens them to match the app.
      if (tiles) L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19, className: 'osm-tiles',
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
      }).addTo(map)
      const line = track.points.map(p => [p[0], p[1]] as Leaflet.LatLngTuple)
      const shown = focus ? areas : []
      for (const area of shown) L.polyline(line.slice(area.start, area.end + 1), { color: 'var(--hm-focus)', weight: 18, opacity: 0.6, interactive: false }).addTo(map)
      L.polyline(line, { color: 'var(--hm-sunken)', weight: 8, opacity: 0.75 }).addTo(map)
      if (showHeart && range) {
        for (const run of heartRuns(track.points, range))
          L.polyline(run.line, { color: run.color, weight: 5, opacity: 0.95 })
            .bindTooltip(run.bpm === null ? 'No heart-rate reading' : `≈ ${Math.round(run.bpm)} bpm`, { sticky: true })
            .addTo(map)
      } else L.polyline(line, { color: 'var(--hm-vital)', weight: 4, opacity: 0.95 }).addTo(map)
      const distance = cumulativeMeters(track.points), length = distance[distance.length - 1]
      const every = [1000, 2000, 5000, 10000, 20000, 50000].find(s => length / s <= 10) ?? 100000
      const markers = [L.latLng(line[0]), L.latLng(line[line.length - 1])]
      for (let i = 1, next = every; i < line.length; i++) for (; distance[i] >= next; next += every) {
        markers.push(L.latLng(line[i]))
        L.marker(line[i], { interactive: false, keyboard: false, icon: L.divIcon({ className: 'route-km', iconSize: [18, 18], html: String(next / 1000) }) }).addTo(map)
      }
      L.circleMarker(line[0], { radius: 7, color: '#081012', weight: 2, fillColor: '#ffffff', fillOpacity: 1 }).bindTooltip('Start').addTo(map)
      L.circleMarker(line[line.length - 1], { radius: 7, color: '#ffffff', weight: 2, fillColor: '#081012', fillOpacity: 1 }).bindTooltip('Finish').addTo(map)
      const removeArrows = addDirectionArrows(L, map, track.points, markers)
      map.on('unload', removeArrows)
      const overlay = addFocusOverlay(L, map, track.points, shown)
      controls.current = { map, overlay }
      overlay.fit(0, line.length - 1, false)
      // Attribution links must not navigate the app window.
      node.addEventListener('click', stopLinks)

      // Zoom in on a stretch of the ride to see each GPS point's exact heart-rate reading.
      if (showHeart && range) {
        const baseZoom = map.getZoom()
        const detail = L.layerGroup().addTo(map)
        const syncDetail = (): void => {
          if (!map) return
          detail.clearLayers()
          if (map.getZoom() - baseZoom < DETAIL_ZOOM_IN) return
          const bounds = map.getBounds()
          const visible = track.points.filter(p => bounds.contains([p[0], p[1]]))
          const step = Math.max(1, Math.ceil(visible.length / MAX_DETAIL_POINTS))
          for (let i = 0; i < visible.length; i += step) {
            const p = visible[i]
            const bpm = p[3]
            L.circleMarker([p[0], p[1]], { radius: 5, weight: 1.5, color: '#ffffff', fillColor: heartPointColor(bpm, range), fillOpacity: 0.95 })
              .bindTooltip(bpm === null ? 'No heart-rate reading' : `${Math.round(bpm)} bpm · ${formatDuration(p[2])} in`, { sticky: true })
              .addTo(detail)
          }
        }
        map.on('zoomend moveend', syncDetail)
      }
    }).catch(cause => setError(`Could not draw the map: ${String(cause)}`))
    return () => { cancelled = true; node.removeEventListener('click', stopLinks); controls.current?.overlay.remove(); controls.current = null; map?.remove() }
  }, [track, tiles, showHeart, range, focus, areas])

  const heart = track?.points.map(p => p[3]).filter((v): v is number => v !== null) ?? []
  const altitudes = track?.points.map(p => p[4]).filter((v): v is number => v !== null) ?? []
  return <div className="route">
    <div className="route-head">
      <div><span className="section-kicker">ROUTE</span><h3>{activity.sport} · {new Date(activity.startedAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}</h3></div>
      <div className="route-toggles">
        <label className="check-row route-toggle" title="Highlight the stretches of this activity most worth working on"><input type="checkbox" checked={focus} onChange={e => { setFocus(e.target.checked); rememberFlag('garmin.mapFocus', e.target.checked) }} /> Focus areas</label>
        <label className="check-row route-toggle" title="Colour each stretch by heart rate: blue is your easiest effort on this ride, red your hardest"><input type="checkbox" checked={byHeart} disabled={track !== null && range === null} onChange={e => { setByHeart(e.target.checked); rememberFlag('garmin.mapHeart', e.target.checked) }} /> Colour by heart rate</label>
        <label className="check-row route-toggle" title="Map tiles are downloaded from OpenStreetMap, which reveals the area being viewed. The route itself never leaves your computer."><input type="checkbox" checked={tiles} onChange={e => { setTiles(e.target.checked); rememberFlag('garmin.mapTiles', e.target.checked) }} /> Background map</label>
        <div className="route-zoom">
          <button type="button" className="chip" onClick={() => { const c = controls.current; if (c && track) { c.overlay.clear(); c.overlay.fit(0, track.points.length - 1) } }}>Whole route</button>
          <button type="button" className="chip" aria-label="Zoom out" onClick={() => controls.current?.map.zoomOut()}>−</button>
          <button type="button" className="chip" aria-label="Zoom in" onClick={() => controls.current?.map.zoomIn()}>+</button>
        </div>
      </div>
    </div>
    {error ? <div className="empty-chart route-empty">{error}</div> : <div ref={container} className="route-map" role="img" aria-label={`GPS route of ${activity.sport} activity${showHeart ? ', coloured by heart rate' : ''}`} />}
    {focus && track && <p className="subtle">{areas.length ? 'Numbered stretches are compared with the rest of this activity. Click a box to zoom to its stretch, and again to go back.' : 'No stretch stood out on this route, so there is nothing to call out.'}</p>}
    {showHeart && range && <div className="heart-legend" aria-label={`Heart rate colour scale from ${range.low} to ${range.high} bpm`}>
      <span>Easier · {range.low} bpm</span>
      <span className="heart-legend-bar" style={{ background: `linear-gradient(90deg, ${HEART_STOPS.join(', ')})` }} />
      <span>{range.high} bpm · Harder</span>
    </div>}
    {showHeart && range && <p className="subtle">Zoom in on a stretch of the route to see each GPS point's exact bpm reading.</p>}
    {track && range === null && <p className="subtle">No heart-rate readings on this route, so it cannot be coloured by effort.</p>}
    {track && <div className="route-stats">
      {activity.distanceMeters !== undefined && <span><strong>{(activity.distanceMeters / 1000).toFixed(2)}</strong> km</span>}
      <span><strong>{formatDuration(activity.durationSeconds)}</strong></span>
      {heart.length > 0 && <span><strong>{Math.round(heart.reduce((a, b) => a + b, 0) / heart.length)}</strong> bpm avg · max {Math.max(...heart)}</span>}
      {altitudes.length > 1 && <span><strong>{Math.round(Math.min(...altitudes))}–{Math.round(Math.max(...altitudes))}</strong> m altitude</span>}
      <span className="subtle">{track.points.length} GPS points</span>
    </div>}
  </div>
}
