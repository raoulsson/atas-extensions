using System;
using System.Collections.Generic;

namespace OrderFlowCard;

/// <summary>One chart bar, reduced to what the card adds up.</summary>
public readonly record struct BarFlow(DateTime Open, DateTime LastTrade, decimal Volume, decimal Delta);

/// <summary>One finished or running period, for example 5 minutes.</summary>
public readonly record struct PeriodFlow(DateTime Open, DateTime LastTrade, decimal Volume, decimal Delta)
{
    /// <summary>As ATAS's Cluster Statistic computes it: from the open to the last trade, not to the clock.</summary>
    public decimal VolumePerSecond
    {
        get
        {
            var seconds = (decimal)(LastTrade - Open).TotalSeconds;
            return seconds > 0m ? Volume / seconds : Volume;
        }
    }
}

/// <summary>Adds chart bars up into periods. The newest bar may be put again and again while it trades.</summary>
public sealed class PeriodStats
{
    private readonly TimeSpan _period;
    private readonly List<PeriodFlow> _periods = new();
    private PeriodFlow? _beforeLastBar;   // the running period without the newest bar
    private int _lastBar = -1;

    public PeriodStats(TimeSpan period) => _period = period;

    public IReadOnlyList<PeriodFlow> Periods => _periods;
    public int LastBar => _lastBar;

    /// <summary>True when bars of this length fill the period exactly.</summary>
    public static bool Fits(TimeSpan bar, TimeSpan period) =>
        bar > TimeSpan.Zero && period.Ticks % bar.Ticks == 0;

    public void Put(int bar, BarFlow flow)
    {
        if (bar < _lastBar || bar > _lastBar + 1)
            throw new ArgumentOutOfRangeException(nameof(bar), $"Bar {bar} after bar {_lastBar}.");
        var open = new DateTime(flow.Open.Ticks - flow.Open.Ticks % _period.Ticks, flow.Open.Kind);
        if (bar > _lastBar)
        {
            var samePeriod = _periods.Count > 0 && _periods[^1].Open == open;
            _beforeLastBar = samePeriod ? _periods[^1] : null;
            if (!samePeriod) _periods.Add(default);
            _lastBar = bar;
        }
        _periods[^1] = _beforeLastBar is { } before
            ? new PeriodFlow(open, flow.LastTrade, before.Volume + flow.Volume, before.Delta + flow.Delta)
            : new PeriodFlow(open, flow.LastTrade, flow.Volume, flow.Delta);
    }
}
