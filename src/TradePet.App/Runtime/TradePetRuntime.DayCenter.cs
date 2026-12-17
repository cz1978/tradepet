using TradePet.App.Views;
using TradePet.Core.Domain;
using TradePet.Core.Localization;
using TradePet.Core.Session;
using TradePet.Core.Trading;

namespace TradePet.App.Runtime;

public sealed partial class TradePetRuntime
{
    private const string BriefingShownKey = "daily-briefing-shown-v1";
    private (string Account, DateOnly Date)? _briefedDay;
    private DayCenterWindow? _dayCenter;
    private decimal _livePnlPeak;

    public Task ShowDayCenterAsync(bool alerts) => WithStateGateAsync(async () =>
    {
        if (_account is null || !_serverDateAuthoritative || !_persistenceAvailable)
        {
            await ShowSpeechAsync(UiText.Get("DayCenter"), UiText.Get("DayWaiting"), TimeSpan.FromSeconds(6));
            return;
        }
        var key = _account.Scope.AccountKey;
        var date = _serverDate;
        try
        {
            var (cards, _) = await BuildBriefingAsync(key, date);
            var deliveries = await _database.LoadAlertDeliveriesAsync(key, date, _cancellation.Token);
            await OnUiAsync(() =>
            {
                if (_dayCenter is null)
                {
                    _dayCenter = new DayCenterWindow(_viewModel);
                    _dayCenter.Closed += (_, _) => _dayCenter = null;
                }
                var window = _dayCenter;
                window.SetBriefing($"****{Math.Abs(_account.Scope.Login % 10000):0000}    ·    {date:yyyy-MM-dd}    ·    {UiText.Get("DayServerTime")}", cards, alerts);
                window.SetAlerts(deliveries, _serverUtcOffsetSeconds);
                UpdateDayMonitor(window);
                window.Show();
                if (window.WindowState == System.Windows.WindowState.Minimized)
                    window.WindowState = System.Windows.WindowState.Normal;
                window.Activate();
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Write($"Day center unavailable: {ex}");
            await ShowSpeechAsync(UiText.Get("DayCenter"), UiText.Get("DayReadError"), TimeSpan.FromSeconds(6));
        }
    });

    private void UpdateDayMonitor(DayCenterWindow window)
    {
        if (!_workerConnected || !_hasInitialDeals || !_viewModel.SupportsTradeHistory ||
            _dailyState is not { } state || state.ServerDate != _serverDate || state.AccountKey != _account?.Scope.AccountKey)
        {
            window.MonitorText.Text = UiText.Get("DayWaiting");
            window.MonitorDetail.Text = "";
            return;
        }
        window.MonitorText.Text = string.Format(UiText.Get("DayMonitor"),
            (state.RealizedPnl + state.FloatingPnl).ToString("+0.##;-0.##;0"), _account.Currency,
            state.HighWaterPnl.ToString("0.##"), _viewModel.GivebackDisplay);
        window.MonitorDetail.Text = string.Format(UiText.Get("DayMonitorDetails"),
            state.RealizedPnl.ToString("+0.##;-0.##;0"), state.FloatingPnl.ToString("+0.##;-0.##;0"),
            state.TradeCount, state.ConsecutiveLosses);
    }

    private async Task TryShowDailyBriefingAsync()
    {
        if (!_viewModel.DailyBriefingEnabled || _viewModel.IsFocusMode || !_persistenceAvailable ||
            _account is null || !_serverDateAuthoritative || _workerSessionPhase != WorkerSessionPhase.Live ||
            _petState.Current.ActiveAlertPriority is not null || _viewModel.IsBubbleVisible) return;
        var key = _account.Scope.AccountKey;
        var date = _serverDate;
        if (_briefedDay == (key, date)) return;
        var scope = $"account:{key}";
        try
        {
            var shown = await _database.LoadSettingAsync<string>(scope, BriefingShownKey, _cancellation.Token);
            if (shown != date.ToString("yyyy-MM-dd"))
            {
                var (_, shortText) = await BuildBriefingAsync(key, date);
                if (_viewModel.IsFocusMode || _viewModel.IsBubbleVisible || _petState.Current.ActiveAlertPriority is not null) return;
                await ShowSpeechAsync(UiText.Get("DayBriefing"), shortText, TimeSpan.FromSeconds(14));
                await _database.SaveSettingAsync(scope, BriefingShownKey, date.ToString("yyyy-MM-dd"), _cancellation.Token);
            }
            _briefedDay = (key, date);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _briefedDay = (key, date);
            AppLog.Write($"Daily briefing failed: {ex}");
        }
    }

    private async Task<(IReadOnlyList<DayCard> Cards, string ShortText)> BuildBriefingAsync(string key, DateOnly date)
    {
        var previous = await _database.LoadPreviousReviewAsync(key, date, _cancellation.Token);
        var (today, recent) = await _database.LoadBriefingAsync(key, date, _cancellation.Token);
        var cards = new List<DayCard>();
        var action = previous?.NextAction.Trim();
        var goals = _activeImprovementGoals.Where(goal => goal.AccountKey == key &&
                goal.Status == ImprovementGoalStatus.Active && goal.StartServerDate <= date &&
                (goal.EndServerDate is null || goal.EndServerDate >= date))
            .Select(goal => goal.Name).Distinct().ToArray();
        var focus = new List<string>();
        if (!string.IsNullOrWhiteSpace(today?.PreMarketPlan)) focus.Add(today.PreMarketPlan.Trim());
        focus.AddRange(goals);
        cards.Add(new(UiText.Get("DayCarry"), string.IsNullOrWhiteSpace(action) ? UiText.Get("DayNoActionYet") : action,
            previous?.ServerDate.ToString("yyyy-MM-dd") ?? ""));
        cards.Add(new(UiText.Get("DayFocus"), focus.Count == 0 ? UiText.Get("DayNoFocus") : string.Join("\n", focus)));
        var limits = string.Format(UiText.Get("DayLimits"), _settings.ResolvedDailyTarget?.ToString("0.##") ?? "—",
            _settings.DailyLoss?.ToString("0.##") ?? "—", _settings.MaximumTrades?.ToString() ?? "—");
        var protection = _settings.GivebackStart is > 0m
            ? string.Format(UiText.Get("DayProtection"), _settings.GivebackStart, GivebackPreferences.FormatLevels(_settings))
            : UiText.Get("DayNoProtection");
        cards.Add(new(UiText.Get("DayBoundaries"), limits + "\n" + protection, _account?.Currency ?? ""));

        var now = _timeProvider.GetUtcNow();
        var offset = TimeSpan.FromSeconds(_serverUtcOffsetSeconds);
        var events = _economicCalendarEvents.Where(item => item.Importance == EconomicEventImportance.High &&
                item.ScheduledAtUtc >= now && ResolveServerDate(item.ScheduledAtUtc) == date && item.ActualValue is null)
            .OrderBy(item => item.ScheduledAtUtc)
            .Select(item => $"{item.ScheduledAtUtc.ToOffset(offset):HH:mm}    {FormatMacroEventName(item)}").ToArray();
        var calendar = !_macroCalendarSnapshotReceived ? UiText.Get("DayCalendarPending") :
            events.Length == 0 ? UiText.Get("DayCalendarEmpty") : string.Join("\n", events);
        cards.Add(new(UiText.Get("DayCalendar"), calendar));
        var patterns = recent.Where(item => !item.EvidenceInsufficient && string.IsNullOrWhiteSpace(item.MissingData) &&
                item.Level is BehaviorRiskLevel.Attention or BehaviorRiskLevel.Critical)
            .GroupBy(item => item.Rule).OrderByDescending(group => group.Count()).Take(3)
            .Select(group => $"{UiText.Translate(FormatBehaviorRule(group.Key))}  × {group.Count()}").ToArray();
        cards.Add(new(UiText.Get("DayPatterns"), patterns.Length == 0 ? UiText.Get("DayNoPatterns") : string.Join("     ", patterns)));
        if (previous is not null && !string.IsNullOrWhiteSpace(previous.PostMarketSummary))
            cards.Add(new(UiText.Get("DayPrevious"), previous.PostMarketSummary, previous.ServerDate.ToString("yyyy-MM-dd")));

        var lead = !string.IsNullOrWhiteSpace(action) ? action : focus.FirstOrDefault() ?? patterns.FirstOrDefault() ?? limits;
        var compact = lead.ReplaceLineEndings(" ");
        if (compact.Length > 56) compact = compact[..55] + "…";
        return (cards, $"{compact}\n{events.FirstOrDefault() ?? calendar}\n{UiText.Get("DayOpenHint")}");
    }

    private void RecordAlertResponse(PendingAlert? pending, AlertResponse response)
    {
        if (pending is not { AccountKey: { } key, DeliveryKey: { } deliveryKey }) return;
        _ = SaveResponseAsync();
        async Task SaveResponseAsync()
        {
            try
            {
                await WithStateGateAsync(async () =>
                {
                    await _database.RecordAlertResponseAsync(key, pending.Date, deliveryKey, response, _cancellation.Token);
                    await RefreshAlertCenterAsync();
                });
            }
            catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
            catch (Exception ex) { AppLog.Write($"Alert response was not saved: {ex}"); }
        }
    }

    private async Task RefreshAlertCenterAsync()
    {
        if (_dayCenter is not { } window || _account is null || !_persistenceAvailable) return;
        try
        {
            var items = await _database.LoadAlertDeliveriesAsync(_account.Scope.AccountKey, _serverDate, _cancellation.Token);
            await OnUiAsync(() => window.SetAlerts(items, _serverUtcOffsetSeconds));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppLog.Write($"Alert list refresh failed: {ex}"); }
    }

    private async Task ShowInformationReminderAsync(string headline, string details, TimeSpan duration, bool marketNotice = false)
    {
        if (_petState.Current.ActiveAlertPriority is not null) return;
        var key = _account?.Scope.AccountKey;
        var date = _serverDate;
        await ShowSpeechAsync(headline, details, duration, marketNotice: marketNotice);
        if (key is null || !_persistenceAvailable || !_serverDateAuthoritative) return;
        var fact = new RuleFact(RuleFactKind.Alert, AlertPriority.Informational, 0, headline, details);
        var alert = new CombinedAlert($"notice:{Guid.NewGuid():N}", fact.Priority, headline, [fact], _timeProvider.GetUtcNow());
        try
        {
            await _database.TryMarkAlertDeliveredAsync(key, date, alert, _cancellation.Token);
            await RefreshAlertCenterAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppLog.Write($"Reminder history unavailable: {ex}"); }
    }
}
