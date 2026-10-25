using TradePet.Core.Domain;
using TradePet.Core.Pet;
using Xunit;

namespace TradePet.Core.Tests;

public sealed class PetBehaviorEngineTests
{
    [Theory]
    [InlineData(TradeContextState.Flat)]
    [InlineData(TradeContextState.Disconnected)]
    public void IdleLife_AlternatesWalkingDirectionsWithRestBetweenWalks(TradeContextState context)
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.CreateInitial(now);
        state = state with { Current = state.Current with { TradeContext = context } };
        var walks = new List<PetActivity>();
        var previousWasWalking = false;

        for (var step = 1; step <= 32; step++)
        {
            state = engine.Advance(state, now.AddSeconds(step * 8));
            var isWalking = state.Current.Activity is PetActivity.RunningRight or PetActivity.RunningLeft;
            Assert.False(previousWasWalking && isWalking);
            if (isWalking) walks.Add(state.Current.Activity);
            previousWasWalking = isWalking;
        }

        Assert.Equal(Enumerable.Range(0, 16)
            .Select(index => index % 2 == 0 ? PetActivity.RunningRight : PetActivity.RunningLeft), walks);
    }

    [Fact]
    public void RiskInterruption_ResumesWalkCycleWithoutRepeatingRightDirection()
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.Advance(engine.CreateInitial(now), now.AddSeconds(8));
        Assert.Equal(PetActivity.RunningRight, state.Current.Activity);
        state = engine.ApplySignal(state, PetSignal.Risk, now.AddSeconds(9));
        state = engine.CompleteInterruption(state, now.AddSeconds(10));
        Assert.Equal(PetActivity.RunningRight, state.Current.Activity);
        state = engine.Advance(state, now.AddSeconds(18));
        Assert.Equal(PetActivity.Waiting, state.Current.Activity);
        state = engine.Advance(state, now.AddSeconds(26));
        Assert.Equal(PetActivity.RunningLeft, state.Current.Activity);
    }

    [Theory]
    [InlineData(PetSignal.ProfitClosed)]
    [InlineData(PetSignal.LossClosed)]
    public void ClosedTrade_ReceivesCalmCompanyWithoutBlockingSpeech(PetSignal signal)
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.SynchronizeTradeContext(engine.CreateInitial(now), TradeContextState.Flat, now);
        state = engine.ApplySignal(state, signal, now);

        Assert.Equal(PetMood.Calm, state.Current.Mood);
        Assert.Equal(PetActivity.Waiting, state.Current.Activity);
        Assert.Null(state.Current.ActiveAlertPriority);
        Assert.Equal(TradeContextState.Flat, state.Current.TradeContext);

        var next = engine.Advance(state, now.AddSeconds(8));
        Assert.NotEqual(PetActivity.Waiting, next.Current.Activity);
    }

    [Theory]
    [InlineData(PetSignal.ProfitClosed)]
    [InlineData(PetSignal.LossClosed)]
    public void ClosedTrade_DoesNotReplaceAnActiveRiskAlert(PetSignal signal)
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.ApplySignal(engine.CreateInitial(now), PetSignal.Risk, now);
        state = engine.ApplySignal(state, signal, now.AddSeconds(1));

        Assert.Equal(AlertPriority.Critical, state.Current.ActiveAlertPriority);
        Assert.Equal(PetMood.Concerned, state.Current.Mood);
        Assert.Equal(PetActivity.Failed, state.Current.Activity);
    }

    [Fact]
    public void RiskInterruptsActivityAndHoldingResumesAsReview()
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.SynchronizeTradeContext(engine.CreateInitial(now), TradeContextState.Holding, now);
        state = engine.ApplySignal(state, PetSignal.TradeOpened, now.AddSeconds(1));
        state = engine.ApplySignal(state, PetSignal.Risk, now.AddSeconds(2));

        Assert.Equal(PetActivity.Failed, state.Current.Activity);
        Assert.Equal(TradeContextState.Holding, state.Current.TradeContext);
        Assert.Equal(AlertPriority.Critical, state.Current.ActiveAlertPriority);

        state = engine.CompleteInterruption(state, now.AddSeconds(3));
        Assert.Equal(PetActivity.Review, state.Current.Activity);
        Assert.Equal(PetMood.Attentive, state.Current.Mood);
        Assert.Null(state.Current.ActiveAlertPriority);
    }

    [Fact]
    public void DisconnectionDoesNotStopPetLife()
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.CreateInitial(now);
        state = engine.Advance(state with { Current = state.Current with { TradeContext = TradeContextState.Flat } }, now.AddSeconds(1));
        var activity = state.Current.Activity;

        state = engine.ApplySignal(state, PetSignal.Disconnected, now.AddSeconds(2));

        Assert.Equal(activity, state.Current.Activity);
        Assert.Equal(TradeContextState.Disconnected, state.Current.TradeContext);
    }

    [Fact]
    public void RepeatedHoldingSnapshots_DoNotRestartActivity()
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var holding = engine.SynchronizeTradeContext(engine.CreateInitial(now), TradeContextState.Holding, now);
        var waiting = engine.Advance(holding, now.AddSeconds(8));
        var repeated = engine.SynchronizeTradeContext(waiting, TradeContextState.Holding, now.AddSeconds(9));

        Assert.Equal(PetActivity.Review, holding.Current.Activity);
        Assert.Equal(PetActivity.Waiting, waiting.Current.Activity);
        Assert.Same(waiting, repeated);
    }

    [Theory]
    [InlineData(PetSignal.TradeOpened)]
    [InlineData(PetSignal.ProfitClosed)]
    [InlineData(PetSignal.LossClosed)]
    [InlineData(PetSignal.DailyTargetReached)]
    public void TradeFeedback_DoesNotInventAChangeInPositionState(PetSignal signal)
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        foreach (var context in Enum.GetValues<TradeContextState>())
        {
            var state = engine.SynchronizeTradeContext(engine.CreateInitial(now), context, now);
            state = engine.ApplySignal(state, signal, now);
            Assert.Equal(context, state.Current.TradeContext);
            Assert.Null(state.Current.ActiveAlertPriority);
        }
    }

    [Theory]
    [InlineData(TradeContextState.Holding, TradeContextState.Flat, PetActivity.Idle)]
    [InlineData(TradeContextState.Flat, TradeContextState.Holding, PetActivity.Review)]
    public void SnapshotDuringRisk_PreservesAlertAndResumesLatestContext(
        TradeContextState before, TradeContextState after, PetActivity expected)
    {
        var engine = new PetBehaviorEngine();
        var now = DateTimeOffset.UtcNow;
        var state = engine.SynchronizeTradeContext(engine.CreateInitial(now), before, now);
        state = engine.ApplySignal(state, PetSignal.Risk, now);
        state = engine.SynchronizeTradeContext(state, after, now.AddSeconds(1));
        state = engine.Advance(state, now.AddSeconds(8));
        Assert.Equal(PetActivity.Failed, state.Current.Activity);
        Assert.Equal(AlertPriority.Critical, state.Current.ActiveAlertPriority);
        state = engine.CompleteInterruption(state, now.AddSeconds(9));
        Assert.Equal(expected, state.Current.Activity);
        Assert.Equal(after, state.Current.TradeContext);
        Assert.Null(state.Current.ActiveAlertPriority);
    }
}
