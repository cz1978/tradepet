using TradePet.Core.Localization;
using TradePet.Core.Trading;

namespace TradePet.App.Runtime;

public sealed partial class TradePetRuntime
{
    private MarketWatch _watch = new();
    private bool _watchReady;
    private (MarketPulse Pulse, DateTimeOffset At)? _pendingMarket;

    private Task ResetMarketWatchAsync()
    {
        _watch = new();
        _watchReady = false;
        _pendingMarket = null;
        if (_viewModel.IsMarketNotice) DismissActiveAlert();
        return OnUiAsync(() => _viewModel.SetMarketPulse(null));
    }

    private async Task ObserveMarketAsync(WatchFrame? frame)
    {
        if (!_viewModel.MarketWatchEnabled)
        {
            if (_watchReady || _pendingMarket != null || _viewModel.IsMarketNotice) await ResetMarketWatchAsync();
            return;
        }
        var now = _timeProvider.GetUtcNow();
        var pulse = frame == null ? null : _watch.Observe(frame, now);
        await OnUiAsync(() => _viewModel.SetMarketPulse(pulse));
        if (pulse is null) return;
        if (!_watchReady)
        {
            _watchReady = true;
            AppLog.Write($"Market watch ready (M5, {frame!.Bars.Length} bars).");
        }

        if (pulse.Alert != MarketEvent.None)
            _pendingMarket = (pulse, now);
        if (_pendingMarket is not { } pending) return;
        if (pending.Pulse.Symbol != pulse.Symbol || (now - pending.At).TotalSeconds > MarketWatch.MaxAgeSeconds)
        {
            _pendingMarket = null;
            return;
        }
        if (_petState.Current.ActiveAlertPriority != null) return;
        _pendingMarket = null;

        var trigger = pending.Pulse;
        var reasons = new List<string>();
        if (trigger.Alert.HasFlag(MarketEvent.HighBreak))
            reasons.Add($"{UiText.Get("WatchHigh")} {trigger.AlertHigh:0.#####}");
        if (trigger.Alert.HasFlag(MarketEvent.LowBreak))
            reasons.Add($"{UiText.Get("WatchLow")} {trigger.AlertLow:0.#####}");
        if (trigger.Alert.HasFlag(MarketEvent.Release))
            reasons.Add($"{UiText.Get("WatchRelease")} · {UiText.Get("WatchMomentum")} {trigger.Momentum:+0.###;-0.###;0}");

        var headline = $"{pulse.Symbol} · {UiText.Get("WatchFocus")}";
        var details = $"M5 · {string.Join(" / ", reasons)}\n{UiText.Get("WatchQuote")} {pulse.Price:0.#####} · ATR(14) {pulse.Atr:0.###}";
        await ShowInformationReminderAsync(headline, details, TimeSpan.FromSeconds(12), marketNotice: true);
    }
}
