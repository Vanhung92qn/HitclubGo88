using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu.Classic;

/// <summary>
/// JACKPOT HISTORY 1013, ["6","MiniGame","taixiuPlugin",{cmd:"1013",aid:"1",L:1,S:&lt;page − 1&gt;}] — generation B's alone: the jackpot
/// label, then the popup's arrows, one pop a page (TRH:62-74, TXC:1608-1616, LSH:47-53; docs/cong/go88/HOP-DONG-TAI-XIU.md §2, §3.8). The
/// client puts up its loading overlay, and only a 1013 takes it down (TXC:815-817): every request is answered — over the budget, a page it
/// could not have sent, a database that fails: with no pop, which the client toasts "Chưa có lịch sử nổ hũ". Only the pops of rounds that
/// ended (<see cref="TaiXiuClassicJackpotHistoryStore"/>): a round's pop is in no answer before its dice show.
/// </summary>
internal sealed class TaiXiuClassicJackpotHistoryCommand(ITaiXiuRoundStore rounds, DatabaseWork database, ITaiXiuWire wire, BusinessCalendar calendar)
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
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuClassicWire.JackpotHistory, ex);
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
        if (!wire.TryReadNumber(body["aid"], out var asset) || asset != TaiXiuClassicWire.Asset)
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
