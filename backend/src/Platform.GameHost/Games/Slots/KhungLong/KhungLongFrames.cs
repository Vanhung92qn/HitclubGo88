using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.KhungLong;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Platform.GameHost.Games.Slots.KhungLong;

/// <summary>
/// Khủng Long's frames, key for key as the recorded server sent them (ktek_slotv3_9809/_frompack/9809_Tutorial_VND.json,
/// called REC below: twenty steps of one trial session at bet level 7; docs/cong/go88/HOP-DONG-KHUNG-LONG.md). Its client is
/// a slot v3, so USE_SHORT_PARAM is hard-coded: every name is the short one, a boolean is "T" or "F", and a step rides flat
/// (<see cref="Cc30SlotDialect.Short"/>). A key the recording leaves out at zero is left out: <c>wa</c>, <c>wat</c>,
/// <c>bcnt</c>, <c>scnt</c>, <c>rRe</c>, <c>rta</c>, <c>fRe</c>, <c>fta</c>, <c>fa</c>, and <c>pl</c> and <c>scr</c> on a step
/// nobody ate from. <c>nm</c> and <c>fm</c> are left out too, and that is this version's own: FAKE_NEXT_MODE is on
/// (GameConfig9809.ts:16), so the client works the next mode out of <c>rRe</c> and <c>fRe</c> itself (L:3885 _checkNextMode).
/// C = ktek_slotv3_9809/scripts, L = assets/scripts/T215/slotlib.js.
/// </summary>
internal sealed class KhungLongFrames : ICc30SlotFrames
{
    /// <summary>GameConfig9809.ts:13 GAME_ID, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    public const string ServiceId = "9809";

    /// <summary>
    /// GameConfig9809.ts:17 JP_PREFIX_EVENT. This version has no jackpot at all (HOP-DONG-KHUNG-LONG.md §9), so no key is ever
    /// built from it; the family asks for one all the same.
    /// </summary>
    public const string Prefix = ServiceId + "_";

    /// <summary>What a step must pay, in total bets, for the big-win banner to play at all, and for MEGA and for SUPER.</summary>
    public const int BigWin = 10;

    /// <inheritdoc cref="BigWin"/>
    public const int MegaWin = 25;

    /// <inheritdoc cref="BigWin"/>
    public const int SuperWin = 40;

    /// <summary>
    /// The join's <c>ed</c>, which the client splits by "#" into <c>key:value</c> and reads <c>bw</c> of (L:3916-3938
    /// parseExtendData, parseBigwinConfig splitting it by ";"): the three rates of the big win, in TOTAL BETS. REC pins three
    /// points - 1.5 total bets with no banner (step 4), 13.25 and 13.75 as BIG (steps 14 and 19), 43.95 as SUPER (step 9) - so
    /// MEGA is somewhere between 13.75 and 43.95 and 25 is the round number in there.
    /// </summary>
    public static readonly string ExtendData = string.Create(CultureInfo.InvariantCulture, $"bw:{BigWin};{MegaWin};{SuperWin}");

    /// <summary>The four states REC uses, from slotlib's own enum: the paid spin, a free spin, and a cascade step of either.</summary>
    private const int NormalMode = 1;

    private const int FreeMode = 2;

    private const int RespinMode = 8;

    private const int RespinNormalMode = 81;

    private const int RespinFreeMode = 82;

    public string PoolPrefix => Prefix;

