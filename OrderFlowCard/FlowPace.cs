using System;
using System.Collections.Generic;

namespace OrderFlowCard;

/// <summary>
/// Delta per second over the last few seconds, oldest first, the running value last. <see cref="Usual"/> is the
/// size this pace normally has, 0 while too little has been seen to say.
/// </summary>
public readonly record struct PaceView(decimal[] Columns, decimal Usual)
{
    public static readonly PaceView Empty = new(Array.Empty<decimal>(), 0m);
}

/// <summary>
/// Measures how fast delta builds up. The window is a time and not a number of trades, because ten trades last
/// a tenth of a second in a rush and seconds in a lull, so an average over them would hide the speed itself.
/// </summary>
public sealed class FlowPace
{
    public const int ColumnsShown = 30;
    private const int StepsPerWindow = 5;
    private const int StepsRemembered = 150;   // 30 windows: 5 minutes for a window of 10 seconds

    private readonly record struct Trade(DateTime Time, decimal Delta);
    private readonly record struct Step(decimal Pace, bool Traded);

    private readonly TimeSpan _window, _step;
    private readonly Queue<Trade> _trades = new();   // the last window
    private readonly List<Step> _steps = new();
    private DateTime? _next;                         // when the next column is due

    public FlowPace(TimeSpan window)
    {
        _window = window;
        _step = window / StepsPerWindow;
    }

    /// <summary>A buy counts up, a sell down; a trade without an aggressor is 0, as in ATAS's own delta.</summary>
    public void Add(DateTime time, decimal delta)
    {
        Advance(time);
        _trades.Enqueue(new Trade(time, delta));
    }

    public PaceView Read(DateTime now)
    {
        Advance(now);
        if (_steps.Count == 0) return PaceView.Empty;
        var past = Math.Min(ColumnsShown - 1, _steps.Count);
        var columns = new decimal[past + 1];
        for (var i = 0; i < past; i++) columns[i] = _steps[_steps.Count - past + i].Pace;
        columns[past] = Measure(now).Pace;
        return new PaceView(columns, Usual());
    }

    private void Advance(DateTime now)
    {
        // A replay set back, or a long silence: what was measured before says nothing about now.
        if (_next is { } due && (now < due - 2 * _window || now > due + StepsRemembered * _step))
        {
            _next = null;
            _trades.Clear();
            _steps.Clear();
        }
        // The first column waits until a whole window has been watched.
        _next ??= new DateTime(now.Ticks - now.Ticks % _step.Ticks, now.Kind) + _step + _window;
        for (; _next <= now; _next += _step)
        {
            _steps.Add(Measure(_next.Value));
            if (_steps.Count > StepsRemembered) _steps.RemoveAt(0);
        }
        while (_trades.Count > 0 && _trades.Peek().Time <= now - _window) _trades.Dequeue();
    }

    private Step Measure(DateTime end)
    {
        var sum = 0m;
        var traded = false;
        foreach (var trade in _trades)
        {
            if (trade.Time <= end - _window || trade.Time > end) continue;
            sum += trade.Delta;
            traded = true;
        }
        return new Step(sum / (decimal)_window.TotalSeconds, traded);
    }

    // Silent windows are left out: after the daily break they would make the first ordinary trades look fast.
    private decimal Usual()
    {
        var sum = 0m;
        var count = 0;
        foreach (var step in _steps)
        {
            if (!step.Traded) continue;
            sum += Math.Abs(step.Pace);
            count++;
        }
        return count >= ColumnsShown ? sum / count : 0m;
    }
}
