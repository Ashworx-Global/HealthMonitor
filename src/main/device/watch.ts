import { readdir, stat } from 'node:fs/promises'
import { join } from 'node:path'

/** A single slow or disconnected mount (e.g. a stale network drive) must not stall scanning the rest, or starve Node's small fs thread pool for the whole app. */
const SCAN_TIMEOUT_MS = 1500

async function withTimeout<T>(promise: Promise<T>, fallback: T): Promise<T> {
  return Promise.race([
    promise,
    new Promise<T>(resolve => setTimeout(() => resolve(fallback), SCAN_TIMEOUT_MS)),
  ])
}

const isDir = (path: string): Promise<boolean> => withTimeout(stat(path).then(s => s.isDirectory()).catch(() => false), false)

export async function findGarminVolumes(roots: string[]): Promise<string[]> {
  const checked = await Promise.all(roots.map(async root => {
    const [activity, settings] = await Promise.all([isDir(join(root, 'GARMIN', 'Activity')), isDir(join(root, 'GARMIN', 'Settings'))])
    return (activity || settings) ? root : null
  }))
  return checked.filter((root): root is string => root !== null)
}

const winDriveRoots = (): string[] => Array.from({ length: 26 }, (_, i) => `${String.fromCharCode(65 + i)}:\\`)

async function listDirs(path: string): Promise<string[]> {
  try {
    return (await withTimeout(readdir(path, { withFileTypes: true }), []))
      .filter(entry => entry.isDirectory() || entry.isSymbolicLink())
      .map(entry => join(path, entry.name))
  } catch { return [] }
}

/**
 * Actual storage roots to scan, per platform:
 * - Windows: drive letters (C:\, D:\ ...)
 * - macOS:   mounted volumes under /Volumes
 * - Linux:   removable media under /media/<user>, /run/media/<user>, and /mnt
 */
export async function deviceRoots(): Promise<string[]> {
  if (process.platform === 'win32') return winDriveRoots()
  const roots: string[] = []
  const containers = process.platform === 'darwin'
    ? ['/Volumes']
    : ['/media', '/run/media', '/mnt']
  for (const container of containers) {
    for (const entry of await listDirs(container)) {
      roots.push(entry)
      // /media and /run/media nest one level deeper (user directory)
      if (container === '/media' || container === '/run/media') roots.push(...await listDirs(entry))
    }
  }
  return [...new Set(roots)]
}

export function startDeviceWatcher(
  onFound: (root: string) => Promise<void>,
  options: { roots?: () => Promise<string[]>; identify?: typeof findGarminVolumes; intervalMs?: number } = {},
): () => void {
  const roots = options.roots ?? deviceRoots
  const identify = options.identify ?? findGarminVolumes
  const seen = new Set<string>()
  let stopped = false, busy = false
  async function scan(): Promise<void> {
    if (stopped || busy) return
    busy = true
    try {
      const found = await identify(await roots())
      for (const old of seen) if (!found.includes(old)) seen.delete(old)
      for (const root of found) if (!seen.has(root)) {
        seen.add(root)
        try { await onFound(root) } catch { seen.delete(root) }
      }
    } finally { busy = false }
  }
  void scan()
  const interval = setInterval(() => { void scan() }, options.intervalMs ?? 12000)
  return () => { stopped = true; clearInterval(interval) }
}