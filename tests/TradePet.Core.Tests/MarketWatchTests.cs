using TradePet.Core.Trading;
using Xunit;

namespace TradePet.Core.Tests;

public sealed class MarketWatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 3, TimeSpan.Zero);
    private static WatchFrame Flat() => new("XAUUSD.s", Now, Enumerable.Range(-59, 60)
        .Select(i => new WatchBar(Now.ToUnixTimeSeconds() - 3 + i * 300, 100, 101, 99, 100)).ToArray());

    [Fact]
    public void LiveWickTriggersIndependentlyOfSqueeze_OncePerSide()
    {
        var frame = Flat();
        var watch = new MarketWatch();
        var initial = watch.Observe(frame, Now)!;
        Assert.True(initial.Compressed);
        Assert.Equal(2, initial.Atr);
        Assert.Equal(0, initial.Momentum);
        Assert.Equal(MarketEvent.None, initial.Alert);
        frame.Bars[^1] = frame.Bars[^1] with { High = 101.01 };
        var up = watch.Observe(frame, Now)!;
        Assert.True(up.Compressed);
        Assert.Equal(MarketEvent.HighBreak, up.Alert);
        Assert.Equal(101, up.AlertHigh);
        Assert.Equal(MarketEvent.None, watch.Observe(frame, Now)!.Alert);
        frame.Bars[^1] = frame.Bars[^1] with { Low = 98 };
        Assert.Equal(MarketEvent.LowBreak, watch.Observe(frame, Now)!.Alert);
        Assert.Equal(MarketEvent.None, watch.Observe(frame, Now)!.Alert);
    }

    [Fact]
    public void BreakAfterReconnectCountsEvenWhenPreviousHighWasHigher()
    {
        var frame = Flat();
        var watch = new MarketWatch();
        frame.Bars[^1] = frame.Bars[^1] with { High = 105 };
        Assert.Equal(MarketEvent.None, watch.Observe(frame, Now)!.Alert);
        Assert.Equal(MarketEvent.None, watch.Observe(frame, Now)!.Alert);
        frame.Bars[^1] = frame.Bars[^1] with { Close = 102 };
        Assert.Equal(MarketEvent.HighBreak, watch.Observe(frame, Now)!.Alert);
    }

    [Fact]
    public void ReleaseAndRecompressionCanOccurBeforeClose()
    {
        var frame = Flat();
        var watch = new MarketWatch();
        watch.Observe(frame, Now);
        frame.Bars[^1] = frame.Bars[^1] with { High = 112, Close = 112 };
        var pulse = watch.Observe(frame, Now)!;
        Assert.False(pulse.Compressed);
        Assert.Equal(MarketEvent.Release | MarketEvent.HighBreak, pulse.Alert);
        Assert.True(pulse.Momentum > 0);
        Assert.Equal(2, pulse.Atr);
        frame.Bars[^1] = frame.Bars[^1] with { Close = 100 };
        Assert.True(watch.Observe(frame, Now)!.Compressed);
        frame.Bars[^1] = frame.Bars[^1] with { Close = 112 };
        Assert.Equal(MarketEvent.None, watch.Observe(frame, Now)!.Alert);
    }

    [Fact]
    public void LastWickAtRolloverIsNotLostOrReplayed()
    {
        var frame = Flat() with { QuotedAt = Now.AddSeconds(296) };
        var watch = new MarketWatch();
        watch.Observe(frame, frame.QuotedAt);
        frame.Bars[^1] = frame.Bars[^1] with { Low = 98 };
        var next = frame with { QuotedAt = Now.AddMinutes(5),
            Bars = [..frame.Bars, new(frame.Bars[^1].OpenTime + 300, 100, 100, 100, 100)] };
        var late = watch.Observe(next, next.QuotedAt)!;
        Assert.Equal(MarketEvent.LowBreak, late.Alert);
        Assert.Equal(99, late.AlertLow);
        Assert.Equal(98, late.Lower);
        Assert.Equal(MarketEvent.None, watch.Observe(next, next.QuotedAt)!.Alert);
    }

    [Fact]
    public void FreshBaselineAfterMissingQuotesOrSymbolChange_SkipsOldWicks()
    {
        var watch = new MarketWatch();
        var frame = Flat();
        Assert.Null(watch.Observe(frame with { Bars = frame.Bars[..39] }, Now));
        watch.Observe(frame, Now);
        frame.Bars[^1] = frame.Bars[^1] with { High = 120 };
        Assert.Null(watch.Observe(frame, Now.AddSeconds(31)));
        var resumed = frame with { QuotedAt = Now.AddSeconds(32) };
        Assert.Equal(MarketEvent.None, watch.Observe(resumed, resumed.QuotedAt)!.Alert);
        frame.Bars[^1] = frame.Bars[^1] with { Low = 97 };
        Assert.Equal(MarketEvent.None, watch.Observe(resumed with { Symbol = "EURUSD" }, resumed.QuotedAt)!.Alert);
        frame.Bars[^1] = frame.Bars[^1] with { Low = double.NaN };
        Assert.Null(watch.Observe(resumed, resumed.QuotedAt));
    }

    [Fact]
    public void LinearTrendEndpointAndWilderRangeUseCompletedBaseline()
    {
        var frame = Flat();
        for (int i = 0; i < frame.Bars.Length; i++)
        {
            var price = 100 + i;
            frame.Bars[i] = new(frame.Bars[i].OpenTime, price, price + 1, price - 1, price);
        }
        var pulse = new MarketWatch().Observe(frame, Now)!;
        Assert.False(pulse.Compressed);
        Assert.Equal(9.5, pulse.Momentum, 8);
        Assert.Equal(159, pulse.Upper);
        Assert.Equal(138, pulse.Lower);
        Assert.Equal(2, pulse.Atr);
    }
}
