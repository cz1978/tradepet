using TradePet.Core.Domain;
using TradePet.Core.Protocol;
using TradePet.Core.Trading;
using System.Text.Json;

namespace TradePet.Infrastructure.Mt5;

public sealed record Mt5SnapshotBatch(
    AccountSnapshot Account,
    IReadOnlyList<PositionSnapshot> Positions,
    IReadOnlyList<OrderSnapshot> Orders,
    int? ServerUtcOffsetSeconds,
    IReadOnlyList<SymbolSpecification> SymbolSpecifications,
    bool SupportsOrderHistory = false,
    WatchFrame? MarketWatch = null);

public sealed record Mt5HistoryProgress(
    int RangeYear,
    bool IsComplete,
    int SourceCount,
    DateTimeOffset RangeFromUtc,
    DateTimeOffset RangeToUtc);

public sealed record Mt5DealBatch(
    IReadOnlyList<DealRecord> Deals,
    IReadOnlyList<AccountCashFlow> CashFlows,
    Mt5HistoryProgress? HistoryProgress,
    DateOnly? ServerDate,
    IReadOnlyList<SymbolSpecification> SymbolSpecifications,
    bool IsRecovery = false,
    IReadOnlyDictionary<long, long>? Mt4PositionAliases = null);

public static class Mt5PayloadMapper
{
    private static decimal? OptionalDecimal(System.Text.Json.JsonElement value, string name) =>
        value.TryGetProperty(name, out var number) && number.ValueKind == System.Text.Json.JsonValueKind.Number &&
        number.TryGetDecimal(out var result) ? result : null;
    public static Mt5SnapshotBatch MapSnapshot(ProtocolEnvelope envelope)
    {
        if (envelope.Kind != "snapshot")
        {
            throw new ArgumentException("Envelope is not a snapshot.", nameof(envelope));
        }

        var payload = envelope.Payload;
        var capturedAt = payload.GetProperty("capturedAtUtc").GetDateTimeOffset();
        var accountPayload = payload.GetProperty("account");
        var scope = new AccountScope(
            accountPayload.GetProperty("server").GetString() ?? string.Empty,
            accountPayload.GetProperty("login").GetInt64());
        var account = new AccountSnapshot(
            scope,
            accountPayload.GetProperty("currency").GetString() ?? string.Empty,
            payload.GetProperty("balance").GetDecimal(),
            payload.GetProperty("equity").GetDecimal(),
            payload.GetProperty("floatingPnl").GetDecimal(),
            accountPayload.GetProperty("marginMode").GetInt32(),
            capturedAt,
            OptionalDecimal(accountPayload, "usedMargin"), OptionalDecimal(accountPayload, "freeMargin"),
            OptionalDecimal(accountPayload, "marginLevel"));
        var positions = payload.GetProperty("positions").EnumerateArray().Select(position => new PositionSnapshot(
            position.GetProperty("ticket").GetInt64(),
            position.GetProperty("positionId").GetInt64(),
            position.GetProperty("symbol").GetString() ?? string.Empty,
            ParseSide(position.GetProperty("side").GetString()),
            position.GetProperty("volume").GetDecimal(),
            position.GetProperty("entryPrice").GetDecimal(),
            position.GetProperty("currentPrice").GetDecimal(),
            position.GetProperty("profit").GetDecimal(),
            position.GetProperty("stopLoss").GetDecimal(),
            position.GetProperty("takeProfit").GetDecimal(),
            position.GetProperty("openedAtUtc").GetDateTimeOffset(),
            capturedAt,
            position.TryGetProperty("swap", out var swap) ? swap.GetDecimal() : 0m,
            position.TryGetProperty("initialRiskAmount", out var risk) && risk.ValueKind != System.Text.Json.JsonValueKind.Null
                ? risk.GetDecimal()
                : null)).ToArray();
        var orders = payload.GetProperty("orders").EnumerateArray().Select(order => new OrderSnapshot(
            order.GetProperty("ticket").GetInt64(),
            order.GetProperty("symbol").GetString() ?? string.Empty,
            order.GetProperty("type").GetString() ?? string.Empty,
            order.GetProperty("volume").GetDecimal(),
            order.GetProperty("price").GetDecimal(),
            order.GetProperty("stopLoss").GetDecimal(),
            order.GetProperty("takeProfit").GetDecimal(),
            order.GetProperty("createdAtUtc").GetDateTimeOffset())).ToArray();
        int? serverUtcOffsetSeconds = payload.TryGetProperty("serverUtcOffsetSeconds", out var offset)
            ? offset.GetInt32()
            : null;
        return new Mt5SnapshotBatch(account, positions, orders, serverUtcOffsetSeconds, MapSymbolSpecifications(payload),
            payload.TryGetProperty("historyAvailable", out var history) && history.GetBoolean(), MapWatch(payload));
    }

