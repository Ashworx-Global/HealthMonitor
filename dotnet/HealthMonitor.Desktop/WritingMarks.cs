using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Wavy lines under the mistakes in a text box: red for spelling, amber for grammar. It lies over the box, draws nothing else
/// and lets every click through, so the text itself is never touched.
/// </summary>
public sealed class WritingMarks : Control
{
    private readonly TextBox _box;
    private TextPresenter? _presenter;
    private string _text = "";
    private IReadOnlyList<WritingIssue> _marks = [];
    private (object? Layout, Matrix? Place) _drawn;

    public WritingMarks(TextBox box)
    {
        _box = box;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    /// <summary>Underlines these mistakes, which were found in <paramref name="text"/>. They follow their words as the box is edited.</summary>
    public void Show(string text, IReadOnlyList<WritingIssue> marks)
    {
        (_text, _marks) = (text, marks);
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
        Palette.Changed += InvalidateVisual;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        Palette.Changed -= InvalidateVisual;
        _presenter = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>The text was wrapped differently, or scrolled: the lines have to move with it.</summary>
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (Presenter is { } text && _drawn != (text.TextLayout, text.TransformToVisual(this))) InvalidateVisual();
    }

    private TextPresenter? Presenter => _presenter ??= _box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();

    /// <summary>Where each marked piece is on screen: one box per line it runs over.</summary>
    public IEnumerable<(WritingIssue Issue, Rect Box)> Places()
    {
        // While an accent or a character is being composed, what is shown is not yet what is in the box.
        if (Presenter is not { } text || !string.IsNullOrEmpty(text.PreeditText) || text.TransformToVisual(this) is not { } place) yield break;
        var now = _box.Text ?? "";
        if (now != _text) (_marks, _text) = (WritingIssue.Follow(_marks, _text, now), now);
        foreach (var issue in _marks)
        {
            if (issue.Length <= 0) continue;
            foreach (var box in text.TextLayout.HitTestTextRange(issue.Start, issue.Length))
                if (box.Width >= 1) yield return (issue, box.TransformToAABB(place));
        }
    }

    public override void Render(DrawingContext context)
    {
        _drawn = (Presenter?.TextLayout, Presenter?.TransformToVisual(this));
        foreach (var (issue, box) in Places())
            context.DrawGeometry(null, new Pen(issue.Kind == IssueKind.Spelling ? Palette.OutOfRange : Palette.Borderline, 1.3), Wave(box));
    }

    private static StreamGeometry Wave(Rect box)
    {
        const double step = 2.5, height = 2.5;
        var geometry = new StreamGeometry();
        using var draw = geometry.Open();
        var (x, y, up) = (box.Left, box.Bottom - 0.5, true);
        draw.BeginFigure(new Point(x, y), false);
        while (x < box.Right)
        {
            x = Math.Min(x + step, box.Right);
            draw.LineTo(new Point(x, up ? y - height : y));
            up = !up;
        }
        draw.EndFigure(false);
        return geometry;
    }
}
