using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using GearAOIStudio.Models;
using GearAOIStudio.Services;

namespace GearAOIStudio.Controls;

public partial class AnnotatedImageCanvas : UserControl
{
    private bool _isDragging;
    private Point _lastMouse;
    private bool _needsFit = true;
    private bool _redrawQueued;

    public static readonly DependencyProperty SourceImageProperty = DependencyProperty.Register(
        nameof(SourceImage), typeof(BitmapSource), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(null, OnSourceImageChanged));

    public static readonly DependencyProperty DetectionsProperty = DependencyProperty.Register(
        nameof(Detections), typeof(IEnumerable<DetectionBox>), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(null, OnDetectionsCollectionChanged));

    public static readonly DependencyProperty GroundTruthsProperty = DependencyProperty.Register(
        nameof(GroundTruths), typeof(IEnumerable<GroundTruthBox>), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(null, OnGroundTruthsCollectionChanged));

    public static readonly DependencyProperty ShowBoxesProperty = DependencyProperty.Register(
        nameof(ShowBoxes), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(true, OnOverlayChanged));

    public static readonly DependencyProperty ShowConfidenceProperty = DependencyProperty.Register(
        nameof(ShowConfidence), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(true, OnOverlayChanged));

    public static readonly DependencyProperty ShowCoordinatesProperty = DependencyProperty.Register(
        nameof(ShowCoordinates), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(false, OnOverlayChanged));

    public static readonly DependencyProperty ShowGroundTruthProperty = DependencyProperty.Register(
        nameof(ShowGroundTruth), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(false, OnOverlayChanged));

    public static readonly DependencyProperty SelectedBoxProperty = DependencyProperty.Register(
        nameof(SelectedBox), typeof(DetectionBox), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(null, OnOverlayChanged));

    public static readonly DependencyProperty SelectedGroundTruthProperty = DependencyProperty.Register(
        nameof(SelectedGroundTruth), typeof(GroundTruthBox), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(null, OnOverlayChanged));

    public static readonly DependencyProperty IsAlertActiveProperty = DependencyProperty.Register(
        nameof(IsAlertActive), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(false, OnAlertChanged));

    public static readonly DependencyProperty PreserveViewOnFrameUpdateProperty = DependencyProperty.Register(
        nameof(PreserveViewOnFrameUpdate), typeof(bool), typeof(AnnotatedImageCanvas),
        new PropertyMetadata(false));

    public BitmapSource? SourceImage
    {
        get => (BitmapSource?)GetValue(SourceImageProperty);
        set => SetValue(SourceImageProperty, value);
    }

    public IEnumerable<DetectionBox>? Detections
    {
        get => (IEnumerable<DetectionBox>?)GetValue(DetectionsProperty);
        set => SetValue(DetectionsProperty, value);
    }

    public IEnumerable<GroundTruthBox>? GroundTruths
    {
        get => (IEnumerable<GroundTruthBox>?)GetValue(GroundTruthsProperty);
        set => SetValue(GroundTruthsProperty, value);
    }

    public bool ShowBoxes
    {
        get => (bool)GetValue(ShowBoxesProperty);
        set => SetValue(ShowBoxesProperty, value);
    }

    public bool ShowConfidence
    {
        get => (bool)GetValue(ShowConfidenceProperty);
        set => SetValue(ShowConfidenceProperty, value);
    }

    public bool ShowCoordinates
    {
        get => (bool)GetValue(ShowCoordinatesProperty);
        set => SetValue(ShowCoordinatesProperty, value);
    }

    public bool ShowGroundTruth
    {
        get => (bool)GetValue(ShowGroundTruthProperty);
        set => SetValue(ShowGroundTruthProperty, value);
    }

    public DetectionBox? SelectedBox
    {
        get => (DetectionBox?)GetValue(SelectedBoxProperty);
        set => SetValue(SelectedBoxProperty, value);
    }

    public GroundTruthBox? SelectedGroundTruth
    {
        get => (GroundTruthBox?)GetValue(SelectedGroundTruthProperty);
        set => SetValue(SelectedGroundTruthProperty, value);
    }

