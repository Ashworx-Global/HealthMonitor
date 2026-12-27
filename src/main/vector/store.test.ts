import { afterEach, expect, it } from 'vitest'
import { mkdtemp, readFile, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { remove, search, upsert } from './store'

const dirs: string[] = []
afterEach(async () => { for (const dir of dirs.splice(0)) await rm(dir, { recursive: true, force: true }) })

it('finds the closer match first and round-trips through the index file', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-vector-')); dirs.push(root)
  await upsert(root, 'a', 'Cholesterol 210 mg/dL, elevated LDL')
  await upsert(root, 'b', 'A cycling ride around the bay with steady heart rate')
  const hits = await search(root, 'cholesterol and LDL results', 5)
  expect(hits[0].id).toBe('a')
  const file = JSON.parse(await readFile(join(root, 'data', 'vector-index', 'index.json'), 'utf8'))
  expect(file.entries).toHaveLength(2)
})
it('updates an entry in place instead of duplicating it, and removes it on request', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-vector-')); dirs.push(root)
  await upsert(root, 'a', 'first version', { kind: 'medical' })
  await upsert(root, 'a', 'second version', { kind: 'medical' })
  let hits = await search(root, 'second version', 5)
  expect(hits).toHaveLength(1)
  expect(hits[0].text).toBe('second version')
  await remove(root, 'a')
  hits = await search(root, 'second version', 5)
  expect(hits).toHaveLength(0)
})
it('removing an id that is not present is a no-op', async () => {
  const root = await mkdtemp(join(tmpdir(), 'garmin-vector-')); dirs.push(root)
  await expect(remove(root, 'missing')).resolves.toBeUndefined()
})
