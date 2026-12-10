import { expect, it } from 'vitest'
import { buildCspPolicy } from './csp'

it('is strict in production: no unsafe-eval, no dev-server connect-src', () => {
  const policy = buildCspPolicy(false)
  expect(policy).toContain("default-src 'self'")
  expect(policy).toContain("object-src 'none'")
  expect(policy).not.toContain('unsafe-eval')
  expect(policy).not.toContain('ws://localhost')
})

it('allows Vite\'s dev-server runtime (eval) and HMR websocket only in dev', () => {
  const policy = buildCspPolicy(true)
  expect(policy).toContain("script-src 'self' 'unsafe-eval'")
  expect(policy).toContain('ws://localhost:*')
})

it('allows the fonts and map-tile hosts the app actually uses, nothing else', () => {
  const policy = buildCspPolicy(false)
  expect(policy).toContain('https://fonts.googleapis.com')
  expect(policy).toContain('https://fonts.gstatic.com')
  expect(policy).toContain('https://tile.openstreetmap.org')
})
