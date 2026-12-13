import { mkdir, readFile } from 'node:fs/promises'
import { join } from 'node:path'
import { atomicWrite } from '../io'
import { cosineSimilarity, embedText } from './embed'

export interface VectorEntry { id: string; text: string; metadata: Record<string, unknown>; vector: number[] }
export interface VectorHit { id: string; text: string; metadata: Record<string, unknown>; score: number }

interface IndexFile { schemaVersion: 1; entries: VectorEntry[] }
const indexPath = (archiveRoot: string): string => join(archiveRoot, 'data', 'vector-index', 'index.json')

async function readIndex(archiveRoot: string): Promise<IndexFile> {
  try {
    const parsed = JSON.parse(await readFile(indexPath(archiveRoot), 'utf8')) as IndexFile
    if (parsed?.schemaVersion === 1 && Array.isArray(parsed.entries)) return parsed
  } catch (error) { if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error }
  return { schemaVersion: 1, entries: [] }
}
async function writeIndex(archiveRoot: string, index: IndexFile): Promise<void> {
  await mkdir(join(archiveRoot, 'data', 'vector-index'), { recursive: true })
  await atomicWrite(indexPath(archiveRoot), JSON.stringify(index, null, 2))
}

/**
 * A small file-backed vector index: embeds text with `embedText` and stores vectors alongside their
 * source text and metadata in one JSON file under the archive root, so it's covered by the existing
 * "mirror to Google Drive" backup with no extra plumbing. Fine for a personal archive's data volume;
 * there is no need for a real vector database engine at this scale.
 */
export async function upsert(archiveRoot: string, id: string, text: string, metadata: Record<string, unknown> = {}): Promise<void> {
  const index = await readIndex(archiveRoot)
  const entry: VectorEntry = { id, text, metadata, vector: embedText(text) }
  const at = index.entries.findIndex(e => e.id === id)
  if (at >= 0) index.entries[at] = entry; else index.entries.push(entry)
  await writeIndex(archiveRoot, index)
}

export async function remove(archiveRoot: string, id: string): Promise<void> {
  const index = await readIndex(archiveRoot)
  const next = index.entries.filter(e => e.id !== id)
  if (next.length !== index.entries.length) await writeIndex(archiveRoot, { ...index, entries: next })
}

export async function search(archiveRoot: string, query: string, k = 5): Promise<VectorHit[]> {
  const index = await readIndex(archiveRoot)
  const queryVector = embedText(query)
  return index.entries
    .map(e => ({ id: e.id, text: e.text, metadata: e.metadata, score: cosineSimilarity(queryVector, e.vector) }))
    .sort((a, b) => b.score - a.score)
    .slice(0, k)
}
