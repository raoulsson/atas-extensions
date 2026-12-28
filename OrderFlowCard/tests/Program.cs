using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OrderFlowCard;

// Without arguments: the fixed checks. With two Data Feed Connector exports, <1m.csv> <5m.csv>: also adds the
// 1-minute bars up and compares every 5-minute bar with ATAS's own.
var checks = 0;
void Check(bool ok, string what) { checks++; if (!ok) throw new Exception(what); }
var five = TimeSpan.FromMinutes(5);
DateTime T(int minute, double second = 0) => new DateTime(2026, 12, 28, 6, 0, 0, DateTimeKind.Utc).AddMinutes(minute).AddSeconds(second);

var stats = new PeriodStats(five);
stats.Put(0, new(T(3), T(3, 59), 10, -4));
Check(stats.Periods.Count == 1 && stats.Periods[0].Open == T(0), "A period opens on the clock, not at its first bar");
stats.Put(1, new(T(4), T(4, 30), 5, 5));
stats.Put(1, new(T(4), T(4, 59), 20, 9));
Check(stats.Periods[0] is { Volume: 30, Delta: 5 }, "A repeated bar replaces itself");
stats.Put(2, new(T(5), T(5, 20), 40, -7));
stats.Put(2, new(T(5), T(5, 40), 80, -9));
Check(stats.Periods.Count == 2 && stats.Periods[1] is { Volume: 80, Delta: -9 }, "A new period starts from zero");
Check(stats.Periods[0].Volume == 30, "The finished period stays");
Check(stats.Periods[1].VolumePerSecond == 2m, "Volume per second runs to the last trade");
stats.Put(3, new(T(14), T(14), 3, 3));
Check(stats.Periods.Count == 3 && stats.Periods[2].Open == T(10), "Empty periods are not invented");
Check(PeriodStats.Fits(TimeSpan.FromMinutes(1), five) && PeriodStats.Fits(five, five), "1m and 5m charts fit");
Check(!PeriodStats.Fits(TimeSpan.FromMinutes(2), five) && !PeriodStats.Fits(TimeSpan.FromMinutes(15), five)
      && !PeriodStats.Fits(TimeSpan.Zero, five), "2m, 15m and tick charts do not");

// Pace: 10-second window, a column every 2 seconds.
FlowPace Pace() => new(TimeSpan.FromSeconds(10));
var pace = Pace();
pace.Add(T(0, 0), 50);
Check(pace.Read(T(0, 11)).Columns.Length == 0, "No column before a whole window was watched");
pace.Add(T(0, 11), 20);
pace.Add(T(0, 11.5), -5);
Check(pace.Read(T(0, 12)).Columns is [1.5m, 1.5m], "The average is buys minus sells of the last 10 seconds");
Check(pace.Read(T(0, 21.2)).Columns is [.., -0.5m], "A trade leaves the running column after exactly 10 seconds");
Check(pace.Read(T(0, 21.2)).Columns.Length == 6, "Finished columns stay, one every 2 seconds");
Check(pace.Read(T(0, 40)).Columns is [1.5m, 1.5m, 1.5m, 1.5m, 1.5m, 0m, ..] and [.., 0m], "Silence runs the columns down to 0");

pace = Pace();
for (var s = 0; s < 120; s++) pace.Add(T(0, s), s % 40 < 20 ? 3 : -3);
var steady = pace.Read(T(0, 120));
Check(steady.Columns.Length == FlowPace.ColumnsShown, "No more columns than the strip has places");
Check(steady.Usual is > 1m and < 3m, "The usual pace is a size, so buying and selling do not cancel");
for (var s = 120; s < 130; s++) pace.Add(T(0, s), 30);
Check(pace.Read(T(0, 130)).Columns[^1] > 3 * pace.Read(T(0, 130)).Usual, "A burst stands out against the usual pace");
var before = pace.Read(T(0, 142)).Usual;
Check(pace.Read(T(0, 240)).Usual == before, "Silence does not lower the usual pace");
Check(pace.Read(T(60)).Columns.Length == 0, "A long break starts over");
pace.Add(T(60), 1);
pace.Add(T(10), 1);
Check(pace.Read(T(10, 12)).Columns.Length > 0 && pace.Read(T(10, 12)).Columns[^1] == 0m, "A replay set back starts over");
Console.WriteLine($"Passed {checks} checks.");

if (args.Length == 2)
{
    var sums = new PeriodStats(five);
    var bar = 0;
    foreach (var flow in Read(args[0])) sums.Put(bar++, flow);
    var expected = new Dictionary<DateTime, BarFlow>();
    foreach (var flow in Read(args[1])) expected[flow.Open] = flow;
    int compared = 0, mismatches = 0;
    // The first period may be cut by the start of the history, the last one was still trading during the export.
    for (var i = 1; i < sums.Periods.Count - 1; i++)
    {
        var sum = sums.Periods[i];
        if (!expected.TryGetValue(sum.Open, out var own)) continue;
        compared++;
        if (sum.Volume == own.Volume && sum.Delta == own.Delta) continue;
        mismatches++;
        Console.WriteLine($"{sum.Open:yyyy-MM-dd HH:mm}Z volume {sum.Volume} / {own.Volume}, delta {sum.Delta} / {own.Delta}");
    }
    Console.WriteLine($"5m bars compared={compared} mismatches={mismatches}");
}

static IEnumerable<BarFlow> Read(string path)
{
    using var reader = new StreamReader(path);
    var header = reader.ReadLine()!.Split(';');
    int time = Array.IndexOf(header, "DateTime"), volume = Array.IndexOf(header, "Volume"), delta = Array.IndexOf(header, "Delta");
    while (reader.ReadLine() is { } line)
    {
        var cells = line.Split(';');
        var open = DateTime.Parse(cells[time], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        yield return new(open, open, decimal.Parse(cells[volume], CultureInfo.InvariantCulture), decimal.Parse(cells[delta], CultureInfo.InvariantCulture));
    }
}
