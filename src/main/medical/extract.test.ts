import { expect, it } from 'vitest'
import { extractDataPoints, extractPdfText, findReportDate } from './extract'

/** A minimal, hand-built single-page PDF with selectable text, for testing extraction without a fixture binary. */
function minimalPdf(text: string): Uint8Array {
  const stream = Buffer.from(`BT /F1 24 Tf 72 712 Td (${text.replace(/[()\\]/g, c => `\\${c}`)}) Tj ET`)
  const objects = [
    '1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj',
    '2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj',
    '3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >> endobj',
    '4 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj',
  ]
  let pdf = Buffer.from('%PDF-1.4\n')
  const offsets: number[] = []
  for (const obj of objects) { offsets.push(pdf.length); pdf = Buffer.concat([pdf, Buffer.from(obj + '\n')]) }
  offsets.push(pdf.length)
  pdf = Buffer.concat([pdf, Buffer.from(`5 0 obj << /Length ${stream.length} >> stream\n`), stream, Buffer.from('\nendstream endobj\n')])
  const xrefOffset = pdf.length
  let xref = `xref\n0 ${objects.length + 2}\n0000000000 65535 f \n`
  for (const off of offsets) xref += `${String(off).padStart(10, '0')} 00000 n \n`
  pdf = Buffer.concat([pdf, Buffer.from(xref), Buffer.from(`trailer << /Size ${objects.length + 2} /Root 1 0 R >>\nstartxref\n${xrefOffset}\n%%EOF`)])
  return new Uint8Array(pdf)
}

it('extracts selectable text from a PDF', async () => {
  const text = await extractPdfText(minimalPdf('Cholesterol: 210 mg/dL'))
  expect(text).toContain('Cholesterol')
  expect(text).toContain('210')
})
it('finds an ISO date in the text and ignores an invalid one', () => {
  expect(findReportDate('Collected 2026-03-05 at the clinic')).toBe('2026-03-05')
  expect(findReportDate('No date here')).toBeUndefined()
})
it('extracts label/value/unit lines conservatively, skipping date lines and prose', () => {
  const points = extractDataPoints('Cholesterol: 210 mg/dL\nDate: 2026-03-05\nYour results look mostly normal.\nGlucose 95 mg/dL\nWeight 82.5 kg')
  expect(points).toEqual([
    { metric: 'Cholesterol', value: 210, unit: 'mg/dL' },
    { metric: 'Glucose', value: 95, unit: 'mg/dL' },
    { metric: 'Weight', value: 82.5, unit: 'kg' },
  ])
})
