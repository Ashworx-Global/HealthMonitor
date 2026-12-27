import { randomUUID } from 'node:crypto'
import { rename, rm, writeFile } from 'node:fs/promises'

export async function atomicWrite(path: string, bytes: string | Uint8Array): Promise<void> {
  const temp = `${path}.${randomUUID()}.tmp`
  await writeFile(temp, bytes)
  try { await rename(temp, path) }
  catch (error) { await rm(temp, { force: true }); throw error }
}
