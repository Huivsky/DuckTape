// DuckTape — осциллограмма уровня для карточек Ленты.
using System;
using System.Windows;
using System.Windows.Media;

namespace DuckTape.Ui;

/// <summary>
/// Прокручивающаяся осциллограмма: история реальных пиков, зеркально от средней линии — так звук
/// привыкли видеть в плеерах и редакторах. Новые значения появляются справа, один столбик — 50 мс.
/// <see cref="Threshold"/> рисует пунктир порога (столбики ниже него тусклые), <see cref="Ceiling"/> — пунктир
/// потолка громкости (часть столбика выше него тусклая).
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    private const double SlotMs = 50;
    private const double BarWidth = 3;
    private const double BarGap = 2;

    private static readonly Brush FadeMask = CreateFadeMask();

    private readonly double[] _ring = new double[240];
    private int _head;
    private DateTime _slotStart = DateTime.MinValue;

    private Color _accent = Color.FromRgb(0xFF, 0xC8, 0x67);
    private Brush _bright = Brushes.Orange;
    private Brush _dim = Brushes.Gray;
    private Brush _line = Brushes.Gray;
    private Pen _markerPen = new(Brushes.Orange, 1);
    private double _threshold = double.NaN;
    private double _ceiling = double.NaN;

    public WaveformView()
    {
        SnapsToDevicePixels = true;
        BuildBrushes();
    }

    /// <summary>Цвет столбиков; тусклые части, средняя линия и пунктир строятся из него же.</summary>
    public Color Accent
    {
        get => _accent;
        set { _accent = value; BuildBrushes(); InvalidateVisual(); }
    }

    /// <summary>Порог в шкале отображения (0..1, см. <see cref="Scale"/>) или NaN — без порога.</summary>
    public double Threshold
    {
        get => _threshold;
        set { if (Same(_threshold, value)) return; _threshold = value; InvalidateVisual(); }
    }

    /// <summary>Потолок громкости в шкале отображения (0..1) или NaN — без потолка.</summary>
    public double Ceiling
    {
        get => _ceiling;
        set { if (Same(_ceiling, value)) return; _ceiling = value; InvalidateVisual(); }
    }

    /// <summary>Линейный пик 0..1 → высота столбика. Корень: тихий голос виден, громкий не упирается в край.</summary>
    public static double Scale(double peak01) => Math.Sqrt(Math.Clamp(peak01, 0, 1));

    /// <summary>
    /// Добавить замер. Время делится на слоты по 50 мс, поэтому скорость прокрутки не зависит
    /// от того, как часто приходят снимки движка (50, 100 или 500 мс).
    /// </summary>
    public void Push(double peak01)
    {
        var v = Scale(peak01);
        var now = DateTime.UtcNow;
        var elapsed = (now - _slotStart).TotalMilliseconds;
        if (elapsed > 2000 || elapsed < 0)
        {
            // первый замер или окно было скрыто: лента начинается заново
            Array.Clear(_ring);
            _head = 0;
            _ring[0] = v;
            _slotStart = now;
        }
        else if (elapsed < SlotMs)
        {
            if (v > _ring[_head]) _ring[_head] = v; // тот же слот — держим максимум
        }
        else
        {
            var slots = Math.Min((int)(elapsed / SlotMs), _ring.Length);
            var prev = _ring[_head];
            for (var i = 1; i <= slots; i++)
            {
                _head = (_head + 1) % _ring.Length;
                _ring[_head] = prev + (v - prev) * i / slots; // пропущенные слоты — плавный переход
            }
            _slotStart = _slotStart.AddMilliseconds(slots * SlotMs);
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // вся площадь ловит подсказку
        var mid = Math.Round(h / 2);
        var half = h / 2 - 1;
        dc.DrawRectangle(_line, null, new Rect(0, mid - 0.5, w, 1));

        const double period = BarWidth + BarGap;
        var count = Math.Min(_ring.Length, (int)((w + BarGap) / period));
        var x0 = w - count * period + BarGap; // прижато к правому краю: самое свежее справа
        var hasThreshold = !double.IsNaN(_threshold);
        var hasCeiling = !double.IsNaN(_ceiling);

        dc.PushOpacityMask(FadeMask);
        for (var i = 0; i < count; i++)
        {
            var v = _ring[(_head - (count - 1 - i) + _ring.Length) % _ring.Length];
            var bh = Math.Max(2, v * half * 2);
            var rect = new Rect(x0 + i * period, mid - bh / 2, BarWidth, bh);
            if (hasCeiling && v > _ceiling)
            {
                // то, что выше потолка, срезано приглушением — рисуется тускло
                dc.DrawRoundedRectangle(_dim, null, rect, 1.5, 1.5);
                var ch = Math.Max(2, _ceiling * half * 2);
                dc.DrawRoundedRectangle(_bright, null, new Rect(rect.X, mid - ch / 2, BarWidth, ch), 1.5, 1.5);
            }
            else
            {
                dc.DrawRoundedRectangle(hasThreshold && v < _threshold ? _dim : _bright, null, rect, 1.5, 1.5);
            }
        }
        dc.Pop();

        if (hasThreshold) DrawMarker(dc, w, mid, _threshold * half);
        if (hasCeiling) DrawMarker(dc, w, mid, _ceiling * half);
    }

    private void DrawMarker(DrawingContext dc, double w, double mid, double offset)
    {
        var top = Math.Round(mid - offset) + 0.5;
        var bottom = Math.Round(mid + offset) - 0.5;
        dc.DrawLine(_markerPen, new Point(0, top), new Point(w, top));
        dc.DrawLine(_markerPen, new Point(0, bottom), new Point(w, bottom));
    }

    private void BuildBrushes()
    {
        var a = _accent;
        var deep = Color.FromRgb((byte)(a.R * 0.62), (byte)(a.G * 0.62), (byte)(a.B * 0.62));
        // как столбики в концепте: тёмные у основания (средняя линия), яркие на концах
        var bright = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        bright.GradientStops.Add(new GradientStop(a, 0));
        bright.GradientStops.Add(new GradientStop(deep, 0.5));
        bright.GradientStops.Add(new GradientStop(a, 1));
        _bright = Frozen(bright);
        _dim = Frozen(new SolidColorBrush(Color.FromArgb(0x55, a.R, a.G, a.B)));
        _line = Frozen(new SolidColorBrush(Color.FromArgb(0x30, a.R, a.G, a.B)));
        var pen = new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xB0, a.R, a.G, a.B))), 1)
        {
            DashStyle = new DashStyle(new double[] { 3, 3 }, 0)
        };
        pen.Freeze();
        _markerPen = pen;
    }

    private static Brush CreateFadeMask()
    {
        // старые столбики у левого края плавно гаснут
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x20, 0, 0, 0), 0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.3));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 1));
        return Frozen(mask);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static bool Same(double a, double b) => double.IsNaN(a) ? double.IsNaN(b) : !double.IsNaN(b) && Math.Abs(a - b) < 1e-4;
}
