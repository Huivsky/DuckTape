// DuckTape: осциллограмма уровня для карточек Ленты.
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DuckTape.Ui;

/// <summary>
/// Прокручивающаяся осциллограмма: история реальных пиков, зеркально от средней линии, так звук
/// привыкли видеть в плеерах и редакторах. Новые значения появляются справа, один столбик соответствует 50 мс.
/// <see cref="Threshold"/> рисует пунктир порога (столбики ниже него тусклые), <see cref="Ceiling"/> рисует пунктир
/// потолка громкости (часть столбика выше него тусклая). С <see cref="ThresholdDraggable"/> пунктир порога
/// можно тянуть мышью: контрол только сообщает значение (<see cref="ThresholdDragged"/>), а новый порог ставит владелец.
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    private const double SlotMs = 50;
    private const double GrabDistance = 6;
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
    private Pen _markerPenHot = new(Brushes.Orange, 1.6);
    private double _threshold = double.NaN;
    private double _ceiling = double.NaN;
    private bool _dragging;
    private bool _hot;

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

    /// <summary>Порог в шкале отображения (0..1, см. <see cref="Scale"/>) или NaN, если порога нет.</summary>
    public double Threshold
    {
        get => _threshold;
        set { if (Same(_threshold, value)) return; _threshold = value; InvalidateVisual(); }
    }

    /// <summary>Можно ли тянуть пунктир порога мышью.</summary>
    public bool ThresholdDraggable { get; set; }

    /// <summary>Пользователь тянет пунктир: значение в шкале отображения (0..1) и признак «отпустил».</summary>
    public event Action<double, bool>? ThresholdDragged;

    /// <summary>Потолок громкости в шкале отображения (0..1) или NaN, если потолка нет.</summary>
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
            if (v > _ring[_head]) _ring[_head] = v; // тот же слот, держим максимум
        }
        else
        {
            var slots = Math.Min((int)(elapsed / SlotMs), _ring.Length);
            var prev = _ring[_head];
            for (var i = 1; i <= slots; i++)
            {
                _head = (_head + 1) % _ring.Length;
                // Тишина не размазывает новый звук назад по пропущенным слотам: первый
                // громкий замер после паузы рождается одним столбиком у правого края.
                _ring[_head] = prev <= 0 && v > 0
                    ? (i == slots ? v : 0)
                    : prev + (v - prev) * i / slots; // пропущенные слоты заполняем плавно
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
        var len = _ring.Length;
        for (var i = 0; i < count; i++)
        {
            var idx = (_head - (count - 1 - i) + len) % len;
            var v = _ring[idx];
            // Лёгкое сглаживание по соседям: огибающая читается мягче, одиночные иглы не дёргаются.
            // Крайние столбики не трогаем, чтобы не подмешать устаревшее значение из кольца.
            if (i > 0 && i < count - 1)
            {
                var before = _ring[(idx - 1 + len) % len];
                var after = _ring[(idx + 1) % len];
                v = (before + v * 2 + after) * 0.25;
            }
            var bh = Math.Max(2, v * half * 2);
            var rect = new Rect(x0 + i * period, mid - bh / 2, BarWidth, bh);
            if (hasCeiling && v > _ceiling)
            {
                // то, что выше потолка, срезано приглушением и рисуется тускло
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

        if (hasThreshold) DrawMarker(dc, w, mid, _threshold * half, _hot ? _markerPenHot : _markerPen);
        if (hasCeiling) DrawMarker(dc, w, mid, _ceiling * half, _markerPen);
    }

    private static void DrawMarker(DrawingContext dc, double w, double mid, double offset, Pen pen)
    {
        var top = Math.Round(mid - offset) + 0.5;
        var bottom = Math.Round(mid + offset) - 0.5;
        dc.DrawLine(pen, new Point(0, top), new Point(w, top));
        dc.DrawLine(pen, new Point(0, bottom), new Point(w, bottom));
    }

    // ─── перетаскивание порога: пунктир зеркальный, поэтому тянуть можно за верхнюю или нижнюю линию ───

    private double ValueAt(double y)
    {
        var mid = Math.Round(ActualHeight / 2);
        var half = ActualHeight / 2 - 1;
        return half <= 0 ? 0 : Math.Clamp(Math.Abs(y - mid) / half, 0, 1);
    }

    private bool NearThreshold(double y)
    {
        if (double.IsNaN(_threshold)) return false;
        var mid = Math.Round(ActualHeight / 2);
        var offset = _threshold * (ActualHeight / 2 - 1);
        return Math.Abs(Math.Abs(y - mid) - offset) <= GrabDistance;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!ThresholdDraggable) return;
        var y = e.GetPosition(this).Y;
        if (_dragging) ThresholdDragged?.Invoke(ValueAt(y), false);
        else SetHot(NearThreshold(y));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!ThresholdDraggable || !NearThreshold(e.GetPosition(this).Y)) return;
        _dragging = true;
        CaptureMouse();
        SetHot(true);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        var y = e.GetPosition(this).Y;
        _dragging = false; // до ReleaseMouseCapture, чтобы OnLostMouseCapture не сообщил второй раз
        ReleaseMouseCapture();
        ThresholdDragged?.Invoke(ValueAt(y), true);
        SetHot(NearThreshold(y));
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!_dragging) return;
        _dragging = false;
        if (!double.IsNaN(_threshold)) ThresholdDragged?.Invoke(_threshold, true);
        SetHot(false);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging) SetHot(false);
    }

    private void SetHot(bool hot)
    {
        if (_hot == hot) return;
        _hot = hot;
        Cursor = hot ? Cursors.SizeNS : null;
        InvalidateVisual();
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
        var hot = new Pen(Frozen(new SolidColorBrush(a)), 1.6) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) };
        hot.Freeze();
        _markerPenHot = hot;
    }

    private static Brush CreateFadeMask()
    {
        // Новые столбики рождаются справа: там альфа плавно нарастает, а слева история
        // остаётся полностью непрозрачной.
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0, 0, 0), 0.80));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 0.93));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0x28, 0, 0, 0), 1));
        return Frozen(mask);
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static bool Same(double a, double b) => double.IsNaN(a) ? double.IsNaN(b) : !double.IsNaN(b) && Math.Abs(a - b) < 1e-4;
}
