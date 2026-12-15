using System.Text.Json.Nodes;

namespace Platform.Protocol.BanCa;

/// <summary>A player as the lobby's 1001 shows them (docs/HOP-DONG-BAN-CA.md §3.2).</summary>
/// <param name="Avatar">"avatar_NN", NN 01..20: the frame of that name (CC/r001/utils2.ts:245-275), the lobby's own avatar.</param>
/// <param name="Wallet">The main balance, in coins: the lobby's label shows it as is.</param>
public sealed record BanCaLobbyPlayer(long PlayerId, string Name, string Avatar, long Wallet);

/// <summary>A seat as 2002's <c>lu</c> and 2003 show it (docs §4.3; CC/r054/gfPlayer.ts:80-124).</summary>
/// <param name="Wallet">What the seat's session holds: its escrow. Never null (Big.js throws on it).</param>
/// <param name="BulletLevel">The level its gun shows; 0 for the player's own seat — the client takes the one it remembers.</param>
public sealed record BanCaSeatShown(short Seat, long PlayerId, string Name, string Avatar, long Wallet, long BulletLevel)
{
    /// <summary>The bet of the laser the player holds, or null: the gun its client shows again (gfGunSkillController.ts:111-127, 290-302).</summary>
    public long? LaserBet { get; init; }

    /// <summary>Room 3 while a dragon swims: the seat's balls of its visit (<c>dgbtyp</c>, its tray rebuilt: gfDragonEffectLayer.ts:101-116); else null.</summary>
    public int? DragonBalls { get; init; }

    /// <summary>The frog gun the player holds — its bullets left, its bet, its end (server ms) — or null (docs §11).</summary>
    public (int Left, long Bet, long EndsAt)? FrogGun { get; init; }
}

/// <summary>A fish on the wire (docs §5.2): its id (≥ 1), its kind, its BuildTick on the server's clock and its whole path.</summary>
public sealed record BanCaFishShown(long FishId, int Kind, long BuildTick, IReadOnlyList<(double X, double Y)> Points)
{
    /// <summary>The king's payout and level (<c>po</c>, <c>lvl</c>: LeaderFish1993.ts:82-88); null for every other fish.</summary>
    public (int Payout, int Level)? King { get; init; }

    /// <summary>The dragon's side (<c>isL</c>: it swims in from the right when true, gfDragon.ts:58); null for every other fish.</summary>
    public bool? FromLeft { get; init; }

    /// <summary>The golden frog's state (<c>stt</c> 0..7, GoldenFrog1993.ts:142-213); null for every other fish.</summary>
    public int? FrogState { get; init; }

    /// <summary>
    /// A lucky fish's times (<c>mul</c> 2..5: its ring of light, gfBaseFish.js:120, 195-202 of the gen-B client); null for every other
    /// fish. Only Hải Thần's world makes lucky fish.
    /// </summary>
    public int? Lucky { get; init; }

    /// <summary>
    /// The dragon's path (<c>ip</c> 1..3, gfDragon.js:87 of the gen-B client) where its bundle reads it in place of <see cref="FromLeft"/>, the
    /// golden god's (1..12, F9/T343/GoldenGod1999.js:83, 92-95); else null.
    /// </summary>
    public int? PathId { get; init; }

    /// <summary>
    /// A god's time on the screen, in ms (<c>dur</c>: the golden god's life, the silver god's speed over its two points —
    /// F9/T343/GoldenGod1999.js:82; F9/T343/SilverGod1999.js:15-20; the key F9/T343/GoldenGodConfig1999.js:144-146); null for every other
    /// fish. Only Hải Thần's room 4 makes gods.
    /// </summary>
    public int? Duration { get; init; }
}

/// <summary>A parade under way as 2002 shows it: its kind, its slots in order (a dead one at kind −1), its anchor (<c>pttl</c>).</summary>
public sealed record BanCaParadeShown(int Kind, IReadOnlyList<(long FishId, int Kind)> Slots, long Anchor)
{
    /// <summary>
    /// The items still on a boss of the parade, by its fish id (<c>lItm</c> of its slot: Trấn Hải Thần's, gfMiniBoss33.js:182-185 of the
    /// gen-B client); none for every other slot. Only Hải Thần's parades carry a boss.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<int>> Items { get; init; } = NoItems;

