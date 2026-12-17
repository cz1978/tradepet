using TradePet.Core.Domain;
using TradePet.Core.Localization;
using TradePet.Core.Trading;

namespace TradePet.App.ViewModels;

public sealed partial class MainViewModel
{
    private bool _marketWatchEnabled = true;
    private bool _isMarketNotice;
    private MarketPulse? _market;

    public bool MarketWatchEnabled
    {
        get => _marketWatchEnabled;
        set
        {
            if (!SetProperty(ref _marketWatchEnabled, value)) return;
            _market = null;
            RaisePropertyChanged(nameof(MarketBadgeVisible));
            RefreshMarketDisplay();
        }
    }

    public bool IsMarketNotice
    {
        get => _isMarketNotice;
        set
        {
            if (SetProperty(ref _isMarketNotice, value)) RefreshMarketDisplay();
            // A distinct trigger may arrive while the preceding notice is still visible.
            else if (value) RaisePropertyChanged(nameof(IsMarketNotice));
        }
    }

    public void SetMarketPulse(MarketPulse? pulse)
    {
        if (_market == pulse) return;
        var oldPhase = _market?.Phase;
        _market = pulse;
        if (oldPhase != pulse?.Phase) RefreshMarketDisplay();
        else RaisePropertyChanged(nameof(MarketDetails));
    }

    private void RefreshMarketDisplay()
    {
        RaisePropertyChanged(nameof(MarketBadge));
        RaisePropertyChanged(nameof(MarketColor));
        RaisePropertyChanged(nameof(MarketDetails));
        RaiseMarketPoseChanged();
    }

    private void RaiseMarketPoseChanged()
    {
        RaisePropertyChanged(nameof(MarketPose));
        RaisePropertyChanged(nameof(PetActivity));
    }

    private MarketPhase? DisplayPhase => IsMarketNotice && _market != null ? MarketPhase.Focus : _market?.Phase;
    public bool MarketBadgeVisible => MarketWatchEnabled;
    public string MarketBadge => "XAU · " + UiText.Get(DisplayPhase is { } phase ? "Watch" + phase : "WatchWaiting");
    public string MarketColor => DisplayPhase switch
    {
        MarketPhase.Focus => "#FF805C",
        MarketPhase.Watching => "#FFCD66",
        MarketPhase.Squeeze => "#B8A2FF",
        MarketPhase.Quiet or MarketPhase.Fading => "#74D1C6",
        _ => "#8C99AC"
    };

    public MarketPhase? MarketPose => !MarketWatchEnabled || IsFocusMode || !PetIdleAnimationsEnabled ||
        (IsBubbleVisible && !IsMarketNotice) ? null : DisplayPhase;

    private PetActivity? MarketActivity => MarketPose switch
        {
            MarketPhase.Quiet => PetActivity.Idle,
            MarketPhase.Squeeze => PetActivity.Waiting,
            MarketPhase.Watching => PetActivity.Review,
            MarketPhase.Focus => IsMarketNotice ? PetActivity.Jumping : PetActivity.Review,
            MarketPhase.Fading => PetActivity.Waiting,
            _ => null
        };

    public string MarketDetails => !MarketWatchEnabled ? UiText.Get("WatchOff")
        : _market is not { } p ? UiText.Get("WatchUnavailable")
        : $"{p.Symbol} · M5 · {p.Price:0.#####} · {UiText.Get("Watch" + p.Phase)}\n" +
          $"DC(20) {p.Lower:0.#####} – {p.Upper:0.#####} · ATR(14) {p.Atr:0.###}\n" +
          $"TTM {UiText.Get(p.Compressed ? "WatchCompressed" : "WatchOpen")} · {UiText.Get("WatchMomentum")} {p.Momentum:+0.###;-0.###;0}";
}
