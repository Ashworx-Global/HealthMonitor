import { createHash, randomUUID } from 'node:crypto'
import { rename, rm, writeFile } from 'node:fs/promises'

export const sha = (bytes: Uint8Array): string => createHash('sha256').update(bytes).digest('hex')
export async function atomicWrite(path: string, bytes: string | Uint8Array): Promise<void> {
  const temp = `${path}.${randomUUID()}.tmp`
  await writeFile(temp, bytes)
  try { await rename(temp, path) }
  catch (error) { await rm(temp, { force: true }); throw error }
}

let importQueue: Promise<void> = Promise.resolve()
/** Serialize archive writers (imports, on-demand insights, medical uploads, monthly summaries) so they never interleave. */
export function runExclusive<T>(task: () => Promise<T>): Promise<T> {
  const run = importQueue.then(task)
  importQueue = run.then(() => {}, () => {})
  return run
}
