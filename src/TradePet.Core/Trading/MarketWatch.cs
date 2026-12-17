namespace TradePet.Core.Trading;

public readonly record struct WatchBar(long OpenTime, double Open, double High, double Low, double Close);
public sealed record WatchFrame(string Symbol, DateTimeOffset QuotedAt, WatchBar[] Bars);

public enum MarketPhase { Quiet, Squeeze, Watching, Focus, Fading }
[Flags]
public enum MarketEvent { None = 0, HighBreak = 1, LowBreak = 2, Release = 4 }

public sealed record MarketPulse(string Symbol, MarketPhase Phase, double Price, double Upper, double Lower,
    double Atr, double Momentum, bool Compressed, MarketEvent Alert, double AlertHigh, double AlertLow);

// One instance per instrument and account. All calculations use M5 bars, oldest first.
// Only the last bar is provisional. No tick count, volume or price-unit thresholds.
public sealed class MarketWatch
{
    private const int Length = 20, AtrLength = 14;
    public const int MaxAgeSeconds = 30;
    private string? _symbol;
    private long _barTime;
    private DateTimeOffset _quoteTime;
    private bool _compressed;
    private MarketEvent _seen;
    private double _initialHigh, _initialLow, _lastPrice;

    public MarketPulse? Observe(WatchFrame frame, DateTimeOffset now)
    {
        var bars = frame.Bars;
        if ((now - frame.QuotedAt).TotalSeconds is < -5 or > MaxAgeSeconds ||
            string.IsNullOrWhiteSpace(frame.Symbol) || bars.Length is < 40 or > 256 ||
            frame.QuotedAt.ToUnixTimeSeconds() - bars[^1].OpenTime is < 0 or >= 300)
            return null;
        for (var i = 0; i < bars.Length; i++)
        {
            var b = bars[i];
            if (b.OpenTime <= 0 || b.OpenTime % 300 != 0 || (i > 0 && b.OpenTime <= bars[i - 1].OpenTime) ||
                !(b.Low > 0 && b.High < 1e15 && b.Low <= b.Open && b.Open <= b.High &&
                  b.Low <= b.Close && b.Close <= b.High)) return null;
        }

        var current = bars[^1];
        var history = bars.AsSpan(0, bars.Length - 1);
        var (upper, lower) = Channel(history);
        var atr = WilderAtr(history);
        var squeezed = InSqueeze(bars);
        var priorSqueeze = InSqueeze(history);
        var momentum = Momentum(bars);
        var previous = Momentum(history);
        var growing = Math.Abs(momentum) > Math.Abs(previous);
        var live = Breaks(current.High, current.Low, upper, lower);
        var continuous = _symbol == frame.Symbol && frame.QuotedAt >= _quoteTime &&
            (frame.QuotedAt - _quoteTime).TotalSeconds <= MaxAgeSeconds;
        var same = continuous && current.OpenTime == _barTime;
        var rolled = continuous && bars[^2].OpenTime == _barTime;
        var alert = MarketEvent.None;
        var alertHigh = upper;
        var alertLow = lower;

        // A wick can form after the last poll of the preceding candle.
        if (rolled)
        {
            var (oldHigh, oldLow) = Channel(history[..^1]);
            var late = NewBreaks(bars[^2], oldHigh, oldLow);
            if (late.HasFlag(MarketEvent.HighBreak)) alertHigh = oldHigh;
            if (late.HasFlag(MarketEvent.LowBreak)) alertLow = oldLow;
            alert = late;
            if (_compressed && !priorSqueeze && !_seen.HasFlag(MarketEvent.Release))
                alert |= MarketEvent.Release;
        }
        // Start/reconnect with the existing wick as baseline, not as a new crossing.
        if (!same)
        {
            _seen = MarketEvent.None;
            _initialHigh = rolled ? upper : Math.Max(current.High, upper);
            _initialLow = rolled ? lower : Math.Min(current.Low, lower);
            _lastPrice = current.Close;
        }
        if (same) live = NewBreaks(current, upper, lower);
        if ((same ? _compressed : priorSqueeze) && !squeezed) live |= MarketEvent.Release;
        if (same || rolled) alert |= live & ~_seen;
        if (same || rolled) _seen |= live;
        _lastPrice = current.Close;
        _compressed = squeezed;
        _symbol = frame.Symbol;
        _quoteTime = frame.QuotedAt;
        _barTime = current.OpenTime;

        var active = current.Close > upper || current.Close < lower || (priorSqueeze && !squeezed);
        var phase = alert != MarketEvent.None || active ? MarketPhase.Focus
            : atr > 0 && TrueRange(current, bars[^2].Close) > atr ? MarketPhase.Watching
            : squeezed ? (growing ? MarketPhase.Watching : MarketPhase.Squeeze)
            : Math.Abs(momentum) < atr && TrueRange(bars[^2], bars[^3].Close) < atr ? MarketPhase.Quiet
            : growing ? MarketPhase.Watching
            : Math.Abs(momentum) < Math.Abs(previous) ? MarketPhase.Fading : MarketPhase.Quiet;
        return new(frame.Symbol, phase, current.Close, upper, lower, atr, momentum, squeezed, alert, alertHigh, alertLow);
    }

