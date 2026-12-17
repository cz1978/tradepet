using SkiaSharp;
using TradePet.Core.Trading;

namespace TradePet.App.Controls;

// The atlas has unequal gutters. Register each drawing to its ground line instead
// of cutting equal tiles, so the feet stay planted even when the silhouette changes.
internal static partial class MarketSpriteAnimation
{
    private static readonly int[] Top = [12, 328, 632, 944];
    private static readonly int[] Ground = [298, 610, 928, 1244];
    private static readonly int[,] Center =
    {
        { 169, 480, 786, 1102 }, { 171, 483, 788, 1112 },
        { 175, 483, 786, 1105 }, { 165, 467, 778, 1094 }
    };

    public static void Paint(SKCanvas canvas, SKBitmap atlas, int width, int height, MarketPhase phase, long elapsedMs,
        SKBitmap? daily, SKBitmap? active, int firstClip)
    {
        var scale = Math.Min(width / 192f, height / 208f);
        canvas.Save();
        canvas.Translate((width - 192 * scale) / 2, height - 208 * scale);
        canvas.Scale(scale);
        using var brush = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        using var sprite = new SKPaint { FilterQuality = SKFilterQuality.Low };
        var clip = SelectClip(phase, elapsedMs, firstClip);
        var extra = clip.Sheet switch { 1 => daily, 2 => active, _ => null };
        if (extra != null)
        {
            PaintExtra(canvas, extra, brush, sprite, phase, clip.Sheet, clip.Time);
            canvas.Restore();
            return;
        }
        if (clip.Sheet == 0) elapsedMs = clip.Time;

        void Pose(int row, int col, float size, float lift = 0)
        {
            var x = Center[row, col];
            var bottom = Ground[row] + 3;
            var source = new SKRect(x - 136, Top[row], x + 136, bottom);
            var target = new SKRect(96 - 136 * size, 204 - lift - source.Height * size,
                96 + 136 * size, 204 - lift);
            canvas.DrawBitmap(atlas, source, target, sprite);
        }

        switch (phase)
        {
            case MarketPhase.Quiet:
                var sleep = elapsedMs % 4400;
                Pose(0, sleep < 900 ? 0 : sleep < 1260 ? 1 : sleep < 3920 ? 2 : 3, .56f);
                for (var i = 0; i < 2; i++)
                {
                    var t = (elapsedMs + 1000 * i) % 2000 / 2000f;
                    SleepMark(canvas, brush, 138 + t * 28, 72 - t * 58, 8 + t * 9, t);
                }
                break;

            case MarketPhase.Squeeze:
                var ready = elapsedMs % 1850;
                Pose(1, ready < 380 ? 0 : ready < 1050 ? 1 : ready < 1390 ? 2 : 3, .63f);
                var pull = (1 - MathF.Cos(ready * MathF.Tau / 1850)) / 2;
                // Inward chevrons express compression without implying a trade direction.
                foreach (var side in new[] { -1, 1 })
                {
                    var edge = 96 + side * (90 - 12 * pull);
                    Stroke(canvas, brush, new SKColor(194, 158, 255), 5,
                        new(edge, 48), new(edge - 11 * side, 60), new(edge, 72));
                }
                break;

            case MarketPhase.Watching:
                var scan = elapsedMs % 3200;
                var col = scan < 270 ? 0 : scan < 820 ? 1 : scan < 1530 ? 2 : scan < 2380 ? 3 : scan < 2820 ? 2 : 1;
                Pose(2, col, .69f);
                if (col > 0)
                {
                    var lens = col switch { 1 => new SKPoint(47, 76), 2 => new SKPoint(39, 66), _ => new SKPoint(42, 49) };
                    var length = 4 + 10 * MathF.Pow(MathF.Max(0, MathF.Sin(scan * MathF.Tau / 800)), 2);
                    Glint(canvas, brush, lens, length);
                }
                break;

            case MarketPhase.Fading:
                var rest = elapsedMs % 4800;
                Pose(2, rest < 480 ? 2 : rest < 830 ? 1 : 0, .66f);
                if (rest is >= 830 and < 2300)
                {
                    var exhale = (rest - 830) / 1470f;
                    brush.Color = new SKColor(188, 234, 229, (byte)(215 * (1 - exhale)));
                    brush.Style = SKPaintStyle.Fill;
                    for (var i = 0; i < 3; i++)
                        canvas.DrawCircle(52 - 27 * exhale - i * 8, 94 - i * 6 - exhale * 14, 3 + i + 3 * exhale, brush);
                }
                break;

            case MarketPhase.Focus:
                // Two quick calls, then slower reminders while the market remains active.
                var call = elapsedMs < 1600 ? elapsedMs % 800 : (elapsedMs - 1600) % 2300;
                var flight = Math.Clamp((call - 175) / 340f, 0, 1);
                var lift = 4 * flight * (1 - flight);
                var pose = call < 95 ? 0 : call < 200 ? 1 : call < 490 ? 2 : call < 600 ? 0 : 3;
                brush.Style = SKPaintStyle.Fill;
                brush.Color = new SKColor(30, 24, 37, 90);
                canvas.DrawOval(98, 199, 55 - 22 * lift, 6 - 2 * lift, brush);
                Pose(3, pose, .61f, lift * 19);
                if (call is >= 95 and < 490 or >= 600 and < 1100)
                {
                    var y = pose == 2 ? 88 - lift * 19 : 107;
                    var spread = 12 + 8 * MathF.Abs(MathF.Sin(call * MathF.Tau / 410));
                    for (var i = -1; i <= 1; i++)
                        Stroke(canvas, brush, new SKColor(255, 105, 71), 5,
                            new(18, y + i * 9), new(5, y + i * spread));
                }
                if (call < 1300) Exclamation(canvas, brush, 165, 23 + 4 * MathF.Sin(call * MathF.Tau / 460));
                break;
        }
        canvas.Restore();
    }

