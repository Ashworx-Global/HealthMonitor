import { expect, it } from 'vitest'
import { updateManagedSummary } from './write'
it('preserves user prose outside the generated block', () => {
  const first = updateManagedSummary(null, 'Old facts', null)
  const updated = updateManagedSummary(`My own note\n\n${first}\nAfterword`, 'New facts', 'Good consistency')
  expect(updated).toContain('My own note')
  expect(updated).toContain('Afterword')
  expect(updated).toContain('New facts')
  expect(updated).not.toContain('Old facts')
})
it('keeps existing AI commentary when facts are refreshed without new commentary', () => {
  const withAi = updateManagedSummary(null, 'Old facts', 'Steady week.')
  const refreshed = updateManagedSummary(withAi, 'New facts', null)
  expect(refreshed).toContain('New facts')
  expect(refreshed).toContain('Steady week.')
  expect(refreshed.match(/AI commentary/g)).toHaveLength(1)
  expect(updateManagedSummary(withAi, 'New facts', 'Busier week.')).not.toContain('Steady week.')
})
