import { join } from 'node:path'
import { verifyReadonly } from './verify-readonly'
import { deviceRoots } from '../src/main/device/watch'

const device = process.argv[2] ?? (await deviceRoots())[0] ?? '.'
const archive = process.argv[3] ?? join(process.env.HOME ?? process.cwd(), 'GarminData')
const timeZone = process.argv[4] ?? Intl.DateTimeFormat().resolvedOptions().timeZone
const staging = join(process.env.XDG_DATA_HOME ?? process.env.LOCALAPPDATA ?? process.env.HOME ?? process.cwd(), 'GarminData', 'staging')
const report = await verifyReadonly(device, archive, staging, timeZone)
console.log(JSON.stringify(report, null, 2))
if (!report.watchUnchanged || report.pending || report.errors.length || report.missingArtifacts.length) process.exitCode = 1