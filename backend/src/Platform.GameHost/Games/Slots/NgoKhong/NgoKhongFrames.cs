using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NgoKhong;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;
using static Games.Slots.NgoKhong.NgoKhongSymbols;

namespace Platform.GameHost.Games.Slots.NgoKhong;

/// <summary>
/// Hắc Thoại Ngộ Không's frames, key for key as the recorded server sent them (ktek_slot_9831/_frompack/TutorialData9831.json,
/// called TDATA below — one session of 43 steps at bet "50"; docs/cong/go88/HOP-DONG-NGO-KHONG.md). Its client HAS
/// USE_SHORT_PARAM (Config9831.js:131), so every name is the short one and a step rides flat in <c>data</c>
/// (<see cref="Cc30SlotDialect.Short"/>, which GSS:815 reads as <c>t.data</c> and not <c>t.data[serviceId].data</c>) — TDATA's own
/// nesting is the tutorial file's wrapper, not the wire's. A boolean is "T"/"F"; a key the recording leaves out is left out
/// (<c>wa</c> at zero, <c>fRe</c> at zero, <c>rRe</c> with no respin owed, <c>fa</c> on a respin step). K = ktek_slot_9831/scripts.
/// </summary>
internal sealed class NgoKhongFrames : ICc30SlotFrames
{
    public const string ServiceId = "9831";

    /// <summary>Config9831.js:119 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>
    /// What the join tells the client of its big wins (Director.js:298-316 splits <c>eData</c> on "#", takes the part holding
    /// "bw" and reads its numbers): the chain totals, in bets, at which the client calls a win BIG, MEGA and SUPER. It MUST go
    /// out — K/T577/UIManager9831.js:36 reads <c>bigWinConfig[0]</c> with no guard, so a client joined without it throws on its
    /// first win — and these are the three the recorded session pays by (24.76 bets BIG, 53.64 and 73.70 MEGA, 105.30 SUPER).
    /// </summary>
    public const string BigWins = "bw:20;50;80";

    /// <summary>The names the client gives those three (TDATA <c>wt</c>, a text and not a number), with the bets each needs.</summary>
    private static readonly (int Bets, string Name)[] WinTypes = [(80, "SUPER"), (50, "MEGA"), (20, "BIG")];

    /// <summary>How many rows each reel has, reel by reel: all four here (Config9831.js:120 <c>TABLE_FORMAT: [4,4,4,4,4]</c>).</summary>
    private static readonly int[] Shape = [.. Enumerable.Repeat(NgoKhongSymbols.Rows, NgoKhongSymbols.Reels)];

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The join's <c>exD</c>: the eleven bet levels (<c>mb</c>, which Director.js:325-330 keys by the first character of each
    /// entry) and the big-win thresholds (<c>ed</c>). This version carries nothing from one session to the next, and its one
    /// extra level is not offered.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder([.. NgoKhongGame.Ladder.All.Select(bet => bet.TotalBet)]),
        ["ed"] = BigWins,
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = NgoKhongGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var session = shown.After;
        var board = shown.Board;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // s and ss (KHAO-SAT-KTEK.md §6.2: RESPIN/RESPIN_NORMAL/RESPIN_FREE 8/81/82; K/T578/FreeGameWriter9831.js:261 reads 82).
        var (state, sub) = shown.Command switch
        {
            PlayCommand.NormalSpin => (1, 1),
            PlayCommand.FreeSpin => (2, 2),
            _ => (8, session.Free ? 82 : 81),
        };
        frame["s"] = state;
        frame["ss"] = sub;
        frame["mx"] = Names(board.Cells);

        if (board.Wins.Count > 0)
        {
            frame["pl"] = Lines(board.Wins, bet);
        }