    /// <summary>
    /// The join's <c>exD</c>: the ten bet levels (<c>mb</c>), the two extra levels (<c>eb</c>) and the big win's rates
    /// (<c>ed</c>). Both ladders are read the same way - the client splits by ",", takes the FIRST CHARACTER of the part
    /// before ";" as the key and <c>Number()</c> of the part after it as the value (L:2280-2296 parseBetConfig, fed
    /// <c>exD.mb</c> and <c>exD.eb</c> at L:9400-9401 and L:9452; the short names map to mBet and eBet at L:2836-2842).
    /// 🔴 <c>mb</c> is one entry a BET level, not one an entry of <see cref="BetLadder.All"/>: with two extra levels that
    /// would be twenty entries, and the thirteen keys of a bet level would run out.
    /// 🔴 <c>eb</c> holds MULTIPLIERS of the main bet, not counts of coins: the client's own total is
    /// <c>betValue * extraBetValue</c> (L:2204-2211 calculateTotalBet, <c>extraBetValue</c> at L:2160-2165 falling back to 1
    /// for a key it was never given). So "0;1" is the plain spin and "1;17" is the bought round, which is what the buy
    /// popup prices and what the wallet it draws takes off (BuyFeatureModule.ts:68-71 getTotalExtraBet, slotlib.js:5695-5704
    /// _updateWalletAfterBuyFeatureSpin). The books take the same: <see cref="KhungLongGame.BuyCoins"/> coins of the level.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder(
            [.. KhungLongGame.Ladder.All.Where(bet => bet.ExtraLevel == KhungLongGame.Ladder.FirstExtraKey).Select(bet => bet.TotalBet)]),
        ["eb"] = ExtraLadder,
        ["ed"] = ExtendData,
    };

    /// <summary>
    /// The two extra levels as the client reads them: the key each is sent under, and what it multiplies the main bet by.
    /// Keyed from <see cref="BetLadder.FirstExtraKey"/>, which is 0 here, so <see cref="Cc30SlotFrame.Ladder"/> - keyed from
    /// 1 and through <see cref="BetLadder.KeyOf"/> - is not the builder for it.
    /// </summary>
    public static readonly string ExtraLadder = string.Join(
        ',',
        KhungLongGame.Ladder.ExtraKeys.Select(key => string.Create(
            CultureInfo.InvariantCulture,
            $"{key};{KhungLongGame.Ladder.ExtraCoins[key - KhungLongGame.Ladder.FirstExtraKey] / CoinsASpin}")));

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = KhungLongGame.ReadShown(played.Shown);
        var bet = KhungLongGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Khủng Long.");
        var stage = shown.Stage;
        var session = shown.After;
        var frame = Cc30SlotFrame.ShortHead(ServiceId, played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished);

        // The step's state and substate. A cascade step is state 8 whichever game it belongs to, and the substate says which.
        var respin = played.Command == PlayCommand.Respin;
        frame["s"] = respin ? RespinMode : stage.Free ? FreeMode : NormalMode;
        frame["ss"] = respin
            ? stage.Free ? RespinFreeMode : RespinNormalMode
            : stage.Free ? FreeMode : NormalMode;

        frame["mx"] = Names(stage.Spun);
        frame["mx1"] = Names(stage.Final);
        if (stage.Moves.Count > 0)
        {
            frame["scr"] = Script(stage);
        }

        if (stage.Pays.Count > 0)
        {
            frame["pl"] = Pays(stage, bet);
        }

        if (stage.Rewards.Count > 0)
        {
            frame["sRwd"] = new JsonArray([.. stage.Rewards.Select(reward => (JsonNode)string.Create(
                CultureInfo.InvariantCulture,
                $"{NameOf(reward.Symbol)}-{reward.At}"))]);
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        Bars(frame, session);

        // 🔴 rta counts the cascade steps the session has PROMISED, not the ones it has taken: it goes up on the step that
        // invites the next one, which REC walks through exactly (step 0 rRe 1 rta 1, step 1 no rRe rta 1, step 3 rRe 1 rta 2).
        var again = session.Phase == KhungLongPhase.Respin;
        if (again)
        {
            frame["rRe"] = 1;
        }

        var promised = session.Respins + (again ? 1 : 0);
        if (promised > 0)
        {
            frame["rta"] = promised;
        }

        if (stage.FreeAwarded > 0)
        {
            frame["fg"] = stage.FreeAwarded;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        // The banner names the whole spin, cascade and all, and only once the cascade is over: REC has wt and bwa on the step
        // that ends one and on no other.
        if (!again)
        {
            var spin = bet.Pay(session.SpinWonCoins);
            if (Banner(spin, bet) is { } banner)
            {
                frame["wt"] = banner;
                frame["bwa"] = spin;
            }
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. The client reads it by <c>ss</c> and takes four things
    /// out of it (C/T461/GameDataStore9809.ts:246-285 _getResumeInfo): the board to carry on from, the pay lines to carry on
    /// with, the board the walking animation runs over, and the paid game's board. A session of this version is open at a
    /// cascade step or between free spins, never anywhere else. <c>isResume</c> is the client's own flag and is never sent
    /// (L:7909 calls parseDataPS(t, true)).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = KhungLongGame.Read(open.State);
        var bet = KhungLongGame.Ladder.At(session.BetLevel, session.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Khủng Long.");
        var frame = Cc30SlotFrame.ShortHead(ServiceId, open.PublicId, open.Version, null, bet.Id, finished: false);
        var free = session.Phase == KhungLongPhase.FreeGame || session.InFree;
        if (session.Phase == KhungLongPhase.Respin)
        {
            frame["s"] = RespinMode;
            frame["ss"] = free ? RespinFreeMode : RespinNormalMode;
            // 81 carries on from nMx1, 82 from rMx, and both walk over rMx: the board standing is all of them. The board the
            // walk is traced over is keyed by MODE, not by substate - fMx1 inside the free round, nMx1 outside it
            // (C/T461/GameDataStore9809.ts:56-58, b = fMx1 || mx1 || nMx1 once freeGameTotal > 0; C/T468/SlotTableData9809.ts:98
            // getRawResumeMatrix) - and the eruption is read off THAT board, not off rMx: with none of the three keys present
            // the client builds neither cascadeInfo nor explodeInfo (C/T461/GameDataStore9809.ts:57-67), so a volcano standing
            // at the resume never blows and the board freezes the way bug 1 used to freeze it.
            // 🔴 No rLn (respinGamePayLines): a pay line left on the resume is the client's own "this step paid, do not
            // erupt" (same guard, !C), and it would put out the very eruption this board is carried for.
            // 🔴 A fresh array each time - a JsonNode belongs to one parent, and handing the same one to two keys throws
            // on the join.
            frame[free ? "fMx1" : "nMx1"] = Names(session.Cells);
            frame["rMx"] = Names(session.Cells);
            frame["rRe"] = 1;
        }
        else
        {
            frame["s"] = FreeMode;
            frame["ss"] = FreeMode;
            frame["fMx"] = Names(session.Cells);
        }

        Bars(frame, session);
        if (session.Respins > 0)
        {
            frame["rta"] = session.Respins;
        }

        if (session.FreeLeft > 0)
        {
            frame["fRe"] = session.FreeLeft;
        }

        if (session.FreeTotal > 0)
        {
            frame["fta"] = session.FreeTotal;
        }

        if (session.FreeWonCoins > 0)
        {
            frame["fa"] = bet.Pay(session.FreeWonCoins);
        }

        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): L:3169-3250 asks for it, L/T307/BetHistoryGameMode.ts draws the
    // board and C/T466/BetHistoryGameMode9809.ts replays the walk from result.metaDataDetail.scr over matrixResult.
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (L:3312-3371 _formatScrollData): "index:mode:option". A cascade step
    /// is listed under the game it belongs to, and this version has no free option, so the third field is 0.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var mode = KhungLongGame.ReadShown(played.Shown).Stage.Free ? "free" : "normal";
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (L:3267-3306 _formatSummaryData). No jackpot anywhere in it (§9).</summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        var total = 0;
        foreach (var played in session.Steps)
        {
            var shown = KhungLongGame.ReadShown(played.Shown);
            if (shown.Stage.Free)
            {
                free += played.Won;
            }
            else
            {
                normal += played.Won;
            }

            total = Math.Max(total, shown.After.FreeTotal);
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A session of Khủng Long of no step.");
        var bet = KhungLongGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Khủng Long.");
        return new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = 0,
            ["totalJpWinAmount"] = 0,
            ["freeGameTotal"] = total,
            ["selectedOption"] = 0,
            ["jpInfo"] = new JsonArray(),
        };
    }

    /// <summary>
    /// A step of the session as its detail shows it. The board it draws is the one the step was FILLED with, because the
    /// detail replays the walk over it from <c>scr</c> (C/T466/BetHistoryGameMode9809.ts:213-246 formatDataMoving reads
    /// <c>result.metaDataDetail.scr</c> and <c>matrixResult</c>), and the two bars ride in the same place (:43-52). This
    /// version pays clusters, not lines, so <c>paylines</c> is empty and the cell shows its own text instead.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = KhungLongGame.ReadShown(played.Shown);
        var bet = KhungLongGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Khủng Long.");
        var stage = shown.Stage;
        var detail = new JsonObject
        {
            ["bcnt"] = shown.After.Bar,
            ["scnt"] = shown.After.Scatters,
        };
        if (stage.Moves.Count > 0)
        {
            detail["scr"] = Script(stage);
        }

        return new JsonObject
        {
            ["mode"] = stage.Free ? "free" : "normal",
            ["matrixResult"] = Names(stage.Spun),
            ["matrixFormat"] = Format(stage.Size),
            ["betDenom"] = bet.Coin,
            ["totalBetAmount"] = bet.TotalBet,
            ["paylines"] = new JsonArray(),
            ["winAmount"] = played.Won,
            ["result"] = new JsonObject { ["metaDataDetail"] = detail },
        };
    }

    /// <summary>The two bars after this step, each left out when it stands at nothing (REC drops <c>scnt</c> at zero).</summary>
    private static void Bars(JsonObject frame, KhungLongSession session)
    {
        if (session.Bar > 0)
        {
            frame["bcnt"] = session.Bar;
        }

        if (session.Scatters > 0)
        {
            frame["scnt"] = session.Scatters;
        }
    }

    /// <summary>
    /// The script of the step: who walked where, what fired, and the whole board after each turn
    /// (C/T461/GameDataStore9809.ts:286-365 formatDataMoving splits an entry by ":" and its third field by ";").
    /// </summary>
    private static JsonArray Script(KhungLongStage stage)
    {
        var script = new JsonArray();
        foreach (var move in stage.Moves)
        {
            switch (move.Kind)
            {
                case KhungLongMoveKind.Walk:
                    // "D:<dinosaur>:<cells it stepped on>:<what it has collected so far>", the walk's first cell being where
                    // it already stood. The tally rides even when it is empty, as REC's "D:5:13;12:" has it.
                    script.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"D:{NameOf(move.Actor)}:{string.Join(';', move.Path)}:{string.Join(';', move.Collected.Select(tally => $"{NameOf(tally.Symbol)}|{tally.Count}"))}"));
                    break;
                case KhungLongMoveKind.Transform:
                    script.Add(string.Create(CultureInfo.InvariantCulture, $"F:{Special(move.Actor)}:{string.Join(';', Cells(move.Board))}"));
                    break;
                case KhungLongMoveKind.Settled:
                    script.Add(string.Create(CultureInfo.InvariantCulture, $"X:{NameOf(move.Actor)}:{string.Join(';', Cells(move.Board))}"));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(stage), move.Kind, "Not a move of Khủng Long.");
            }
        }

        return script;
    }

    /// <summary>
    /// What each kind of food the step collected paid: "&lt;symbol&gt;;&lt;money&gt;;&lt;cells&gt;;&lt;combinations&gt;;&lt;coins a cell&gt;"
    /// (C/T461/GameDataStore9809.ts:227-245 _convertPaylines). The combinations are always 1, and the money is written with one
    /// decimal, which is REC's shape and not its arithmetic - the client reads it with parseFloat. 🔴 The multipliers are NOT
    /// in here: the client works out what an "M-&lt;n&gt;" pays from the name itself (:245-250 _calcWin).
    /// </summary>
    private static JsonArray Pays(KhungLongStage stage, CoinBet bet) =>
        new([.. stage.Pays.Select(pay => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{NameOf(pay.Symbol)};{bet.Pay(pay.Coins).ToString("0.0", CultureInfo.InvariantCulture)};{pay.Cells};1;{pay.Each}"))]);

    /// <summary>The big win's tier by what the whole spin paid, in total bets, or null for one under <see cref="BigWin"/> of them.</summary>
    private static string? Banner(long won, CoinBet bet) => won switch
    {
        _ when won >= checked(bet.TotalBet * SuperWin) => "SUPER",
        _ when won >= checked(bet.TotalBet * MegaWin) => "MEGA",
        _ when won >= checked(bet.TotalBet * BigWin) => "BIG",
        _ => null,
    };

    /// <summary>
    /// The rows of each reel. The board is always square, and the client works the side out of the cell count itself. 🔴 One
    /// node a slot - <c>Enumerable.Repeat</c> would hand the array the SAME node <paramref name="size"/> times, and a node
    /// belongs to one parent.
    /// </summary>
    private static JsonArray Format(int size) => new([.. Enumerable.Range(0, size).Select(_ => (JsonNode)size)]);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. Cells(cells).Select(name => (JsonNode)name)]);

    /// <summary>
    /// The cells by the names the client knows them by. An erupting volcano carries a number the client sorts its eruptions by
    /// and reads no other meaning into (C/T461/GameDataStore9809.ts:96-121), so they are numbered up the board.
    /// </summary>
    private static IEnumerable<string> Cells(IReadOnlyList<short> cells)
    {
        var erupting = 0;
        foreach (var cell in cells)
        {
            yield return cell == Erupting ? EruptingName(erupting++) : NameOf(cell);
        }
    }

    /// <summary>The number a special symbol goes by in a script's "F" line: F1 is 1, F4 is 4.</summary>
    private static int Special(short symbol) => symbol switch
    {
        Rain => 1,
        Storm => 2,
        Volcano => 3,
        Hurricane => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(symbol), symbol, "Not a special symbol of Khủng Long."),
    };
}
