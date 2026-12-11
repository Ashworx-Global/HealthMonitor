import { expect, it } from 'vitest'
import { DEFAULT_PRESETS, describeAmount, validateNutritionEntry, validateNutritionLibrary } from './nutrition'

const sample = (overrides: Record<string, unknown> = {}) => ({
  schemaVersion: 1, id: '11111111-2222-3333-4444-555555555555', name: 'Coke', category: 'drink',
  loggedAt: '2026-12-10T08:00:00+02:00', volumeMl: 330, ...overrides,
})

it('accepts a well-formed nutrition entry and normalises the time to UTC', () => {
  const e = validateNutritionEntry(sample())
  expect(e.loggedAt).toBe('2026-12-10T06:00:00.000Z')
  expect(e.volumeMl).toBe(330)
})
it('rejects malformed entries with readable reasons', () => {
  expect(() => validateNutritionEntry(sample({ id: 'not-a-uuid' }))).toThrow(/UUID/)
  expect(() => validateNutritionEntry(sample({ category: 'snack' }))).toThrow(/drink.*food/)
  expect(() => validateNutritionEntry(sample({ loggedAt: 'yesterday' }))).toThrow(/ISO/)
  expect(() => validateNutritionEntry(sample({ volumeMl: -10 }))).toThrow(/volumeMl/)
  expect(() => validateNutritionEntry(sample({ volumeMl: 9000 }))).toThrow(/volumeMl/)
  expect(() => validateNutritionEntry({ ...sample(), schemaVersion: 2 })).toThrow(/schemaVersion/)
  expect(() => validateNutritionEntry(sample({ name: '' }))).toThrow(/name/)
})
it('accepts a quantity-only entry with no volume', () => {
  const e = validateNutritionEntry(sample({ volumeMl: undefined, quantity: '2 slices', name: 'Toast', category: 'food' }))
  expect(e.quantity).toBe('2 slices')
  expect(describeAmount(e)).toBe('2 slices')
})
it('describes a volume amount', () => {
  expect(describeAmount(validateNutritionEntry(sample()))).toBe('330 ml')
  expect(describeAmount(validateNutritionEntry(sample({ volumeMl: undefined })))).toBe('')
})

it('validates the default preset library', () => {
  const lib = validateNutritionLibrary({ presets: DEFAULT_PRESETS, mealTemplates: [] })
  expect(lib.presets).toHaveLength(DEFAULT_PRESETS.length)
  expect(lib.presets.find(p => p.id === 'water')?.servings).toEqual([{ label: 'Glass', volumeMl: 250 }, { label: 'Tin', volumeMl: 330 }])
})
it('derives slug ids for meal templates and rejects malformed items', () => {
  const lib = validateNutritionLibrary({ presets: [], mealTemplates: [{ name: 'Breakfast combo', items: [{ name: 'Oats' }, { name: 'Coffee', volumeMl: 250 }] }] })
  expect(lib.mealTemplates[0].id).toBe('breakfast-combo')
  expect(() => validateNutritionLibrary({ mealTemplates: [{ name: 'X', items: [] }] })).toThrow(/items/)
  expect(() => validateNutritionLibrary({ presets: [{ name: 'X', category: 'drink', servings: [{ label: 'Tin', volumeMl: -5 }] }] })).toThrow(/volumeMl/)
})
