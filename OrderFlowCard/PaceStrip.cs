using System;
using System.Drawing;
using System.Linq;
using OFT.Rendering.Context;

namespace OrderFlowCard;

/// <summary>Draws the pace as columns up and down from a zero line; the part beyond the usual pace has its own colour.</summary>
internal static class PaceStrip
{
    // Three times the usual pace fills the strip, unless a column on show is faster still.
    private const decimal FullAtUsual = 3m;

    private static readonly Color ZeroLine = Color.FromArgb(255, 110, 114, 128);
    private static readonly Color FastBuy = Color.FromArgb(255, 40, 212, 120);
    private static readonly Color FastSell = Color.FromArgb(255, 255, 152, 36);

    public static void Draw(RenderContext context, Rectangle area, PaceView pace, Color buy, Color sell)
    {
        var half = (area.Height - 1) / 2;
        var zero = area.Top + half;
        var full = Math.Max(FullAtUsual * pace.Usual, pace.Columns.Select(Math.Abs).DefaultIfEmpty().Max());
        if (full > 0m)
            for (var i = 0; i < pace.Columns.Length; i++)
            {
                // Counted from the right, so the running column is always at the same place.
                var slot = FlowPace.ColumnsShown - pace.Columns.Length + i;
                var left = area.Left + slot * area.Width / FlowPace.ColumnsShown;
                var right = area.Left + (slot + 1) * area.Width / FlowPace.ColumnsShown;
                Column(left, Math.Max(1, right - left - 1), pace.Columns[i]);
            }
        context.FillRectangle(ZeroLine, new Rectangle(area.Left, zero, area.Width, 1));

        void Column(int left, int width, decimal value)
        {
            var size = Math.Abs(value);
            var usual = pace.Usual > 0m ? Math.Min(size, pace.Usual) : size;
            int whole = (int)Math.Round(size / full * half), low = (int)Math.Round(usual / full * half);
            var up = value > 0m;
            if (low > 0)
                context.FillRectangle(up ? buy : sell, new Rectangle(left, up ? zero - low : zero + 1, width, low));
            if (whole > low)
                context.FillRectangle(up ? FastBuy : FastSell, new Rectangle(left, up ? zero - whole : zero + 1 + low, width, whole - low));
        }
    }
}
