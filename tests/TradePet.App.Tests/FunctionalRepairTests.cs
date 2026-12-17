using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using TradePet.App.Runtime;
using TradePet.App.ViewModels;
using TradePet.Application.Runtime;
using TradePet.Core.Domain;
using TradePet.Core.Pet;
using TradePet.Core.Protocol;
using TradePet.Core.Session;
using TradePet.Core.Trading;
using TradePet.Core.Review;
using TradePet.Infrastructure.Persistence;
using TradePet.Infrastructure.Mt5;
using Xunit;

namespace TradePet.App.Tests;

public sealed class FunctionalRepairTests
{
    [Fact]
    public void MarketPose_TracksAllPhasesWithoutRestartOnPriceChangesAndYieldsToOtherBubbles()
    {
        var vm = new MainViewModel(new Scheduler());
        var changes = 0;
        vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(MainViewModel.MarketPose)) changes++; };
        foreach (var phase in Enum.GetValues<MarketPhase>())
        {
            var pulse = new MarketPulse("XAUUSD.s", phase, 100, 101, 99, 2, 0, false, MarketEvent.None, 101, 99);
            vm.SetMarketPulse(pulse);
            Assert.Equal(phase, vm.MarketPose);
            var before = changes;
            vm.SetMarketPulse(pulse with { Price = 100.1 });
            Assert.Equal(before, changes);
        }
        vm.IsBubbleVisible = true;
        Assert.Null(vm.MarketPose);
        var notices = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsMarketNotice) && vm.IsMarketNotice) notices++;
        };
        vm.IsMarketNotice = true;
        vm.IsMarketNotice = true;
        Assert.Equal(2, notices);
        Assert.Equal(MarketPhase.Focus, vm.MarketPose);
        vm.PetIdleAnimationsEnabled = false;
        Assert.Null(vm.MarketPose);
        vm.PetIdleAnimationsEnabled = true;
        vm.IsFocusMode = true;
        Assert.Null(vm.MarketPose);
        vm.IsFocusMode = false;
        vm.SetMarketPulse(null);
        Assert.Null(vm.MarketPose);
    }

    [Fact]
    public async Task MarketWatch_PreservesRiskAlertAndDeliversFreshBreakAfterAcknowledgement()
    {
        var clock = new Clock { Now = new DateTimeOffset(2026, 12, 17, 8, 0, 2, TimeSpan.Zero) };
        await using var fixture = await Fixture.CreateAsync(clock);
        var bars = Enumerable.Range(-39, 40).Select(i =>
            new WatchBar(clock.Now.ToUnixTimeSeconds() - 2 + i * 300, 100, 101, 99, 100)).ToArray();
        var frame = new WatchFrame("XAUUSD.s", clock.Now, bars);
        await fixture.CallAsync("ObserveMarketAsync", frame);
        var alert = new CombinedAlert("watch-risk", AlertPriority.Critical, "Risk", [], clock.Now);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, false, true);
        bars[^1] = bars[^1] with { Low = 98 };
        await fixture.CallAsync("ObserveMarketAsync", frame);
        Assert.Equal("Risk", fixture.ViewModel.BubbleHeadline);
        Assert.Equal(PetActivity.Failed, fixture.ViewModel.PetActivity);
        Assert.Null(fixture.ViewModel.MarketPose);
        fixture.Call("AcknowledgeAlert");
        await fixture.CallAsync("ObserveMarketAsync", frame);
        Assert.True(fixture.ViewModel.IsMarketNotice);
        Assert.Contains("99", fixture.ViewModel.BubbleDetails);
    }

    [Fact]
    public async Task MarketWatch_FlatAccountShowsIntrabarAlertAndDisconnectClearsIt()
    {
        var clock = new Clock { Now = new DateTimeOffset(2026, 12, 17, 8, 0, 2, TimeSpan.Zero) };
        await using var fixture = await Fixture.CreateAsync(clock);
        var bars = Enumerable.Range(-59, 60).Select(i =>
            new WatchBar(clock.Now.ToUnixTimeSeconds() - 2 + i * 300, 100, 101, 99, 100)).ToArray();
        var batch = new Mt5SnapshotBatch(fixture.Account, [], [], 0, [],
            MarketWatch: new WatchFrame("XAUUSD.s", clock.Now, bars));
        await fixture.CallAsync("HandleSnapshotAsync", batch);
        Assert.Equal(PetActivity.Waiting, fixture.ViewModel.PetActivity);
        Assert.Contains("XAUUSD.s", fixture.ViewModel.MarketDetails);
        Assert.False(fixture.ViewModel.IsMarketNotice);
        bars[^1] = bars[^1] with { High = 102, Close = 102 };
        await fixture.CallAsync("HandleSnapshotAsync", batch);
        var version = fixture.Get<long>("_alertVersion");
        Assert.True(fixture.ViewModel.IsMarketNotice);
        Assert.Equal(PetActivity.Jumping, fixture.ViewModel.PetActivity);
        Assert.Contains("101", fixture.ViewModel.BubbleDetails);
        Assert.Contains("XAUUSD.s", fixture.ViewModel.BubbleHeadline);
        await fixture.CallAsync("HandleSnapshotAsync", batch);
        Assert.Equal(version, fixture.Get<long>("_alertVersion"));
        await fixture.ConnectAsync(false);
        Assert.False(fixture.ViewModel.IsMarketNotice);
        Assert.DoesNotContain("XAUUSD.s", fixture.ViewModel.MarketDetails);
        await fixture.ConnectAsync(true);
        await fixture.CallAsync("HandleSnapshotAsync", batch);
        Assert.False(fixture.ViewModel.IsMarketNotice);
        fixture.ViewModel.MarketWatchEnabled = false;
        bars[^1] = bars[^1] with { Low = 98 };
        await fixture.CallAsync("HandleSnapshotAsync", batch);
        Assert.False(fixture.ViewModel.IsMarketNotice);
        Assert.False(fixture.ViewModel.MarketBadgeVisible);
    }

    [Fact]
    public async Task Briefing_UsesLastCompletedReviewAcrossWeekendAndPersistsOncePerServerDay()
    {
        var clock = new Clock { Now = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero) };
        await using var fixture = await Fixture.CreateAsync(clock);
        var key = fixture.Account.Scope.AccountKey;
        var date = fixture.Get<ServerClock>("_serverClock").ServerDate;
        var friday = new DailyJournal(key, date.AddDays(-3), "", "", "Summary", "", "", "Friday focus",
            ReviewCompletionStatus.Reviewed, 0, "v1", clock.Now, clock.Now);
        Assert.True((await fixture.Database.SaveDailyJournalAsync(friday, 0)).IsSaved);
        await fixture.Database.SaveDailyJournalAsync(friday with { ServerDate = date.AddDays(-1),
            Status = ReviewCompletionStatus.Draft, NextAction = "draft" }, 0);
        await fixture.Database.SaveDailyJournalAsync(friday with { ServerDate = date, NextAction = "today" }, 0);
        Assert.Null(await fixture.Database.LoadPreviousReviewAsync("other", date));
        fixture.ViewModel.IsFocusMode = true;
        await fixture.CallAsync("TryShowDailyBriefingAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        fixture.ViewModel.IsFocusMode = false;
        await fixture.CallAsync("TryShowDailyBriefingAsync");
        Assert.Contains("Friday focus", fixture.ViewModel.BubbleDetails);
        await fixture.ExpireBubbleAsync(fixture.Get<long>("_alertVersion"));
        fixture.Set("_briefedDay", null!);
        await fixture.CallAsync("TryShowDailyBriefingAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task AlertHistory_RecordsActionsPerDeliveryAndIsolatesAccountsAndDates()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        var key = fixture.Account.Scope.AccountKey;
        var date = fixture.Get<ServerClock>("_serverClock").ServerDate;
        await fixture.EvaluateFloatingLossAsync(-150m);
        fixture.Call("SnoozeAlert");
        await fixture.Scheduler.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Call("AcknowledgeAlert");
        var history = await fixture.Database.LoadAlertDeliveriesAsync(key, date);
        Assert.Equal(2, history.Count);
        Assert.Equal(AlertResponse.Acknowledged, history[0].Response);
        Assert.Equal(AlertResponse.Snoozed, history[1].Response);
        Assert.Empty(await fixture.Database.LoadAlertDeliveriesAsync(key, date.AddDays(1)));
        Assert.Empty(await fixture.Database.LoadAlertDeliveriesAsync("other", date));
        await fixture.EvaluateFloatingLossAsync(-250m);
        fixture.Call("MuteCurrentTradeAlert");
        Assert.Equal(AlertResponse.Muted, (await fixture.Database.LoadAlertDeliveriesAsync(key, date))[0].Response);
    }

    [Fact]
    public async Task Giveback_SnoozedHigherLevelCannotReturnAsLowerLevel()
    {
        await using var fixture = await Fixture.CreateAsync();
        var date = fixture.Get<ServerClock>("_serverClock").ServerDate;
        var key = fixture.Account.Scope.AccountKey;
        var plan = DailyPlanSettings.BalancedDefault with { GivebackStartAmount = 100m, GivebackValue = 20m, GivebackSecondValue = 50m };
        fixture.Set("_settings", plan);
        var result = new TradePet.Core.Trading.DailyStateCalculator().Calculate(key, date, [], [], plan, null, 100m, 40m);
        fixture.Set("_dailyState", result.State);
        var alert = new CombinedAlert("daily:test", AlertPriority.Important, "Giveback", result.NewFacts, DateTimeOffset.UtcNow);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, true, true);
        fixture.Call("SnoozeAlert");
        fixture.Get<Dictionary<long, PositionSnapshot>>("_positions")[42] = fixture.Position(42) with { Profit = 70m };
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        Assert.Single(await fixture.Database.LoadAlertDeliveriesAsync(key, date));
    }

    [Fact]
    public async Task Persistence_CheckpointsMarketDataButImmediatelySavesPositionChanges()
    {
        var clock = new Clock();
        await using var fixture = await Fixture.CreateAsync(clock);
        var at = clock.GetUtcNow();
        var first = fixture.Position(201) with { OpenedAtUtc = at, CapturedAtUtc = at };
        var second = fixture.Position(202) with { OpenedAtUtc = at, CapturedAtUtc = at };
        await fixture.SnapshotAtAsync(at, first, second);
        var saved = await fixture.QueryAsync("SELECT payload_json FROM positions WHERE ticket=201");
        clock.Now = at.AddSeconds(1);
        first = first with { Profit = -1m, CapturedAtUtc = clock.Now };
        await fixture.SnapshotAtAsync(clock.Now, first, second);
        Assert.Equal(-1m, fixture.Get<Dictionary<long, PositionSnapshot>>("_positions")[201].Profit);
        Assert.Equal(saved, await fixture.QueryAsync("SELECT payload_json FROM positions WHERE ticket=201"));
        clock.Now = at.AddSeconds(5);
        await fixture.SnapshotAtAsync(clock.Now, first, second);
        var checkpoint = await fixture.QueryAsync("SELECT payload_json FROM positions WHERE ticket=201");
        Assert.NotEqual(saved, checkpoint);
        var dailyCheckpoint = fixture.Get<DateTimeOffset>("_lastDailyStatePersistedAtUtc");
        clock.Now = at.AddSeconds(10);
        await fixture.SnapshotAtAsync(clock.Now, first with { CapturedAtUtc = clock.Now }, second);
        Assert.Equal(checkpoint, await fixture.QueryAsync("SELECT payload_json FROM positions WHERE ticket=201"));
        Assert.Equal(dailyCheckpoint, fixture.Get<DateTimeOffset>("_lastDailyStatePersistedAtUtc"));
        Assert.Equal(8L, await fixture.QueryAsync("SELECT COUNT(*) FROM position_pnl_samples"));
        clock.Now = at.AddMilliseconds(10250);
        await fixture.SnapshotAtAsync(clock.Now, first with { Volume = 0.05m }, second);
        Assert.NotEqual(checkpoint, await fixture.QueryAsync("SELECT payload_json FROM positions WHERE ticket=201"));
        clock.Now = at.AddMilliseconds(10500);
        await fixture.SnapshotAtAsync(clock.Now, second);
        Assert.Equal(0L, await fixture.QueryAsync("SELECT COUNT(*) FROM positions WHERE ticket=201"));
        Assert.Equal(1L, await fixture.QueryAsync("SELECT COUNT(*) FROM positions WHERE ticket=202"));
    }

    [Fact]
    public async Task Persistence_RiskThresholdIsSavedBeforeMarketCheckpoint()
    {
        var clock = new Clock();
        await using var fixture = await Fixture.CreateAsync(clock);
        var position = fixture.Position(204);
        await fixture.SnapshotAtAsync(clock.Now, position);
        fixture.Set("_settings", DailyPlanSettings.BalancedDefault with { DailyLoss = 1m });
        clock.Now = clock.Now.AddMilliseconds(250);
        await fixture.SnapshotAtAsync(clock.Now, position with { Profit = -2m });
        var saved = await fixture.Database.LoadTradingDayAsync(fixture.Account.Scope.AccountKey,
            fixture.Get<DailyState>("_dailyState").ServerDate);
        Assert.NotNull(saved);
        Assert.True(saved.Value.State.LossAlerted);
        Assert.Equal(-2m, saved.Value.State.FloatingPnl);
    }

    [Fact]
    public async Task Persistence_FailedWritesDoNotAdvanceSampleOrSnapshotCheckpoints()
    {
        await using var fixture = await Fixture.CreateAsync();
        var at = fixture.Account.CapturedAtUtc;
        var position = fixture.Position(203);
        fixture.Set("_persistenceAvailable", false);
        await fixture.SnapshotAtAsync(at, position);
        Assert.Empty(fixture.Get<Dictionary<long, DateTimeOffset>>("_pnlSamplePersistedAt"));
        Assert.Equal(default, fixture.Get<DateTimeOffset>("_lastSnapshotPersistedAtUtc"));
        fixture.Set("_persistenceAvailable", true);
        await fixture.SnapshotAtAsync(at.AddMilliseconds(250), position);
        Assert.Equal(1L, await fixture.QueryAsync("SELECT COUNT(*) FROM positions"));
        Assert.Equal(1L, await fixture.QueryAsync("SELECT COUNT(*) FROM position_pnl_samples"));
    }

    [Theory]
    [InlineData(TradingPlatform.Mt5)]
    [InlineData(TradingPlatform.Mt4)]
    public async Task PetSnapshots_ExistingHoldingsAndReductionsDoNotLookFlatOrReplayOpen(TradingPlatform platform)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Set("_activePlatform", platform);
        await fixture.ConnectAsync(true);
        var position = fixture.Position(501);
        await fixture.SnapshotAsync(position);
        Assert.Equal(TradeContextState.Holding, fixture.Pet.Current.TradeContext);
        Assert.Equal(PetActivity.Review, fixture.ViewModel.PetActivity);
        Assert.False(fixture.ViewModel.IsBubbleVisible);

        var waiting = new PetBehaviorEngine().Advance(fixture.Pet, DateTimeOffset.UtcNow);
        fixture.Set("_petState", waiting);
        await fixture.SnapshotAsync(position with { Volume = 0.05m });
        Assert.Equal(PetActivity.Waiting, fixture.ViewModel.PetActivity);
        Assert.Equal(TradeContextState.Holding, fixture.Pet.Current.TradeContext);
        Assert.False(fixture.ViewModel.IsBubbleVisible);

        await fixture.SnapshotAsync();
        Assert.Equal(TradeContextState.Flat, fixture.Pet.Current.TradeContext);
        Assert.Equal(PetActivity.Idle, fixture.ViewModel.PetActivity);
    }

    [Theory]
    [InlineData(TradingPlatform.Mt5)]
    [InlineData(TradingPlatform.Mt4)]
    public async Task PetSnapshots_NewOpeningWavesOnceWithoutBlockingThenResumesHolding(TradingPlatform platform)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Set("_activePlatform", platform);
        await fixture.SnapshotAsync();
        var position = fixture.Position(501);
        await fixture.SnapshotAsync(position);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
        Assert.Equal(PetActivity.Waving, fixture.ViewModel.PetActivity);
        Assert.Equal("开仓了。", fixture.ViewModel.BubbleHeadline);
        Assert.Null(fixture.Pet.Current.ActiveAlertPriority);
        Assert.False(fixture.ViewModel.IsAlertActionVisible);
        var version = fixture.Get<long>("_alertVersion");

        await fixture.SnapshotAsync(position);
        Assert.Equal(version, fixture.Get<long>("_alertVersion"));
        await fixture.ExpireBubbleAsync(version);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        Assert.Equal(PetActivity.Review, fixture.ViewModel.PetActivity);
        Assert.Null(fixture.Pet.ResumeActivity);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-5)]
    public async Task PetTradeClose_WithAnotherPositionKeepsHolding(int pnl)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConnectAsync(true);
        await fixture.SnapshotAsync(fixture.Position(501));
        var now = DateTimeOffset.UtcNow;
        var date = DateOnly.FromDateTime(now.UtcDateTime);
        var trade = new TradeRecord(fixture.Account.Scope.AccountKey, 502, "OTHER", TradeSide.Buy,
            now.AddMinutes(-5), now, date, date, 1m, 1.1m, 0.1m, 0.1m, 0m, pnl, true);
        await fixture.CallAsync("RegisterClosedTradeZoneAsync", trade, true);
        Assert.Equal(TradeContextState.Holding, fixture.Pet.Current.TradeContext);
        Assert.Equal(PetActivity.Waiting, fixture.ViewModel.PetActivity);
        await fixture.SnapshotAsync(fixture.Position(501));
        Assert.Equal(TradeContextState.Holding, fixture.Pet.Current.TradeContext);
        Assert.Equal(PetActivity.Waiting, fixture.ViewModel.PetActivity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PetRisk_SnapshotAndOpeningCannotReplaceAlert_ExitUsesLatestPositions(bool stillHolding)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SnapshotAsync();
        var alert = new CombinedAlert("pet-risk", AlertPriority.Critical, "Risk", [], DateTimeOffset.UtcNow);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, false, true);
        await fixture.SnapshotAsync(fixture.Position(501));
        Assert.Equal(PetActivity.Failed, fixture.ViewModel.PetActivity);
        Assert.Equal("Risk", fixture.ViewModel.BubbleHeadline);
        if (!stillHolding) await fixture.SnapshotAsync();
        Assert.Equal(PetActivity.Failed, fixture.ViewModel.PetActivity);
        if (stillHolding) fixture.Call("AcknowledgeAlert");
        else await fixture.ExpireBubbleAsync(fixture.Get<long>("_alertVersion"));
        Assert.Equal(stillHolding ? PetActivity.Review : PetActivity.Idle, fixture.ViewModel.PetActivity);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        Assert.Null(fixture.Pet.Current.ActiveAlertPriority);
    }

    [Fact]
    public async Task PetReconnect_UsesFreshSnapshotAndOldBubbleTimerCannotClearNewAlert()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SnapshotAsync();
        await fixture.SnapshotAsync(fixture.Position(501));
        var oldVersion = fixture.Get<long>("_alertVersion");
        await fixture.ConnectAsync(false);
        Assert.Equal(TradeContextState.Disconnected, fixture.Pet.Current.TradeContext);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        Assert.Equal(PetActivity.Idle, fixture.ViewModel.PetActivity);
        await fixture.ConnectAsync(true);
        Assert.Equal(TradeContextState.Disconnected, fixture.Pet.Current.TradeContext);
        await fixture.SnapshotAsync(fixture.Position(501));
        Assert.Equal(PetActivity.Review, fixture.ViewModel.PetActivity);
        Assert.False(fixture.ViewModel.IsBubbleVisible);

        var alert = new CombinedAlert("new-risk", AlertPriority.Critical, "New risk", [], DateTimeOffset.UtcNow);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, false, true);
        await fixture.ExpireBubbleAsync(oldVersion);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
        Assert.Equal(PetActivity.Failed, fixture.ViewModel.PetActivity);
        Assert.Equal("New risk", fixture.ViewModel.BubbleHeadline);
    }

    [Fact]
    public async Task PetOpening_RespectsFocusMode()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SnapshotAsync();
        fixture.ViewModel.IsFocusMode = true;
        await fixture.SnapshotAsync(fixture.Position(501));
        Assert.Equal(PetActivity.Review, fixture.ViewModel.PetActivity);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task PetOpening_RiskPreemptsWaveAndSurvivesItsOldTimer()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SnapshotAsync();
        await fixture.SnapshotAsync(fixture.Position(501));
        var openingVersion = fixture.Get<long>("_alertVersion");
        var alert = new CombinedAlert("opening-risk", AlertPriority.Important, "Opening risk", [], DateTimeOffset.UtcNow);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, false, true);
        Assert.Equal(PetActivity.Failed, fixture.ViewModel.PetActivity);
        Assert.True(fixture.ViewModel.IsAlertActionVisible);
        await fixture.ExpireBubbleAsync(openingVersion);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
        Assert.Equal("Opening risk", fixture.ViewModel.BubbleHeadline);
        fixture.Call("AcknowledgeAlert");
        Assert.Equal(PetActivity.Review, fixture.ViewModel.PetActivity);
    }

    [Fact]
    public async Task PetAccountSwitch_DiscardsOldAlertAndUsesNewAccountPositions()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.ConnectAsync(true);
        await fixture.SnapshotAsync(fixture.Position(501));
        var alert = new CombinedAlert("old-account-risk", AlertPriority.Critical, "Old account", [], DateTimeOffset.UtcNow);
        await fixture.CallAsync("ShowAlertAsync", alert, PetSignal.Risk, null!, null!, false, true);
        var next = fixture.Account with { Scope = new AccountScope("Other", 2) };
        await fixture.CallAsync("HandleSnapshotAsync", new Mt5SnapshotBatch(next, [], [], 0, []));
        Assert.Equal(TradeContextState.Flat, fixture.Pet.Current.TradeContext);
        Assert.Equal(PetActivity.Idle, fixture.ViewModel.PetActivity);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        Assert.Null(fixture.Pet.Current.ActiveAlertPriority);
    }

    [Fact]
    public async Task PetDailyTarget_UsesCalmFeedbackAndKeepsFlatAccountFlat()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.SnapshotAsync();
        fixture.Set("_settings", DailyPlanSettings.BalancedDefault with { DailyTarget = 1m });
        fixture.Get<Dictionary<long, DealRecord>>("_deals")[701] = new(701, 701, 701, "TEST", TradeSide.Buy,
            DealEntryKind.Out, 0.1m, 1m, 5m, 0m, 0m, 0m, DateTimeOffset.UtcNow);
        fixture.Call("InvalidateAnalytics");
        await fixture.CallAsync("RecalculateDailyAsync", false);
        Assert.Equal(PetActivity.Waiting, fixture.ViewModel.PetActivity);
        Assert.Equal(PetMood.Calm, fixture.Pet.Current.Mood);
        Assert.Equal(TradeContextState.Flat, fixture.Pet.Current.TradeContext);
        Assert.True(fixture.ViewModel.IsAlertActionVisible);
    }

    [Fact]
    public async Task VisibleBehaviorSettings_SaveWithoutRemovedPlanDeviationField()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.ViewModel.SetBehaviorSettings(BehaviorPolicy.Balanced);
        fixture.ViewModel.BehaviorSettings[0].Value = "7";
        await fixture.Runtime.SaveBehaviorSettingsAsync();
        var saved = await fixture.Database.LoadSettingAsync<BehaviorPolicySet>(
            "account:" + fixture.Account.Scope.AccountKey, "behavior-profiles-v1");
        Assert.NotNull(saved);
        Assert.Equal(7, saved.Selected.ReentryThreshold);
        Assert.False(saved.Selected.EnabledRules.PlanDeviationRate);
    }

    [Fact]
    public async Task MissingStops_AreRetriedAndEachPositionIsDelivered()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(101, "FIRST");
        fixture.AddPosition(102, "SECOND");
        await fixture.CallAsync("EvaluateMissingStopLossRemindersAsync", fixture.Account.CapturedAtUtc);
        Assert.Single(fixture.Get<HashSet<long>>("_missingStopLossAlerted"));
        Assert.Contains("FIRST", fixture.ViewModel.BubbleHeadline);
        fixture.Call("DismissActiveAlert");
        await fixture.CallAsync("EvaluateMissingStopLossRemindersAsync", fixture.Account.CapturedAtUtc.AddSeconds(20));
        Assert.Equal(2, fixture.Get<HashSet<long>>("_missingStopLossAlerted").Count);
        Assert.Contains("SECOND", fixture.ViewModel.BubbleHeadline);
    }

    [Fact]
    public async Task SnoozedAlert_IsDiscardedAfterAccountSwitch()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "OLD-ACCOUNT");
        await fixture.CallAsync("EvaluateMissingStopLossRemindersAsync", fixture.Account.CapturedAtUtc);
        fixture.Call("SnoozeAlert");
        await fixture.Scheduler.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var next = fixture.Account with { Scope = new AccountScope("Other", 2) };
        await fixture.Sessions.SwitchAsync(next.Scope.AccountKey);
        fixture.Set("_account", next);
        fixture.Get<Dictionary<long, PositionSnapshot>>("_positions").Clear();
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FloatingLoss_MuteCoversAllStagesUntilRecoveryOrFlat(bool flat)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        Assert.True(fixture.ViewModel.CanMuteCurrentAlert);
        Assert.Equal("本轮静音", fixture.ViewModel.MuteCurrentAlertText);
        fixture.Call("MuteCurrentTradeAlert");
        await fixture.EvaluateFloatingLossAsync(-350m);
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);

        if (flat) fixture.Get<Dictionary<long, PositionSnapshot>>("_positions").Clear();
        await fixture.EvaluateFloatingLossAsync(flat ? -350m : 0m);
        fixture.AddPosition(104, "NEW-LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
    }

    [Theory]
    [InlineData("AcknowledgeAlert")]
    [InlineData("DismissActiveAlert")]
    public async Task FloatingLoss_HigherAlertDiscardsQueuedLowerStages(string dismiss)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        var blocker = new CombinedAlert("blocker", AlertPriority.Important, "Busy", [], fixture.Account.CapturedAtUtc);
        await fixture.CallAsync("ShowAlertAsync", blocker, PetSignal.Risk, null!, null!, false, true);
        await fixture.EvaluateFloatingLossAsync(-150m);
        Assert.Equal("Busy", fixture.ViewModel.BubbleHeadline);
        await fixture.EvaluateFloatingLossAsync(-350m);
        Assert.NotEqual("Busy", fixture.ViewModel.BubbleHeadline);
        fixture.Call(dismiss);
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Theory]
    [InlineData("AcknowledgeAlert")]
    [InlineData("MuteCurrentTradeAlert")]
    public async Task FloatingLoss_ActionOnHigherStageCancelsEarlierSnooze(string action)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        fixture.Call("SnoozeAlert");
        await fixture.Scheduler.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.EvaluateFloatingLossAsync(-350m);
        fixture.Call(action);
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task FloatingLoss_AcknowledgementSuppressesSameStageButAllowsEscalation()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        fixture.Call("AcknowledgeAlert");
        await fixture.EvaluateFloatingLossAsync(-90m);
        await fixture.EvaluateFloatingLossAsync(-160m);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        await fixture.EvaluateFloatingLossAsync(-250m);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task FloatingLoss_SnoozeShowsOnceAndDoesNotRepeatAfterAcknowledgement()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        fixture.Call("SnoozeAlert");
        await fixture.Scheduler.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(fixture.ViewModel.IsBubbleVisible);
        fixture.Call("AcknowledgeAlert");
        await fixture.EvaluateFloatingLossAsync(-160m);
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task FloatingLoss_PreviousEpisodeSnoozeCannotReturnInNewEpisode()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.AddPosition(103, "LOSS");
        await fixture.EvaluateFloatingLossAsync(-150m);
        fixture.Call("SnoozeAlert");
        await fixture.Scheduler.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.EvaluateFloatingLossAsync(0m);
        await fixture.EvaluateFloatingLossAsync(-160m);
        fixture.Call("DismissActiveAlert");
        fixture.Scheduler.FiveMinutes.TrySetResult();
        await fixture.Get<Task>("_snoozedAlertTask").WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.CallAsync("DrainDeferredAlertsAsync");
        Assert.False(fixture.ViewModel.IsBubbleVisible);
    }

    [Fact]
    public async Task GoalNotificationSwitch_ControlsTheGoalReminder()
    {
        await using var fixture = await Fixture.CreateAsync();
        var now = fixture.Account.CapturedAtUtc; var date = DateOnly.FromDateTime(now.UtcDateTime);
        var policy = BehaviorPolicy.Balanced;
        var goal = new ImprovementGoal("goal", fixture.Account.Scope.AccountKey, "GOAL-CAP", BehaviorRuleKind.ReentryCount,
            BehaviorGoalMeasurement.PolicyVersion(policy), date, date.AddDays(6), 100m, null, "adherence", "", false,
            ImprovementGoalStatus.Active, 1, now.AddMinutes(-1), now, ObservationWindowDays: 7);
        var trade = new TradeRecord(fixture.Account.Scope.AccountKey, 5, "TEST", TradeSide.Buy, now, null,
            date, null, 100m, null, 1m, 1m, 1m, 0m, false);
        var evaluation = new BehaviorEvaluation("eval", goal.AccountKey, date, 5, BehaviorRuleKind.ReentryCount,
            3m, null, 2m, BehaviorRiskLevel.Attention, true, "count=3", now);
        var observation = BehaviorGoalMeasurement.Measure(goal, evaluation, trade, [], policy);
        await fixture.CallAsync("NotifyGoalObservationAsync", goal, observation, evaluation, trade, now);
        Assert.False(fixture.ViewModel.IsBubbleVisible);
        await fixture.CallAsync("NotifyGoalObservationAsync", goal with { NotificationEnabled = true }, observation, evaluation, trade, now);
        Assert.True(fixture.ViewModel.IsBubbleVisible);
        Assert.Contains("GOAL-CAP", fixture.ViewModel.BubbleHeadline);
    }

    [Fact]
    public async Task AutomaticBackups_RunOnceDailyRespectDisableAndKeepSevenCopies()
    {
        await using var fixture = await Fixture.CreateAsync();
        var directory = fixture.Get<string>("_automaticBackupDirectory");
        fixture.ViewModel.AutomaticBackupEnabled = false;
        await fixture.CallAsync("CreateAutomaticBackupIfDueAsync", CancellationToken.None);
        Assert.False(Directory.Exists(directory));
        fixture.ViewModel.AutomaticBackupEnabled = true;
        await fixture.CallAsync("CreateAutomaticBackupIfDueAsync", CancellationToken.None);
        await fixture.CallAsync("CreateAutomaticBackupIfDueAsync", CancellationToken.None);
        Assert.Single(Directory.GetFiles(directory, "*.zip"));
        for (var i = 0; i < 8; i++)
        {
            await fixture.Database.SaveSettingAsync("global", "automatic-backup-day-v1", "previous-day");
            await fixture.CallAsync("CreateAutomaticBackupIfDueAsync", CancellationToken.None);
        }
        Assert.Equal(7, Directory.GetFiles(directory, "*.zip").Length);
    }

    [Fact]
    public async Task OfflineAccount_CanQueryAndReplaySavedFactsWithoutTerminal()
    {
        await using var fixture = await Fixture.CreateAsync();
        var now = fixture.Account.CapturedAtUtc; var date = DateOnly.FromDateTime(now.UtcDateTime);
        var trade = new TradeRecord(fixture.Account.Scope.AccountKey, 301, "TEST", TradeSide.Buy,
            now.AddMinutes(-5), now, date, date, 100m, 105m, 1m, 1m, 0m, 5m, true);
        await fixture.Database.UpsertTradeAsync(trade);
        fixture.Set("_offlineReviewOnly", true);
        fixture.Get<WorkerSession>("_workerSession").Disconnect();
        fixture.ViewModel.SelectedReviewPeriod = "自定义";
        var account = Assert.Single(await fixture.Database.LoadLocalAccountsAsync());
        await fixture.CallAsync("SelectOfflineAccountAsync", account);
        Assert.Equal(1, fixture.ViewModel.ReviewWorkspace.TotalCount);
        await fixture.ViewModel.ReviewWorkspace.OpenTradeAsync!(301);
        await fixture.ViewModel.ReviewWorkspace.LoadReplayAsync!();
        Assert.NotNull(fixture.ViewModel.ReviewWorkspace.ReplayChartFrame);
        Assert.False(fixture.Get<WorkerSession>("_workerSession").IsConnected);
    }

    [Fact]
    public async Task ChartObjects_ComposeAPlanDraftWithoutPersistingOrChangingHistoricalPlans()
    {
        await using var fixture = await Fixture.CreateAsync();
        var now = fixture.Account.CapturedAtUtc; var date = DateOnly.FromDateTime(now.UtcDateTime);
        var items = fixture.Get<Dictionary<string, PlanItem>>("_planItems");
        PlanItem Item(string key, PlanCategory category, decimal low, decimal high) =>
            new(key, fixture.Account.Scope.AccountKey, date, key, category, "TEST", low, high, key, true, now);
        items["entry"] = Item("entry", PlanCategory.LongWatchZone, 99m, 101m);
        items["stop"] = Item("stop", PlanCategory.StopReference, 98m, 98m);
        items["target"] = Item("target", PlanCategory.TargetReference, 105m, 105m);
        await fixture.CallAsync("ComposeChartPlanCoreAsync");
        Assert.Equal("TEST", fixture.ViewModel.NewPlanSymbol);
        Assert.Equal(TradeSide.Buy, fixture.ViewModel.NewPlanSide);
        Assert.Equal("98", fixture.ViewModel.NewPlanStop);
        Assert.Empty(await fixture.Database.LoadStructuredTradePlansAsync(fixture.Account.Scope.AccountKey, date, date));
        await fixture.Runtime.CreateStructuredPlanAsync();
        Assert.Single(await fixture.Database.LoadStructuredTradePlansAsync(fixture.Account.Scope.AccountKey, date, date));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        public required AppDatabase Database { get; init; }
        public required MainViewModel ViewModel { get; init; }
        public required TradePetRuntime Runtime { get; init; }
        public required AccountSnapshot Account { get; init; }
        public required AccountSessionCoordinator Sessions { get; init; }
        public required Scheduler Scheduler { get; init; }
        public required string DatabasePath { get; init; }
        public static async Task<Fixture> CreateAsync(TimeProvider? timeProvider = null)
        {
            var root = Path.Combine(Path.GetTempPath(), $"tradepet-functional-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            var databasePath = Path.Combine(root, "tradepet.db");
            var attachments = Path.Combine(root, "attachments");
            var database = new AppDatabase(databasePath);
            await database.InitializeAsync();
            var scheduler = new Scheduler();
            var sessions = new AccountSessionCoordinator();
            var viewModel = new MainViewModel(scheduler);
            var runtime = new TradePetRuntime(viewModel, new(database, database, new ReviewPackageWriter(),
                new ReviewAttachmentStore(database, attachments), new ReviewBackupService(database, attachments, databasePath), timeProvider ?? TimeProvider.System,
                scheduler, sessions, new MaintenanceCoordinator(), Path.Combine(root, "automatic")));
            var account = new AccountSnapshot(new("Functional", 1), "USD", 10000m, 9990m, -10m, 2, (timeProvider ?? TimeProvider.System).GetUtcNow());
            await database.UpsertAccountAsync(account);
            await sessions.SwitchAsync(account.Scope.AccountKey);
            var fixture = new Fixture { Database = database, ViewModel = viewModel, Runtime = runtime,
                Account = account, Sessions = sessions, Scheduler = scheduler, DatabasePath = databasePath };
            fixture.Set("_account", account);
            fixture.Set("_behaviorPolicies", BehaviorPolicySet.CreateDefault(account.Scope.AccountKey));
            fixture.Set("_settings", DailyPlanSettings.BalancedDefault with { StopLossReminderEnabled = true });
            fixture.Get<ServerClock>("_serverClock").ApplyWorkerOffset(0);
            fixture.Get<WorkerSession>("_workerSession").Connect(account.Scope.AccountKey);
            fixture.Get<WorkerSession>("_workerSession").MarkSnapshotReceived(false);
            return fixture;
        }
        public T Get<T>(string name) => (T)typeof(TradePetRuntime).GetField(name, Flags)!.GetValue(Runtime)!;
        public void Set(string name, object value) => typeof(TradePetRuntime).GetField(name, Flags)!.SetValue(Runtime, value);
        public object? Call(string name, params object[] args) => typeof(TradePetRuntime).GetMethod(name, Flags)!.Invoke(Runtime, args);
        public Task CallAsync(string name, params object[] args) => (Task)Call(name, args)!;
        public PetBehaviorState Pet => Get<PetBehaviorState>("_petState");
        public PositionSnapshot Position(long id) => new(id, id, "TEST", TradeSide.Buy,
            0.1m, 1m, 1m, 0m, 0.9m, 0m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        public Task SnapshotAsync(params PositionSnapshot[] positions) => CallAsync("HandleSnapshotAsync",
            new Mt5SnapshotBatch(Account with { CapturedAtUtc = DateTimeOffset.UtcNow }, positions, [], 0, []));
        public Task SnapshotAtAsync(DateTimeOffset at, params PositionSnapshot[] positions) => CallAsync("HandleSnapshotAsync",
            new Mt5SnapshotBatch(Account with { CapturedAtUtc = at }, positions, [], 0, []));
        public async Task<object?> QueryAsync(string sql)
        {
            await using var connection = new SqliteConnection($"Data Source={DatabasePath}");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return await command.ExecuteScalarAsync();
        }
        public Task ConnectAsync(bool connected) => CallAsync("HandleConnectionAsync",
            ProtocolEnvelope.Create("pet-test", 1, "connection", new { connected }, Account.Scope.AccountKey));
        public Task ExpireBubbleAsync(long version) => CallAsync("HideBubbleLaterAsync", version, TimeSpan.Zero);
        public Task EvaluateFloatingLossAsync(decimal pnl)
        {
            var account = Account with { FloatingPnl = pnl, CapturedAtUtc = DateTimeOffset.UtcNow };
            Set("_account", account);
            return CallAsync("EvaluateFloatingLossAlertsAsync", account, false);
        }
        public void AddPosition(long id, string symbol) => Get<Dictionary<long, PositionSnapshot>>("_positions")[id] =
            new(id, id, symbol, TradeSide.Buy, 0.1m, 1m, 1m, -5m, 0m, 0m,
                Account.CapturedAtUtc.AddMinutes(-5), Account.CapturedAtUtc);
        public ValueTask DisposeAsync() => Runtime.DisposeAsync();
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Scheduler : IAsyncScheduler
    {
        public TaskCompletionSource Scheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FiveMinutes { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            if (delay == TimeSpan.Zero) return;
            if (delay != TimeSpan.FromMinutes(5)) { await Task.Delay(Timeout.Infinite, cancellationToken); return; }
            Scheduled.TrySetResult();
            await FiveMinutes.Task.WaitAsync(cancellationToken);
        }
    }
}