    // Optional in both transports. An invalid quote must never discard the account snapshot.
    private static WatchFrame? MapWatch(JsonElement payload)
    {
        if (!payload.TryGetProperty("marketWatch", out var watch) || watch.ValueKind != JsonValueKind.Object ||
            !watch.TryGetProperty("symbol", out var symbol) || symbol.ValueKind != JsonValueKind.String ||
            !watch.TryGetProperty("quotedAtUtc", out var time) || time.ValueKind != JsonValueKind.String ||
            !time.TryGetDateTimeOffset(out var quotedAt) ||
            !watch.TryGetProperty("bars", out var data) || data.ValueKind != JsonValueKind.Array ||
            data.GetArrayLength() is < 40 or > 256) return null;
        var bars = new WatchBar[data.GetArrayLength()];
        var index = 0;
        foreach (var row in data.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 5 ||
                row.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Number) ||
                !row[0].TryGetInt64(out var start) || !row[1].TryGetDouble(out var open) ||
                !row[2].TryGetDouble(out var high) || !row[3].TryGetDouble(out var low) ||
                !row[4].TryGetDouble(out var close)) return null;
            bars[index++] = new(start, open, high, low, close);
        }
        return new(symbol.GetString()!, quotedAt, bars);
    }

    public static IReadOnlyList<DealRecord> MapDeals(ProtocolEnvelope envelope)
        => MapDealBatch(envelope).Deals;

    public static Mt5DealBatch MapDealBatch(ProtocolEnvelope envelope)
    {
        if (envelope.Kind != "deals")
        {
            throw new ArgumentException("Envelope is not a deals event.", nameof(envelope));
        }

        var deals = envelope.Payload.GetProperty("deals").EnumerateArray().Select(deal => new DealRecord(
            deal.GetProperty("ticket").GetInt64(),
            deal.GetProperty("orderTicket").GetInt64(),
            deal.GetProperty("positionId").GetInt64(),
            deal.GetProperty("symbol").GetString() ?? string.Empty,
            ParseSide(deal.GetProperty("side").GetString()),
            Enum.Parse<DealEntryKind>(deal.GetProperty("entryKind").GetString() ?? string.Empty, ignoreCase: true),
            deal.GetProperty("volume").GetDecimal(),
            deal.GetProperty("price").GetDecimal(),
            deal.GetProperty("profit").GetDecimal(),
            deal.GetProperty("commission").GetDecimal(),
            deal.GetProperty("swap").GetDecimal(),
            deal.GetProperty("fee").GetDecimal(),
            deal.GetProperty("occurredAtUtc").GetDateTimeOffset())).ToArray();
        var accountKey = envelope.AccountKey ?? string.Empty;
        var cashFlows = envelope.Payload.TryGetProperty("cashFlows", out var cashFlowPayload)
            ? cashFlowPayload.EnumerateArray().Select(item => new AccountCashFlow(
                accountKey,
                item.GetProperty("ticket").GetInt64(),
                item.GetProperty("type").GetString() ?? string.Empty,
                item.GetProperty("amount").GetDecimal(),
                item.GetProperty("occurredAtUtc").GetDateTimeOffset())).ToArray()
            : [];
        Mt5HistoryProgress? progress = null;
        if (envelope.Payload.TryGetProperty("historySync", out var sync))
        {
            progress = new Mt5HistoryProgress(
                sync.GetProperty("rangeYear").GetInt32(),
                sync.GetProperty("isComplete").GetBoolean(),
                sync.GetProperty("sourceCount").GetInt32(),
                sync.GetProperty("rangeFromUtc").GetDateTimeOffset(),
                sync.GetProperty("rangeToUtc").GetDateTimeOffset());
        }

        return new Mt5DealBatch(deals, cashFlows, progress, envelope.ServerDate, MapSymbolSpecifications(envelope.Payload),
            envelope.Payload.TryGetProperty("isRecovery", out var recovery) && recovery.GetBoolean(),
            accountKey.StartsWith("MT4:", StringComparison.Ordinal) && envelope.Payload.TryGetProperty("mt4PositionAliases", out var aliases)
                ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<long, long>>(aliases) : null);
    }

    private static IReadOnlyList<SymbolSpecification> MapSymbolSpecifications(System.Text.Json.JsonElement payload)
    {
        if (!payload.TryGetProperty("symbolSpecifications", out var specifications))
        {
            return [];
        }

        return specifications.EnumerateArray()
            .Select(item => new SymbolSpecification(
                item.GetProperty("symbol").GetString() ?? string.Empty,
                item.GetProperty("point").GetDecimal(),
                item.GetProperty("tickSize").GetDecimal(),
                item.GetProperty("digits").GetInt32()))
            .Where(item => !string.IsNullOrWhiteSpace(item.Symbol) && item.PriceStep > 0m)
            .ToArray();
    }

    private static TradeSide ParseSide(string? value) =>
        string.Equals(value, "buy", StringComparison.OrdinalIgnoreCase) ? TradeSide.Buy : TradeSide.Sell;
}
