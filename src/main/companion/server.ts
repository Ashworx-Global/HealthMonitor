import { createHash, randomBytes, randomInt, randomUUID, timingSafeEqual } from 'node:crypto'
import { createSocket, type Socket } from 'node:dgram'
import { createReadStream } from 'node:fs'
import { createServer, type IncomingMessage, type Server, type ServerResponse } from 'node:http'
import { readFile, rename, stat, writeFile } from 'node:fs/promises'
import { hostname, networkInterfaces, type NetworkInterfaceInfo } from 'node:os'
import { join } from 'node:path'
import type { ArchiveConfig } from '../../shared/archive'
import { validateWorkout } from '../../shared/workout'
import { DEFAULT_PRESETS, validateNutritionEntry, type NutritionLibrary } from '../../shared/nutrition'
import { importWorkout, type WorkoutResult } from '../import/workouts'
import { importNutrition, type NutritionResult } from '../import/nutrition'
import { fingerprintApk, readApkVersion } from './deploy'

export const COMPANION_PORT = 47321
export const DISCOVERY_PORT = 47322
export const DISCOVERY_MESSAGE = 'HEALTHMONITOR_DISCOVER_V1'
const PAIRING_MS = 5 * 60_000
const MAX_ATTEMPTS = 5
const MAX_BODY = 2 * 1024 * 1024
const MAX_WORKOUTS = 50
const MAX_NUTRITION = 50

interface StoredDevice { id: string; name: string; tokenHash: string; pairedAt: string; lastSeen?: string; workouts?: number; nutrition?: number }
export interface PendingUpdate { sha256: string; size: number; pushedAt: string; versionCode?: number; versionName?: string }
interface StoredState { enabled: boolean; serverId: string; devices: StoredDevice[]; pushedUpdate?: PendingUpdate }
export interface CompanionDevice { id: string; name: string; pairedAt: string; lastSeen?: string; workouts: number; nutrition: number }
export interface CompanionStatus {
  enabled: boolean; running: boolean; port: number; addresses: string[]; name: string
  devices: CompanionDevice[]; pairing: { code: string; expiresAt: string } | null; error: string | null
  pushedUpdate: PendingUpdate | null
}

const hashToken = (token: string): string => createHash('sha256').update(token).digest('hex')

interface LanInterface { name: string; address: string; netmask: string }

const VIRTUAL_ADAPTER_NAME = /veth|docker|br-|vmnet|vboxnet|virbr|(^|[^a-z])tun\d|(^|[^a-z])tap\d|utun|wireguard|^wg\d|tailscale|zerotier|(^|[^a-z])zt\d|hyper-v|vethernet/i
const isRfc1918 = (ip: string): boolean => {
  const parts = ip.split('.').map(Number)
  if (parts.length !== 4 || parts.some(n => Number.isNaN(n))) return false
  const [a, b] = parts
  return a === 10 || (a === 172 && b >= 16 && b <= 31) || (a === 192 && b === 168)
}
/** Real Wi-Fi/Ethernet interfaces before VPNs, container bridges and other virtual adapters, and ordinary home/office ranges before anything else — so both the UI and discovery prefer an address the phone can actually reach. */
function lanInterfaces(interfaces: () => NodeJS.Dict<NetworkInterfaceInfo[]> = networkInterfaces): LanInterface[] {
  const found: LanInterface[] = []
  for (const [name, addrs] of Object.entries(interfaces())) {
    for (const addr of addrs ?? []) if (addr.family === 'IPv4' && !addr.internal) found.push({ name, address: addr.address, netmask: addr.netmask })
  }
  const score = (i: LanInterface): number => (isRfc1918(i.address) ? 2 : 0) + (VIRTUAL_ADAPTER_NAME.test(i.name) ? 0 : 1)
  return found.sort((a, b) => score(b) - score(a))
}
/** IPv4 addresses of this computer, so the phone can be told where to connect — best candidate first. */
export function lanAddresses(interfaces: () => NodeJS.Dict<NetworkInterfaceInfo[]> = networkInterfaces): string[] {
  return lanInterfaces(interfaces).map(i => i.address)
}

const ipToInt = (ip: string): number => ip.split('.').map(Number).reduce((acc, part) => (acc << 8) + part, 0) >>> 0
/** Is `ip` on the same subnet as this interface, given its netmask? */
export function sameSubnet(ip: string, candidate: LanInterface): boolean {
  const mask = ipToInt(candidate.netmask)
  return (ipToInt(ip) & mask) === (ipToInt(candidate.address) & mask)
}

class HttpError extends Error { constructor(readonly status: number, message: string) { super(message) } }

