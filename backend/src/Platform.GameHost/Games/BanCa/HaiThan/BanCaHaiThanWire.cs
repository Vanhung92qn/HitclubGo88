using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;
using Platform.Protocol.BanCa.HaiThan;

namespace Platform.GameHost.Games.BanCa.HaiThan;

/// <summary>Hải Thần's frames (2400, the gen-B bundle ktek_fish_1999; docs/cong/go88/HOP-DONG-BAN-CA.md §2, §6, §7, §9).</summary>
internal sealed class BanCaHaiThanWire : IBanCaWire
{
    /// <summary>The jackpot history's type of the dragon's jackpot: the cell's dragon icon (P/JackpotCellHistory1999_e341dc50.prefab:279-301).</summary>
    public const string GrandJackpot = "GRAND";

    /// <summary>The jackpot history's type of the golden god's jackpot (§7).</summary>
    public const string FortuneJackpot = "FORTUNE";

    /// <summary>The jackpot history's type of the silver god's jackpot (§7).</summary>
    public const string MajorJackpot = "MAJOR";

    /// <summary>Each jackpot's pops in the history: the type the bundle asks and its rows carry, by the pops' cause (§7).</summary>
    private static readonly IReadOnlyDictionary<string, BanCaPopCause> CauseOfType = new Dictionary<string, BanCaPopCause>(StringComparer.Ordinal)
    {
        [GrandJackpot] = BanCaPopCause.DragonBall,
        [FortuneJackpot] = BanCaPopCause.GoldenGod,
        [MajorJackpot] = BanCaPopCause.SilverGod,
    };

    /// <summary>
    /// "Avatar{n−1}" of the player's avatar id n (<see cref="AvatarUrls.IdFor"/>: the one it chose, 1..20, else the default its id gives —
    /// the index of every other game's "avatar_NN"); an id the atlas does not hold, "Avatar0" (§2.1).
    /// </summary>
    public string AvatarOf(long playerId, short? avatarId) => BanCaHaiThanFrames.Avatar(AvatarUrls.IdFor(playerId, avatarId));

    /// <summary>1007 <c>{am}</c>: the dragon's jackpot (room 3) — the gods' two are 1012's (§2.2).</summary>
    public JsonObject LobbyJackpots(IReadOnlyDictionary<RoomKind, long> amounts) =>
        BanCaHaiThanFrames.LobbyJackpot(amounts.GetValueOrDefault(RoomKind.Dragon));

    /// <summary>
    /// The banner of the pop's jackpot, by its cause (§6): the dragon's (32), the golden god's (79), the silver god's (39); none for another —
    /// the bundle would drop its notice anyway.
    /// </summary>
    public JsonObject? JackpotNotice(int requestId, BanCaPopNotice pop)
    {
        ArgumentNullException.ThrowIfNull(pop);
        int? banner = pop.Cause switch
        {
            BanCaPopCause.DragonBall => BanCaHaiThanFrames.DragonBanner,
            BanCaPopCause.GoldenGod => BanCaHaiThanFrames.GoldenGodBanner,
            BanCaPopCause.SilverGod => BanCaHaiThanFrames.SilverGodBanner,
            _ => null,
        };
        return banner is { } kind ? BanCaHaiThanFrames.JackpotNotice(requestId, pop.DisplayName, pop.Amount, kind) : null;
    }

    /// <summary>1012 / 2034 <c>{kind, am}</c>, the golden god's then the silver god's (§2.2): one object each, never an array.</summary>
    public IReadOnlyList<JsonObject> GodJackpots(int requestId, IReadOnlyDictionary<BanCaPot, long> gods)
    {
        ArgumentNullException.ThrowIfNull(gods);
        var frames = new List<JsonObject>(2);
        if (gods.TryGetValue(BanCaPot.Golden, out var golden))
        {
            frames.Add(BanCaHaiThanFrames.GodJackpot(requestId, BanCaHaiThanFrames.GoldenGodBanner, golden));
        }

        if (gods.TryGetValue(BanCaPot.Silver, out var silver))
        {
            frames.Add(BanCaHaiThanFrames.GodJackpot(requestId, BanCaHaiThanFrames.SilverGodBanner, silver));
        }

        return frames;
    }

