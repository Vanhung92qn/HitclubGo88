using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// SESSION DETAIL 1007, [6,"MiniGame","taixiuPlugin",{cmd:1007,sid,aid}] — the "Thống kê" button (sid − 1) and the arrows
/// (sid ± 1) (TaiXiuGameView.ts:317-326, TaiXiuSessionAnalyticsView.ts:136-161). The client puts up an overlay with no
/// deadline: every request is answered (F10) — a round not settled yet (its dice still being shaken by the client), an
/// unknown one, a request it cannot serve, a database that fails: <c>{ended:false}</c>, which takes the overlay down
/// ("Phiên chưa kết thúc"). A refunded session is answered with the newest settled one before it, under that session's
/// own number — the popup shows what it is told (TaiXiuSessionAnalyticsView.ts:267-281), and its "&lt;" goes on from
/// there (review P5.6, C-12).
/// </summary>
internal sealed class TaiXiuSessionDetailCommand(ITaiXiuRoundStore rounds, DatabaseWork database, TaiXiuRoundView view, ITaiXiuWire wire)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>
    /// Every bet of the round, up to a bound no round is meant to reach (P7c Q5, 2026-10-13, replacing E9's 2,000 newest):
    /// the client adds the rows up into each side's "Tổng đặt / Tổng hoàn" (TaiXiuSessionAnalyticsView.ts:316-331), so an
    /// answer cut short shows wrong totals. About 50 bytes a row: ~1 MB at the bound, in one frame, only when a player asks
    /// (the query budget: 5, then one per 250 ms). A round that reaches it is logged — its totals then show short.
    /// </summary>
    public const int MaxBets = 20_000;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!wire.TryReadNumber(request.Body["sid"], out var sid)
            || !wire.TryReadNumber(request.Body["aid"], out var asset) || asset != TaiXiuWire.Asset)
        {
            return request.Reply(NotEnded(request));
        }

        SessionDetailRecord? detail;
        try
        {
            detail = await database.BoundedAsync(token => rounds.ReadSessionDetailAsync(sid, MaxBets, token), cancellationToken);
        }
        catch (CrowdDisplayException ex)
        {
            // Never shown wrong (P7c §6.2): the client's totals are the sum of the rows.
            TaiXiuLog.CrowdDisplayBroken(request.Logger, ex, sid);
            return request.Reply(NotEnded(request));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuWire.SessionDetail, ex);
            return request.Reply(NotEnded(request));
        }

        if (detail is not { Round: { Dice: { } dice } round })
        {
            return request.Reply(NotEnded(request));
        }

        if (detail.Bets.Count >= MaxBets)
        {
            TaiXiuLog.SessionDetailAtBound(request.Logger, round.Sid, MaxBets);
        }

        return request.Reply(wire.SessionDetail(
            round.Sid,
            dice.First,
            dice.Second,
            dice.Third,
            round.OpensAt.ToUnixTimeMilliseconds(),
            [.. detail.Bets.Select(bet => new TaiXiuSessionBet((int)bet.Side, bet.DisplayName, bet.Amount, bet.Refund, bet.PlacedAt.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>Over the budget, or from a zone not logged in: <c>{ended:false}</c> all the same (V14).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(NotEnded(request));

    /// <summary>
    /// "Not ended" under the session asked for, or the round this host shows when that is later — or when none could be read: a wire
    /// that names the session (generation B) has its client say "Phiên chưa kết thúc" for one at or past the round it shows
    /// (TXC:800-814). Sunwin's names none.
    /// </summary>
    private JsonArray NotEnded(ZoneRequest request)
    {
        var asked = wire.TryReadNumber(request.Body["sid"], out var sid) ? sid : 0;
        return wire.SessionNotEnded(Math.Max(asked, view.Current?.Sid ?? 0));
    }
}

/// <summary>
/// BET HISTORY 1009, [6,"MiniGame","taixiuPlugin",{cmd:1009,L,S,aid}] — the "Lịch sử" button, L 500 and S 0
/// (TaiXiuGameView.ts:805-815): the player's settled rounds, newest first, one item each. Its overlay has no deadline
/// either: whatever happens, it is answered — with no item when nothing can be read.
/// </summary>
internal sealed class TaiXiuBetHistoryCommand(ITaiXiuRoundStore rounds, DatabaseWork database, ITaiXiuWire wire) : IZoneCommandHandler, IZoneCommandRefusal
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
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuWire.BetHistory, ex);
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
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != TaiXiuWire.Asset)
        {
            return false;
        }

        skip = (int)skipped;
        take = (int)Math.Min(count, MaxItems);
        return true;
    }
}

/// <summary>
/// JACKPOT HISTORY 1013, ["6","MiniGame","taixiuPlugin",{cmd:"1013",aid:"1",L:1,S:&lt;page − 1&gt;}] — generation B's alone: the jackpot
/// label, then the popup's arrows, one pop a page (TRH:62-74, TXC:1608-1616, LSH:47-53; docs/cong/go88/HOP-DONG-TAI-XIU.md §2, §3.8). The
/// client puts up its loading overlay, and only a 1013 takes it down (TXC:815-817): every request is answered — over the budget, a page it
/// could not have sent, a database that fails: with no pop, which the client toasts "Chưa có lịch sử nổ hũ". Only the pops of rounds that
/// ended (<see cref="TaiXiuJackpotHistoryStore"/>): a round's pop is in no answer before its dice show.
/// </summary>
internal sealed class TaiXiuJackpotHistoryCommand(ITaiXiuRoundStore rounds, DatabaseWork database, ITaiXiuWire wire, BusinessCalendar calendar)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Pops an answer holds at most. The client asks one (<c>L:1</c>); its short form, which no screen sends, means 100 (TRH:62-74).</summary>
    public const int MaxPops = 100;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!TryReadPage(wire, request.Body, out var skip, out var take))
        {
            return request.Reply(wire.JackpotHistory(null, calendar));
        }

        TaiXiuJackpotPage page;
        try
        {
            page = await database.BoundedAsync(token => rounds.ReadJackpotPopsAsync(skip, take, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuWire.JackpotHistory, ex);
            return request.Reply(wire.JackpotHistory(null, calendar));
        }

        return request.Reply(wire.JackpotHistory(page, calendar));
    }

    /// <summary>Over the budget, or from a zone not logged in: no pop, but an answer.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(wire.JackpotHistory(null, calendar));

    /// <summary>
    /// The page asked for: <c>S</c> pages of <c>L</c> pops skipped, then <c>L</c> — never more than <see cref="MaxPops"/>. Without <c>L</c>
    /// and <c>S</c> (the request's short form, TRH:62-74): the first 100. False for <c>aid</c> other than 1, or a page the client could not
    /// have sent.
    /// </summary>
    internal static bool TryReadPage(ITaiXiuWire wire, JsonObject body, out int skip, out int take)
    {
        skip = 0;
        take = 0;
        if (!wire.TryReadNumber(body["aid"], out var asset) || asset != TaiXiuWire.Asset)
        {
            return false;
        }

        var count = (long)MaxPops;
        var page = 0L;
        if ((body["L"] is not null && !wire.TryReadNumber(body["L"], out count)) || count is < 1 or > MaxPops
            || (body["S"] is not null && !wire.TryReadNumber(body["S"], out page)) || page < 0 || page * count > int.MaxValue)
        {
            return false;
        }

        skip = (int)(page * count);
        take = (int)count;
        return true;
    }
}
