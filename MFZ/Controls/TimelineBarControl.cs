using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MFZ.Converters;
using MFZ.Helpers;
using MFZ.ViewModels;

namespace MFZ.Controls;

/// <summary>
/// Шкала видеоряда: пропорциональные сегменты роликов в цветах групп,
/// выделенная зона допуска (цель ± допуск), отметка цели и минутная разметка.
/// </summary>
public sealed class TimelineBarControl : FrameworkElement
{
    private const double BarHeight = 36;
    private const double AxisHeight = 20;
    private const double Radius = 6;

    // Цвета — из палитры темы (Themes/Theme.xaml)
    private static readonly Brush BackgroundBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x25, 0x37, 0x45)));
    private static readonly Brush ToleranceBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x48, 0x8F, 0xC9, 0xA8)));
    private static readonly Pen SeparatorPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x11, 0x21, 0x2D)), 2));
    private static readonly Pen TargetPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xCC, 0xD0, 0xCF)), 2));
    private static readonly Pen OverrunPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x9A, 0x9A)), 3));
    private static readonly Pen TickPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x4A, 0x5C, 0x6A)), 1));
    private static readonly Brush MandatoryMarkBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x06, 0x14, 0x1B)));
    private static readonly Brush SegmentTextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x06, 0x14, 0x1B)));
    private static readonly Brush AxisTextBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x9B, 0xA8, 0xAB)));

    private readonly List<(Rect Rect, ITimelineSegment Segment, int Number)> _hitAreas = [];
    private readonly System.Windows.Controls.ToolTip _toolTip = new();
    private INotifyCollectionChanged? _observed;

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IEnumerable), typeof(TimelineBarControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSegmentsChanged));

    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(TimeSpan), typeof(TimelineBarControl),
        new FrameworkPropertyMetadata(TimeSpan.FromMinutes(15), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ToleranceProperty = DependencyProperty.Register(
        nameof(Tolerance), typeof(TimeSpan), typeof(TimelineBarControl),
        new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Меняется вьюмоделью при любом пересчёте — повод перерисовать шкалу.</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(int), typeof(TimelineBarControl),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public TimelineBarControl()
    {
        // Один экземпляр подсказки: её текст меняется на лету при движении мыши по сегментам
        _toolTip.Content = "Шкала видеоряда";
        ToolTip = _toolTip;
        ToolTipService.SetInitialShowDelay(this, 200);
    }

    public IEnumerable? Segments
    {
        get => (IEnumerable?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public TimeSpan Target
    {
        get => (TimeSpan)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public TimeSpan Tolerance
    {
        get => (TimeSpan)GetValue(ToleranceProperty);
        set => SetValue(ToleranceProperty, value);
    }

    public int Version
    {
        get => (int)GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (TimelineBarControl)d;
        if (control._observed is not null)
            control._observed.CollectionChanged -= control.OnCollectionChanged;

        control._observed = e.NewValue as INotifyCollectionChanged;
        if (control._observed is not null)
            control._observed.CollectionChanged += control.OnCollectionChanged;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
        => new(0, BarHeight + AxisHeight);

    protected override void OnRender(DrawingContext dc)
    {
        _hitAreas.Clear();

        var width = ActualWidth;
        if (width <= 2) return;

        var segments = Segments?.OfType<ITimelineSegment>().ToList() ?? [];
        var total = TimeSpan.FromTicks(segments.Sum(s => Math.Max(0, s.Duration.Ticks)));
        var target = Target > TimeSpan.Zero ? Target : TimeSpan.FromMinutes(15);
        var tolerance = Tolerance < TimeSpan.Zero ? TimeSpan.Zero : Tolerance;
        var upper = target + tolerance;
        var lower = target - tolerance;

        // Масштаб: вся шкала чуть длиннее верхней границы или фактической длительности
        var scaleSeconds = Math.Max(upper.TotalSeconds, total.TotalSeconds) * 1.06;
        double X(TimeSpan t) => Math.Clamp(t.TotalSeconds / scaleSeconds * width, 0, width);

        var bar = new Rect(0, 0, width, BarHeight);
        dc.DrawRoundedRectangle(BackgroundBrush, null, bar, Radius, Radius);

        // Всё остальное — внутри скруглённой полосы
        dc.PushClip(new RectangleGeometry(bar, Radius, Radius));

        // Зона допуска
        dc.DrawRectangle(ToleranceBrush, null, new Rect(new Point(X(lower), 0), new Point(X(upper), BarHeight)));

        // Сегменты роликов
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var x = 0.0;
        var number = 0;
        foreach (var segment in segments)
        {
            number++;
            var w = Math.Max(0, segment.Duration.TotalSeconds) / scaleSeconds * width;
            if (w <= 0) continue;

            var rect = new Rect(x, 0, w, BarHeight);
            dc.DrawRectangle(GroupPalette.For(segment.Group), SeparatorPen, rect);
            if (segment.IsMandatory)
                dc.DrawRectangle(MandatoryMarkBrush, null, new Rect(x, BarHeight - 4, w, 4)); // полоса «100% в ряд»

            if (w > 44)
            {
                var label = new FormattedText(
                    segment.Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 12, SegmentTextBrush, dpi)
                {
                    MaxTextWidth = w - 12,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis
                };
                dc.DrawText(label, new Point(x + 6, (BarHeight - label.Height) / 2));
            }

            _hitAreas.Add((rect, segment, number));
            x += w;
        }

        // Перебор — черта по участку сверх верхней границы
        if (total > upper)
            dc.DrawLine(OverrunPen, new Point(X(upper), 1.5), new Point(X(total), 1.5));

        // Цель
        var tx = X(target);
        dc.DrawLine(TargetPen, new Point(tx, 0), new Point(tx, BarHeight));

        dc.Pop();

        // Минутная разметка (шаг 1, 2 или 5 минут — чтобы подписи не налезали)
        var minutes = scaleSeconds / 60;
        var step = minutes <= 20 ? 1 : minutes <= 40 ? 2 : 5;
        for (var m = 0; m <= minutes; m += step)
        {
            var mx = X(TimeSpan.FromMinutes(m));
            dc.DrawLine(TickPen, new Point(mx, BarHeight), new Point(mx, BarHeight + 4));
            var text = new FormattedText(
                m.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, AxisTextBrush, dpi);
            var lx = Math.Clamp(mx - text.Width / 2, 0, Math.Max(0, width - text.Width));
            dc.DrawText(text, new Point(lx, BarHeight + 4));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        var p = e.GetPosition(this);
        foreach (var (rect, segment, number) in _hitAreas)
        {
            if (rect.Contains(p))
            {
                _toolTip.Content = $"{number}. {segment.Title} — {TimeFormat.Duration(segment.Duration)} (группа {segment.Group})"
                          + (segment.IsMandatory ? ", 100% в ряд" : string.Empty);
                return;
            }
        }

        _toolTip.Content = $"Цель {TimeFormat.Duration(Target)} ± {TimeFormat.Duration(Tolerance)}. Зелёная зона — допустимая длительность, светлая линия — цель.";
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
