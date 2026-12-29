using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace GearAOIStudio.Controls;

public sealed class DonutChartControl : FrameworkElement
{
    public static readonly DependencyProperty OkCountProperty = DependencyProperty.Register(
        nameof(OkCount), typeof(int), typeof(DonutChartControl),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NgCountProperty = DependencyProperty.Register(
        nameof(NgCount), typeof(int), typeof(DonutChartControl),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CenterTitleProperty = DependencyProperty.Register(
        nameof(CenterTitle), typeof(string), typeof(DonutChartControl),
        new FrameworkPropertyMetadata("合格率", FrameworkPropertyMetadataOptions.AffectsRender));

    public int OkCount
    {
        get => (int)GetValue(OkCountProperty);
        set => SetValue(OkCountProperty, value);
    }

    public int NgCount
    {
        get => (int)GetValue(NgCountProperty);
        set => SetValue(NgCountProperty, value);
    }

    public string CenterTitle
    {
        get => (string)GetValue(CenterTitleProperty);
        set => SetValue(CenterTitleProperty, value);
    }

    private static readonly Brush OkBrush = Freeze(Color.FromRgb(0x10, 0x7C, 0x10));
    private static readonly Brush NgBrush = Freeze(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly Brush TrackBrush = Freeze(Color.FromArgb(0x28, 0x80, 0x80, 0x80));

    private static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 40) return;

        double size = Math.Min(w, h) - 16;
        double thickness = Math.Max(14, size * 0.16);
        double radius = (size - thickness) / 2.0;
        var center = new Point(w / 2.0, h / 2.0);

        // Background track ring
        dc.DrawEllipse(null, new Pen(TrackBrush, thickness), center, radius, radius);

        int total = OkCount + NgCount;
        double okRate = total > 0 ? (double)OkCount / total : 0;

        if (total > 0)
        {
            if (OkCount == total)
            {
                dc.DrawEllipse(null, new Pen(OkBrush, thickness), center, radius, radius);
            }
            else if (NgCount == total)
            {
                dc.DrawEllipse(null, new Pen(NgBrush, thickness), center, radius, radius);
            }
            else
            {
                double okAngle = okRate * 360.0;
                DrawArc(dc, center, radius, -90, okAngle, OkBrush, thickness);
                DrawArc(dc, center, radius, -90 + okAngle, 360.0 - okAngle, NgBrush, thickness);
            }
        }

        // Foreground color adapts to Fluent 2 theme
        var textBrush = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;
        var subBrush = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
        var tf = new Typeface(new FontFamily("Microsoft JhengHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var tfSub = new Typeface(new FontFamily("Microsoft JhengHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        string rateText = total > 0 ? $"{okRate * 100:F1}%" : "--";
        var ftVal = new FormattedText(rateText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tf, Math.Max(18, radius * 0.42), textBrush, dpi);
        var ftLbl = new FormattedText(CenterTitle, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            tfSub, Math.Max(11, radius * 0.2), subBrush, dpi);

        dc.DrawText(ftVal, new Point(center.X - ftVal.Width / 2, center.Y - ftVal.Height * 0.65));
        dc.DrawText(ftLbl, new Point(center.X - ftLbl.Width / 2, center.Y + ftVal.Height * 0.30));
    }

    private static void DrawArc(DrawingContext dc, Point center, double radius, double startDeg, double sweepDeg, Brush brush, double thickness)
    {
        if (sweepDeg <= 0.1) return;
        double startRad = startDeg * Math.PI / 180.0;
        double endRad = (startDeg + sweepDeg) * Math.PI / 180.0;

        var startPt = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var endPt = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var fig = new PathFigure { StartPoint = startPt, IsClosed = false };
        fig.Segments.Add(new ArcSegment(
            endPt,
            new Size(radius, radius),
            0,
            sweepDeg > 180,
            SweepDirection.Clockwise,
            true));

        var geo = new PathGeometry([fig]);
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