/**
 * Local receiver for the Android companion app. Phones pair with a one-time 6-digit code shown in the desktop app
 * and then upload finished workouts with a per-device token. Only a hash of each token is stored.
 */
export class CompanionServer {
  private state: StoredState | null = null
  private http: Server | null = null
  private udp: Socket | null = null
  private pairing: { code: string; expires: number; attempts: number } | null = null
  private error: string | null = null

  constructor(
    private readonly userData: string,
    private readonly getConfig: () => Promise<ArchiveConfig>,
    private readonly options: { port?: number; discoveryPort?: number; host?: string; onWorkout?: (result: WorkoutResult) => void; onNutrition?: (result: NutritionResult) => void } = {},
  ) {}

  private get file(): string { return join(this.userData, 'companion.json') }
  private async load(): Promise<StoredState> {
    if (this.state) return this.state
    try {
      const parsed = JSON.parse(await readFile(this.file, 'utf8')) as Partial<StoredState>
      this.state = { enabled: parsed.enabled === true, serverId: typeof parsed.serverId === 'string' ? parsed.serverId : randomUUID(), devices: Array.isArray(parsed.devices) ? parsed.devices : [], pushedUpdate: parsed.pushedUpdate }
    } catch { this.state = { enabled: false, serverId: randomUUID(), devices: [] } }
    return this.state
  }
  private async save(): Promise<void> {
    const temp = `${this.file}.${randomUUID()}.tmp`
    await writeFile(temp, JSON.stringify(this.state, null, 2), { mode: 0o600 })
    await rename(temp, this.file)
  }

  async status(): Promise<CompanionStatus> {
    const state = await this.load()
    const pairing = this.pairing && this.pairing.expires > Date.now() ? { code: this.pairing.code, expiresAt: new Date(this.pairing.expires).toISOString() } : null
    return {
      enabled: state.enabled, running: this.http?.listening ?? false, port: this.port, addresses: lanAddresses(), name: hostname(),
      devices: state.devices.map(({ id, name, pairedAt, lastSeen, workouts, nutrition }) => ({ id, name, pairedAt, lastSeen, workouts: workouts ?? 0, nutrition: nutrition ?? 0 })),
      pairing, error: this.error, pushedUpdate: state.pushedUpdate ?? null,
    }
  }

  /** Fingerprints the configured APK and marks it as the build paired phones should fetch and install next time they check in. */
  async pushUpdate(): Promise<CompanionStatus> {
    const config = await this.getConfig()
    if (!config.androidApkPath) throw new Error('Set the Android APK path in Settings first')
    let fingerprint: { sha256: string; size: number }
    try { fingerprint = await fingerprintApk(config.androidApkPath) }
    catch { throw new Error(`No APK file at ${config.androidApkPath}`) }
    const version = await readApkVersion(config.androidApkPath)
    const state = await this.load()
    state.pushedUpdate = { ...fingerprint, ...version, pushedAt: new Date().toISOString() }
    await this.save()
    return this.status()
  }
  async clearPushedUpdate(): Promise<CompanionStatus> {
    const state = await this.load()
    delete state.pushedUpdate
    await this.save()
    return this.status()
  }
  private get port(): number { return this.options.port ?? COMPANION_PORT }

  async setEnabled(enabled: boolean): Promise<CompanionStatus> {
    const state = await this.load()
    state.enabled = enabled
    await this.save()
    if (enabled) await this.start(); else await this.stop()
    return this.status()
  }
  async startPairing(): Promise<CompanionStatus> {
    if (!(await this.load()).enabled) await this.setEnabled(true)
    this.pairing = { code: String(randomInt(0, 1_000_000)).padStart(6, '0'), expires: Date.now() + PAIRING_MS, attempts: 0 }
    return this.status()
  }
  cancelPairing(): void { this.pairing = null }
  async removeDevice(id: string): Promise<CompanionStatus> {
    const state = await this.load()
    state.devices = state.devices.filter(d => d.id !== id)
    await this.save()
    return this.status()
  }

  /** Start listening if the user has enabled the companion. Safe to call repeatedly. */
  async start(): Promise<void> {
    const state = await this.load()
    if (!state.enabled || this.http) return
    this.error = null
    const server = createServer((req, res) => { void this.handle(req, res) })
    try {
      await new Promise<void>((resolve, reject) => { server.once('error', reject); server.listen(this.port, this.options.host ?? '0.0.0.0', () => { server.off('error', reject); resolve() }) })
    } catch (cause) {
      this.error = (cause as NodeJS.ErrnoException).code === 'EADDRINUSE' ? `Port ${this.port} is already in use, so phones cannot connect. Is another copy of Health Monitor running?` : `Could not start the phone receiver: ${String(cause)}`
      return
    }
    this.http = server
    this.startDiscovery()
  }
  async stop(): Promise<void> {
    this.pairing = null
    this.udp?.close(); this.udp = null
    const server = this.http; this.http = null
    if (server) await new Promise<void>(resolve => server.close(() => resolve()))
  }
  get address(): number | null { const a = this.http?.address(); return a && typeof a === 'object' ? a.port : null }

