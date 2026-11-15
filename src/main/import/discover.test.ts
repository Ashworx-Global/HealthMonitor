import { expect, it } from 'vitest'
import { mkdtemp, mkdir, writeFile, rm } from 'node:fs/promises'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
import { discoverFitFiles } from './discover'
it('discovers FIT files in relevant watch folders without unrelated files', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-discover-'))
  try {
    await mkdir(join(root, 'GARMIN', 'Sleep'), { recursive: true })
    await writeFile(join(root, 'GARMIN', 'Sleep', 'sleep.FIT'), 'fit')
    await writeFile(join(root, 'GARMIN', 'Sleep', 'readme.txt'), 'text')
    expect((await discoverFitFiles(root)).map(p => p.split(/[\\/]/).pop())).toEqual(['sleep.FIT'])
  } finally { await rm(root, { recursive: true, force: true }) }
})
it('falls back to nested FIT exports when no GARMIN folder exists', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-exports-'))
  try {
    await mkdir(join(root, 'exports', '2026', 'rides'), { recursive: true })
    await writeFile(join(root, 'exports', '2026', 'rides', 'ride1.fit'), 'fit1')
    await writeFile(join(root, 'exports', '2026', 'rides', 'notes.txt'), 'notes')
    await mkdir(join(root, 'node_modules', 'junk'), { recursive: true })
    await writeFile(join(root, 'node_modules', 'junk', 'junk.fit'), 'junk')
    expect((await discoverFitFiles(root)).map(p => p.split(/[\\/]/).pop())).toEqual(['ride1.fit'])
  } finally { await rm(root, { recursive: true, force: true }) }
})
