using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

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
            || !wire.TryReadNumber(request.Body["aid"], out var asset) || asset != TaiXiuClassicWire.Asset)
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
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuClassicWire.SessionDetail, ex);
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
