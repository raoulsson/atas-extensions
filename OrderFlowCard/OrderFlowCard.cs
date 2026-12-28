using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Drawing;
using System.Globalization;
using ATAS.Indicators;
using OFT.Rendering.Context;
using OFT.Rendering.Control;
using OFT.Rendering.Tools;

namespace OrderFlowCard;

/// <summary>
/// A small card on the chart with delta, volume and volume per second of the last few 5-minute periods, whatever
/// finer timeframe the chart runs, and how fast delta is building up right now. The look follows the Stream Deck Connector's card. Drag it to move it.
/// </summary>
[DisplayName("Order Flow Card")]
[Category("Custom")]
public sealed class OrderFlowCard : Indicator
{
    // Delta is shaded against the strongest of these periods: 4 hours of 5-minute bars.
    private const int ShadeWindow = 48;

    private static readonly Color PanelFill = Color.FromArgb(255, 16, 18, 24);
    private static readonly Color Border = Color.FromArgb(255, 78, 82, 96);
    private static readonly Color DimText = Color.FromArgb(255, 150, 154, 166);
    private static readonly Color CellFill = Color.FromArgb(255, 38, 41, 51);
    private static readonly Color Sell = Color.FromArgb(255, 224, 20, 36);
    private static readonly Color Buy = Color.FromArgb(255, 36, 88, 232);
    private static readonly RenderStringFormat Centered = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    private static readonly RenderStringFormat LeftAligned = new() { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };

    private readonly object _gate = new();
    private PeriodStats _stats;
    private string _warning = string.Empty;

    private static readonly TimeSpan RedrawEvery = TimeSpan.FromSeconds(1);
    private FlowPace _pace;
    private string _paceInstrument;
    private DateTime _lastTradeTime;
    private long _lastTradeTick;   // Environment.TickCount64 when it arrived

    private RenderFont _title, _body, _value;
    private double _fontScale = -1;

    private Rectangle _panel = Rectangle.Empty;
    private bool _dragging;
    private int _grabX, _grabY;

    private int _periodMinutes = 5, _columns = 4, _opacityPercent = 50, _paceSeconds = 10;
    private bool _showPace = true;
    private double _scale = 1.0;

    public OrderFlowCard() : base(true)
    {
        DenyToChangePanel = true;
        DataSeries[0].IsHidden = true;
        EnableCustomDrawing = true;
        SubscribeToDrawingEvents(DrawingLayouts.Final);
    }

    [Range(1, 60), Display(Name = "Period (minutes)", GroupName = "Card", Order = 0,
        Description = "The period the card adds the chart's bars up to. The chart must be this timeframe or a finer one that divides it.")]
    public int PeriodMinutes { get => _periodMinutes; set { _periodMinutes = Math.Clamp(value, 1, 60); RecalculateValues(); } }

    [Range(1, 12), Display(Name = "Periods shown", GroupName = "Card", Order = 1,
        Description = "The running period is the one on the right.")]
    public int Columns { get => _columns; set { _columns = Math.Clamp(value, 1, 12); RedrawChart(); } }

    // A whole percent: ATAS's settings dialog steps numbers by 1.
    [Range(20, 100), Display(Name = "Opacity (%)", GroupName = "Card", Order = 2,
        Description = "How solid the card's fills are. Text stays solid.")]
    public int OpacityPercent { get => _opacityPercent; set { _opacityPercent = Math.Clamp(value, 20, 100); RedrawChart(); } }

    [Range(0.6, 2.5), Display(Name = "Scale", GroupName = "Card", Order = 3)]
    public double Scale { get => _scale; set { _scale = Math.Clamp(value, 0.6, 2.5); RedrawChart(); } }

    [Display(Name = "Show pace", GroupName = "Pace", Order = 10,
        Description = "Delta per second as columns from a zero line, newest on the right. Blue up and red down is the usual pace of the last minutes; green and orange is what goes beyond it.")]
    public bool ShowPace { get => _showPace; set { _showPace = value; RedrawChart(); } }

    [Range(5, 60), Display(Name = "Average over (seconds)", GroupName = "Pace", Order = 11,
        Description = "Each column is the average of this many seconds. A new one starts every fifth of it.")]
    public int PaceSeconds
    {
        get => _paceSeconds;
        set { lock (_gate) { _paceSeconds = Math.Clamp(value, 5, 60); _pace = null; } RedrawChart(); }
    }

    // Where the card was dragged to; -1 is the default place. Saved with the chart.
    [Browsable(false)] public int CardX { get; set; } = -1;
    [Browsable(false)] public int CardY { get; set; } = -1;

