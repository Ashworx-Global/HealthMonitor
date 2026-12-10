/**
 * Content-Security-Policy for the renderer page. The Vite dev server needs a looser policy (HMR's
 * websocket, and its own inline/eval-based module runtime); the packaged app, loaded from a local
 * file with no dev server, uses the strict one. External sources allowed: Google Fonts (the app's
 * own typeface) and OpenStreetMap tiles (the route map) — nothing else is reachable from the page
 * itself; AI and Hevy requests are made from the main process, not the renderer.
 */
export function buildCspPolicy(isDev: boolean): string {
  return [
    "default-src 'self'",
    `script-src 'self'${isDev ? " 'unsafe-eval'" : ''}`,
    "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com",
    "font-src 'self' https://fonts.gstatic.com",
    "img-src 'self' data: https://tile.openstreetmap.org",
    `connect-src 'self'${isDev ? ' ws://localhost:* http://localhost:*' : ''}`,
    "object-src 'none'",
    "base-uri 'self'",
    "frame-src 'none'",
  ].join('; ')
}
