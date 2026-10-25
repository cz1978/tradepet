using TradePet.Core.Domain;

namespace TradePet.Core.Pet;

public sealed class PetBehaviorEngine
{
    private static readonly PetActivity[] FlatSequence =
    [
        PetActivity.Idle,
        PetActivity.RunningRight,
        PetActivity.Waiting,
        PetActivity.RunningLeft,
    ];

    private static readonly PetActivity[] HoldingSequence =
    [
        PetActivity.Review,
        PetActivity.Waiting,
        PetActivity.Idle,
    ];

    public PetBehaviorState CreateInitial(DateTimeOffset nowUtc) =>
        new(
            new PetState(PetMood.Calm, PetActivity.Idle, TradeContextState.Disconnected, null, nowUtc),
            null,
            [PetActivity.Idle],
            false);

    public PetBehaviorState SynchronizeTradeContext(
        PetBehaviorState state, TradeContextState context, DateTimeOffset nowUtc)
    {
        if (state.Current.TradeContext == context) return state;
        var activity = context == TradeContextState.Holding ? PetActivity.Review : PetActivity.Idle;
        var interrupted = state.Current.ActiveAlertPriority is not null || state.ResumeActivity is not null;
        return state with
        {
            Current = state.Current with
            {
                TradeContext = context,
                Activity = interrupted ? state.Current.Activity : activity,
                Mood = interrupted ? state.Current.Mood :
                    context == TradeContextState.Holding ? PetMood.Attentive : PetMood.Calm,
                ActivityStartedAtUtc = interrupted ? state.Current.ActivityStartedAtUtc : nowUtc,
            },
            ResumeActivity = interrupted ? activity : null,
            RecentActivities = interrupted ? state.RecentActivities : AppendHistory(state.RecentActivities, activity),
        };
    }

    public PetBehaviorState ApplySignal(PetBehaviorState state, PetSignal signal, DateTimeOffset nowUtc)
    {
        var current = state.Current;
        var resume = state.ResumeActivity;
        var next = signal switch
        {
            PetSignal.Connected => current with
            {
                TradeContext = TradeContextState.Flat,
                ActiveAlertPriority = null,
                ActivityStartedAtUtc = nowUtc,
            },
            PetSignal.Disconnected => current with
            {
                TradeContext = TradeContextState.Disconnected,
                ActiveAlertPriority = null,
                ActivityStartedAtUtc = nowUtc,
            },
            PetSignal.TradeOpened => current.ActiveAlertPriority is not null
                ? current
                : ReactToOpening(),
            PetSignal.Holding => current with
            {
                Mood = PetMood.Attentive,
                Activity = PetActivity.Review,
                TradeContext = TradeContextState.Holding,
                ActiveAlertPriority = null,
                ActivityStartedAtUtc = nowUtc,
            },
            PetSignal.Flat => current with
            {
                Mood = PetMood.Calm,
                TradeContext = TradeContextState.Flat,
                ActiveAlertPriority = null,
                ActivityStartedAtUtc = nowUtc,
            },
            PetSignal.DailyTargetReached => current with
            {
                Mood = PetMood.Calm,
                Activity = PetActivity.Waiting,
                ActivityStartedAtUtc = nowUtc,
            },
            PetSignal.ProfitClosed or PetSignal.LossClosed =>
                current.ActiveAlertPriority is not null
                    ? current
                    : current with
                    {
                        Mood = current.TradeContext == TradeContextState.Holding ? PetMood.Attentive : PetMood.Calm,
                        Activity = PetActivity.Waiting,
                        ActivityStartedAtUtc = nowUtc,
                    },
            PetSignal.Risk => Interrupt(PetMood.Concerned, PetActivity.Failed, current.TradeContext, AlertPriority.Critical),
            _ => throw new ArgumentOutOfRangeException(nameof(signal)),
        };

        return state with
        {
            Current = next,
            ResumeActivity = resume,
            RecentActivities = AppendHistory(state.RecentActivities, next.Activity),
        };

        PetState Interrupt(PetMood mood, PetActivity activity, TradeContextState context, AlertPriority priority)
        {
            resume ??= current.Activity;
            return new PetState(mood, activity, context, priority, nowUtc);
        }

        PetState ReactToOpening()
        {
            resume ??= current.Activity;
            return current with
            {
                Mood = PetMood.Attentive,
                Activity = PetActivity.Waving,
                ActivityStartedAtUtc = nowUtc,
            };
        }
    }

    public PetBehaviorState CompleteInterruption(PetBehaviorState state, DateTimeOffset nowUtc)
    {
        var nextActivity = state.Current.TradeContext == TradeContextState.Holding
            ? PetActivity.Review
            : state.ResumeActivity is { } resume && FlatSequence.Contains(resume) ? resume : PetActivity.Idle;
        var nextMood = state.Current.TradeContext == TradeContextState.Holding ? PetMood.Attentive : PetMood.Calm;
        return state with
        {
            Current = state.Current with
            {
                Mood = nextMood,
                Activity = nextActivity,
                ActiveAlertPriority = null,
                ActivityStartedAtUtc = nowUtc,
            },
            ResumeActivity = null,
            RecentActivities = AppendHistory(state.RecentActivities, nextActivity),
        };
    }

    public PetBehaviorState Advance(PetBehaviorState state, DateTimeOffset nowUtc)
    {
        if (state.Current.ActiveAlertPriority is not null) return state;
        var sequence = state.Current.TradeContext == TradeContextState.Holding ? HoldingSequence : FlatSequence;
        var currentIndex = Array.IndexOf(sequence, state.Current.Activity);
        var next = sequence[(currentIndex + 1 + sequence.Length) % sequence.Length];
        return state with
        {
            Current = state.Current with
            {
                Activity = next,
                ActivityStartedAtUtc = nowUtc,
            },
            RecentActivities = AppendHistory(state.RecentActivities, next),
        };
    }

    private static IReadOnlyList<PetActivity> AppendHistory(IReadOnlyList<PetActivity> history, PetActivity next) =>
        history.Append(next).TakeLast(5).ToArray();
}
