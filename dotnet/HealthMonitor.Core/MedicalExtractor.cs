using System.Text.RegularExpressions;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Listener;

namespace HealthMonitor.Core;

/// <summary>
/// Conservative, best-effort extraction of a report date and "label: number unit" lines (the
/// common shape of lab-result rows) from a medical report's plain text — a direct port of the
/// real app's src/main/medical/extract.ts. Deliberately a simple regex, not a real medical-document
/// parser: every result is surfaced in the UI as "extracted automatically, not verified" so the
/// user checks it against the original file.
/// </summary>
public static partial class MedicalExtractor
{
    [GeneratedRegex(@"\b(\d{4}-\d{2}-\d{2})\b")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9 /()%._-]{2,40}?)\s*[:\-]?\s+(-?\d+(?:\.\d+)?)\s*([a-zA-Zµ%/]{1,12})?\s*$")]
    private static partial Regex LinePattern();

    /// <summary>
    /// Extracts a PDF's text layer page by page using iText7's layout-based parser (<see
    /// cref="LocationTextExtractionStrategy"/>) — the .NET equivalent of the real app's
    /// pdfjs-dist usage. Only works for PDFs that carry real text (not a scanned/photographed
    /// page rendered as an image), matching the real app's own fallback for those: no OCR either
    /// side, so an image-only PDF correctly yields no text and this PoC surfaces that as
    /// <see cref="MedicalParseStatus.NoText"/>, same as the real app does.
    /// </summary>
    public static string? ExtractPdfText(string path)
    {
        using var pdf = new PdfDocument(new PdfReader(path));
        var text = new System.Text.StringBuilder();
        for (var page = 1; page <= pdf.GetNumberOfPages(); page++)
        {
            var pageText = PdfTextExtractor.GetTextFromPage(pdf.GetPage(page), new LocationTextExtractionStrategy());
            if (!string.IsNullOrWhiteSpace(pageText)) text.AppendLine(pageText);
        }
        return text.Length > 0 ? text.ToString().Trim() : null;
    }

    /// <summary>First ISO date found in the text, taken as the report's own date. Best-effort only.</summary>
    public static DateOnly? FindReportDate(string text)
    {
        var match = DatePattern().Match(text);
        return match.Success && DateOnly.TryParse(match.Groups[1].Value, out var date) ? date : null;
    }

    public static List<MedicalDataPoint> ExtractDataPoints(string text)
    {
        var points = new List<MedicalDataPoint>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || DatePattern().IsMatch(line)) continue;
            var match = LinePattern().Match(line);
            if (!match.Success) continue;
            points.Add(new MedicalDataPoint
            {
                Metric = match.Groups[1].Value.Trim(),
                Value = double.Parse(match.Groups[2].Value),
                Unit = match.Groups[3].Success ? match.Groups[3].Value : null,
            });
        }
        return points;
    }
}
