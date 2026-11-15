import { readdir } from 'node:fs/promises'
import { join } from 'node:path'

const folders = ['Activity', 'Sleep', 'Monitor', 'Metrics', 'SUMMARY', 'Totals', 'Records', 'HSA']

export async function discoverFitFiles(garminRoot: string): Promise<string[]> {
  const files: string[] = []
  let sawGarminFolders = false
  for (const folder of folders) {
    try {
      const entries = await readdir(join(garminRoot, 'GARMIN', folder), { withFileTypes: true })
      sawGarminFolders = true
      for (const entry of entries)
        if (entry.isFile() && /\.fit$/i.test(entry.name)) files.push(join(garminRoot, 'GARMIN', folder, entry.name))
    } catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
  }
  if (sawGarminFolders || files.length) return files.sort()
  // Fallback: arbitrary export folder (e.g. Garmin Connect web exports) with FIT files nested at any depth
  const walk = async (dir: string, depth: number): Promise<void> => {
    if (depth > 4) return
    let entries
    try { entries = await readdir(dir, { withFileTypes: true }) }
    catch { return }
    for (const entry of entries) {
      if (entry.name.startsWith('.') || entry.name === 'node_modules') continue
      const path = join(dir, entry.name)
      if (entry.isDirectory()) await walk(path, depth + 1)
      else if (entry.isFile() && /\.fit$/i.test(entry.name)) files.push(path)
    }
  }
  await walk(garminRoot, 0)
  return files.sort()
}