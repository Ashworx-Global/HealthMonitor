export const SUMMARY_START = '<!-- garmin-data:start -->'
export const SUMMARY_END = '<!-- garmin-data:end -->'
export const AI_HEADING = '## AI commentary (not medical advice)'

/** The AI commentary currently inside a summary's managed block, if any. */
export function existingInsights(summary: string | null): string | null {
  if (!summary) return null
  const from = summary.indexOf(SUMMARY_START), to = summary.indexOf(SUMMARY_END)
  if (from < 0 || to < from) return null
  const block = summary.slice(from, to)
  const at = block.indexOf(AI_HEADING)
  return at < 0 ? null : block.slice(at + AI_HEADING.length).trim() || null
}
