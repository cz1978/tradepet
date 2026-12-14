using System.Collections.Concurrent;
using TradePet.Core.Domain;
using TradePet.Core.Trading;
using TradePet.Core.Localization;

namespace TradePet.App.Runtime;

public sealed partial class TradePetRuntime
{
    private readonly ConcurrentDictionary<string, PendingAlert> _deferredAlerts = new(StringComparer.Ordinal);
    private PendingAlert? _activeAlertContext;
    private Task _snoozedAlertTask = Task.CompletedTask;
    private readonly ConcurrentDictionary<string, PendingAlert> _snoozedAlerts = new(StringComparer.Ordinal);
    private long _floatingLossEpisodeVersion;
    private decimal _floatingLossNotifiedThreshold;
    private decimal _floatingLossAcknowledgedThreshold;
    private bool _floatingLossAlertsMuted;

    private static bool IsFloatingLossAlert(string id) => id.StartsWith("floating-loss:", StringComparison.Ordinal);

    private decimal? FloatingLossThreshold(string id) => IsFloatingLossAlert(id) &&
        int.TryParse(id.Split(':')[^2], out var stage)
            ? _floatingLossPolicy.Levels.FirstOrDefault(level => level.Stage == stage && level.Enabled)?.LossPercentage
            : null;

    private void CancelPendingAlerts(Func<PendingAlert, bool> matches)
    {
        foreach (var entry in _deferredAlerts.Where(entry => matches(entry.Value)).ToArray())
            ((ICollection<KeyValuePair<string, PendingAlert>>)_deferredAlerts).Remove(entry);
        foreach (var entry in _snoozedAlerts.Where(entry => matches(entry.Value)).ToArray())
            ((ICollection<KeyValuePair<string, PendingAlert>>)_snoozedAlerts).Remove(entry);
    }

    private void ResetFloatingLossEpisode()
    {
        _floatingLossEpisodeVersion++;
        _floatingLossNotifiedThreshold = 0m;
        _floatingLossAcknowledgedThreshold = 0m;
        _floatingLossAlertsMuted = false;
        CancelPendingAlerts(pending => IsFloatingLossAlert(pending.Alert.Id));
        if (_activeAlertId is { } id && IsFloatingLossAlert(id)) DismissActiveAlert();
    }

    private async Task NotifyGoalObservationAsync(ImprovementGoal goal, GoalObservation observation,
        BehaviorEvaluation evaluation, TradeRecord trade, DateTimeOffset observedAtUtc)
    {
        if (!goal.NotificationEnabled || observation.Status != GoalObservationStatus.Failed) return;
        var fact = new RuleFact(RuleFactKind.Alert, AlertPriority.Important, 25,
            string.Format(UiText.Get("FunctionalGoalReminder"), goal.Name),
            string.Format(UiText.Get("FunctionalGoalReminderDetail"), trade.Symbol, UiText.Translate(evaluation.Summary),
                evaluation.Threshold));
        var alert = _alertComposer.Compose($"goal:{goal.Id}:{trade.PositionId}", [fact], observedAtUtc);
        if (alert is not null) await ShowAlertAsync(alert, PetSignal.Risk);
    }

    private sealed record PendingAlert(CombinedAlert Alert, PetSignal Signal, LossZoneState? Zone,
        decimal? Price, bool Persist, bool Deduplicate, string? AccountKey, long Generation, DateOnly Date,
        long FloatingLossEpisodeVersion, string? DeliveryKey = null);

    private PendingAlert CaptureAlert(CombinedAlert alert, PetSignal signal, LossZoneState? zone,
        decimal? price, bool persist, bool deduplicate) => new(alert, signal, zone, price, persist,
        deduplicate, _account?.Scope.AccountKey, _accountSessions.Current?.Generation ?? -1, _serverDate,
        _floatingLossEpisodeVersion);

