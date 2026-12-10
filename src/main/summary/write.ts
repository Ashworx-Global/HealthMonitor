import { AI_HEADING as aiHeading, SUMMARY_END as end, SUMMARY_START as start, existingInsights } from '../../shared/summary'

export { existingInsights }

/**
 * Rewrite the managed block of a day summary. Text outside the markers survives.
 * Passing `null` insights keeps any commentary already there, so refreshing facts never erases it.
 */
export function updateManagedSummary(previous: string | null, facts: string, insights: string | null): string {
  const commentary = insights ?? existingInsights(previous)
  const block = `${start}\n${facts.trimEnd()}${commentary ? `\n\n${aiHeading}\n${commentary.trim()}` : ''}\n${end}`
  if (!previous) return `${block}\n`
  const from = previous.indexOf(start), to = previous.indexOf(end)
  if (from < 0 || to < from) return `${previous.trimEnd()}\n\n${block}\n`
  return previous.slice(0, from) + block + previous.slice(to + end.length)
}