    protected override void OnCalculate(int bar, decimal value)
    {
        lock (_gate)
        {
            if (bar == 0 || _stats is null || bar < _stats.LastBar)
            {
                var period = TimeSpan.FromMinutes(_periodMinutes);
                _stats = new PeriodStats(period);
                _warning = PeriodStats.Fits(ChartPeriod(), period)
                    ? string.Empty : $"needs a time chart that divides {_periodMinutes}m";
            }
            if (_warning.Length > 0) return;
            // From the last known bar on: its final trades may have come with the call for the next bar.
            for (var index = Math.Max(0, _stats.LastBar); index <= bar; index++)
            {
                var candle = GetCandle(index);
                _stats.Put(index, new BarFlow(candle.Time, candle.LastTime, candle.Volume, candle.Delta));
            }
        }
    }

    // The columns have to move on while nothing trades, and then nothing else asks for a redraw.
    protected override void OnInitialize()
    {
        base.OnInitialize();
        SubscribeToTimer(RedrawEvery, RedrawPace);
    }

    protected override void OnDispose()
    {
        UnsubscribeFromTimer(RedrawEvery, RedrawPace);
        base.OnDispose();
    }

    private void RedrawPace() { if (_showPace) RedrawChart(); }

    protected override void OnNewTrade(MarketDataArg trade)
    {
        base.OnNewTrade(trade);
        if (trade is null) return;
        var delta = trade.Direction switch
        {
            TradeDirection.Buy => trade.Volume,
            TradeDirection.Sell => -trade.Volume,
            _ => 0m
        };
        lock (_gate)
        {
            var instrument = InstrumentInfo?.Instrument;
            if (_pace is null || instrument != _paceInstrument)
            {
                _pace = new FlowPace(TimeSpan.FromSeconds(_paceSeconds));
                _paceInstrument = instrument;
            }
            _pace.Add(trade.Time, delta);
            _lastTradeTime = trade.Time;
            _lastTradeTick = Environment.TickCount64;
        }
    }

    // The market's clock, run on from the last trade: this computer's own may differ, and a replay's always does.
    private PaceView ReadPace() => _pace is null
        ? PaceView.Empty
        : _pace.Read(_lastTradeTime.AddMilliseconds(Environment.TickCount64 - _lastTradeTick));

    private TimeSpan ChartPeriod()
    {
        try { return ChartInfo?.GetTimeFrameTypeChartPeriod() ?? TimeSpan.Zero; }
        catch (ArgumentException) { return TimeSpan.Zero; }   // tick, range and volume charts have no period
    }

    protected override void OnRender(RenderContext context, DrawingLayouts layout)
    {
        if (ChartInfo is null) return;
        PeriodFlow[] shown;
        var strongest = 0m;
        string warning;
        PaceView pace;
        lock (_gate)
        {
            warning = _warning;
            pace = ReadPace();
            var periods = _stats?.Periods;
            var count = periods?.Count ?? 0;
            shown = new PeriodFlow[Math.Min(_columns, count)];
            for (var i = 0; i < shown.Length; i++) shown[i] = periods[count - shown.Length + i];
            for (var i = Math.Max(0, count - ShadeWindow); i < count; i++) strongest = Math.Max(strongest, Math.Abs(periods[i].Delta));
        }
        if (shown.Length == 0 && warning.Length == 0) return;
        Draw(context, ChartInfo.PriceChartContainer.Region, $"{InstrumentInfo?.Instrument}  {_periodMinutes}m",
            shown, strongest, pace, warning);
    }

