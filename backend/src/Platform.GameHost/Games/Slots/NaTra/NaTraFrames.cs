using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.NaTra;

/// <summary>
/// Na Tra's frames, key for key as the recorded server sent them (TutorialData9929.json; docs/HOP-DONG-SLOT-CC30.md §3–§9):
/// short keys, <c>isF</c>/<c>isT</c> as "T"/"F", a pay line's amount with two decimals, a key left out where the recording leaves it
/// out (<c>wa</c> without a win, <c>fRe</c> at zero, <c>eba</c> before a bonus). N = cc30-natra-9929/_restored_scripts/.
/// </summary>
internal sealed class NaTraFrames : ICc30SlotFrames
{
    public const string ServiceId = "9929";

    // StateGameMode (CustomEnum.ts): what s says a frame is.
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int OptionState = 3;
    private const int BonusState = 4;

    // Na Tra carries nothing: its join tells the bets alone.
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mb"] = Cc30SlotFrame.Ladder(NaTraGame.Ladder.Coins),
        ["eb"] = Cc30SlotFrame.Ladder([.. NaTraGame.Ladder.ExtraCoins.Select(coins => (long)coins)]),
    };

    /// <summary>The join's <c>exD</c>: the bets (<see cref="ICc30SlotFrames.Extend"/>).</summary>
    public JsonObject Extend() => ((ICc30SlotFrames)this).Extend(Cc30SlotCarries.None);

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = NaTraGame.ReadShown(played.Shown);
        var bet = NaTraGame.Ladder.At(played.BetLevel, played.ExtraLevel) ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Na Tra.");
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        switch (played.Command)
        {
            case PlayCommand.NormalSpin:
                Spin(frame, shown.Spin!, bet);
                break;
            case PlayCommand.FreeSpinOption:
                Option(frame, shown);
                break;
            case PlayCommand.FreeSpin when shown.Free is { } free:
                Free(frame, free, shown.After, bet);
                break;
            case PlayCommand.FreeSpin when shown.TopUp is { } topUp:
                TopUpSpin(frame, topUp, bet);
                break;
            case PlayCommand.MiniGame:
                Pick(frame, shown.Pick!, bet);
                break;
            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        if (played.Won > 0)
        {
            frame["wa"] = played.Won;
        }

        if (played.SessionWon > 0)
        {
            frame["wat"] = played.SessionWon;
        }

        if (played.JackpotTier is { } tier)
        {
            // The pool and what the house added: what the client shows as won (MiniWriter9929.ts:28-39 takes eba's share back off).
            var popped = played.JackpotWon + played.Boost;
            frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(popped)));
            if (played.Command == PlayCommand.MiniGame)
            {
                frame["ba"] = popped;
            }
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): N/r003/SlotBetHistoryDetail9929.ts, SlotBetSummaryHistory9929.ts and
    // SlotBetTableHistoryDetail9929.ts read it — every step shown as the frame it was played with showed it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// SlotBetHistoryDetail9929.ts:191-207: "normal" the paid spin; "free_option" the choice, which opens no tab and starts the free
    /// tabs' count again; "free" a free spin, its third field 1 for Đại Chiến ("Free" n) and 2 for Luyện Công ("Topup" n); "bonus" a
    /// pick of Thiên Kiếp ("Bonus" n). The index is the step's version less one: the paid spin's is 0, every tab's at least 1, as the
    /// detail asks for it (:89-104). The fourth and fifth fields no client class reads; the sixth is 1 on a step that popped
    /// (SlotBetHistoryDetail.ts:249-254).
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var shown = NaTraGame.ReadShown(played.Shown);
            var (mode, option) = played.Command switch
            {
                PlayCommand.NormalSpin => ("normal", 0),
                PlayCommand.FreeSpinOption => ("free_option", shown.Option),
                PlayCommand.FreeSpin => ("free", shown.Free is not null ? 1 : 2),
                _ => ("bonus", 0),
            };
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:{option}:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>
    /// SlotBetSummaryHistory9929.ts:60-72: the whole win, the paid spin's, the free game's (shown as "Free" or "Topup" by the option,
    /// a number), and each pop by its pool's key and what it paid (<c>jpInfo</c>).
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        var option = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            switch (played.Command)
            {
                case PlayCommand.NormalSpin:
                    normal += played.Won;
                    break;
                case PlayCommand.FreeSpinOption:
                    option = NaTraGame.ReadShown(played.Shown).Option;
                    break;
                case PlayCommand.FreeSpin:
                    free += played.Won;
                    break;
            }

            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject { ["id"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ["amt"] = played.JackpotWon + played.Boost });
            }
        }

        return new JsonObject
        {
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["selectedOption"] = option,
            ["jpInfo"] = pops,
        };
    }

    /// <summary>
    /// SlotBetTableHistoryDetail9929.ts:39-90: the grid the step showed, column by column (<c>matrixResult</c>, a pick's board for a
    /// pick), its fires and Scatters with their coins — <c>result.scatter</c> the purple ones and a free spin's Scatters, whose sum
    /// Nguyên Thần shows (:49-52); <c>scatter1</c> the green, <c>scatter2</c> the blue; all three always there (:45) — the step's
    /// option (a number, 1 Đại Chiến, 2 Luyện Công), its win, and the pop it paid. The totals of the free game and of the pick are what
    /// lets the tab show its win (:78). The choice of the free option is shown as no step: null.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count || session.Steps[index].Command == PlayCommand.FreeSpinOption)
        {
            return null;
        }

        var played = session.Steps[index];
        var frame = Step(played, userId);
        long free = 0;
        long bonus = 0;
        foreach (var step in session.Steps)
        {
            free += step.Command == PlayCommand.FreeSpin ? step.Won : 0;
            bonus += step.Command == PlayCommand.MiniGame ? step.Won + step.JackpotWon + step.Boost : 0;
        }

        var item = new JsonObject
        {
            ["matrixResult"] = (frame["mx"] ?? frame["bMx"])!.DeepClone(),
            // Config9929.ts NORMAL_TABLE_FORMAT; a pick's board is five columns of three too (MiniTable.ts:23-26, 76-80).
            ["matrixFormat"] = new JsonArray(3, 3, 3, 3, 3),
            ["result"] = new JsonObject
            {
                ["scatter"] = frame["s0"]?.DeepClone() ?? new JsonArray(),
                ["scatter1"] = frame["s1"]?.DeepClone() ?? new JsonArray(),
                ["scatter2"] = frame["s2"]?.DeepClone() ?? new JsonArray(),
            },
            ["selectedOption"] = played.Command == PlayCommand.FreeSpin ? frame["opt"]!.GetValue<int>() : 0,
            ["winAmount"] = played.Won,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = bonus,
        };
        if (played.JackpotTier is { } tier)
        {
            // Shown as the pool's name and the step's win with it, a pick's alone (:79-89).
            item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
            {
                ["jackpotId"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            });
        }

        return item;
    }

    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = NaTraGame.Read(open.State);
        var bet = NaTraGame.Ladder.At(open.BetLevel, open.ExtraLevel) ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Na Tra.");
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = session.Phase switch
        {
            NaTraPhase.Choosing => NormalState,
            NaTraPhase.Picking => BonusState,
            _ => FreeState,
        };
        frame["nMx"] = Names(session.Matrix);
        frame["s0"] = Cells(session.Scatters);
        if (open.Won > 0)
        {
            frame["wat"] = open.Won;
        }

        var spin = NaTraSpin.Read(session.Matrix, [.. session.Scatters.Select(scatter => scatter.Value)], null);
        if (spin.Wins.Count > 0)
        {
            frame["nLn"] = Lines(spin.Wins, bet);
        }

        switch (session.Phase)
        {
            case NaTraPhase.Choosing:
                frame["fso"] = new JsonArray(1, 2);
                frame["ssi"] = Sums(spin.ScatterCoins, 0, 0);
                break;
            case NaTraPhase.FreeGame:
            {
                var free = session.Free!;
                frame["opt"] = 1;
                frame["fMx"] = Names(session.Matrix);
                Spins(frame, free.Left, free.Total);
                frame["tsc"] = free.Credit;
                frame["ssi"] = Sums(free.Value, 0, 0);
                if (free.WonCoins > 0)
                {
                    frame["fa"] = bet.Pay(free.WonCoins);
                }

                break;
            }

            case NaTraPhase.TopUp:
            {
                var topUp = session.TopUp!;
                frame["opt"] = 2;
                frame["fMx"] = Board(topUp, []);
                Spins(frame, topUp.Left, topUp.Total);
                Fires(frame, topUp);
                break;
            }

            case NaTraPhase.Picking:
            {
                var pick = session.Pick!;
                frame["bRe"] = 1;
                frame["bTa"] = 1;
                frame["bpRe"] = pick.PicksLeft;
                frame["bMx"] = new JsonArray([.. pick.Cells.Select(cell => (JsonNode)(int)cell)]);
                Bonus(frame, pick, bet);
                break;
            }
        }

        return frame;
    }

    private static JsonObject Head(Guid publicId, int version, string? commandId, string betId, bool finished, string userId)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["uId"] = userId,
            ["sId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame["cId"] = commandId;
        }

        frame["v"] = version;
        frame["bId"] = betId;
        frame["isF"] = finished ? Cc30SlotWire.Yes : Cc30SlotWire.No;
        frame["isT"] = Cc30SlotWire.No;
        return frame;
    }

    // ng: the grid, its ways, its Scatters (shown, not paid: wsc, wsa) and what it opens (TDATA sessions 0–4, step 1).
    private static void Spin(JsonObject frame, NaTraSpin spin, CoinBet bet)
    {
        frame["s"] = NormalState;
        frame["mx"] = Names(spin.Matrix);
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin.Wins, bet);
        }

        if (spin.Scatters.Count > 0)
        {
            frame["s0"] = Cells(spin.Scatters);
            frame["wsc"] = spin.ScatterCoins;
            frame["wsa"] = bet.Pay(spin.ScatterCoins);
        }

        if (spin.Pick is not null)
        {
            frame["bg"] = 1;
            frame["bRe"] = 1;
        }

        if (spin.OpensOption)
        {
            frame["fso"] = new JsonArray(1, 2);
        }
    }

    // fo: the option and the free game it opens (TDATA session 3 step 2, session 4 step 2); Luyện Công's frame shows the grid again.
    private static void Option(JsonObject frame, NaTraShown shown)
    {
        var session = shown.After;
        frame["s"] = OptionState;
        frame["opt"] = shown.Option;
        frame["s0"] = Cells(session.Scatters);
        frame["ssi"] = Sums(session.Scatters.Sum(scatter => scatter.Value), 0, 0);
        if (session.Free is { } free)
        {
            Spins(frame, free.Left, free.Total);
        }
        else if (session.TopUp is { } topUp)
        {
            Spins(frame, topUp.Left, topUp.Total);
            frame["mx"] = Names(session.Matrix);
        }
    }

    // fg of Đại Chiến (TDATA session 4 steps 3–10): every Spirit pays the Scatters' coins, tsc counts them, fa the game's wins.
    private static void Free(JsonObject frame, FreeSpin spin, NaTraSession after, CoinBet bet)
    {
        var free = spin.After;
        frame["s"] = FreeState;
        frame["opt"] = 1;
        frame["mx"] = Names(spin.Matrix);
        if (spin.Wins.Count > 0)
        {
            frame["pl"] = Lines(spin.Wins, bet);
        }

        frame["s0"] = Cells(after.Scatters);
        frame["tsc"] = free.Credit;
        frame["ssi"] = Sums(free.Value, 0, 0);
        Spins(frame, free.Left, free.Total);
        if (free.WonCoins > 0)
        {
            frame["fa"] = bet.Pay(free.WonCoins);
        }

        if (free.Left <= 0)
        {
            BigWin(frame, bet.Pay(free.WonCoins), bet);
        }
    }

    // fg of Luyện Công (TDATA session 3 steps 3–8): the board, the fires by kind, paid on the last spin.
    private static void TopUpSpin(JsonObject frame, TopUpSpin spin, CoinBet bet)
    {
        var topUp = spin.After;
        frame["s"] = FreeState;
        frame["opt"] = 2;
        frame["mx"] = Board(topUp, spin.Pluses);
        Fires(frame, topUp);
        Spins(frame, topUp.Left, topUp.Total);
        if (spin.Finished)
        {
            var paid = bet.Pay(spin.WonCoins);
            frame["fa"] = paid;
            BigWin(frame, paid, bet);
        }
    }

    // mg (TDATA session 2 steps 2–8): the value revealed, the board, the picks left; the bonuses as amounts of each seed.
    private static void Pick(JsonObject frame, PickReveal reveal, CoinBet bet)
    {
        var pick = reveal.After;
        frame["s"] = BonusState;
        frame["bv"] = (int)reveal.Value;
        frame["bMx"] = new JsonArray([.. pick.Cells.Select(cell => (JsonNode)(int)cell)]);
        frame["bTa"] = 1;
        if (!pick.Won)
        {
            frame["bRe"] = 1;
            frame["bpRe"] = pick.PicksLeft;
        }

        Bonus(frame, pick, bet);
    }

    // eba: what each jackpot would gain, GRAND first (MiniWriter9929.ts:20, 28-39), once a bonus is open.
    private static void Bonus(JsonObject frame, PickState pick, CoinBet bet)
    {
        if (pick.BonusPercent > 0)
        {
            frame["eba"] = string.Join(';', JackpotTiers.All.Reverse().Select(tier => Cc30SlotFrame.Amount(NaTraGame.Boost(bet, tier, pick.BonusPercent))));
        }
    }

    // The last free spin's big win (SlotDirector.ts:641-668): the type by the wins over the total bet, at 10, 20 and 30 of it.
    private static void BigWin(JsonObject frame, long won, CoinBet bet)
    {
        frame["bwa"] = won;
        frame["bwc"] = Cc30SlotWire.BigWinConfig;
        var times = won / bet.TotalBet;
        if (times >= 10)
        {
            frame["wt"] = times >= 30 ? "SUPER" : times >= 20 ? "MEGA" : "BIG";
        }
    }

    private static void Spins(JsonObject frame, int left, int total)
    {
        if (left > 0)
        {
            frame["fRe"] = left;
        }

        frame["fta"] = total;
    }

    private static void Fires(JsonObject frame, TopUpState topUp)
    {
        frame["s0"] = Cells(topUp.Purples);
        if (topUp.Greens.Count > 0)
        {
            frame["s1"] = Cells(topUp.Greens);
        }

        if (topUp.Blues.Count > 0)
        {
            frame["s2"] = Cells(topUp.Blues);
        }

        frame["ssi"] = Sums(topUp.PurpleCoins, topUp.GreenCoins, topUp.BlueCoins);
    }

    // The board as mx shows it (TopUpWriter9929.ts:291-298): purple A, green A1, blue A2, this spin's +1 SPIN J, empty 10.
    private static JsonArray Board(TopUpState topUp, IReadOnlyList<int> pluses)
    {
        var cells = Enumerable.Repeat("10", TopUp.CellCount).ToArray();
        foreach (var fire in topUp.Purples)
        {
            cells[fire.Index] = "A";
        }

        foreach (var fire in topUp.Greens)
        {
            cells[fire.Index] = "A1";
        }

        foreach (var fire in topUp.Blues)
        {
            cells[fire.Index] = "A2";
        }

        foreach (var plus in pluses)
        {
            cells[plus] = "J";
        }

        return new JsonArray([.. cells.Select(cell => (JsonNode)cell)]);
    }

    private static JsonArray Names(IReadOnlyList<short> matrix) =>
        new([.. matrix.Select(symbol => (JsonNode)NaTraSymbols.NameOf(symbol))]);

    private static JsonArray Cells(IEnumerable<CellValue> cells) =>
        new([.. cells.Select(cell => (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{cell.Index};{cell.Value}"))]);

    // "<symbol>;<amount, two decimals>;<reels>;<ways>;<coins of the table>" (SlotUtils.ts:94-108).
    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        new([.. wins.Select(win => (JsonNode)string.Create(
            CultureInfo.InvariantCulture,
            $"{NaTraSymbols.NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"))]);

    private static string Sums(long first, long second, long third) =>
        string.Create(CultureInfo.InvariantCulture, $"{first};{second};{third}");
}