    private static void Stroke(SKCanvas canvas, SKPaint paint, SKColor color, float thickness, params SKPoint[] points)
    {
        paint.Style = SKPaintStyle.Stroke;
        for (var pass = 0; pass < 2; pass++)
        {
            paint.StrokeWidth = pass == 0 ? thickness + 4 : thickness;
            paint.Color = pass == 0 ? new SKColor(32, 25, 43, color.Alpha) : color;
            for (var i = 1; i < points.Length; i++) canvas.DrawLine(points[i - 1], points[i], paint);
        }
    }

    private static void SleepMark(SKCanvas canvas, SKPaint paint, float x, float y, float size, float t)
    {
        var opacity = (byte)(255 * MathF.Min(1, MathF.Min(t, 1 - t) * 5));
        Stroke(canvas, paint, new SKColor(163, 219, 255, opacity), 4,
            new(x, y), new(x + size, y), new(x, y + size), new(x + size, y + size));
    }

    private static void Glint(SKCanvas canvas, SKPaint paint, SKPoint p, float r)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(255, 246, 194);
        using var star = new SKPath();
        star.MoveTo(p.X, p.Y - r);
        star.LineTo(p.X + 2, p.Y - 2);
        star.LineTo(p.X + r, p.Y);
        star.LineTo(p.X + 2, p.Y + 2);
        star.LineTo(p.X, p.Y + r);
        star.LineTo(p.X - 2, p.Y + 2);
        star.LineTo(p.X - r, p.Y);
        star.LineTo(p.X - 2, p.Y - 2);
        star.Close();
        canvas.DrawPath(star, paint);
    }

    private static void Exclamation(SKCanvas canvas, SKPaint paint, float x, float y)
    {
        var red = new SKColor(255, 98, 68);
        Stroke(canvas, paint, red, 9, new(x + 5, y - 10), new(x + 1, y + 10));
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(32, 25, 43);
        canvas.DrawCircle(x - 1, y + 22, 7, paint);
        paint.Color = red;
        canvas.DrawCircle(x - 1, y + 22, 5, paint);
    }
}