    private void Draw(RenderContext context, Rectangle area, string title, PeriodFlow[] shown, decimal strongest,
        PaceView pace, string warning)
    {
        EnsureFonts();
        int pad = Px(10), gap = Px(3);
        var titleSize = context.MeasureString(title, _title);
        var rowH = context.MeasureString("0", _value).Height + Px(6);
        var labelW = context.MeasureString("Vol/sec", _body).Width + Px(8);
        // Wide enough for the longest usual figure, so the card does not change size with every trade.
        var cellW = context.MeasureString("-88.88K", _value).Width + Px(8);

        var contentW = warning.Length > 0
            ? context.MeasureString(warning, _body).Width
            : labelW + shown.Length * cellW + (shown.Length - 1) * gap;
        var width = Math.Max(contentW, titleSize.Width) + 2 * pad;
        var rows = warning.Length > 0 ? 1 : 3;
        var stripH = _showPace && warning.Length == 0 ? 2 * rowH + gap : 0;
        var height = pad + titleSize.Height + gap + rows * rowH + (rows - 1) * gap + (stripH > 0 ? gap + stripH : 0) + pad;

        var x = CardX < 0 ? area.Left + Px(10) : CardX;
        var y = CardY < 0 ? area.Top + Px(40) : CardY;
        if (area.Width > width) x = Math.Clamp(x, area.Left, area.Right - width);
        if (area.Height > height) y = Math.Clamp(y, area.Top, area.Bottom - height);
        var panel = new Rectangle(x, y, width, height);
        lock (_gate) _panel = panel;

        context.FillRectangle(Fade(PanelFill), panel, Px(6));
        context.DrawRectangle(new RenderPen(Border, 1f), panel, Px(6));
        context.DrawString(title, _title, Color.White, x + pad, y + pad);
        var top = y + pad + titleSize.Height + gap;
        if (warning.Length > 0) { context.DrawString(warning, _body, Color.Orange, x + pad, top); return; }

        Row(0, "Delta", p => p.Delta, true);
        Row(1, "Volume", p => p.Volume, false);
        Row(2, "Vol/sec", p => p.VolumePerSecond, false);
        if (stripH > 0) Pace(top + rows * (rowH + gap));

        void Pace(int stripTop)
        {
            context.DrawString("Pace", _body, DimText, new Rectangle(x + pad, stripTop, labelW, rowH), LeftAligned);
            var now = pace.Columns.Length == 0 ? "..." : pace.Columns[^1].ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture);
            context.DrawString(now, _value, Color.White, new Rectangle(x + pad, stripTop + rowH + gap, labelW, rowH), LeftAligned);
            var strip = new Rectangle(x + pad + labelW, stripTop, shown.Length * cellW + (shown.Length - 1) * gap, stripH);
            context.FillRectangle(Fade(CellFill), strip, Px(3));
            PaceStrip.Draw(context, strip, pace, Buy, Sell);
        }

        void Row(int row, string label, Func<PeriodFlow, decimal> figure, bool signed)
        {
            var rowTop = top + row * (rowH + gap);
            context.DrawString(label, _body, DimText, new Rectangle(x + pad, rowTop, labelW, rowH), LeftAligned);
            for (var i = 0; i < shown.Length; i++)
            {
                var number = figure(shown[i]);
                var cell = new Rectangle(x + pad + labelW + i * (cellW + gap), rowTop, cellW, rowH);
                // Delta keeps its full colour at any opacity setting: the colour is the message.
                context.FillRectangle(signed ? DeltaFill(number, strongest) : Fade(CellFill), cell, Px(3));
                context.DrawString(Short(number), _value, i == shown.Length - 1 ? Color.White : Color.Gainsboro, cell, Centered);
            }
        }
    }

    private static Color DeltaFill(decimal delta, decimal strongest)
    {
        if (delta == 0m || strongest == 0m) return CellFill;
        var share = 0.2 + 0.8 * (double)(Math.Abs(delta) / strongest);
        var full = delta < 0m ? Sell : Buy;
        int Mix(int from, int to) => (int)Math.Round(from + (to - from) * share);
        return Color.FromArgb(255, Mix(PanelFill.R, full.R), Mix(PanelFill.G, full.G), Mix(PanelFill.B, full.B));
    }

    private static string Short(decimal number) => Math.Abs(number) >= 1000m
        ? (number / 1000m).ToString("0.##", CultureInfo.InvariantCulture) + "K"
        : number.ToString("0.##", CultureInfo.InvariantCulture);

    private int Px(double size) => (int)Math.Round(size * _scale);
    private Color Fade(Color color) => Color.FromArgb(color.A * _opacityPercent / 100, color.R, color.G, color.B);

    private void EnsureFonts()
    {
        if (_fontScale == _scale) return;
        _title = new RenderFont("Segoe UI", (float)(10.5 * _scale), FontStyle.Bold);
        _body = new RenderFont("Segoe UI", (float)(9.0 * _scale));
        _value = new RenderFont("Segoe UI", (float)(9.5 * _scale), FontStyle.Bold);
        _fontScale = _scale;
    }

    public override bool ProcessMouseDown(RenderControlMouseEventArgs e)
    {
        Rectangle panel;
        lock (_gate) panel = _panel;
        if (e is null || !Visible || !panel.Contains(e.X, e.Y)) return base.ProcessMouseDown(e);
        _dragging = true;
        _grabX = e.X - panel.Left;
        _grabY = e.Y - panel.Top;
        e.Handled = true;
        return true;
    }

    public override bool ProcessMouseMove(RenderControlMouseEventArgs e)
    {
        if (!_dragging || e is null) return base.ProcessMouseMove(e);
        // Drawing keeps the card inside the chart; below 0 would read as "never moved".
        CardX = Math.Max(0, e.X - _grabX);
        CardY = Math.Max(0, e.Y - _grabY);
        RedrawChart();
        e.Handled = true;
        return true;
    }

    public override bool ProcessMouseUp(RenderControlMouseEventArgs e)
    {
        if (!_dragging) return base.ProcessMouseUp(e);
        _dragging = false;
        if (e is not null) e.Handled = true;
        return true;
    }
}