    private static readonly IReadOnlyDictionary<long, IReadOnlyList<int>> NoItems = new Dictionary<long, IReadOnlyList<int>>();
}

/// <summary>2002's <c>rd</c>: the scene, the fish still swimming, and the parade under way if any.</summary>
public sealed record BanCaRoomShown(int Scene, IReadOnlyList<BanCaFishShown> Fish, BanCaParadeShown? Parade);

/// <summary>
/// Bắn Cá's frames, each spelled as the client reads it (docs/HOP-DONG-BAN-CA.md). A frame is <c>{requestId, content}</c>:
/// <c>requestId</c> an integer (the client compares 3999, 3000, 2019 with <c>===</c>, gfNetworkSocket.ts:130-138), <c>content</c>
/// a map — 1007's an array. Down, the client renames every key through gfNetworkKeyMap (<c>map[k] || k</c>,
/// gfNetworkParser.ts:84-97): these builders send the short keys. Never a nil money field, never an ext type, never
/// <c>cpm</c>/<c>pek</c> (they switch the client to XOR, gfNetworkSocket.ts:109-145). Numbers are integers within ±(2^53 − 1).
/// </summary>
public static class BanCaFrames
{
    /// <summary>What the info popup's "Hũ Rồng" page shows, six labels (F/r002/ValuePageInfo1993.ts:26-31): 0 until the dragon room.</summary>
    public static readonly IReadOnlyList<long> NoDragonJackpots = [0, 0, 0, 0, 0, 0];

    /// <summary>
    /// The lobby's jackpot labels before the jackpots exist (docs §3.3): one entry per room, 3 and 4 above all — a 2033 in room
    /// 4 reads its own entry unguarded (F/r002/DataStore1993.ts:51-56).
    /// </summary>
    public static readonly IReadOnlyList<(int Kind, long Amount)> NoJackpots = [(1, 0), (3, 0), (4, 0)];

    /// <summary>3999: the pong — any frame with that id (CC/r056/gfNetworkParser.ts:26-33).</summary>
    public static JsonObject Pong() => Frame(BanCaWire.Ping, new JsonObject());

    /// <summary>3000 <c>{code}</c>: the client closes and never comes back (gfNetworkSocket.ts:191-210); the raw key <c>code</c>.</summary>
    public static JsonObject Kick(int code) => Frame(BanCaWire.Kick, new JsonObject { ["code"] = Int(code) });

    /// <summary>2019: sent away for doing nothing — popup 207, back to the lobby (gfNetworkSocket.ts:138,224-227).</summary>
    public static JsonObject SentAwayIdle() => Frame(BanCaWire.GameIdle, new JsonObject());

    /// <summary>2029 <c>{code}</c>: a refusal in the room, shown as a popup with its own words (docs §14; 205 sends 2008 on OK).</summary>
    public static JsonObject GameError(int code) => Frame(BanCaWire.GameError, new JsonObject { ["code"] = Int(code) });

    /// <summary>1002 <c>{code}</c>: a refusal the lobby shows as a popup with its own words (docs §14).</summary>
    public static JsonObject SystemMessage(int code) => Frame(BanCaWire.SystemMessage, new JsonObject { ["code"] = Int(code) });

