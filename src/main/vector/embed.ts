const DIMENSIONS = 512

/** Lowercase word and character-trigram tokens, so similar words (e.g. "cholesterol"/"cholest") still overlap. */
function tokens(text: string): string[] {
  const words = text.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}\s]/gu, ' ').split(/\s+/).filter(Boolean)
  const grams: string[] = []
  for (const word of words) for (let i = 0; i <= word.length - 3; i++) grams.push(word.slice(i, i + 3))
  return [...words, ...grams]
}

function hash(token: string): number {
  let h = 2166136261
  for (let i = 0; i < token.length; i++) { h ^= token.charCodeAt(i); h = Math.imul(h, 16777619) }
  return (h >>> 0) % DIMENSIONS
}

/**
 * Deterministic, dependency-free text embedding: hashed word + character-trigram counts, L2-normalized.
 * No neural network, no model download, nothing leaves the machine. Weaker semantically than a learned
 * embedding, but needs no native/WASM asset and bundles cleanly — see the plan's packaging note. Isolated
 * here so a future neural embedder only has to replace this one function.
 */
export function embedText(text: string): number[] {
  const vector = new Array<number>(DIMENSIONS).fill(0)
  for (const token of tokens(text)) vector[hash(token)] += 1
  const norm = Math.sqrt(vector.reduce((sum, v) => sum + v * v, 0))
  return norm > 0 ? vector.map(v => v / norm) : vector
}

export function cosineSimilarity(a: number[], b: number[]): number {
  let dot = 0
  for (let i = 0; i < a.length; i++) dot += a[i] * b[i]
  return dot
}
