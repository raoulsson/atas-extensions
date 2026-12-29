# atas-extensions

Custom indicators for the [ATAS](https://atas.net/) order-flow platform.

## Order Flow Card

`OrderFlowCard/` is an indicator that draws a small card on the chart with **delta**, **volume** and
**volume per second** of the last few 5-minute periods, also when the chart runs a finer timeframe,
and the current **pace** of delta below them.
Drag the card to move it; its place is saved with the chart.

- The figures are the chart's own bars added up, so the chart must be a time chart that divides the
  period: 1m or 5m for the default. Other charts show a notice in the card.
- Volume per second is volume divided by the time from the period's open to its last trade, the
  formula of ATAS's Cluster Statistic.
- Delta is shaded against the strongest of the last 48 periods.
- Pace is delta per second, averaged over the last 10 seconds, as columns from a zero line: buying up,
  selling down. A new column starts every 2 seconds, the strip holds the last minute, and the running
  value is on the right and in figures. Columns that grow are the acceleration.
- Blue and red reach up to the usual pace (the average size over the last 5 minutes); green and
  orange are what goes beyond it. The second colour starts after about a minute of trades.
- Pace needs live trades. After loading the chart it starts empty.

| Setting | Default | Notes |
|---|---|---|
| Period (minutes) | 5 | 1-60 |
| Periods shown | 4 | The running one is on the right. |
| Opacity (%) | 50 | Fills only; text and delta colours stay solid. |
| Scale | 1.0 | 0.6-2.5 |
| Show pace | on | |
| Average over (seconds) | 10 | 5-60. Column step, strip length and the span of "usual" grow with it. |

Build with `dotnet build OrderFlowCard/OrderFlowCard.csproj -c Release` and install
`OrderFlowCard.dll` like the exporter below. The project picks its platform from the OS: classic
ATAS on Windows (`net10.0-windows`, `C:\tools\ATAS Platform`) or ATAS X on macOS (`net10.0`,
`/Applications/ATAS X.app/Contents/MonoBundle`, installed to
`~/Library/Application Support/ATAS/Indicators`); override with `-p:AtasTarget=windows|mac` and
`-p:ATAS_BASE=...`. The macOS build compiled against ATAS X 8.0.17.641 on 2026-12-29 and was
installed there; it has not been seen on an ATAS X chart, and the Windows build has not been run
since the project file gained the second platform. Checks:
`dotnet run --project OrderFlowCard/tests/OrderFlowCard.Tests.csproj`; given a 1m and a 5m export of
the Data Feed Connector it also compares the sums with ATAS's own 5m bars. On MNQH7 (2026-12-28)
12,920 of 12,922 bars were equal. The pace equalled an independent sum
over 516 seconds of recorded MNQ trades. Seen live on a MESH7 chart on 2026-12-28, pace included.

## CSV Exporter (OHLCV)

`CsvExporterOHLCV.cs` is an ATAS custom indicator that exports the bars of the
current chart to a CSV file as `DateTime;Open;High;Low;Close;Volume`. It renders
nothing on the chart — it just adds an **Export Now** toggle to the indicator
settings that acts as a one-shot export button.

### Output format

```
DateTime;Open;High;Low;Close;Volume
2026-07-02 14:57:00;29798.25;29800.00;29762.00;29784.75;9235
2026-07-02 14:58:00;29784.75;29799.00;29773.50;29794.25;6366
```

- **DateTime** is the bar's *open* time, written in **UTC** (`yyyy-MM-dd HH:mm:ss`).
  This deliberately avoids day/month ambiguity — parse it as UTC downstream.
- **Volume** is total contracts traded in the bar (`candle.Volume`).
- With *Include Delta / Ticks* enabled, two extra columns are appended:
  `Ticks` (trade count) and `Delta` (aggressive buy − sell volume).

### Settings

| Setting | Default | Notes |
|---|---|---|
| Export Now | off | Tick to write the file; resets itself afterward. |
| Output Folder | `C:\atas-export` | Created automatically if missing. |
| Delimiter | `;` | |
| Include Delta / Ticks | off | Adds `Ticks` and `Delta` columns. |
| Skip Forming (last) Bar | on | The right-most bar may still be in progress with partial volume. |

## Requirements

- **ATAS Platform** (this project is built against a .NET 10 install; see below).
- **.NET 10 SDK**.
- **Visual Studio 2022+** or Rider.

## Build

The project references ATAS assemblies directly from the install folder. Two
things must match your machine:

1. **`ATAS_BASE`** in `CsvExporterOHLCV.csproj` — point it at your ATAS install
   (default here is `C:\tools\ATAS Platform`, a non-default location).
2. **`TargetFramework`** must match the .NET runtime your ATAS build uses.
   This install runs on **.NET 10**, so the project targets `net10.0-windows`.

   > If ATAS is updated to a different runtime, the build fails with
   > `CS1705: ... uses 'System.Runtime, Version=X' which has a higher version...`.
   > The fix is to change the `net10.0-windows` line to match, nothing more.

Then build:

```bash
dotnet build -c Release
```

The compiled `CsvExporterOHLCV.dll` lands in `bin\Release\net10.0-windows\`.

## Install

Copy the built DLL into the ATAS indicators folder:

```
%APPDATA%\ATAS\Indicators\
```

Restart ATAS, then add **CSV Exporter (OHLCV)** from the indicator catalog under
the **Custom Indicators** category.

## Usage

1. Open the chart / instrument / timeframe you want to export.
2. Add the CSV Exporter indicator.
3. In its settings, tick **Export Now**.
4. The CSV appears in the configured output folder, named
   `<instrument>_<yyyyMMdd_HHmmss>.csv`.

## Data caveat: thin volume on the oldest bars

Volume in the exported file is only as complete as the historical **tick depth**
the data provider serves. On a **live CQG feed**, CQG backfills full intraday
tick/volume history only for a limited window back. The oldest bars in a deep
chart load — the far edge of your lookback — sit beyond that window, so their
volume comes through truncated (single-digit values like `2, 3, 4, 5`) even
though the OHLC looks fine. As you move forward into the range where full tick
history exists, volume becomes accurate.

This is a property of the feed's historical depth, **not** a bug in the exporter
or a sign of demo/simulated data — the exporter faithfully writes whatever ATAS
holds for each bar. Rithmic feeds have the same limitation.

**Practical guidance:** for reliable volume, export only the window you actually
analyze rather than a deep multi-day load, so every bar sits inside the
full-tick zone. (A `StartDate` cutoff filter can be added to the indicator to
enforce this automatically regardless of how much history is loaded.)
