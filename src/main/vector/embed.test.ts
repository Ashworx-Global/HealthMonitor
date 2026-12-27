import { expect, it } from 'vitest'
import { cosineSimilarity, embedText } from './embed'

it('is deterministic and gives similar text a higher score than dissimilar text', () => {
  const a = embedText('Cholesterol 210 mg/dL, elevated LDL noted by the doctor')
  const b = embedText('Cholesterol 212 mg/dL, elevated LDL noted by the doctor')
  const c = embedText('A cycling ride around the bay with steady heart rate')
  expect(embedText('same text')).toEqual(embedText('same text'))
  expect(cosineSimilarity(a, b)).toBeGreaterThan(cosineSimilarity(a, c))
})
it('normalizes to a unit vector, and empty text stays the zero vector', () => {
  const vector = embedText('any text here')
  const norm = Math.sqrt(vector.reduce((sum, v) => sum + v * v, 0))
  expect(norm).toBeCloseTo(1, 5)
  expect(embedText('')).toEqual(embedText('').map(() => 0))
})
