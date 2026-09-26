using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Text;
using ATAS.Indicators;
using OFT.Attributes;
using Utils.Common.Logging;

// Exports the chart's bars as DateTime;O;H;L;C;Volume to a CSV file.
// The indicator draws nothing on the chart. Toggle "Export Now" in the
// indicator settings to write the file.
//
// NOTE ON VERSIONS: method/property names below (GetCandle, CurrentBar,
// InstrumentInfo, LogInfo) are stable across recent ATAS SDKs, but the
// attribute namespaces (OFT.Attributes / DataAnnotations) shift between
// releases. If the project won't compile, the fix is almost always the
// using-directives at the top, not the logic.

[DisplayName("CSV Exporter (OHLCV)")]
[Category("Custom")]
public class CsvExporterOHLCV : Indicator
{
    private bool _export;

    [Display(Name = "Export Now", GroupName = "Export", Order = 10,
        Description = "Tick this to write the CSV. It resets itself after export.")]
    public bool ExportNow
    {
        get => _export;
        set
        {
            _export = value;
            if (value)
            {
                DoExport();
                _export = false; // behave like a one-shot button
            }
        }
    }

    [Display(Name = "Output Folder", GroupName = "Export", Order = 20)]
    public string OutputFolder { get; set; } = @"C:\atas-export";

    [Display(Name = "Delimiter", GroupName = "Export", Order = 30)]
    public string Delimiter { get; set; } = ";";

    [Display(Name = "Include Delta / Ticks", GroupName = "Export", Order = 40,
        Description = "Adds Volume, Ticks and Delta columns instead of just Volume.")]
    public bool IncludeExtras { get; set; } = false;

    [Display(Name = "Skip Forming (last) Bar", GroupName = "Export", Order = 50,
        Description = "The right-most bar may still be in progress with partial volume.")]
    public bool SkipLastBar { get; set; } = true;

    public CsvExporterOHLCV()
        : base(true) // uses OnCalculate; we don't actually plot anything
    {
        DenyToChangePanel = true;
    }

    protected override void OnCalculate(int bar, decimal value)
    {
        // Intentionally empty. This indicator only exports on demand.
    }

    private void DoExport()
    {
        try
        {
            if (CurrentBar <= 0)
            {
                this.LogInfo("CSV export: no bars loaded.");
                return;
            }

            Directory.CreateDirectory(OutputFolder);

            var symbol = InstrumentInfo?.Instrument ?? "instrument";
            foreach (var c in Path.GetInvalidFileNameChars())
                symbol = symbol.Replace(c, '_');

            var file = Path.Combine(
                OutputFolder,
                $"{symbol}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");

            var ci = CultureInfo.InvariantCulture;
            var d = Delimiter;
            var sb = new StringBuilder();

            sb.AppendLine(IncludeExtras
                ? $"DateTime{d}Open{d}High{d}Low{d}Close{d}Volume{d}Ticks{d}Delta"
                : $"DateTime{d}Open{d}High{d}Low{d}Close{d}Volume");

            // CurrentBar is the NUMBER of bars, not the index of the right-most one: GetCandle(CurrentBar)
            // throws ArgumentOutOfRange (verified live in DataFeedConnector, 2026-09-26). So the right-most,
            // possibly still forming bar is CurrentBar - 1. The old `SkipLastBar ? CurrentBar - 1 :
            // CurrentBar` never skipped anything with SkipLastBar on, and read past the end with it off.
            var lastBar = SkipLastBar ? CurrentBar - 2 : CurrentBar - 1;

            for (int i = 0; i <= lastBar; i++)
            {
                var candle = GetCandle(i);

                // candle.Time is the bar's OPEN time, in UTC.
                // Use candle.LastTime if you want the bar close time instead.
                var t = candle.Time.ToString("yyyy-MM-dd HH:mm:ss", ci);

                if (IncludeExtras)
                {
                    sb.AppendLine(string.Join(d,
                        t,
                        candle.Open.ToString(ci),
                        candle.High.ToString(ci),
                        candle.Low.ToString(ci),
                        candle.Close.ToString(ci),
                        candle.Volume.ToString(ci),
                        candle.Ticks.ToString(ci),
                        candle.Delta.ToString(ci)));
                }
                else
                {
                    sb.AppendLine(string.Join(d,
                        t,
                        candle.Open.ToString(ci),
                        candle.High.ToString(ci),
                        candle.Low.ToString(ci),
                        candle.Close.ToString(ci),
                        candle.Volume.ToString(ci)));
                }
            }

            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            this.LogInfo($"CSV export complete: {file} ({lastBar + 1} bars).");
        }
        catch (Exception e)
        {
            this.LogError($"CSV export failed: {e.Message}");
        }
    }
}