    private static MarketEvent Breaks(double high, double low, double upper, double lower) =>
        (high > upper ? MarketEvent.HighBreak : MarketEvent.None) |
        (low < lower ? MarketEvent.LowBreak : MarketEvent.None);

    private MarketEvent NewBreaks(WatchBar bar, double upper, double lower)
    {
        // A crossing after reconnect still counts even if the old wick was more extreme.
        var extremes = Breaks(bar.High, bar.Low, _initialHigh, _initialLow);
        var crossed = Breaks(bar.Close, bar.Close, upper, lower) & ~Breaks(_lastPrice, _lastPrice, upper, lower);
        return (extremes | crossed) & ~_seen;
    }

    private static (double High, double Low) Channel(ReadOnlySpan<WatchBar> bars)
    {
        var high = double.MinValue;
        var low = double.MaxValue;
        foreach (var b in bars[^Length..])
        {
            high = Math.Max(high, b.High);
            low = Math.Min(low, b.Low);
        }
        return (high, low);
    }

    private static double TrueRange(WatchBar b, double previous) =>
        Math.Max(b.High, previous) - Math.Min(b.Low, previous);

    private static double WilderAtr(ReadOnlySpan<WatchBar> bars)
    {
        var atr = 0d;
        for (var i = 1; i < bars.Length; i++)
        {
            var tr = TrueRange(bars[i], bars[i - 1].Close);
            atr += (tr - atr) / Math.Min(i, AtrLength);
        }
        return atr;
    }

    private static double AverageClose(ReadOnlySpan<WatchBar> bars)
    {
        var sum = 0d;
        foreach (var b in bars[^Length..]) sum += b.Close;
        return sum / Length;
    }

    private static bool InSqueeze(ReadOnlySpan<WatchBar> bars)
    {
        var mean = AverageClose(bars);
        double variance = 0, typical = 0, range = 0;
        for (var i = bars.Length - Length; i < bars.Length; i++)
        {
            var b = bars[i];
            variance += (b.Close - mean) * (b.Close - mean);
            typical += (b.High + b.Low + b.Close) / 3;
            range += TrueRange(b, bars[i - 1].Close);
        }
        // Bollinger (20, 2 population SD) fully inside Keltner (20, 1.5).
        return Math.Abs(mean - typical / Length) + 2 * Math.Sqrt(variance / Length) < 1.5 * range / Length;
    }

    private static double Momentum(ReadOnlySpan<WatchBar> bars)
    {
        // Endpoint of a least-squares line over 20 detrended closes.
        const double midpoint = (Length - 1) / 2d;
        double sum = 0, covariance = 0, variance = 0;
        for (var i = 0; i < Length; i++)
        {
            var window = bars[..(bars.Length - Length + i + 1)];
            var (high, low) = Channel(window);
            var value = window[^1].Close - ((high + low) / 2 + AverageClose(window)) / 2;
            sum += value;
            covariance += (i - midpoint) * value;
            variance += (i - midpoint) * (i - midpoint);
        }
        return sum / Length + midpoint * covariance / variance;
    }
}
