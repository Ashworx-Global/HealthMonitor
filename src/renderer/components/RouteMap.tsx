import { useEffect, useRef, useState } from 'react'
import type * as Leaflet from 'leaflet'
import 'leaflet/dist/leaflet.css'
import type { Activity, ActivityTrack } from '../../shared/archive'

const TILE_PREF = 'garmin.mapTiles'
function tilesWanted(): boolean { try { return localStorage.getItem(TILE_PREF) !== 'off' } catch { return true } }
function rememberTiles(on: boolean): void { try { localStorage.setItem(TILE_PREF, on ? 'on' : 'off') } catch { /* storage unavailable */ } }

function formatDuration(seconds: number): string {
  const h = Math.floor(seconds / 3600), m = Math.round((seconds % 3600) / 60)
  return h ? `${h} h ${m} min` : `${m} min`
}

/** Draws one activity's GPS route. The background map is optional because it loads tiles from the internet. */
export function RouteMap({ day, activity }: { day: string; activity: Activity }) {
  const container = useRef<HTMLDivElement>(null)
  const [track, setTrack] = useState<ActivityTrack | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [tiles, setTiles] = useState(tilesWanted)

  useEffect(() => {
    let current = true
    setTrack(null); setError(null)
    window.garmin.readTrack(day, activity.id)
      .then(result => { if (current) { if (result) setTrack(result); else setError('No route file for this activity yet. Use Re-process archive to create it.') } })
      .catch(cause => { if (current) setError(`Could not load the route: ${String(cause)}`) })
    return () => { current = false }
  }, [day, activity.id])

  useEffect(() => {
    if (!track || !container.current) return
    const node = container.current
    let map: Leaflet.Map | null = null
    let cancelled = false
    const stopLinks = (event: MouseEvent): void => { if ((event.target as HTMLElement).closest('a[href^="http"]')) event.preventDefault() }
    // Leaflet touches window on import, so load it only when a map is actually drawn.
    void import('leaflet').then(({ default: L }) => {
    if (cancelled) return
    map = L.map(node, { zoomControl: true, attributionControl: true, scrollWheelZoom: false })
    // OpenStreetMap's standard tiles need no API key; CSS darkens them to match the app.
    if (tiles) L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19, className: 'osm-tiles',
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
    }).addTo(map)
    const line = track.points.map(p => [p[0], p[1]] as Leaflet.LatLngTuple)
    L.polyline(line, { color: '#0c1615', weight: 7, opacity: 0.7 }).addTo(map)
    L.polyline(line, { color: '#a8d7ad', weight: 4, opacity: 0.95 }).addTo(map)
    L.circleMarker(line[0], { radius: 7, color: '#0c1615', weight: 2, fillColor: '#8bc59c', fillOpacity: 1 }).bindTooltip('Start').addTo(map)
    L.circleMarker(line[line.length - 1], { radius: 7, color: '#0c1615', weight: 2, fillColor: '#d8b78e', fillOpacity: 1 }).bindTooltip('Finish').addTo(map)
    map.fitBounds(L.latLngBounds(track.bounds), { padding: [24, 24] })
    // Attribution links must not navigate the app window.
    node.addEventListener('click', stopLinks)
    }).catch(cause => setError(`Could not draw the map: ${String(cause)}`))
    return () => { cancelled = true; node.removeEventListener('click', stopLinks); map?.remove() }
  }, [track, tiles])

  const heart = track?.points.map(p => p[3]).filter((v): v is number => v !== null) ?? []
  const altitudes = track?.points.map(p => p[4]).filter((v): v is number => v !== null) ?? []
  return <div className="route">
    <div className="route-head">
      <div><span className="section-kicker">ROUTE</span><h3>{activity.sport} · {new Date(activity.startedAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}</h3></div>
      <label className="check-row route-toggle" title="Map tiles are downloaded from OpenStreetMap, which reveals the area being viewed. The route itself never leaves your computer."><input type="checkbox" checked={tiles} onChange={e => { setTiles(e.target.checked); rememberTiles(e.target.checked) }} /> Background map</label>
    </div>
    {error ? <div className="empty-chart route-empty">{error}</div> : <div ref={container} className="route-map" role="img" aria-label={`GPS route of ${activity.sport} activity`} />}
    {track && <div className="route-stats">
      {activity.distanceMeters !== undefined && <span><strong>{(activity.distanceMeters / 1000).toFixed(2)}</strong> km</span>}
      <span><strong>{formatDuration(activity.durationSeconds)}</strong></span>
      {heart.length > 0 && <span><strong>{Math.round(heart.reduce((a, b) => a + b, 0) / heart.length)}</strong> bpm avg · max {Math.max(...heart)}</span>}
      {altitudes.length > 1 && <span><strong>{Math.round(Math.min(...altitudes))}–{Math.round(Math.max(...altitudes))}</strong> m altitude</span>}
      <span className="subtle">{track.points.length} GPS points</span>
    </div>}
  </div>
}
