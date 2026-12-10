const start = '<!-- garmin-data:start -->'
const end = '<!-- garmin-data:end -->'
const aiHeading = '## AI commentary (not medical advice)'

/** The AI commentary currently inside the managed block, if any. */
export function existingInsights(summary: string | null): string | null {
  if (!summary) return null
  const from = summary.indexOf(start), to = summary.indexOf(end)
  if (from < 0 || to < from) return null
  const block = summary.slice(from, to)
  const at = block.indexOf(aiHeading)
  return at < 0 ? null : block.slice(at + aiHeading.length).trim() || null
}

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