        var won = bet.Pay(board.WonCoins);
        if (won > 0)
        {
            frame["wa"] = won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        // fa counts the free SPINS alone; a respin of one adds nothing to it (TDATA: no step of subState 82 carries it).
        if (shown.Command == PlayCommand.FreeSpin && session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (session.ChainWonCoins > 0)
        {
            frame["cfa"] = bet.Pay(session.ChainWonCoins);
        }

        // 🔴 The client opens the free game on the step that ENDS the paid spin, and out of that frame alone: a frame with tw is left for
        // the respin (K/T578/MainGameWriter9831.js:164-245 makeScriptShowResults) and nothing of it is kept (DataStore9831.js formatData
        // puts each frame in playSession whole). So the award goes out with the spin that won it and, when Wukong destroyed something of
        // that spin, again with the last of its falls — what 622 was found to need on 28/12. Inside the free game a kill's three go out
        // with the kill, as recorded.
        var endsPaidSpin = !shown.Free && !board.Cascades;
        var awarded = endsPaidSpin ? session.FreeTotal : shown.FreeAwarded;
        if (awarded > 0)
        {
            frame["fg"] = awarded;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (board.Cascades)
        {
            frame["rRe"] = 1;
        }

        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        // The name of the win comes when the fall is over and the whole of it is big enough (TDATA v20, v23, v30, v39).
        if (!board.Cascades && Named(session.ChainWonCoins) is { } name)
        {
            frame["wt"] = name;
            frame["bwa"] = bet.Pay(session.ChainWonCoins);
        }

        Monsters(frame, board, session, bet);
        if (session.ErlangKilled)
        {
            frame["wPs"] = Boost(bet);
        }

        if (played.JackpotTier is { } tier)
        {
            // jpAmt and jp carry the POOL alone; Erlang Shen's wPs is a second number, which the client adds to the cutscene
            // itself (K/T578/FreeGameWriter9831.js:68-76 adds wonPrize to the jackpot it shows). TDATA v38: wat rises by
            // wa + jpAmt + wPs together.
            frame["jpAmt"] = played.JackpotWon;
            frame["jp"] = new JsonArray(
                (JsonNode)string.Create(
                    CultureInfo.InvariantCulture,
                    $"{((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier)};{played.JackpotWon.ToString("0.0", CultureInfo.InvariantCulture)}"));
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it: the client resumes from the board as it stands, the free
    /// spins left and what the session has paid (K/T578/SlotGameWriter9831.js:25-60 reads matrix, killedMonsters, winAmountPS).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = NgoKhongGame.Read(open.State);
        var bet = Bet(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        frame["s"] = session.Phase == NgoKhongPhase.Respin ? 8 : session.Free ? 2 : 1;
        frame["ss"] = session.Phase == NgoKhongPhase.Respin ? session.Free ? 82 : 81 : session.Free ? 2 : 1;
        frame["mx"] = Names(session.Cells);
        frame["nMx"] = Names(session.Paid);
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["fRe"] = session.FreeLeft;
            }

            if (session.FreeWonCoins > 0)
            {
                frame["fa"] = bet.Pay(session.FreeWonCoins);
            }
        }

        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        if (session.Phase == NgoKhongPhase.Respin)
        {
            frame["rRe"] = 1;
        }

        if (session.Killed.Count > 0)
        {
            frame["lGk"] = Killed(session.Killed);
        }

        if (session.ErlangKilled)
        {
            frame["wPs"] = Boost(bet);
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13).
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them: "index:mode:option:…", the index the one …Details is asked with. The paid
    /// spin is "normal", a free spin "free" and a respin the mode of the game it falls in, which is how the client labels its tabs.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var shown = NgoKhongGame.ReadShown(played.Shown);
            var mode = ModeOf(played.Command, shown);
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (cc-common T328/SlotHistorySummary.js:51-105).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long jackpot = 0;
        var total = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            var shown = NgoKhongGame.ReadShown(played.Shown);
            if (played.Command != PlayCommand.NormalSpin && shown.After.Free)
            {
                free += played.Won;
            }
            else
            {
                normal += played.Won;
            }

            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, shown.After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = ((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Hắc Thoại Ngộ Không with no step.");
        var bet = Bet(first.BetLevel, first.ExtraLevel, first.SessionId);
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = 0,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = total,
            ["selectedOption"] = 0,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// A step of the session as its detail shows it: the grid, the mode, the coin, the ways it paid, and — under
    /// <c>result.metaDataDetail</c>, which this client reads on EVERY step — the same reading of the board the live step carries
    /// (K/T580/SlotTableHistory9831.js:28-57 renderResult takes iCs, lGk, wPs, hPs, rFw out of it, :168-174 renderExtendData fg and
    /// tw; K/T580/BetDetailHistory9831.js:252 updateWinAmount reads wPs with no check at all, so the object has to be there even on a
    /// step that holds nothing). <c>latestWinJackpotInfo</c> is an ARRAY here: the same line reads <c>a[0].jackpotAmount</c>.
    /// 🔴 One file reads that field two ways — :253 as a list, and updateTitleJP (:202-231) as an object, <c>e.jackpotId.indexOf</c>.
    /// The second is dead in this version: it stands behind <c>titleJP &amp;&amp; listJP.length > 0</c>, and the scene that carries the
    /// component (K/KtekGames/cc-release-slot/cc-wukong-9831/g9831L.fire) serializes neither, so both keep the defaults the base class
    /// declares (T328/BetDetailHistory.js:29-30 <c>titleJP: cc.Node</c> = null, <c>listJP: [cc.SpriteFrame]</c> = empty). The list is
    /// what the live page proves: e2e/genb-ngokhong-flow.mjs walks to the pop's own page, the only one this field rides on.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = NgoKhongGame.ReadShown(played.Shown);
        var bet = Bet(played.BetLevel, played.ExtraLevel, played.SessionId);
        var board = shown.Board;
        var after = shown.After;

        // 🔴 A respin says so. The detail's left-hand list drops every step whose mode is "respin" and folds it into the spin before
        // it, reached by the two respin arrows (BetDetailHistory9831.js:85-87 `case "respin": continue;`, :106 reads the scroll to
        // know whether the page it is drawing is one); called "free" instead, a free game of five would list eight rows.
        var detail = new JsonObject();
        Monsters(detail, board, after, bet);
        if (shown.FreeAwarded > 0)
        {
            detail["fg"] = shown.FreeAwarded;
        }

        if (after.ErlangKilled)
        {
            detail["wPs"] = Boost(bet);
        }

        var item = new JsonObject
        {
            ["mode"] = ModeOf(played.Command, shown),
            ["matrixResult"] = Names(board.Cells),
            ["matrixFormat"] = Format(),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["bettingLines"] = 1,
            ["paylines"] = Lines(board.Wins, bet),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
        };
        if (played.JackpotTier is { } tier)
        {
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = ((ICc30SlotFrames)this).PoolKeyOf(played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            });
        }

        return item;
    }

    /// <summary>What Erlang Shen's death adds to the jackpot, in money: twice the pool's seed, paid by the house.</summary>
    private static long Boost(CoinBet bet) =>
        NgoKhongPlay.ErlangSeeds * NgoKhongGame.Pools.Seed(JackpotTier.Grand, bet);

    private static CoinBet Bet(int betLevel, int extraLevel, long sessionId) =>
        NgoKhongGame.Ladder.At(betLevel, extraLevel)
        ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Hắc Thoại Ngộ Không.");

    /// <summary>The monsters of the board, the blows struck on them and what they left (iCs, rFw, hPs, tw, lGk).</summary>
    private static void Monsters(JsonObject frame, NgoKhongBoard board, NgoKhongSession session, CoinBet bet)
    {
        if (board.Monsters.Count > 0)
        {
            frame["iCs"] = Credits(board, bet);
        }

        if (board.Strikes.Count > 0)
        {
            frame["rFw"] = new JsonArray(
                [.. board.Strikes.Select(strike => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{strike.At}:{strike.Kind}"))]);
        }

        // hPs tells what a boss that took a blow and lived has left; one that died is in tw instead (TDATA v2 against v7).
        if (board.Boss != 0 && board.BossHpAfter > 0 && board.BossHpAfter < board.BossHp)
        {
            frame["hPs"] = new JsonArray(
                (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{board.BossAt}:{board.BossHpAfter}"));
        }

        if (board.Destroyed.Count > 0)
        {
            frame["tw"] = new JsonArray([.. board.Destroyed.Select(at => (JsonNode)at)]);
        }

        if (session.Killed.Count > 0)
        {
            frame["lGk"] = Killed(session.Killed);
        }
    }

    /// <summary>
    /// What the history calls a step, in the scroll and on its own page alike — the two have to agree: the list on the left drops
    /// every "respin" row and folds it into the spin before it, which the page then reaches by the respin arrows
    /// (K/T580/BetDetailHistory9831.js:85-87, :106).
    /// </summary>
    private static string ModeOf(PlayCommand command, NgoKhongShown shown) => command switch
    {
        PlayCommand.Respin => "respin",
        PlayCommand.FreeSpin when shown.After.Free => "free",
        _ => "normal",
    };

    private static string Killed(IReadOnlyList<short> killed) => string.Join(',', killed.Select(NameOf));

    /// <summary>A monster as iCs carries it: "cell:lives:credit", the credit in money with one decimal (TDATA "5:3:100000.0").</summary>
    private static JsonArray Credits(NgoKhongBoard board, CoinBet bet) => new(
        [.. board.Monsters.Select(monster => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{monster.At}:{monster.Hp}:{bet.Pay(monster.Credit).ToString("0.0", CultureInfo.InvariantCulture)}"))]);

    /// <summary>The name of a win of this many coins, the biggest it reaches; null for one no name fits.</summary>
    private static string? Named(long coins)
    {
        foreach (var (bets, name) in WinTypes)
        {
            if (coins >= (long)bets * SpinCoins)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// The grid's shape, five reels of four, as the client's own config writes it (Config9831.js:120 <c>TABLE_FORMAT</c>).
    /// 🔴 A node a cell: ONE <see cref="JsonValue"/> cannot stand in an array twice - <c>Enumerable.Repeat((JsonNode)Rows, Reels)</c>
    /// hands the same instance over five times, and the array's constructor threw "The node already has a parent" on EVERY call, so
    /// the detail of a step answered 503 (seen on the real client, 27/12).
    /// </summary>
    private static JsonArray Format() => new([.. Shape.Select(rows => (JsonNode)rows)]);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        new([.. Texts(wins, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A way's win as the client parses it (T249/utils.js:543-564 convertPayLineAllways): the symbol, the money with FOUR
    /// decimals as this version's recording writes it ("6;2000.0000;5;1;10"), the reels of the run, the ways it takes and the
    /// coins of the table.
    /// </summary>
    private static IEnumerable<string> Texts(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals4(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"));
}
