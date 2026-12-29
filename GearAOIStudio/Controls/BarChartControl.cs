using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using GearAOIStudio.Models;

namespace GearAOIStudio.Controls;

public sealed class BarChartControl : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items), typeof(IEnumerable<ChartDataPoint>), typeof(BarChartControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemsChanged));

    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (BarChartControl)d;
        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= chart.OnItemsCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += chart.OnItemsCollectionChanged;
        chart.InvalidateVisual();
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public static readonly DependencyProperty MaxValueOverrideProperty = DependencyProperty.Register(
        nameof(MaxValueOverride), typeof(double?), typeof(BarChartControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OrientationModeProperty = DependencyProperty.Register(
        nameof(OrientationMode), typeof(string), typeof(BarChartControl),
        new FrameworkPropertyMetadata("Horizontal", FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<ChartDataPoint>? Items
    {
        get => (IEnumerable<ChartDataPoint>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public double? MaxValueOverride
    {
        get => (double?)GetValue(MaxValueOverrideProperty);
        set => SetValue(MaxValueOverrideProperty, value);
    }

    public string OrientationMode
    {
        get => (string)GetValue(OrientationModeProperty);
        set => SetValue(OrientationModeProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 40 || h < 30) return;

        var data = Items?.ToList() ?? [];
        var textBrush = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;
        var subBrush = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
        var trackBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0x80, 0x80, 0x80));
        trackBrush.Freeze();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var tf = new Typeface(new FontFamily("Microsoft JhengHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var tfBold = new Typeface(new FontFamily("Microsoft JhengHei UI, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        if (data.Count == 0)
        {
            var empty = new FormattedText("尚無統計資料", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, tf, 12.5, subBrush, dpi);
            dc.DrawText(empty, new Point((w - empty.Width) / 2, (h - empty.Height) / 2));
            return;
        }

        double maxVal = MaxValueOverride ?? Math.Max(1.0, data.Max(d => d.Value));
        if (maxVal <= 0) maxVal = 1.0;

        if (OrientationMode.Equals("Vertical", StringComparison.OrdinalIgnoreCase))
        {
            RenderVertical(dc, w, h, data, maxVal, textBrush, subBrush, trackBrush, tf, tfBold, dpi);
        }
        else
        {
            RenderHorizontal(dc, w, h, data, maxVal, textBrush, subBrush, trackBrush, tf, tfBold, dpi);
        }
    }

    private static void RenderHorizontal(
        DrawingContext dc, double w, double h, List<ChartDataPoint> data, double maxVal,
        Brush textBrush, Brush subBrush, Brush trackBrush, Typeface tf, Typeface tfBold, double dpi)
    {
        double labelW = Math.Min(115, w * 0.34);
        double valueW = 58;
        double barAreaW = Math.Max(30, w - labelW - valueW - 12);
        double rowH = h / data.Count;
        double barH = Math.Clamp(rowH * 0.48, 10, 22);

        for (int i = 0; i < data.Count; i++)
        {
            var item = data[i];
            double cy = i * rowH + rowH / 2.0;

            var ftLbl = new FormattedText(item.Label, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, tf, 12, textBrush, dpi)
            {
                MaxTextWidth = labelW - 6,
                Trimming = TextTrimming.CharacterEllipsis
            };
            dc.DrawText(ftLbl, new Point(0, cy - ftLbl.Height / 2.0));

            double barX = labelW;
            double barY = cy - barH / 2.0;
            dc.DrawRoundedRectangle(trackBrush, null, new Rect(barX, barY, barAreaW, barH), 4, 4);

            double ratio = Math.Clamp(item.Value / maxVal, 0, 1);
            double fillW = barAreaW * ratio;
            if (fillW > 0.5)
            {
                var brush = ParseBrush(item.ColorHex);
                dc.DrawRoundedRectangle(brush, null, new Rect(barX, barY, Math.Max(4, fillW), barH), 4, 4);
            }

            string valStr = string.IsNullOrEmpty(item.DisplayValue) ? item.Value.ToString("F0") : item.DisplayValue;
            var ftVal = new FormattedText(valStr, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, tfBold, 12, subBrush, dpi);
            dc.DrawText(ftVal, new Point(barX + barAreaW + 8, cy - ftVal.Height / 2.0));
        }
    }

    private static void RenderVertical(
        DrawingContext dc, double w, double h, List<ChartDataPoint> data, double maxVal,
        Brush textBrush, Brush subBrush, Brush trackBrush, Typeface tf, Typeface tfBold, double dpi)
    {
        double topPad = 24;
        double bottomPad = 28;
        double chartH = Math.Max(30, h - topPad - bottomPad);
        double slotW = w / data.Count;
        double barW = Math.Clamp(slotW * 0.48, 16, 48);

        // Baseline
        var axisPen = new Pen(trackBrush, 1);
        axisPen.Freeze();
        dc.DrawLine(axisPen, new Point(8, topPad + chartH), new Point(w - 8, topPad + chartH));

        for (int i = 0; i < data.Count; i++)
        {
            var item = data[i];
            double cx = i * slotW + slotW / 2.0;
            double barX = cx - barW / 2.0;

            dc.DrawRoundedRectangle(trackBrush, null, new Rect(barX, topPad, barW, chartH), 4, 4);

            double ratio = Math.Clamp(item.Value / maxVal, 0, 1);
            double fillH = chartH * ratio;
            if (fillH > 0.5)
            {
                var brush = ParseBrush(item.ColorHex);
                dc.DrawRoundedRectangle(brush, null,
                    new Rect(barX, topPad + chartH - fillH, barW, Math.Max(4, fillH)), 4, 4);
            }

            string valStr = string.IsNullOrEmpty(item.DisplayValue) ? item.Value.ToString("F0") : item.DisplayValue;
            var ftVal = new FormattedText(valStr, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, tfBold, 11.5, textBrush, dpi);
            dc.DrawText(ftVal, new Point(cx - ftVal.Width / 2.0, Math.Max(0, topPad + chartH - fillH - ftVal.Height - 4)));

            var ftLbl = new FormattedText(item.Label, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, tf, 11.5, subBrush, dpi)
            {
                MaxTextWidth = slotW - 4,
                TextAlignment = TextAlignment.Center,
                Trimming = TextTrimming.CharacterEllipsis
            };
            dc.DrawText(ftLbl, new Point(cx - ftLbl.Width / 2.0, topPad + chartH + 6));
        }
    }

    private static Brush ParseBrush(string hex)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch
        {
            return new SolidColorBrush(Color.FromRgb(0x0F, 0x6C, 0xBD));
        }
    }
}