    /// <summary><c>jpifn</c> <c>{"79", "39"}</c>: where each god's jackpot is full — both, or none when a row lacks its ceiling (§2.1).</summary>
    public JsonObject WithGodCeilings(JsonObject frame, IReadOnlyList<BanCaPotRow> pots)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(pots);
        return pots.FirstOrDefault(pot => pot.Pot == BanCaPot.Golden)?.FullAt is { } golden
            && pots.FirstOrDefault(pot => pot.Pot == BanCaPot.Silver)?.FullAt is { } silver
                ? BanCaHaiThanFrames.WithGodCeilings(frame, golden, silver)
                : frame;
    }

    /// <summary>The golden god's items (§5); the silver god drops none — a 2042 to it would break the client's god.</summary>
    public JsonObject? GodItems(GodVisit visit, IReadOnlyList<(int ItemId, short Seat, long Won)> items)
    {
        ArgumentNullException.ThrowIfNull(visit);
        ArgumentNullException.ThrowIfNull(items);
        return visit.Golden && items.Count > 0 ? BanCaHaiThanFrames.GodItems(items) : null;
    }

    /// <summary><c>{w: true, r: [{staId, wam}]}</c> (§5).</summary>
    public JsonObject? GodPopped(short winner, long amount) => BanCaHaiThanFrames.GodPopped(winner, amount);

    /// <summary><c>{}</c>: the client's current god plays its vanishing, whichever it is (F9/T343/GodManager1999.js:65-69; §5).</summary>
    public JsonObject? GodGone() => BanCaHaiThanFrames.GoldenGodGone();

    /// <summary><c>{}</c>: the popup's waiting screen ends (§9).</summary>
    public JsonObject? AutoBot() => BanCaHaiThanFrames.AutoBot();

    /// <summary>2002 with <c>lpf</c> always, empty without a parade (§4.4).</summary>
    public JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats) => BanCaHaiThanFrames.Board(serverTime, room, seats);

    /// <summary>Along its path (<c>ip</c> 1..3, never <c>isL</c>: F9/T342/gfDragon.js:14-17, 87; §5).</summary>
    public BanCaFishShown Dragon(BanCaFishShown dragon, DragonVisit visit) => dragon with { PathId = visit.Path };

    /// <summary>
    /// <c>/jackpothistory/fish</c>: the bundle asks <c>API_URL + "jackpothistory/fish"</c> (F9/T335/PopupJackpotHistory1999.js:25;
    /// F9/T226/gfJackpotHistory.js:94-124) and the portal's API_URL is "", the page's own root — measured on the portal at step B5 (§7).
    /// </summary>
    public string JackpotHistoryPath => "/jackpothistory/fish";

    /// <summary>
    /// The jackpots <c>type</c> names — the bundle sends "GRAND-MAJOR-FORTUNE"; none named: all three — the dragon's (GRAND, room 3), the
    /// golden god's (FORTUNE) and the silver god's (MAJOR) of room 4, each with its virtual pops while its board is on (step P4d); no
    /// <c>roomType</c> is sent. Of the levels <c>betIds</c> names; each row typed by its pop's jackpot (§7). None of them named: no page.
    /// </summary>
    public BanCaJackpotAsk? JackpotAsk(IQueryCollection query)
    {
        var types = query["type"].ToString();
        var causes = (types.Length == 0 ? CauseOfType.Keys : types.Split('-').Where(CauseOfType.ContainsKey))
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(type => CauseOfType[type], type => type);
        return causes.Count > 0
            ? new BanCaJackpotAsk(RoomKind.Dragon, BanCaRest.Levels(query["betIds"].ToString()), GrandJackpot) { Causes = causes }
            : null;
    }
}