  private startDiscovery(): void {
    const socket = createSocket({ type: 'udp4', reuseAddr: true })
    socket.on('error', () => { socket.close(); if (this.udp === socket) this.udp = null })
    socket.on('message', (message, from) => {
      if (message.toString('utf8').trim() !== DISCOVERY_MESSAGE) return
      void this.load().then(state => {
        const reply = Buffer.from(JSON.stringify({ app: 'HealthMonitor', serverId: state.serverId, name: hostname(), port: this.address ?? this.port }))
        // Reply from the interface whose subnet actually matches the phone, not whatever the OS routing table
        // would otherwise pick — on a machine with a VPN or another virtual adapter active, that can be a
        // non-LAN address the phone can never reach, even though the computer is right there on the Wi-Fi.
        const match = lanInterfaces().find(i => sameSubnet(from.address, i))
        if (!match) { socket.send(reply, from.port, from.address); return }
        const replySocket = createSocket('udp4')
        replySocket.on('error', () => replySocket.close())
        replySocket.bind(0, match.address, () => { replySocket.send(reply, from.port, from.address, () => replySocket.close()) })
      })
    })
    socket.bind(this.options.discoveryPort ?? DISCOVERY_PORT)
    this.udp = socket
  }

  private async handle(req: IncomingMessage, res: ServerResponse): Promise<void> {
    const reply = (status: number, body: unknown): void => {
      res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' })
      res.end(JSON.stringify(body))
    }
    try {
      const path = (req.url ?? '/').split('?')[0]
      if (req.method === 'GET' && path === '/v1/hello') {
        const state = await this.load()
        return reply(200, { app: 'HealthMonitor', serverId: state.serverId, name: hostname(), pairing: !!this.pairing && this.pairing.expires > Date.now() })
      }
      if (req.method === 'POST' && path === '/v1/pair') return reply(200, await this.pair(await readJson(req)))
      const device = await this.authenticate(req)
      if (req.method === 'GET' && path === '/v1/status') {
        const state = await this.load()
        return reply(200, { ok: true, name: hostname(), deviceName: device.name, update: state.pushedUpdate ?? null })
      }
      if (req.method === 'POST' && path === '/v1/workouts') return reply(200, await this.receive(device, await readJson(req)))
      if (req.method === 'GET' && path === '/v1/nutrition-library') return reply(200, await this.library())
      if (req.method === 'POST' && path === '/v1/nutrition') return reply(200, await this.receiveNutrition(device, await readJson(req)))
      if (req.method === 'GET' && path === '/v1/update/apk') return await this.streamApk(res)
      throw new HttpError(404, 'Not found')
    } catch (error) {
      if (error instanceof HttpError) return reply(error.status, { error: error.message })
      reply(500, { error: 'Health Monitor could not process the request' })
    }
  }

  private async pair(body: unknown): Promise<{ deviceId: string; token: string; serverId: string; name: string }> {
    const { code, deviceName } = (body ?? {}) as Record<string, unknown>
    const pairing = this.pairing
    if (!pairing || pairing.expires < Date.now()) throw new HttpError(403, 'No pairing in progress. Click "Pair a phone" in Health Monitor settings first.')
    if (typeof code !== 'string' || code.length !== 6 || !timingSafeEqual(Buffer.from(code.padEnd(6)), Buffer.from(pairing.code))) {
      pairing.attempts++
      if (pairing.attempts >= MAX_ATTEMPTS) { this.pairing = null; throw new HttpError(403, 'Too many wrong codes. Start pairing again on the computer.') }
      throw new HttpError(403, 'That code is not right. Check the code shown on the computer.')
    }
    this.pairing = null
    const state = await this.load()
    const token = randomBytes(32).toString('base64url')
    const name = typeof deviceName === 'string' && deviceName.trim() ? deviceName.trim().slice(0, 60) : 'Android phone'
    const device: StoredDevice = { id: randomUUID(), name, tokenHash: hashToken(token), pairedAt: new Date().toISOString(), workouts: 0 }
    state.devices.push(device)
    await this.save()
    return { deviceId: device.id, token, serverId: state.serverId, name: hostname() }
  }

