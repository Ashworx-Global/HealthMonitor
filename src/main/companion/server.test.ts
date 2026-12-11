import { afterEach, expect, it } from 'vitest'
import { mkdtemp, mkdir, readFile, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { createSocket } from 'node:dgram'
import type { ArchiveConfig } from '../../shared/archive'
import { sampleWorkout } from '../../shared/workout.fixture'
import { DEFAULT_PRESETS } from '../../shared/nutrition'
import { CompanionServer, DISCOVERY_MESSAGE, lanAddresses, sameSubnet } from './server'

const cleanup: (() => Promise<void>)[] = []
afterEach(async () => { for (const fn of cleanup.splice(0)) await fn() })
async function start(): Promise<{ server: CompanionServer; base: string; userData: string; config: ArchiveConfig; discoveryPort: number }> {
  const root = await mkdtemp(join(tmpdir(), 'companion-')); await mkdir(join(root, 'drive'))
  const config: ArchiveConfig = { archiveRoot: join(root, 'drive', 'GarminData'), stagingRoot: join(root, 'stage'), timeZone: 'Africa/Johannesburg', googleBackup: { enabled: false, mode: 'mounted' } }
  const discoveryPort = 40000 + Math.floor(Math.random() * 20000)
  const server = new CompanionServer(root, async () => config, { port: 0, host: '127.0.0.1', discoveryPort })
  cleanup.push(async () => { await server.stop(); await rm(root, { recursive: true, force: true }) })
  await server.setEnabled(true)
  return { server, base: `http://127.0.0.1:${server.address}`, userData: root, config, discoveryPort }
}
const post = (url: string, body: unknown, token?: string) => fetch(url, { method: 'POST', headers: { 'content-type': 'application/json', ...(token ? { authorization: `Bearer ${token}` } : {}) }, body: JSON.stringify(body) })

it('pairs with the one-time code, stores only a token hash, and accepts workouts from the paired phone', async () => {
  const { server, base, userData, config } = await start()
  expect((await post(`${base}/v1/pair`, { code: '000000' })).status).toBe(403) // no pairing in progress
  const { pairing } = await server.startPairing()
  const paired = await (await post(`${base}/v1/pair`, { code: pairing!.code, deviceName: 'Galaxy' })).json()
  expect(paired.token).toMatch(/^[A-Za-z0-9_-]{40,}$/)
  expect((await server.status()).pairing).toBeNull()
  const stored = await readFile(join(userData, 'companion.json'), 'utf8')
  expect(stored).not.toContain(paired.token)
  expect((await post(`${base}/v1/pair`, { code: pairing!.code })).status).toBe(403) // code is single-use

  expect((await fetch(`${base}/v1/status`)).status).toBe(401)
  expect((await post(`${base}/v1/workouts`, { workouts: [sampleWorkout()] }, 'x'.repeat(43))).status).toBe(401)
  const result = await (await post(`${base}/v1/workouts`, { workouts: [sampleWorkout(), sampleWorkout({ id: 'bad' })] }, paired.token)).json()
  expect(result.results[0]).toEqual({ id: sampleWorkout().id, result: 'imported' })
  expect(result.results[1].error).toMatch(/UUID/)
  const day = JSON.parse(await readFile(join(config.archiveRoot, '2026', '12', '08', 'data', 'day.json'), 'utf8'))
  expect(day.sources[0].sourcePath).toBe(`companion/Galaxy/workout-${sampleWorkout().id}.json`)
  const status = await server.status()
  expect(status.devices[0]).toMatchObject({ name: 'Galaxy', workouts: 1 })
  expect(status.devices[0]).not.toHaveProperty('tokenHash')

  await server.removeDevice(status.devices[0].id)
  expect((await fetch(`${base}/v1/status`, { headers: { authorization: `Bearer ${paired.token}` } })).status).toBe(401)
})

it('serves the default nutrition library and accepts logged entries from the paired phone', async () => {
  const { server, base, config } = await start()
  const { pairing } = await server.startPairing()
  const paired = await (await post(`${base}/v1/pair`, { code: pairing!.code, deviceName: 'Galaxy' })).json()

  const lib = await (await fetch(`${base}/v1/nutrition-library`, { headers: { authorization: `Bearer ${paired.token}` } })).json()
  expect(lib.presets).toHaveLength(DEFAULT_PRESETS.length)
  expect(lib.presets.find((p: { id: string }) => p.id === 'water').servings).toEqual([{ label: 'Glass', volumeMl: 250 }, { label: 'Tin', volumeMl: 330 }])

  const entry = { schemaVersion: 1, id: '11111111-2222-3333-4444-555555555555', name: 'Coke', category: 'drink', loggedAt: '2026-12-08T08:00:00Z', volumeMl: 330 }
  const result = await (await post(`${base}/v1/nutrition`, { entries: [entry, { ...entry, id: 'bad' }] }, paired.token)).json()
  expect(result.results[0]).toEqual({ id: entry.id, result: 'imported' })
  expect(result.results[1].error).toMatch(/UUID/)
  const day = JSON.parse(await readFile(join(config.archiveRoot, '2026', '12', '08', 'data', 'day.json'), 'utf8'))
  expect(day.nutrition).toHaveLength(1)
  expect(day.nutrition[0]).toMatchObject({ name: 'Coke', volumeMl: 330, device: 'Galaxy' })
  const status = await server.status()
  expect(status.devices[0]).toMatchObject({ nutrition: 1 })
})

it('cancels pairing after five wrong codes', async () => {
  const { server, base } = await start()
  const { pairing } = await server.startPairing()
  const wrong = pairing!.code === '111111' ? '222222' : '111111'
  for (let i = 0; i < 4; i++) expect((await (await post(`${base}/v1/pair`, { code: wrong })).json()).error).toMatch(/not right/)
  expect((await (await post(`${base}/v1/pair`, { code: wrong })).json()).error).toMatch(/Too many/)
  expect((await post(`${base}/v1/pair`, { code: pairing!.code })).status).toBe(403)
})

it('pushes an APK update over Wi-Fi and serves it only to paired, authenticated phones', async () => {
  const { server, base, userData, config } = await start()
  await expect(server.pushUpdate()).rejects.toThrow(/Set the Android APK path/)
  const apkPath = join(userData, 'app.apk')
  config.androidApkPath = apkPath
  await expect(server.pushUpdate()).rejects.toThrow(/No APK file at/)
  const { writeFile } = await import('node:fs/promises')
  await writeFile(apkPath, 'fake apk bytes')
  const status = await server.pushUpdate()
  expect(status.pushedUpdate).toMatchObject({ size: 'fake apk bytes'.length })
  expect(status.pushedUpdate!.sha256).toMatch(/^[a-f0-9]{64}$/)

  expect((await fetch(`${base}/v1/update/apk`)).status).toBe(401) // no token

  const { pairing } = await server.startPairing()
  const paired = await (await post(`${base}/v1/pair`, { code: pairing!.code, deviceName: 'Galaxy' })).json()
  const authed = await (await fetch(`${base}/v1/status`, { headers: { authorization: `Bearer ${paired.token}` } })).json()
  expect(authed.update).toMatchObject({ sha256: status.pushedUpdate!.sha256 })

  const apkResponse = await fetch(`${base}/v1/update/apk`, { headers: { authorization: `Bearer ${paired.token}` } })
  expect(apkResponse.status).toBe(200)
  expect(apkResponse.headers.get('content-type')).toBe('application/vnd.android.package-archive')
  expect(await apkResponse.text()).toBe('fake apk bytes')

  const cleared = await server.clearPushedUpdate()
  expect(cleared.pushedUpdate).toBeNull()
  expect((await fetch(`${base}/v1/update/apk`, { headers: { authorization: `Bearer ${paired.token}` } })).status).toBe(404)
  const afterClear = await (await fetch(`${base}/v1/status`, { headers: { authorization: `Bearer ${paired.token}` } })).json()
  expect(afterClear.update).toBeNull()
})

it('rejects non-JSON and oversized bodies, and answers Wi-Fi discovery', async () => {
  const { base, discoveryPort } = await start()
  expect((await fetch(`${base}/v1/pair`, { method: 'POST', body: 'code=1' })).status).toBe(415)
  expect((await fetch(`${base}/v1/pair`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: 'x'.repeat(3 * 1024 * 1024) }).catch(() => ({ status: 413 }))).status).toBe(413)
  const hello = await (await fetch(`${base}/v1/hello`)).json()
  expect(hello.app).toBe('HealthMonitor')
  const socket = createSocket('udp4')
  const reply = new Promise<string>(resolve => socket.on('message', m => resolve(m.toString())))
  socket.send(DISCOVERY_MESSAGE, discoveryPort, '127.0.0.1')
  const parsed = JSON.parse(await reply); socket.close()
  expect(parsed).toMatchObject({ app: 'HealthMonitor', serverId: hello.serverId })
})

it('tells a phone\'s address apart from a VPN or other virtual adapter sharing the same computer', () => {
  const lan = { name: 'wlan0', address: '192.168.1.42', netmask: '255.255.255.0' }
  expect(sameSubnet('192.168.1.200', lan)).toBe(true) // phone on the same Wi-Fi subnet
  expect(sameSubnet('192.169.110.212', lan)).toBe(false) // a VPN/virtual adapter's address, not reachable from the phone's subnet
  expect(sameSubnet('10.8.0.5', lan)).toBe(false)
})

it('prefers a real LAN address over a VPN or virtual adapter, and a private range over a public-looking one', () => {
  const addresses = lanAddresses(() => ({
    tun0: [{ address: '192.169.110.212', netmask: '255.255.255.0', family: 'IPv4', internal: false, mac: '', cidr: null }],
    wlan0: [{ address: '192.168.1.42', netmask: '255.255.255.0', family: 'IPv4', internal: false, mac: '', cidr: null }],
    'vEthernet (WSL)': [{ address: '172.20.0.1', netmask: '255.255.240.0', family: 'IPv4', internal: false, mac: '', cidr: null }],
  }))
  expect(addresses[0]).toBe('192.168.1.42')
})
