import { mkdir, writeFile, readFile, readdir, stat, rm } from 'node:fs/promises'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
import { Encoder, Profile } from '@garmin/fitsdk'
import { importDevice } from '../src/main/import/importer'
import { mirrorArchive } from '../src/main/backup'
import { listDays } from '../src/main/archive/read'

const root = await mkdtempEsm()
// Case 1: watch with GARMIN structure
const watch = join(root, 'watch')
await mkdir(join(watch, 'GARMIN', 'Activity'), { recursive: true })
// Case 2: flat export folder (Garmin Connect web export), no GARMIN structure
const exports = join(root, 'exports')
await mkdir(exports, { recursive: true })
const archive = join(root, 'local-archive')
const drive = join(root, 'google-drive')
await mkdir(drive, { recursive: true })

async function ride(name: string, start: string) {
  const encoder = new Encoder()
  encoder.onMesg(Profile.MesgNum.FILE_ID, { manufacturer: 'development', product: 1, type: 'activity', timeCreated: new Date(start) } as never)
  encoder.onMesg(Profile.MesgNum.SESSION, { sport: 'cycling', startTime: new Date(start), totalTimerTime: 7200, totalDistance: 12000 } as never)
  return encoder.close()
}
await writeFile(join(watch, 'GARMIN', 'Activity', 'ride.fit'), await ride('ride', '2026-11-07T06:15:29Z'))
await writeFile(join(exports, '1234567890.fit'), await ride('export', '2026-11-08T09:30:00Z'))

const config = { archiveRoot: archive, stagingRoot: join(root, 'staging'), timeZone: 'Africa/Johannesburg', googleBackup: { enabled: true, mode: 'mounted' as const, root: drive } }

console.log('IMPORT WATCH:', JSON.stringify(await importDevice(watch, config)))
console.log('IMPORT EXPORTS (no GARMIN structure):', JSON.stringify(await importDevice(exports, config)))
console.log('DAYS:', await listDays(archive))
for (const day of await listDays(archive)) {
  const dayDir = join(archive, ...day.split('-'))
  const raw = await readdir(join(dayDir, 'raw'))
  const json = JSON.parse(await readFile(join(dayDir, 'data', 'day.json'), 'utf8'))
  console.log(`ARCHIVE ${day}: raw=${raw.length} day.json activities=${json.activities.length}`)
}
const mirror = await mirrorArchive(config)
console.log('MIRROR:', JSON.stringify(mirror))
const localDay = await readFile(join(archive, '2026', '11', '08', 'data', 'day.json'), 'utf8')
const remoteDay = await readFile(join(drive, 'GarminData', '2026', '11', '08', 'data', 'day.json'), 'utf8')
console.log('MIRROR MATCH:', localDay === remoteDay ? 'OK' : 'MISMATCH')
await rm(root, { recursive: true, force: true })

async function mkdtempEsm() {
  const { mkdtemp } = await import('node:fs/promises')
  return mkdtemp(join(tmpdir(), 'garmin-e2e-'))
}