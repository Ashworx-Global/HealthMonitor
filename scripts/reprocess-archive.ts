// Re-decode the FIT files already stored in the archive (same as the app's "Re-process archive" button).
// Usage: npx tsx scripts/reprocess-archive.ts [userDataDir]
import { homedir } from 'node:os'
import { join } from 'node:path'
import { loadConfig } from '../src/main/config'
import { reprocessArchive } from '../src/main/import/importer'

const userData = process.argv[2] ?? join(homedir(), '.config', 'garmin-data')
const config = await loadConfig(userData)
console.log(`Re-processing ${config.archiveRoot} …`)
const started = Date.now()
const report = await reprocessArchive(config)
console.log(`${report.files} FIT files across ${report.days} days · ${report.updated} days updated · ${Math.round((Date.now() - started) / 1000)} s`)
for (const error of report.errors) console.log(`  problem: ${error}`)
