import type { MedicalDataPoint } from '../../shared/archive'

/** Extract selectable text from a PDF's pages, joined with blank lines. Scanned/image-only PDFs yield ''. */
export async function extractPdfText(bytes: Uint8Array): Promise<string> {
  const { getDocument } = await import('pdfjs-dist/legacy/build/pdf.mjs')
  const loadingTask = getDocument({ data: bytes, useWorkerFetch: false, disableFontFace: true, verbosity: 0 })
  try {
    const doc = await loadingTask.promise
    const pages: string[] = []
    for (let i = 1; i <= doc.numPages; i++) {
      const page = await doc.getPage(i)
      const content = await page.getTextContent()
      let pageText = ''
      for (const item of content.items) {
        if (!('str' in item)) continue
        pageText += item.str + (item.hasEOL ? '\n' : ' ')
      }
      pages.push(pageText.trim())
    }
    return pages.join('\n\n').trim()
  } finally { await loadingTask.destroy() }
}

const DATE_PATTERN = /\b(\d{4}-\d{2}-\d{2})\b/
/** First ISO date found in the text, taken as the report's own date (not the upload date). Best-effort only. */
export function findReportDate(text: string): string | undefined {
  const match = DATE_PATTERN.exec(text)
  if (!match) return undefined
  return Number.isNaN(Date.parse(`${match[1]}T00:00:00Z`)) ? undefined : match[1]
}

const LINE_PATTERN = /^([A-Za-z][A-Za-z0-9 /()%._-]{2,40}?)\s*[:\-]?\s+(-?\d+(?:\.\d+)?)\s*([a-zA-Zµ%/]{1,12})?\s*$/
/**
 * Conservative, best-effort extraction of "label: number unit" lines (the common shape of lab-result
 * rows). Deliberately simple regex, not a real medical-document parser — every result is surfaced in the
 * UI as "extracted automatically, not verified" so the user checks it against the original file.
 */
export function extractDataPoints(text: string): MedicalDataPoint[] {
  const points: MedicalDataPoint[] = []
  for (const rawLine of text.split('\n')) {
    const line = rawLine.trim()
    if (!line || DATE_PATTERN.test(line)) continue
    const match = LINE_PATTERN.exec(line)
    if (!match) continue
    const [, label, value, unit] = match
    points.push({ metric: label.trim(), value: Number(value), ...(unit ? { unit } : {}) })
  }
  return points
}
