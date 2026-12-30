using System.Windows;
using System.Windows.Media;
using Optimizer.Native;

namespace Optimizer.App;

public sealed class CpuCoreChart : FrameworkElement
{
    public const int HistorySeconds = 60;

    private readonly System.Windows.Media.Pen _gridPen = CreatePen(System.Windows.Media.Color.FromRgb(0x3A, 0x3A, 0x3A), 1);
    private readonly System.Windows.Media.Pen _linePen = CreatePen(System.Windows.Media.Color.FromRgb(0x3D, 0xC5, 0xD8), 1.4);
    private readonly System.Windows.Media.Pen _smtPen = CreatePen(System.Windows.Media.Color.FromRgb(0x7A, 0x8A, 0x99), 1.4);
    private readonly System.Windows.Media.Brush _cellBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x14, 0x14)));
    private readonly System.Windows.Media.Brush _textBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA0, 0xA0, 0xA0)));
    private readonly Typeface _typeface = new("Segoe UI");
    private byte[] _history = [];
    private bool[] _smt = [];
    private int _processorCount;
    private int _sampleCount;
    private int _writeIndex;
    private bool _tracking;

    public CpuCoreChart()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
    }

    public void SetProcessors(int processorCount, IReadOnlyList<CpuLogicalProcessor> processors)
    {
        _processorCount = Math.Max(processorCount, 0);
        _history = new byte[_processorCount * HistorySeconds];
        _smt = new bool[_processorCount];
        foreach (var processor in processors)
        {
            if (processor.Group == 0 && processor.LogicalProcessorIndex < _processorCount)
            {
                var first = processors
                    .Where(item => item.Group == processor.Group && item.CoreIndex == processor.CoreIndex)
                    .Min(item => item.LogicalProcessorIndex);
                _smt[processor.LogicalProcessorIndex] = processor.LogicalProcessorIndex != first;
            }
        }

        ClearHistory();
    }

    public void SetTracking(bool tracking)
    {
        _tracking = tracking;
        if (!tracking)
        {
            ClearHistory();
        }

        InvalidateVisual();
    }

    public void AddSample(ReadOnlySpan<byte> usagePercent)
    {
        if (_processorCount == 0 || usagePercent.Length < _processorCount)
        {
            return;
        }

        for (var core = 0; core < _processorCount; core++)
        {
            _history[(core * HistorySeconds) + _writeIndex] = usagePercent[core];
        }

        _writeIndex = (_writeIndex + 1) % HistorySeconds;
        if (_sampleCount < HistorySeconds)
        {
            _sampleCount++;
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        if (!_tracking)
        {
            DrawMessage(drawingContext, width, height, "Tracking is off. Start tracking to draw each logical processor.");
            return;
        }

        if (_processorCount == 0)
        {
            DrawMessage(drawingContext, width, height, "Waiting for the first CPU sample.");
            return;
        }

        var columns = _processorCount <= 8 ? 4 : _processorCount <= 16 ? 4 : 6;
        var rows = (int)Math.Ceiling(_processorCount / (double)columns);
        var cellWidth = width / columns;
        var cellHeight = height / rows;

        for (var core = 0; core < _processorCount; core++)
        {
            var column = core % columns;
            var row = core / columns;
            var rect = new Rect((column * cellWidth) + 2, (row * cellHeight) + 2, Math.Max(1, cellWidth - 4), Math.Max(1, cellHeight - 4));
            drawingContext.DrawRectangle(_cellBrush, _gridPen, rect);
            DrawCore(drawingContext, core, rect);
        }
    }

    private void DrawCore(DrawingContext drawingContext, int core, Rect rect)
    {
        var latest = Latest(core);
        var label = new FormattedText(
            $"CPU {core}  {latest}%",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Windows.FlowDirection.LeftToRight,
            _typeface,
            10,
            _textBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(label, new System.Windows.Point(rect.Left + 5, rect.Top + 2));

        var plotTop = rect.Top + 16;
        var plotHeight = Math.Max(1, rect.Bottom - plotTop - 2);
        var midY = plotTop + (plotHeight * 0.5);
        drawingContext.DrawLine(_gridPen, new System.Windows.Point(rect.Left, midY), new System.Windows.Point(rect.Right, midY));

        if (_sampleCount < 2)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var start = (_writeIndex - _sampleCount + HistorySeconds) % HistorySeconds;
            for (var i = 0; i < _sampleCount; i++)
            {
                var sample = _history[(core * HistorySeconds) + ((start + i) % HistorySeconds)];
                var x = rect.Left + (rect.Width * i / Math.Max(1, HistorySeconds - 1));
                var y = plotTop + plotHeight - (plotHeight * sample / 100.0);
                if (i == 0)
                {
                    context.BeginFigure(new System.Windows.Point(x, y), false, false);
                }
                else
                {
                    context.LineTo(new System.Windows.Point(x, y), true, false);
                }
            }
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(null, _smt[core] ? _smtPen : _linePen, geometry);
    }

    private byte Latest(int core)
    {
        if (_sampleCount == 0)
        {
            return 0;
        }

        var index = (_writeIndex - 1 + HistorySeconds) % HistorySeconds;
        return _history[(core * HistorySeconds) + index];
    }

    private void ClearHistory()
    {
        Array.Clear(_history);
        _sampleCount = 0;
        _writeIndex = 0;
    }

    private void DrawMessage(DrawingContext drawingContext, double width, double height, string text)
    {
        var message = new FormattedText(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Windows.FlowDirection.LeftToRight,
            _typeface,
            14,
            _textBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawingContext.DrawText(message, new System.Windows.Point(8, Math.Max(8, (height - message.Height) / 2)));
    }

    private static System.Windows.Media.Pen CreatePen(System.Windows.Media.Color color, double thickness)
    {
        var pen = new System.Windows.Media.Pen(Freeze(new SolidColorBrush(color)), thickness);
        pen.Freeze();
        return pen;
    }

    private static System.Windows.Media.Brush Freeze(System.Windows.Media.Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