    public bool IsAlertActive
    {
        get => (bool)GetValue(IsAlertActiveProperty);
        set => SetValue(IsAlertActiveProperty, value);
    }

    public bool PreserveViewOnFrameUpdate
    {
        get => (bool)GetValue(PreserveViewOnFrameUpdateProperty);
        set => SetValue(PreserveViewOnFrameUpdateProperty, value);
    }

    public AnnotatedImageCanvas()
    {
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    private static void OnDetectionsCollectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnnotatedImageCanvas canvas) return;
        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= canvas.OnCollectionItemsChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += canvas.OnCollectionItemsChanged;
        canvas.QueueRedraw();
    }

    private static void OnGroundTruthsCollectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnnotatedImageCanvas canvas) return;
        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= canvas.OnCollectionItemsChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += canvas.OnCollectionItemsChanged;
        canvas.QueueRedraw();
    }

    private void OnCollectionItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRedraw();

    private void QueueRedraw()
    {
        if (_redrawQueued) return;
        _redrawQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _redrawQueued = false;
            RedrawOverlays();
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private static void OnSourceImageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not AnnotatedImageCanvas canvas) return;
        var prev = e.OldValue as BitmapSource;
        var next = e.NewValue as BitmapSource;

        canvas.MainImage.Source = next;
        canvas.EmptyPlaceholder.Visibility = next == null ? Visibility.Visible : Visibility.Collapsed;

        if (next != null)
        {
            double w = next.PixelWidth;
            double h = next.PixelHeight;
            canvas.MainImage.Width = w;
            canvas.MainImage.Height = h;
            canvas.OverlayCanvas.Width = w;
            canvas.OverlayCanvas.Height = h;
            canvas.ViewportGrid.Width = w;
            canvas.ViewportGrid.Height = h;

            bool sizeChanged = prev == null || prev.PixelWidth != next.PixelWidth || prev.PixelHeight != next.PixelHeight;
            if (!canvas.PreserveViewOnFrameUpdate || sizeChanged || canvas._needsFit)
            {
                canvas.FitToView();
            }
        }
        else
        {
            canvas._needsFit = true;
        }
        canvas.RedrawOverlays();
    }

    private static void OnOverlayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AnnotatedImageCanvas canvas)
            canvas.RedrawOverlays();
    }

    private static void OnAlertChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AnnotatedImageCanvas canvas)
            canvas.NgBorderOverlay.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public void FitToView()
    {
        var img = SourceImage;
        double hostW = ViewportHost.ActualWidth > 4 ? ViewportHost.ActualWidth : ActualWidth;
        double hostH = ViewportHost.ActualHeight > 4 ? ViewportHost.ActualHeight : ActualHeight;

        if (img == null || hostW <= 4 || hostH <= 4)
        {
            _needsFit = true;
            return;
        }

        _needsFit = false;
        double scaleX = (hostW - 16) / img.PixelWidth;
        double scaleY = (hostH - 16) / img.PixelHeight;
        double scale = Math.Max(0.05, Math.Min(scaleX, scaleY));

        ScaleTf.ScaleX = scale;
        ScaleTf.ScaleY = scale;
        TranslateTf.X = (hostW - img.PixelWidth * scale) / 2.0;
        TranslateTf.Y = (hostH - img.PixelHeight * scale) / 2.0;
        ZoomText.Text = $"{scale * 100:F0}%";
        RedrawOverlays();
    }

    private void RedrawOverlays()
    {
        OverlayCanvas.Children.Clear();
        var img = SourceImage;
        if (img == null) return;

        double invScale = ScaleTf.ScaleX > 0.01 ? 1.0 / ScaleTf.ScaleX : 1.0;
        double strokeW = Math.Clamp(2.5 * invScale, 1.5, 20.0);
        double fontSize = Math.Clamp(12.5 * invScale, 11.0, 72.0);

        // Optional GT dashed boxes (for evaluation verification)
        if (ShowGroundTruth && GroundTruths != null)
        {
            var gtBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));
            gtBrush.Freeze();
            var gtSelectedBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00));
            gtSelectedBrush.Freeze();
            foreach (var gt in GroundTruths)
            {
                bool gtSelected = SelectedGroundTruth != null
                    && Math.Abs(SelectedGroundTruth.X1 - gt.X1) < 0.5
                    && Math.Abs(SelectedGroundTruth.Y1 - gt.Y1) < 0.5
                    && Math.Abs(SelectedGroundTruth.X2 - gt.X2) < 0.5
                    && Math.Abs(SelectedGroundTruth.Y2 - gt.Y2) < 0.5;

                if (gtSelected)
                {
                    var selRect = new Rectangle
                    {
                        Width = Math.Max(1, gt.X2 - gt.X1),
                        Height = Math.Max(1, gt.Y2 - gt.Y1),
                        Stroke = gtSelectedBrush,
                        StrokeThickness = strokeW * 1.7,
                        Fill = new SolidColorBrush(Color.FromArgb(45, 0xFF, 0x8C, 0x00))
                    };
                    Canvas.SetLeft(selRect, gt.X1);
                    Canvas.SetTop(selRect, gt.Y1);
                    OverlayCanvas.Children.Add(selRect);
                }

                var rect = new Rectangle
                {
                    Width = Math.Max(1, gt.X2 - gt.X1),
                    Height = Math.Max(1, gt.Y2 - gt.Y1),
                    Stroke = gtBrush,
                    StrokeThickness = strokeW * 0.9,
                    StrokeDashArray = [5, 3]
                };
                Canvas.SetLeft(rect, gt.X1);
                Canvas.SetTop(rect, gt.Y1);
                OverlayCanvas.Children.Add(rect);

                var gtTag = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(220, 0x10, 0x7C, 0x10)),
                    CornerRadius = new CornerRadius(3 * invScale),
                    Padding = new Thickness(5 * invScale, 2 * invScale, 5 * invScale, 2 * invScale),
                    Child = new TextBlock
                    {
                        Text = $"GT: {gt.ClassName}",
                        Foreground = Brushes.White,
                        FontSize = fontSize * 0.85,
                        FontWeight = FontWeights.SemiBold
                    }
                };
                Canvas.SetLeft(gtTag, gt.X1);
                Canvas.SetTop(gtTag, Math.Min(img.PixelHeight - 24 * invScale, gt.Y2 + 2 * invScale));
                OverlayCanvas.Children.Add(gtTag);
            }
        }

        if (!ShowBoxes || Detections == null) return;

        var selectedBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00));
        selectedBrush.Freeze();

        foreach (var box in Detections)
        {
            bool isSelected = SelectedBox != null && SelectedBox.Index == box.Index;
            var color = ImageAnnotationService.GetClassColor(box.ClassName, box.IsWrongPart, box.IsDefect);
            var strokeBrush = new SolidColorBrush(color);
            strokeBrush.Freeze();

            var fillBrush = (box.IsDefect || box.IsWrongPart)
                ? new SolidColorBrush(Color.FromArgb(34, color.R, color.G, color.B))
                : null;
            fillBrush?.Freeze();

            if (isSelected)
            {
                var selRect = new Rectangle
                {
                    Width = Math.Max(1, box.Width),
                    Height = Math.Max(1, box.Height),
                    Stroke = selectedBrush,
                    StrokeThickness = strokeW * 1.8,
                    Fill = new SolidColorBrush(Color.FromArgb(40, 0xFF, 0x8C, 0x00)),
                    RadiusX = 3 * invScale,
                    RadiusY = 3 * invScale
                };
                Canvas.SetLeft(selRect, box.X1);
                Canvas.SetTop(selRect, box.Y1);
                OverlayCanvas.Children.Add(selRect);
            }

            var rect = new Rectangle
            {
                Width = Math.Max(1, box.Width),
                Height = Math.Max(1, box.Height),
                Stroke = strokeBrush,
                StrokeThickness = isSelected ? strokeW * 1.2 : strokeW,
                Fill = fillBrush,
                RadiusX = 3 * invScale,
                RadiusY = 3 * invScale
            };
            Canvas.SetLeft(rect, box.X1);
            Canvas.SetTop(rect, box.Y1);
            OverlayCanvas.Children.Add(rect);

            string tag = box.IsDefect ? " [瑕疵]" : box.IsWrongPart ? " [錯件]" : string.Empty;
            string label = ShowConfidence
                ? $"#{box.Index} {box.ClassName}{tag} {box.Confidence:P1}"
                : $"#{box.Index} {box.ClassName}{tag}";
            if (ShowCoordinates)
                label += $"\n({box.X1:F0}, {box.Y1:F0}, {box.X2:F0}, {box.Y2:F0})";

            var badge = new Border
            {
                Background = strokeBrush,
                CornerRadius = new CornerRadius(4 * invScale),
                Padding = new Thickness(6 * invScale, 2.5 * invScale, 6 * invScale, 2.5 * invScale),
                Child = new TextBlock
                {
                    Text = label,
                    Foreground = Brushes.White,
                    FontSize = fontSize,
                    FontWeight = FontWeights.SemiBold,
                    LineHeight = fontSize * 1.25
                }
            };

            double estimatedH = (ShowCoordinates ? 2.5 : 1.35) * fontSize + 6 * invScale;
            double top = box.Y1 - estimatedH - 2 * invScale;
            if (top < 0) top = box.Y1 + 2 * invScale;

            Canvas.SetLeft(badge, Math.Max(0, box.X1));
            Canvas.SetTop(badge, top);
            OverlayCanvas.Children.Add(badge);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Detections is INotifyCollectionChanged dCol)
        {
            dCol.CollectionChanged -= OnCollectionItemsChanged;
            dCol.CollectionChanged += OnCollectionItemsChanged;
        }
        if (GroundTruths is INotifyCollectionChanged gCol)
        {
            gCol.CollectionChanged -= OnCollectionItemsChanged;
            gCol.CollectionChanged += OnCollectionItemsChanged;
        }
        if (SourceImage != null && (_needsFit || !PreserveViewOnFrameUpdate))
            FitToView();
        else
            RedrawOverlays();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (Detections is INotifyCollectionChanged dCol)
            dCol.CollectionChanged -= OnCollectionItemsChanged;
        if (GroundTruths is INotifyCollectionChanged gCol)
            gCol.CollectionChanged -= OnCollectionItemsChanged;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SourceImage != null && (_needsFit || !PreserveViewOnFrameUpdate))
            FitToView();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (SourceImage == null) return;
        var pos = e.GetPosition(ViewportHost);
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        ApplyZoom(factor, pos);
        e.Handled = true;
    }

    private void ApplyZoom(double factor, Point center)
    {
        double oldScale = ScaleTf.ScaleX;
        double newScale = Math.Clamp(oldScale * factor, 0.05, 8.0);
        double actualFactor = newScale / oldScale;

        TranslateTf.X = center.X - (center.X - TranslateTf.X) * actualFactor;
        TranslateTf.Y = center.Y - (center.Y - TranslateTf.Y) * actualFactor;
        ScaleTf.ScaleX = newScale;
        ScaleTf.ScaleY = newScale;
        ZoomText.Text = $"{newScale * 100:F0}%";
        RedrawOverlays();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SourceImage == null) return;
        _isDragging = true;
        _lastMouse = e.GetPosition(ViewportHost);
        CaptureMouse();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var cur = e.GetPosition(ViewportHost);
        TranslateTf.X += cur.X - _lastMouse.X;
        TranslateTf.Y += cur.Y - _lastMouse.Y;
        _lastMouse = cur;
    }

    private void OnZoomInClick(object sender, RoutedEventArgs e)
        => ApplyZoom(1.25, new Point(ViewportHost.ActualWidth / 2, ViewportHost.ActualHeight / 2));

    private void OnZoomOutClick(object sender, RoutedEventArgs e)
        => ApplyZoom(0.8, new Point(ViewportHost.ActualWidth / 2, ViewportHost.ActualHeight / 2));

    private void OnFitClick(object sender, RoutedEventArgs e) => FitToView();
}
