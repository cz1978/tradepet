using System.Globalization;
using TradePet.Core.Domain;

namespace TradePet.Core.Trading;

public sealed record GivebackPreferences(decimal? StartAmount, decimal First, decimal? Second, decimal? Third)
{
    public static GivebackPreferences? Parse(string? startText, string? levelsText)
    {
        decimal? start = null;
        if (!string.IsNullOrWhiteSpace(startText))
        {
            if (!decimal.TryParse(startText.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                    out var amount) || amount <= 0m) return null;
            start = amount;
        }
        var parts = (levelsText ?? "").Replace('，', ',').Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is < 1 or > 3) return null;
        var levels = new decimal?[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!decimal.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
                value is < 1m or > 100m || i > 0 && value <= levels[i - 1]) return null;
            levels[i] = value;
        }
        return new(start, levels[0]!.Value, levels[1], levels[2]);
    }

    public DailyPlanSettings Apply(DailyPlanSettings plan) => plan with
    {
        GivebackMode = GivebackMode.Percentage,
        GivebackStartAmount = StartAmount,
        GivebackValue = First,
        GivebackSecondValue = Second,
        GivebackThirdValue = Third,
    };

    public static string FormatLevels(DailyPlanSettings plan) => string.Join(", ",
        new decimal?[] { plan.GivebackValue, plan.GivebackSecondValue, plan.GivebackThirdValue }
            .Where(level => level.HasValue).Select(level => level!.Value.ToString(CultureInfo.InvariantCulture)));
}
