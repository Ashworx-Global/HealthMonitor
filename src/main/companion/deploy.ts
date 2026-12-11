import { execFile } from 'node:child_process'
import { createHash } from 'node:crypto'
import { createReadStream } from 'node:fs'
import { readFile, stat } from 'node:fs/promises'
import { homedir } from 'node:os'
import { dirname, join } from 'node:path'
import { promisify } from 'node:util'

const run = promisify(execFile)

export interface AdbDevice { serial: string; state: string; model?: string }
export interface AdbStatus { adbPath: string | null; devices: AdbDevice[] }

function candidateAdbPaths(): string[] {
  const sdk = process.env.ANDROID_HOME ?? process.env.ANDROID_SDK_ROOT ?? join(homedir(), 'Android', 'Sdk')
  const exe = process.platform === 'win32' ? 'adb.exe' : 'adb'
  return [join(sdk, 'platform-tools', exe), 'adb']
}

/** Finds a working adb binary: the Android SDK's platform-tools first, then PATH. */
export async function findAdb(): Promise<string | null> {
  for (const candidate of candidateAdbPaths()) {
    try { await run(candidate, ['version']); return candidate } catch { /* try the next one */ }
  }
  return null
}

/** Phones currently visible to adb over USB, each with its authorization state. */
export async function listAdbDevices(adbPath: string): Promise<AdbDevice[]> {
  const { stdout } = await run(adbPath, ['devices', '-l'])
  return stdout.split('\n').slice(1).map(line => line.trim()).filter(Boolean).map(line => {
    const [serial, state, ...rest] = line.split(/\s+/)
    return { serial, state, model: rest.join(' ').match(/model:(\S+)/)?.[1] }
  })
}

export async function adbStatus(): Promise<AdbStatus> {
  const adbPath = await findAdb()
  return { adbPath, devices: adbPath ? await listAdbDevices(adbPath) : [] }
}

/** Installs (or reinstalls over) the app on one phone over USB. No Play Store involved. */
export async function pushApk(adbPath: string, serial: string, apkPath: string): Promise<void> {
  if (!(await stat(apkPath).then(s => s.isFile()).catch(() => false))) throw new Error(`No APK file at ${apkPath}`)
  try { await run(adbPath, ['-s', serial, 'install', '-r', apkPath], { maxBuffer: 16 * 1024 * 1024 }) }
  catch (cause) { throw new Error(explainAdbFailure(cause)) }
}

/** Content fingerprint of the configured APK, so the phone can tell whether it already has this build — independent of version numbers. */
export async function fingerprintApk(apkPath: string): Promise<{ sha256: string; size: number }> {
  const info = await stat(apkPath)
  if (!info.isFile()) throw new Error(`No APK file at ${apkPath}`)
  const hash = createHash('sha256')
  await new Promise<void>((resolve, reject) => {
    const stream = createReadStream(apkPath)
    stream.on('data', (chunk: string | Buffer) => hash.update(chunk))
    stream.on('end', () => resolve())
    stream.on('error', reject)
  })
  return { sha256: hash.digest('hex'), size: info.size }
}

/**
 * The versionCode/versionName Gradle built this APK with, read from the `output-metadata.json` it writes
 * next to every APK it produces. Null when the file isn't there — e.g. an APK that wasn't built by this
 * project's Gradle setup — so the rest of the app can fall back to showing just the content fingerprint.
 */
export async function readApkVersion(apkPath: string): Promise<{ versionCode: number; versionName: string } | null> {
  try {
    const metadata = JSON.parse(await readFile(join(dirname(apkPath), 'output-metadata.json'), 'utf8')) as { elements?: { outputFile?: string; versionCode?: number; versionName?: string }[] }
    const element = metadata.elements?.find(e => e.outputFile === apkPath.split(/[/\\]/).pop()) ?? metadata.elements?.[0]
    if (typeof element?.versionCode !== 'number' || typeof element?.versionName !== 'string') return null
    return { versionCode: element.versionCode, versionName: element.versionName }
  } catch { return null }
}

export function explainAdbFailure(cause: unknown): string {
  const text = cause instanceof Error ? cause.message : String(cause)
  if (/unauthorized/i.test(text)) return 'The phone has not approved USB debugging yet. Unlock it and tap "Allow" on the USB debugging prompt, then try again.'
  if (/device.*(not found|offline)/i.test(text)) return 'The phone disconnected during install. Reconnect it and try again.'
  if (/INSTALL_FAILED_(VERSION_DOWNGRADE|UPDATE_INCOMPATIBLE|SIGNATURE)/i.test(text)) return 'This build cannot overwrite the installed app (signature or version mismatch). Uninstall the app on the phone first, then try again.'
  if (/no devices\/emulators found/i.test(text)) return 'No phone is connected via USB.'
  return `adb could not install the app: ${text.trim()}`
}
