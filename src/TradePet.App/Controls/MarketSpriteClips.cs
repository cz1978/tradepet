using SkiaSharp;
using TradePet.Core.Trading;

namespace TradePet.App.Controls;

internal static partial class MarketSpriteAnimation
{
    // A phrase visits all three actions before returning to one. On a new alert
    // the first double jump always comes before the bell and the flag.
    private static readonly int[] Sequence = [0, 1, 2, 1, 0, 2];

    internal static (int Sheet, int Time) SelectClip(MarketPhase phase, long milliseconds, int firstClip)
    {
        var duration = phase switch
        {
            MarketPhase.Quiet => 5400,
            MarketPhase.Squeeze => 3700,
            MarketPhase.Watching => 4100,
            MarketPhase.Focus => 3000,
            MarketPhase.Fading => 4400,
            _ => 4000
        };
        var start = phase == MarketPhase.Focus ? 0 : firstClip;
        var sheet = (start + Sequence[milliseconds / duration % Sequence.Length]) % 3;
        return (sheet, (int)(milliseconds % duration));
    }

    private sealed record Strip(int Top, int Bottom, float Scale, int[] Anchors, int[] Columns, int[] Beats)
    {
        public int Frame(int ms)
        {
            var i = 0;
            while (i < Beats.Length && ms >= Beats[i]) i++;
            return Columns[i];
        }
    }

    // Anchors follow the hips or feet, so extended props can swing out past the body.
    private static readonly Strip[] Daily =
    [
        new(8, 268, .63f, [157,429,698,976], [0,1,0,1,2,1,2,3], [620,980,1370,1730,2970,3360,4500]),
        new(278, 558, .69f, [162,432,705,976], [0,1,2,1,2,3,2,1,3], [280,600,1130,1340,1680,2260,2780,3090]),
        new(574, 819, .67f, [156,428,698,971], [0,2,0,2,1,2,0,2,3,1,0], [270,480,680,910,1560,1740,1950,2120,3160,3730]),
        new(826, 1103, .665f, [159,435,696,984], [0,1,2,3,2,1,0,1,2,3,2,1,0], [180,430,620,860,1050,1300,1660,1900,2080,2280,2490,2730]),
        new(1118, 1395, .685f, [164,432,703,978], [0,1,2,1,2,1,3,0], [620,900,1610,1840,2550,2820,3800])
    ];

    private static readonly Strip[] Active =
    [
        new(16, 293, .69f, [163,425,696,970], [0,1,0,1,2,3,0,3], [480,920,1220,1730,3200,4070,4590]),
        new(308, 569, .71f, [154,411,699,964], [0,2,1,2,0,3,2,1,2,1,0,3,0], [300,480,650,880,1120,1600,1940,2110,2290,2470,2850,3300]),
        new(580, 848, .71f, [166,431,704,972], [0,1,2,1,3,2,3,1,0], [300,810,1520,1860,2410,2930,3410,3830]),
        new(854, 1125, .63f, [163,429,686,955], [0,1,3,2,3,1,0,1,3,2,3,1,0], [270,460,650,940,1170,1370,1730,1900,2110,2390,2590,2800]),
        new(1144, 1386, .65f, [158,430,698,959], [0,1,2,3,1,2,3,1,2,3,0], [400,730,1130,1430,1700,2150,2540,2800,3270,3960])
    ];