  private async authenticate(req: IncomingMessage): Promise<StoredDevice> {
    const match = /^Bearer ([A-Za-z0-9_-]{20,100})$/.exec(req.headers.authorization ?? '')
    if (!match) throw new HttpError(401, 'Not paired')
    const hash = Buffer.from(hashToken(match[1]), 'hex')
    const device = (await this.load()).devices.find(d => timingSafeEqual(Buffer.from(d.tokenHash, 'hex'), hash))
    if (!device) throw new HttpError(401, 'This phone is no longer paired. Pair it again from Health Monitor settings.')
    return device
  }

  private async receive(device: StoredDevice, body: unknown): Promise<{ results: { id: string; result?: WorkoutResult; error?: string }[] }> {
    const list = (body as { workouts?: unknown })?.workouts
    if (!Array.isArray(list) || list.length > MAX_WORKOUTS) throw new HttpError(400, `Send between 0 and ${MAX_WORKOUTS} workouts`)
    const config = await this.getConfig()
    const results: { id: string; result?: WorkoutResult; error?: string }[] = []
    for (const raw of list) {
      const id = typeof (raw as { id?: unknown })?.id === 'string' ? (raw as { id: string }).id.slice(0, 40) : '?'
      try {
        const workout = { ...validateWorkout(raw), device: device.name }
        const result = await importWorkout(config, workout)
        if (result !== 'unchanged') device.workouts = (device.workouts ?? 0) + 1
        results.push({ id, result })
        this.options.onWorkout?.(result)
      } catch (error) { results.push({ id, error: error instanceof Error ? error.message : String(error) }) }
    }
    device.lastSeen = new Date().toISOString()
    await this.save()
    return { results }
  }

  /** The quick-add presets and meal combos configured in Settings, or the built-in defaults when none are set. */
  private async library(): Promise<NutritionLibrary> {
    const config = await this.getConfig()
    return config.nutrition && (config.nutrition.presets.length || config.nutrition.mealTemplates.length)
      ? config.nutrition : { presets: DEFAULT_PRESETS, mealTemplates: [] }
  }

  private async receiveNutrition(device: StoredDevice, body: unknown): Promise<{ results: { id: string; result?: NutritionResult; error?: string }[] }> {
    const list = (body as { entries?: unknown })?.entries
    if (!Array.isArray(list) || list.length > MAX_NUTRITION) throw new HttpError(400, `Send between 0 and ${MAX_NUTRITION} nutrition entries`)
    const config = await this.getConfig()
    const results: { id: string; result?: NutritionResult; error?: string }[] = []
    for (const raw of list) {
      const id = typeof (raw as { id?: unknown })?.id === 'string' ? (raw as { id: string }).id.slice(0, 40) : '?'
      try {
        const entry = { ...validateNutritionEntry(raw), device: device.name }
        const result = await importNutrition(config, entry)
        if (result !== 'unchanged') device.nutrition = (device.nutrition ?? 0) + 1
        results.push({ id, result })
        this.options.onNutrition?.(result)
      } catch (error) { results.push({ id, error: error instanceof Error ? error.message : String(error) }) }
    }
    device.lastSeen = new Date().toISOString()
    await this.save()
    return { results }
  }

  /** Streams the configured APK to a paired phone once an update has been pushed. Never rethrows once headers are sent — the stream itself ends the response on error. */
  private async streamApk(res: ServerResponse): Promise<void> {
    const config = await this.getConfig()
    const state = await this.load()
    if (!config.androidApkPath || !state.pushedUpdate) throw new HttpError(404, 'No update has been pushed')
    let size: number
    try { size = (await stat(config.androidApkPath)).size }
    catch { throw new HttpError(404, 'The configured APK file is missing') }
    await new Promise<void>(resolve => {
      res.writeHead(200, { 'content-type': 'application/vnd.android.package-archive', 'content-length': String(size), 'cache-control': 'no-store' })
      const stream = createReadStream(config.androidApkPath as string)
      stream.on('error', () => { res.destroy(); resolve() })
      stream.on('end', resolve)
      stream.pipe(res)
    })
  }
}

async function readJson(req: IncomingMessage): Promise<unknown> {
  if (!/^application\/json\b/.test(req.headers['content-type'] ?? '')) throw new HttpError(415, 'Send JSON')
  const chunks: Buffer[] = []
  let size = 0
  for await (const chunk of req) {
    size += (chunk as Buffer).length
    if (size > MAX_BODY) throw new HttpError(413, 'Request too large')
    chunks.push(chunk as Buffer)
  }
  try { return JSON.parse(Buffer.concat(chunks).toString('utf8')) } catch { throw new HttpError(400, 'Malformed JSON') }
}
