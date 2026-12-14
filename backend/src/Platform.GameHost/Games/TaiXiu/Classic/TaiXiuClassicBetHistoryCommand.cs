using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// BET HISTORY 1009, [6,"MiniGame","taixiuPlugin",{cmd:1009,L,S,aid}] — the "Lịch sử" button, L 500 and S 0
/// (TaiXiuGameView.ts:805-815): the player's settled rounds, newest first, one item each. Its overlay has no deadline
/// either: whatever happens, it is answered — with no item when nothing can be read.
/// </summary>
internal sealed class TaiXiuClassicBetHistoryCommand(ITaiXiuRoundStore rounds, DatabaseWork database, ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Rounds an answer holds at most (E9): ~40 KB.</summary>
    public const int MaxItems = 500;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadPage(request.Body, out var skip, out var take))
        {
            return request.Reply(wire.BetHistory([]));
        }

        IReadOnlyList<BetHistoryRecord> items;
        try
        {
            items = await database.BoundedAsync(token => rounds.ReadBetHistoryAsync(request.Session!.PlayerId, skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuClassicWire.BetHistory, ex);
            return request.Reply(wire.BetHistory([]));
        }

        // po is what the round paid out (0 on a loss), never a net (E9).
        return request.Reply(wire.BetHistory(
            [.. items.Select(item => new TaiXiuHistoryItem(
                item.Sid,
                (int)item.Side,
                item.Dice.First,
                item.Dice.Second,
                item.Dice.Third,
                item.Stake,
                item.Refund,
                item.Payout,
                item.PlacedAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>Over the budget, or from a zone not logged in: no item, but an answer (V14).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(wire.BetHistory([]));

    /// <summary>
    /// The page asked for: <c>S</c> rounds skipped, then <c>L</c> — never more than <see cref="MaxItems"/>. False for a page
    /// with nothing to read (<c>L</c> 0), or one the client could not have sent.
    /// </summary>
    internal static bool TryReadPage(JsonObject body, out int skip, out int take)
    {
        skip = 0;
        take = 0;
        if (!FrameValues.TryInteger(body["L"], out var count) || count < 1
            || !FrameValues.TryInteger(body["S"], out var skipped) || skipped is < 0 or > int.MaxValue
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != TaiXiuClassicWire.Asset)
        {
            return false;
        }

        skip = (int)skipped;
        take = (int)Math.Min(count, MaxItems);
        return true;
    }
}