    /// <summary>
    /// 1001, the answer to every 1031 (docs §3.1–§3.2; CC/r044/gfMainController.ts:259-267): every key is copied into the client's
    /// <c>selfInfo</c>. <c>nn</c> a string (<c>.slice</c>, CC/r057/gfUtilities.ts:170-175), <c>wl</c> a number (F/r005/LobbyLayer1993.ts:
    /// 168-170), <c>toc</c> "VND" (else popup 107 without words, gfMainController.ts:588-601), <c>iuig</c> false (true waits for a
    /// 1006 the server never pushes).
    /// </summary>
    public static JsonObject LobbyLogin(BanCaLobbyPlayer player, long serverTime, IReadOnlyList<long> betConfig, IReadOnlyList<long> dragonJackpots)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Frame(BanCaWire.LobbyLogin, new JsonObject
        {
            ["st"] = Int(serverTime),
            ["nn"] = player.Name,
            ["wl"] = Int(player.Wallet),
            ["av"] = player.Avatar,
            ["uid"] = Int(player.PlayerId),
            ["toc"] = "VND",
            ["cr"] = Int(1),
            ["jpif"] = Ints(dragonJackpots),
            ["iuig"] = false,
            ["bc"] = Ints(betConfig),
        });
    }

    /// <summary>
    /// 1005, the answer to the app shown again in the lobby (CC/r054/gfLobbyLayer.ts:95-97): <c>wl</c> required, with <c>toc</c>,
    /// <c>cr</c> and <c>jpif</c> as in 1001.
    /// </summary>
    public static JsonObject LobbyResume(long wallet, IReadOnlyList<long> dragonJackpots) =>
        Frame(BanCaWire.LobbyResume, new JsonObject
        {
            ["wl"] = Int(wallet),
            ["toc"] = "VND",
            ["cr"] = Int(1),
            ["jpif"] = Ints(dragonJackpots),
        });

    /// <summary>1007: an ARRAY of <c>{kind, am}</c> (F/r002/MainController1993.ts:88-93; F/r005/LobbyLayer1993.ts:135-146).</summary>
    public static JsonObject LobbyJackpots(IReadOnlyList<(int Kind, long Amount)> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var list = new JsonArray();
        foreach (var (kind, amount) in jackpots)
        {
            list.Add(new JsonObject { ["kind"] = Int(kind), ["am"] = Int(amount) });
        }

        return new JsonObject { ["requestId"] = Int(BanCaWire.LobbyJackpot), ["content"] = list };
    }

    /// <summary>
    /// 1008 (a lobby) or 2036 (a desk) <c>{typ: 1, data: [name, 32|64, amount]}</c> (docs §12.3): the boss's kind picks the dragon's or
    /// the frog's banner (F/r009/NotifyJackpot1993.ts:50-54), not shown to the player of that name (CC/r044/gfNotifyController.ts:72-77);
    /// the amount is converted and formatted by the client (CC/r056/gfNetworkParser.ts:125-136).
    /// </summary>
    public static JsonObject JackpotNotice(int requestId, string name, int bossKind, long amount) =>
        Frame(requestId, new JsonObject
        {
            ["typ"] = Int(BanCaWire.JackpotNotice),
            ["data"] = new JsonArray(JsonValue.Create(name), Int(bossKind), Int(amount)),
        });

    /// <summary>2044: the dragon is coming — a banner and the ball trays; its content is not read (CC/r043/gfDragonNetworkController.ts:47-49).</summary>
    public static JsonObject DragonWarning() => Frame(BanCaWire.GameBossWarning, new JsonObject());

    /// <summary>
    /// 2042 for the dragon: an ARRAY of <c>{staId, dgbtyp}</c>, each seat's new total of balls of the visit — the balls fly from the
    /// dragon's head to its tray (CC/r043/gfDragonEffectLayer.ts:166-183). Never without a dragon on the client: it throws.
    /// </summary>
    public static JsonObject DragonBalls(IReadOnlyList<(short Seat, int Balls)> seats)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var list = new JsonArray();
        foreach (var (seat, balls) in seats)
        {
            list.Add(new JsonObject { ["staId"] = Int(seat), ["dgbtyp"] = Int(balls) });
        }

        return new JsonObject { ["requestId"] = Int(BanCaWire.GameBossAward), ["content"] = list };
    }

    /// <summary>
    /// 2043 for the dragon (gfDragonEffectLayer.ts:192-205): popped (<c>w</c> true, <c>staId</c> the winner) or gone; <c>r</c> ALWAYS an
    /// array of <c>{staId, wam, dgbtyp}</c> — seats the client has (it reads each one's player unguarded): the winner's <c>wam</c> the
    /// jackpot, the others' what their balls paid.
    /// </summary>
    public static JsonObject DragonEnd(short? winner, IReadOnlyList<(short Seat, long Won, int Balls)> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var list = new JsonArray();
        foreach (var (seat, won, balls) in result)
        {
            list.Add(new JsonObject { ["staId"] = Int(seat), ["wam"] = Int(won), ["dgbtyp"] = Int(balls) });
        }

        var content = new JsonObject { ["w"] = winner is not null };
        if (winner is { } seatOfWinner)
        {
            content["staId"] = Int(seatOfWinner);
        }

        content["r"] = list;
        return Frame(BanCaWire.GameBossEnd, content);
    }

    /// <summary>
    /// 2042 for the golden frog (docs §11): an OBJECT — the frog to <paramref name="state"/> (0..7), an item to the seat
    /// (<paramref name="item"/> 1 coins from its body, 2..4 an armour piece, 0 five fragments; seat −1: a piece with no reward), the
    /// money in it; <paramref name="roared"/> only on the step to state 2 — the roar's fish and their pay, <c>grw</c> their sum
    /// (EffectGoldenFrog1993.ts:97-160; gfEffectLayer.ts:155-174). Any other step leaves <c>lf</c> out.
    /// </summary>
    public static JsonObject FrogAward(short seat, int state, int item, long won, long bet, IReadOnlyList<(long FishId, long Won)>? roared)
    {
        var content = new JsonObject { ["staId"] = Int(seat), ["stt"] = Int(state), ["iid"] = Int(item), ["grw"] = Int(won), ["bmul"] = Int(bet) };
        if (roared is not null)
        {
            content["lf"] = Killed(roared);
        }

        return Frame(BanCaWire.GameBossAward, content);
    }

    /// <summary>
    /// 2043 for the golden frog popped (docs §11): <c>{w: true, r: {staId, wam, iids: [], skInf: {sid: 64, br, bmul, ttl}}}</c> — <c>r</c>
    /// and its <c>skInf</c> OBJECTS, <c>br</c> above 0 (PearlFrog1993.ts:45-84; gfGunSkillController.ts:197-201; FrogGun1993.ts:198-200).
    /// </summary>
    public static JsonObject FrogPopped(short winner, long amount, int gunBullets, long gunBet, long gunEndsAt) =>
        Frame(BanCaWire.GameBossEnd, new JsonObject
        {
            ["w"] = true,
            ["r"] = new JsonObject
            {
                ["staId"] = Int(winner),
                ["wam"] = Int(amount),
                ["iids"] = new JsonArray(),
                ["skInf"] = new JsonObject { ["sid"] = Int(BanCaWire.FrogGunSkill), ["br"] = Int(gunBullets), ["bmul"] = Int(gunBet), ["ttl"] = Int(gunEndsAt) },
            },
        });

    /// <summary>2043 <c>{w: false}</c> for the golden frog: it goes (its winner left), no <c>r</c> (EffectGoldenFrog1993.ts:290-324).</summary>
    public static JsonObject FrogGone() => Frame(BanCaWire.GameBossEnd, new JsonObject { ["w"] = false });

    /// <summary>2057 <c>{sid: 64, ttl}</c>: the frog gun's end on the server's clock — its countdown starts (FrogGun1993.ts:88-131).</summary>
    public static JsonObject FrogGunTime(long endsAt) =>
        Frame(BanCaWire.GameFrogGunTime, new JsonObject { ["sid"] = Int(BanCaWire.FrogGunSkill), ["ttl"] = Int(endsAt) });

    /// <summary>2056 <c>{staId, grw: 0}</c>: the seat's frog gun hidden — its time is up, or its bullets are spent (GunSkillController1993.ts:164-183).</summary>
    public static JsonObject FrogGunGone(short seat) =>
        Frame(BanCaWire.GameFrogGunGone, new JsonObject { ["staId"] = Int(seat), ["grw"] = Int(0) });

    /// <summary>2033 <c>{am}</c>: the room's jackpot (rooms 3 and 4; not converted): room 4 also writes 1007's entry of its room.</summary>
    public static JsonObject RoomJackpot(long amount) => Frame(BanCaWire.GameJackpot, new JsonObject { ["am"] = Int(amount) });

    /// <summary>
    /// 1006 <c>{url, tok, kind}</c> (CC/r055/gfBaseConfig.ts:330-333; CC/r044/gfMainController.ts:269-281): the client loads the room,
    /// closes the lobby socket and opens <c>url</c> with <c>tok</c> as its subprotocol, as is.
    /// </summary>
    public static JsonObject RoomInfo(string url, string ticket, int kind) =>
        Frame(BanCaWire.LobbyRoomInfo, new JsonObject { ["url"] = url, ["tok"] = ticket, ["kind"] = Int(kind) });

    // -----------------------------------------------------------------------------------------------------------------
    // The desk (docs §4–§5)
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>The fire rates the client uses unless told otherwise (CC/r044/gfDataStore.ts:86-89): turbo, normal, in seconds.</summary>
    public static readonly IReadOnlyList<double> FireSpeed = [0.15, 0.25];

    /// <summary>Seconds before the auto-fire changes its target (gfDataStore.ts default).</summary>
    public const long TargetSeconds = 5;

    /// <summary>
    /// 2001, the answer to 3001 (docs §4.2; CC/r044/gfDataStore.ts:160-169): every key is copied into <c>selfInfo</c>. <c>staId</c>
    /// before any 2002 — who is "me", and the screen turned for seats 2 and 3; <c>bc</c> the room's levels, at most 10, rising, as
    /// long in every room. <c>lItm</c> empty as the client's own default (gfDataStore.ts:54); never <c>iInf</c>, <c>cpm</c>,
    /// <c>pek</c> or <c>ubc</c>.
    /// </summary>
    public static JsonObject GameLogin(short seat, long deskId, int room, IReadOnlyList<long> bets, IReadOnlyList<long> dragonJackpots) =>
        Frame(BanCaWire.GameLogin, new JsonObject
        {
            ["staId"] = Int(seat),
            ["dId"] = Int(deskId),
            ["bc"] = Ints(bets),
            ["kind"] = Int(room),
            ["fs"] = new JsonArray(JsonValue.Create(FireSpeed[0]), JsonValue.Create(FireSpeed[1])),
            ["tgt"] = Int(TargetSeconds),
            ["lItm"] = new JsonArray(),
            ["toc"] = "VND",
            ["cr"] = Int(1),
            ["jpif"] = Ints(dragonJackpots),
        });

    /// <summary>
    /// 2002 (docs §4.3, §5.3): the clock (<c>st</c>), the room — its scene, every fish still swimming with its own BuildTick and
    /// path, the parade under way with its dead slots at −1 — and every seat. The client clears its fish and its bullets, then
    /// builds the room from this: the one frame that places fish where the server has them.
    /// </summary>
    public static JsonObject Board(long serverTime, BanCaRoomShown room, IReadOnlyList<BanCaSeatShown> seats)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(seats);
        var data = new JsonObject { ["skd"] = Int(room.Scene), ["lf"] = Fish(room.Fish) };
        if (room.Parade is { } parade)
        {
            data["pkd"] = Int(parade.Kind);
            data["lpf"] = Slots(parade.Slots, parade.Items);
            data["pttl"] = Int(parade.Anchor);
        }
        else
        {
            data["pkd"] = Int(-1);
        }

        var players = new JsonArray();
        foreach (var seat in seats)
        {
            players.Add(Player(seat));
        }

        return Frame(BanCaWire.GameBoard, new JsonObject { ["st"] = Int(serverTime), ["rd"] = data, ["lu"] = players });
    }

    /// <summary>2003: a player sat down, told to those already seated (CC/r044/gfMainController.ts:399-401).</summary>
    public static JsonObject PlayerEnter(BanCaSeatShown seat) => Frame(BanCaWire.GamePlayerEnter, Player(seat));

    /// <summary>2008 <c>{staId}</c>: a seat emptied — told to everyone at the desk, the leaver too (gfMainController.ts:403-408).</summary>
    public static JsonObject Exit(short seat) => Frame(BanCaWire.GameExit, new JsonObject { ["staId"] = Int(seat) });

    /// <summary>2006: a BARE array of fish (CC/r044/gfMainController.ts:344-346; gfFishManager.ts:52-61).</summary>
    public static JsonObject CreateFish(IReadOnlyList<BanCaFishShown> fish) =>
        new() { ["requestId"] = Int(BanCaWire.GameCreateFish), ["content"] = Fish(fish) };

    /// <summary>
    /// 2022 <c>{pkd, lf, skd}</c>: a parade starts (docs §5.4); the fish of the screen flee, the parade's arrive 4 s after the
    /// frame. Never a <c>buildTick</c>: on parade 3 it delays the row fish by 4 s (gfFishGroupHelper.ts:104-120).
    /// </summary>
    public static JsonObject ParadeStart(int paradeKind, IReadOnlyList<(long FishId, int Kind)> slots, int scene) =>
        Frame(BanCaWire.GameParadeStart, new JsonObject { ["pkd"] = Int(paradeKind), ["lf"] = Slots(slots), ["skd"] = Int(scene) });

    /// <summary>2028 <c>{skd}</c>: the parade is over (docs §5.4) — never a <c>pkd</c>, it would lock the freeze button.</summary>
    public static JsonObject ChangeRound(int scene) => Frame(BanCaWire.GameChangeRound, new JsonObject { ["skd"] = Int(scene) });

    /// <summary>2037 <c>{staId, wl}</c>: a seat's balance, absolute (docs §8.1).</summary>
    public static JsonObject Wallet(short seat, long wallet) => Frame(BanCaWire.GameWallet, new JsonObject { ["staId"] = Int(seat), ["wl"] = Int(wallet) });

    /// <summary>
    /// 2005 to the OTHER seats (docs §6.2; CC/r054/gfGameLayer.ts:72-76, gfPlayer.ts:192-216): the shot as they draw it — <c>ag</c>
    /// as the shooter sent it, a number (the client adds 180 for a shooter shown on top), <c>bmul</c> the gun it shows, <c>lfid</c>
    /// the fish its bullet follows. The shooter's own echo would be dropped (gfMainController.ts:335-337): it is not sent.
    /// </summary>
    public static JsonObject Fire(short seat, double angle, long bet, long lockedFish, long bulletId, long fireType) =>
        Fire(seat, angle, bet, lockedFish, bulletId, fireType, null);

    /// <summary>2005 to the other seats; a skill gun's shot with its <c>sid</c> — the frog gun's 64 shows its bullet (F/r005/PlayerLayer1993.ts:47-50).</summary>
    public static JsonObject Fire(short seat, double angle, long bet, long lockedFish, long bulletId, long fireType, int? skill)
    {
        var content = new JsonObject
        {
            ["staId"] = Int(seat),
            ["ag"] = JsonValue.Create(angle),
            ["bmul"] = Int(bet),
            ["lfid"] = Int(lockedFish),
            ["bid"] = Int(bulletId),
            ["fty"] = Int(fireType),
        };
        if (skill is { } sid)
        {
            content["sid"] = Int(sid);
        }

        return Frame(BanCaWire.GameFire, content);
    }

    /// <summary>
    /// 2007 of a free bullet of the frog gun (docs §11): <c>grw</c> with the gun's multiplier in it. Its shooter's copy alone carries
    /// <c>skInf {sid: 64, br}</c> — the bullets left, which the client takes as its count (GunSkillController1993.ts:123-163) — and
    /// <c>mulier</c>, the gun's multiplier (CoinLabelFrogGun1993.ts:24,60-79): another client given them throws
    /// (EffectLayer1993.ts:60-77). <c>fid</c> 0 with <c>grw</c> 0: a miss, told to its shooter only, for the count.
    /// </summary>
    public static JsonObject CannonCaught(short seat, long fishId, long won, long bet, long wallet, (int Left, int Boost)? shooter)
    {
        var frame = Caught(seat, fishId, won, bet, wallet);
        if (shooter is { } mine)
        {
            var content = frame["content"]!.AsObject();
            content["skInf"] = new JsonObject { ["sid"] = Int(BanCaWire.FrogGunSkill), ["br"] = Int(mine.Left) };
            content["mulier"] = Int(mine.Boost);
        }

        return frame;
    }

    /// <summary>
    /// 2007 for a catch, to the whole desk (docs §7.2; F/r002/FishManager1993.ts:96-133): the fish dies on every screen; <c>staId</c>
    /// is required with a reward (gfEffectLayer.ts:271-272); <c>grw</c> the money it paid, <c>bmul</c> the bullet's level (the
    /// effects scale on their ratio); <c>wl</c> the catcher's balance, read by the others only. A miss sends nothing.
    /// </summary>
    public static JsonObject Caught(short seat, long fishId, long won, long bet, long wallet) => Caught(seat, fishId, won, bet, wallet, null, null);

    /// <summary>
    /// 2007 for a special catch (docs §7.2, §9): <paramref name="along"/> the fish it took along as <c>lf</c> <c>[{fid, grw}]</c> —
    /// required, an array even if empty, for the king and a school's leader (FishManager1993.ts:102-108); <paramref name="skill"/>
    /// the gun it grants, <c>sid</c> at the top (the squid's laser: 1, gfBaseFish.ts:176-206).
    /// </summary>
    public static JsonObject Caught(short seat, long fishId, long won, long bet, long wallet, IReadOnlyList<(long FishId, long Won)>? along, int? skill)
    {
        var content = new JsonObject
        {
            ["fid"] = Int(fishId),
            ["staId"] = Int(seat),
            ["grw"] = Int(won),
            ["bmul"] = Int(bet),
            ["wl"] = Int(wallet),
        };
        if (along is not null)
        {
            content["lf"] = Killed(along);
        }

        if (skill is { } sid)
        {
            content["sid"] = Int(sid);
        }

        return Frame(BanCaWire.GameCatchFish, content);
    }

    /// <summary>
    /// 2014 down, to the whole desk (docs §9.1, §9.2): a skill's fish, dead — the laser's beam (<c>sid</c> 1, with the angle it fired
    /// at; ALWAYS answered, or the gun stays locked, gfOneShotGunSkill.ts:43) or the bomb's blast (<c>sid</c> 5, gfEffectLayer.ts:155-174).
    /// <c>ttr</c> the whole of it, added once to the shooter's gold.
    /// </summary>
    public static JsonObject Skill(short seat, int skill, double? angle, IReadOnlyList<(long FishId, long Won)> killed, long total, long bet, long wallet)
    {
        var content = new JsonObject
        {
            ["sid"] = Int(skill),
            ["staId"] = Int(seat),
            ["lf"] = Killed(killed),
            ["ttr"] = Int(total),
            ["bmul"] = Int(bet),
            ["wl"] = Int(wallet),
        };
        if (angle is { } ag)
        {
            content["ag"] = JsonValue.Create(ag);
        }

        return Frame(BanCaWire.GameSkill, content);
    }

    /// <summary>2055 <c>{fid, po, lvl}</c>: the king's payout grew (docs §5.5; LeaderFish1993.ts:155-201).</summary>
    public static JsonObject KingPayout(long fishId, int payout, int level) =>
        Frame(BanCaWire.GameKingPayout, new JsonObject { ["fid"] = Int(fishId), ["po"] = Int(payout), ["lvl"] = Int(level) });

    private static JsonObject Player(BanCaSeatShown seat) => new JsonObject
    {
        ["staId"] = Int(seat.Seat),
        ["uid"] = Int(seat.PlayerId),
        ["nn"] = seat.Name,
        ["av"] = seat.Avatar,
        ["wl"] = Int(seat.Wallet),
        ["bmul"] = Int(seat.BulletLevel),
        // The guns a player holds (initGunSkillData reads an array of {SkillID, BulletRemain, BulletMultiple}): a laser, one shot.
        ["skInf"] = Guns(seat),
    }.WithDragonBalls(seat.DragonBalls);

    /// <summary>The guns a player holds, an ARRAY (initGunSkillData; an object throws, GunSkillController1993.ts:50-53): the laser, the frog gun.</summary>
    private static JsonArray Guns(BanCaSeatShown seat)
    {
        var guns = new JsonArray();
        if (seat.LaserBet is { } laserBet)
        {
            guns.Add(new JsonObject { ["sid"] = Int(BanCaWire.LaserSkill), ["br"] = Int(1), ["bmul"] = Int(laserBet) });
        }

        if (seat.FrogGun is { } gun)
        {
            guns.Add(new JsonObject { ["sid"] = Int(BanCaWire.FrogGunSkill), ["br"] = Int(gun.Left), ["bmul"] = Int(gun.Bet), ["ttl"] = Int(gun.EndsAt) });
        }

        return guns;
    }

    private static JsonObject WithDragonBalls(this JsonObject player, int? balls)
    {
        if (balls is { } count)
        {
            player["dgbtyp"] = Int(count);
        }

        return player;
    }

    internal static JsonArray Killed(IReadOnlyList<(long FishId, long Won)> killed)
    {
        var list = new JsonArray();
        foreach (var (fishId, won) in killed)
        {
            list.Add(new JsonObject { ["fid"] = Int(fishId), ["grw"] = Int(won) });
        }

        return list;
    }

    private static JsonArray Fish(IReadOnlyList<BanCaFishShown> fish)
    {
        var list = new JsonArray();
        foreach (var one in fish)
        {
            var points = new JsonArray();
            foreach (var (x, y) in one.Points)
            {
                points.Add(new JsonObject { ["x"] = JsonValue.Create(x), ["y"] = JsonValue.Create(y) });
            }

            var shown = new JsonObject
            {
                ["fid"] = Int(one.FishId),
                ["fkd"] = Int(one.Kind),
                ["bt"] = Int(one.BuildTick),
                ["pos"] = points,
                ["tf"] = Int(0),
                ["etf"] = Int(0),
            };
            if (one.King is { } king)
            {
                shown["po"] = Int(king.Payout);
                shown["lvl"] = Int(king.Level);
            }

            if (one.FromLeft is { } fromLeft)
            {
                shown["isL"] = fromLeft;
            }

            if (one.FrogState is { } state)
            {
                shown["stt"] = Int(state);
            }

            if (one.Lucky is { } lucky)
            {
                shown["mul"] = Int(lucky);
            }

            if (one.PathId is { } path)
            {
                shown["ip"] = Int(path);
            }

            if (one.Duration is { } duration)
            {
                shown["dur"] = Int(duration);
            }

            list.Add(shown);
        }

        return list;
    }

    private static JsonArray Slots(IReadOnlyList<(long FishId, int Kind)> slots, IReadOnlyDictionary<long, IReadOnlyList<int>>? items = null)
    {
        var list = new JsonArray();
        foreach (var (fishId, kind) in slots)
        {
            var slot = new JsonObject { ["fid"] = Int(fishId), ["fkd"] = Int(kind) };
            if (items is not null && items.TryGetValue(fishId, out var left))
            {
                slot["lItm"] = Ints([.. left.Select(item => (long)item)]);
            }

            list.Add(slot);
        }

        return list;
    }

    /// <summary>A frame <c>{requestId, content}</c>: shared with the frames one version alone reads (<see cref="HaiThan.BanCaHaiThanFrames"/>).</summary>
    internal static JsonObject Frame(int requestId, JsonObject content) => new() { ["requestId"] = Int(requestId), ["content"] = content };

    internal static JsonArray Ints(IReadOnlyList<long> values)
    {
        var list = new JsonArray();
        foreach (var value in values)
        {
            list.Add(Int(value));
        }

        return list;
    }

    internal static JsonValue Int(long value) => JsonValue.Create(value);
}