    private bool IsAlertRelevant(PendingAlert pending)
    {
        if (pending.AccountKey != _account?.Scope.AccountKey || pending.Date != _serverDate ||
            pending.Generation != (_accountSessions.Current?.Generation ?? -1) || !_workerConnected || _account is null ||
            _timeProvider.GetUtcNow() - _account.CapturedAtUtc > TimeSpan.FromSeconds(10)) return false;
        if (IsFloatingLossAlert(pending.Alert.Id) &&
            (pending.FloatingLossEpisodeVersion != _floatingLossEpisodeVersion || _positions.Count == 0 ||
             _floatingLossAlertsMuted || FloatingLossThreshold(pending.Alert.Id) is not { } threshold ||
             threshold < _floatingLossNotifiedThreshold || threshold <= _floatingLossAcknowledgedThreshold)) return false;
        if (pending.Alert.Id.StartsWith("goal:", StringComparison.Ordinal))
        {
            var position = _positions.Values.FirstOrDefault(item => pending.Alert.Id.EndsWith($":{item.PositionId}", StringComparison.Ordinal));
            return position is not null && _activeImprovementGoals.Any(goal => goal.NotificationEnabled &&
                pending.Alert.Id.StartsWith($"goal:{goal.Id}:", StringComparison.Ordinal) &&
                AppliesToGoal(goal, goal.Rule ?? BehaviorRuleKind.ReentryCount, _serverDate,
                    position.Symbol));
        }
        if (pending.Alert.Facts.Any(fact => fact.Kind == RuleFactKind.MissingStopLoss))
            return _settings.StopLossReminderEnabled && long.TryParse(pending.Alert.Id.Split(':')[^1], out var positionId) &&
                _positions.Values.Any(position => position.PositionId == positionId && position.StopLoss <= 0m);
        var identity = AlertTradeIdentity.TryExtract(pending.Alert.Id);
        if (identity is not null && long.TryParse(identity, out var tradeId))
            return _positions.Values.Any(position => position.PositionId == tradeId);
        if (pending.Alert.Id.StartsWith("floating-loss:", StringComparison.Ordinal))
            return RefreshPendingAlert(pending) is not null;
        return !pending.Alert.Id.StartsWith("daily:", StringComparison.Ordinal) || RefreshPendingAlert(pending) is not null;
    }

    private async Task DrainDeferredAlertsAsync()
    {
        if (!_workerConnected || _account is null || _timeProvider.GetUtcNow() - _account.CapturedAtUtc > TimeSpan.FromSeconds(10)) return;
        foreach (var pending in _deferredAlerts.Values.OrderByDescending(item => item.Alert.Priority)
                     .ThenBy(item => item.Alert.OccurredAtUtc).ToArray())
        {
            if (!IsAlertRelevant(pending)) { _deferredAlerts.TryRemove(pending.Alert.Id, out _); continue; }
            if (_petState.Current.ActiveAlertPriority is not null) return;
            if (!((ICollection<KeyValuePair<string, PendingAlert>>)_deferredAlerts).Remove(new(pending.Alert.Id, pending))) continue;
            var alert = RefreshPendingAlert(pending);
            if (alert is not null && await ShowAlertAsync(alert, pending.Signal, pending.Zone, pending.Price,
                    pending.Persist, pending.Deduplicate)) return;
        }
    }

    private CombinedAlert? RefreshPendingAlert(PendingAlert pending)
    {
        if (_account is null) return null;
        var now = _timeProvider.GetUtcNow();
        if (pending.Alert.Id.StartsWith("floating-loss:", StringComparison.Ordinal))
        {
            if (!int.TryParse(pending.Alert.Id.Split(':')[^2], out var stage)) return null;
            var level = _floatingLossPolicy.Levels.FirstOrDefault(item => item.Stage == stage && item.Enabled);
            var loss = Math.Max(0m, -_account.FloatingPnl);
            var percentage = _account.Balance > 0m ? loss / _account.Balance * 100m : 0m;
            if (level is null || percentage < level.LossPercentage) return null;
            var fact = new RuleFact(RuleFactKind.Alert, pending.Alert.Priority, 5,
                UiText.Get("FunctionalFloatingReminder"),
                string.Format(UiText.Get("FunctionalFloatingReminderDetail"), loss, _account.Currency, percentage, stage, level.LossPercentage));
            return _alertComposer.Compose(pending.Alert.Id, [fact], now);
        }
        if (pending.Alert.Id.StartsWith("daily:", StringComparison.Ordinal))
        {
            var kinds = pending.Alert.Facts.Select(item => item.Kind).ToHashSet();
            var current = _dailyCalculator.Calculate(_account.Scope.AccountKey, _serverDate, AnalyticsDailyTrades(),
                _positions.Values.ToArray(), EffectiveAlertSettings(), null, _dailyState?.HighWaterPnl,
                CalculateDailyRealizedPnl(), now);
            var level = pending.Alert.Facts.FirstOrDefault(item => item.Kind == RuleFactKind.ProfitGiveback)?.GivebackLevel;
            return _alertComposer.Compose(pending.Alert.Id, current.NewFacts.Where(item =>
                kinds.Contains(item.Kind) && (item.Kind != RuleFactKind.ProfitGiveback ||
                    item.GivebackLevel == level && _dailyState?.GivebackNotifiedLevel == level)), now);
        }
        return pending.Alert;
    }
}
