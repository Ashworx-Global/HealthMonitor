namespace HealthMonitor.Core;

/// <summary>One "label: value unit" line pulled out of a medical report's text — always surfaced
/// in the UI as unverified, since the extraction is a conservative regex, not a real parser.</summary>
public sealed class MedicalDataPoint
{
    public required string Metric { get; init; }
    public required double Value { get; init; }
    public string? Unit { get; init; }
}

public enum MedicalParseStatus { Ok, NoText, Error }

/// <summary>One uploaded medical report (PDF/txt/md), stored at &lt;archiveRoot&gt;/medical/&lt;id&gt;/, archive-wide rather than attached to a single day.</summary>
public sealed class MedicalReport
{
    public int SchemaVersion { get; init; } = 1;
    public required string Id { get; init; }
    public required string OriginalName { get; init; }
    public required string Sha256 { get; init; }
    public required DateTimeOffset UploadedAt { get; init; }
    /// <summary>Date the report itself is about, when found in the text (not the upload date).</summary>
    public DateOnly? ReportDate { get; init; }
    public string? ExtractedText { get; init; }
    public List<MedicalDataPoint> DataPoints { get; init; } = [];
    public required MedicalParseStatus Parse { get; init; }
    public string? Error { get; init; }
}