    private static void PaintExtra(SKCanvas canvas, SKBitmap sheet, SKPaint paint, SKPaint sprite,
        MarketPhase phase, int set, int ms)
    {
        var daily = set == 1;
        var strip = (daily ? Daily : Active)[(int)phase];
        var col = strip.Frame(ms);
        ReadOnlySpan<int> edges = daily ? [0, 285, 547, 838, 1122] : [0, 278, 555, 841, 1122];
        var source = new SKRect(edges[col], strip.Top, edges[col + 1], strip.Bottom);
        var x = 96 + (source.Left - strip.Anchors[col]) * strip.Scale;
        var enter = Math.Clamp(ms / 260f, 0, 1);
        var lift = 6 * 4 * enter * (1 - enter);
        if (phase == MarketPhase.Focus)
        {
            var hop = ms % 750 / 750f;
            lift += 9 * 4 * hop * (1 - hop);
        }
        var floor = 204 - lift;
        var dest = new SKRect(x, floor - source.Height * strip.Scale, x + source.Width * strip.Scale, floor);
        canvas.DrawBitmap(sheet, source, dest, sprite);
        var pulse = .5f + .5f * MathF.Sin(ms * MathF.Tau / 820);
        switch (phase)
        {
            case MarketPhase.Quiet when daily:
                if (col == 2)
                {
                    var t = (ms < 3300 ? ms - 1730 : ms - 3360) / 1240f;
                    var y = 70 - 36 * t;
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = new SKColor(255, 132, 150);
                    using var heart = new SKPath();
                    heart.MoveTo(37, y + 9);
                    heart.CubicTo(12, y - 6, 29, y - 20, 37, y - 9);
                    heart.CubicTo(45, y - 20, 62, y - 6, 37, y + 9);
                    heart.Close();
                    canvas.DrawPath(heart, paint);
                }
                break;
            case MarketPhase.Quiet:
                if (col == 2) Rays(canvas, paint, new SKColor(157, 210, 255), 24, 55, pulse);
                else if (col < 2) SleepMark(canvas, paint, 146, 39 - 14 * pulse, 12, .5f);
                break;
            case MarketPhase.Squeeze:
                var violet = new SKColor(203, 166, 255);
                if (daily && col == 3) Rays(canvas, paint, violet, 20, 92, pulse);
                if (daily && col == 2) Glint(canvas, paint, new(52, 103), 6 + 6 * pulse);
                if (!daily && col == 1)
                    for (var i = 0; i < 3; i++)
                        Stroke(canvas, paint, violet, 3, new(12, 71 + 6 * i), new(38 - i * 4, 71 + 6 * i));
                break;
            case MarketPhase.Watching:
                if (daily && col == 3) Glint(canvas, paint, new(37, 63), 8 + 7 * pulse);
                if (!daily && col != 0)
                {
                    var lens = col switch { 1 => new SKPoint(57, 72), 2 => new SKPoint(32, 103), _ => new SKPoint(42, 82) };
                    Glint(canvas, paint, lens, 5 + 9 * pulse);
                }
                break;
            case MarketPhase.Focus:
                var right = daily || col < 2;
                Exclamation(canvas, paint, right ? 164 : 19, 28 + 6 * pulse);
                if (daily && col is 1 or 3) Rays(canvas, paint, new SKColor(255, 195, 66), 18, 43, pulse);
                break;
            case MarketPhase.Fading when daily:
                if (col is 0 or 3)
                {
                    for (var i = 0; i < 2; i++)
                    {
                        var t = (ms + i * 550) % 1100 / 1100f;
                        var steamX = 76 + 12 * i;
                        var steamY = 109 - t * 15;
                        paint.Color = new SKColor(171, 216, 209, (byte)(190 * (1 - t)));
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeWidth = 3;
                        using var steam = new SKPath();
                        steam.MoveTo(steamX, steamY);
                        steam.CubicTo(steamX - 9, steamY - 7, steamX + 9, steamY - 12, steamX, steamY - 18);
                        canvas.DrawPath(steam, paint);
                    }
                }
                break;
            case MarketPhase.Fading:
                if (col == 2) Rays(canvas, paint, new SKColor(146, 221, 216), 17, 90, pulse);
                break;
        }
    }

    private static void Rays(SKCanvas canvas, SKPaint paint, SKColor color, float x, float y, float pulse)
    {
        for (var i = -1; i <= 1; i++)
            Stroke(canvas, paint, color, 3, new(x + 5, y + i * 8), new(x - 4 - pulse * 6, y + i * 15));
    }
}
