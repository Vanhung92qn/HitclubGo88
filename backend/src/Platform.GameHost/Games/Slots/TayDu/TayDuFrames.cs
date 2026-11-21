using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.TayDu;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.TayDu;

/// <summary>
/// Tây Du's frames, key for key as the recorded server sent them (TutorialData9947.json; docs/HOP-DONG-SLOT-CC30-WAYS.md §3): a paid spin
/// tells its thirty stopped cells (<c>mx0</c>) and the rows it shows (<c>mx</c>, the client counts the rows from its length), a pay line's
/// amount with two decimals; a free spin its grid with every Wild held, its raw win, the raw sum (<c>fa</c>) until the last spin, which
/// tells it times the multiplier; a pick its peach (<c>symV</c>) and the board (<c>bMx</c>), the third alike its pool (<c>jp</c>). A key left
/// out where the recording leaves it out. TD = cc30-tayduthankhi2-9947/_restored_scripts/.
/// </summary>
internal sealed class TayDuFrames : ICc30SlotFrames
{
    public const string ServiceId = "9956";

    /// <summary>The Wild the free game opens with, as the paid spin that opens it tells it (<c>wp</c>, TutorialData9947.json; nobody reads it).</summary>
    private const string MiddleWild = "7";

    // StateGameMode (CustomEnum.ts): what s says a frame is.
    private const int NormalState = 1;
    private const int FreeState = 2;
    private const int BonusState = 4;

    /// <summary>The join's <c>exD</c>: <c>mb</c> the six bets by their totals, keyed 1 to 6 — no <c>eb</c>, no <c>ed</c> (Director9947 reads neither).</summary>
    public JsonObject Extend(Cc30SlotCarries carries) =>
        new() { ["mb"] = Cc30SlotFrame.Ladder([.. TayDuGame.Ladder.All.Select(bet => bet.TotalBet)]) };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = TayDuGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var after = shown.After;
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        if (shown.Spin is { } spin)
        {
            frame["s"] = NormalState;
            frame["mx0"] = Names(spin.Stopped);
            frame["mx"] = Names(spin.Matrix);
            Lines(frame, "pl", spin.Wins, bet);
            if (spin.OpensPeaches)
            {
                frame["bg"] = 1;
            }

            if (spin.OpensFreeGame)
            {
                frame["fg"] = TayDuFree.Spins;
                frame["wp"] = MiddleWild;
            }

            Free(frame, after, bet, multiplier: false);
            Won(frame, played.Won);
        }
        else if (shown.FreeSpin is { } free)
        {
            frame["s"] = FreeState;
            frame["mx"] = Names(free.Matrix);
            Lines(frame, "pl", free.Wins, bet);
            Free(frame, after, bet, multiplier: true);
            var game = after.Free!;
            frame["fa"] = bet.Pay(game.Left == 0 ? game.WonCoins : game.RawCoins);
            Won(frame, bet.Pay(free.WonCoins));
        }
        else
        {
            // A pick: the peach and the board as far as it is open; the third alike its pool, its amount as the client floors it (TDNW:36-46).
            var reveal = shown.Pick!;
            frame["s"] = BonusState;
            frame["symV"] = SymbolOf(reveal.Tier);
            frame["bMx"] = Board(reveal.After);
            Free(frame, after, bet, multiplier: true);
            if (played.JackpotTier is { } tier)
            {
                frame["jp"] = new JsonArray(string.Concat(Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier), ";", Cc30SlotFrame.Amount(played.JackpotWon)));
            }
        }

        // The session so far: what it paid, and a free game's raw sum while it plays — the recording's free frames count it in (12,780,000 …).
        var told = played.SessionWon + (after.Free is { Left: > 0 } running && played.Command != PlayCommand.NormalSpin ? bet.Pay(running.RawCoins) : 0);
        if (told > 0)
        {
            frame["wat"] = told;
        }

        return frame;
    }

    /// <summary>
    /// An open session as the join resumes it (TD:r006/MainWriter9947.ts:22-291): the paid spin from <c>nMx</c>, its rows, its lines
    /// <c>nLn</c> and its thirty cells <c>mx0</c>; Tiệc Bàn Đào in play from <c>bg</c>, the picks left <c>bpRe</c> and the board <c>bMx</c>;
    /// the free game from <c>fRe</c>, <c>fta</c>, <c>mul</c>, its raw sum <c>fa</c> and the last free spin's grid with every Wild <c>fMx</c>
    /// (none before the first spin: FreeDirector9947.ts:30-41 sets the middle Wild itself).
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = TayDuGame.Read(open.State);
        var bet = BetOf(open.BetLevel, open.ExtraLevel, open.SessionId);
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["s"] = session.Phase == TayDuPhase.Peaches ? BonusState : FreeState;
        var paid = TayDuSpin.Read(session.Stopped);
        frame["nMx"] = Names(paid.Matrix);
        frame["mx0"] = Names(paid.Stopped);
        Lines(frame, "nLn", paid.Wins, bet);
        if (session.Phase == TayDuPhase.Peaches && session.Peaches is { } peaches)
        {
            frame["bg"] = 1;
            frame["bpRe"] = PeachBanquet.CellCount - peaches.Opened.Count;
            frame["bMx"] = Board(peaches);
        }

        Free(frame, session, bet, multiplier: true);
        if (session.Free is { } free)
        {
            frame["fa"] = bet.Pay(free.RawCoins);
            if (session.FreeMatrix is { } last)
            {
                frame["fMx"] = Names(last);
            }
        }

        var told = open.Won + (session.Free is { Left: > 0 } running ? bet.Pay(running.RawCoins) : 0);
        if (told > 0)
        {
            frame["wat"] = told;
        }

        return frame;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30-WAYS.md §3.10): TD:r002/BetDetailHistoryProtrail9947.ts asks the summary, then
    // every step at once (from 0, size 20); BetDetailHistoryPage9947.ts and SlotTableHistory9947.ts draw them.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>One entry a step, "index:mode:0:0:0:pool" as the family's (the client keeps it, reads none of it).</summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new([.. session.Steps.Select(played =>
            (JsonNode)string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{ModeOf(played.Command)}:0:0:0:{played.JackpotWon}"))]);
    }

    /// <summary>
    /// SummaryDetail9947.ts:42-55 and SlotTableHistory9947.ts:57-81: the bet, the whole win and its parts — the paid spin's, the free game's
    /// (raw times the multiplier), the pool — and the free game's spins ("Lượt a/total").
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long jackpot = 0;
        var spins = 0;
        var picks = 0;
        foreach (var played in session.Steps)
        {
            switch (played.Command)
            {
                case PlayCommand.NormalSpin:
                    normal += played.Won;
                    break;
                case PlayCommand.FreeSpin:
                    free += played.Won;
                    spins++;
                    break;
                default:
                    jackpot += played.JackpotWon;
                    picks++;
                    break;
            }
        }

        return new JsonObject
        {
            ["totalBetAmount"] = session.TotalBet,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = spins,
            // The "Chọn hũ" line shows totalJpWinAmount only when bonusGameTotal > 0 (SummaryDetail9947.ts:44, 57): the peaches picked.
            ["bonusGameTotal"] = picks,
        };
    }

    /// <summary>
    /// SlotTableHistory9947.ts:57-148: a spin's mode, grid (the client counts its rows from its length), its lines as one string "[a,b]" — never
    /// absent, "[]" for none, the client splits it — its win and, in the free game, the multiplier as it stood; a pick its board, three by
    /// three, and the third alike its pool's key (only the last pick of a run is drawn, BetDetailHistoryPage9947.ts:85-87).
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = TayDuGame.ReadShown(played.Shown);
        var bet = BetOf(played.BetLevel, played.ExtraLevel, played.SessionId);
        var item = new JsonObject { ["mode"] = ModeOf(played.Command) };
        if (shown.Spin is { } spin)
        {
            item["matrixResult"] = Names(spin.Matrix);
            item["paylines"] = LineString(spin.Wins, bet);
            item["winAmount"] = played.Won;
        }
        else if (shown.FreeSpin is { } free)
        {
            item["matrixResult"] = Names(free.Matrix);
            item["paylines"] = LineString(free.Wins, bet);
            item["winAmount"] = bet.Pay(free.WonCoins);
            item["multiplier"] = shown.After.Free!.Multiplier;
        }
        else
        {
            item["matrixResult"] = Board(shown.Pick!.After);
            item["matrixFormat"] = new JsonArray(3, 3, 3);
            item["winAmount"] = played.JackpotWon;
            if (played.JackpotTier is { } tier)
            {
                item["latestWinJackpotInfo"] = new JsonArray(new JsonObject
                {
                    ["jackpotId"] = Cc30SlotFrame.PoolKey(ServiceId, played.BetLevel, tier),
                    ["jackpotAmount"] = played.JackpotWon,
                });
            }
        }

        return item;
    }

    /// <summary>A peach's symbol on the wire: 1 GRAND, 2 MAJOR, 3 MINOR (TD:r000/MiniItem9947.ts:106-110).</summary>
    public static int CodeOf(JackpotTier tier) => tier switch
    {
        JackpotTier.Grand => 1,
        JackpotTier.Major => 2,
        JackpotTier.Minor => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Not a jackpot of Tây Du."),
    };

    private static string SymbolOf(JackpotTier tier) => CodeOf(tier).ToString(CultureInfo.InvariantCulture);

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpin => "free",
        _ => "bonus",
    };

    private static CoinBet BetOf(int betLevel, int extraLevel, long sessionId) =>
        TayDuGame.Ladder.At(betLevel, extraLevel) ?? throw new InvalidOperationException($"Session {sessionId} is of no bet of Tây Du.");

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

    // The free game the session plays or waits for: fRe the spins left (none at the end), fta its spins, mul in its own frames and the
    // picks it waits behind — the client goes from Tiệc Bàn Đào into it on the last pick's frame (TDMW:428).
    private static void Free(JsonObject frame, TayDuSession after, CoinBet bet, bool multiplier)
    {
        if (after.Free is not { } free)
        {
            return;
        }

        if (free.Left > 0)
        {
            frame["fRe"] = free.Left;
        }

        frame["fta"] = free.Total;
        if (multiplier)
        {
            frame["mul"] = free.Multiplier;
        }
    }

    private static void Won(JsonObject frame, long won)
    {
        if (won > 0)
        {
            frame["wa"] = won;
        }
    }

    // The nine peaches by cell: an open one its symbol, a closed one 0 (the client fills none: TDDS:45-57).
    private static JsonArray Board(PeachState peaches)
    {
        var cells = new int[PeachBanquet.CellCount];
        for (var pick = 0; pick < peaches.Opened.Count; pick++)
        {
            cells[peaches.Opened[pick]] = CodeOf(peaches.RevealAt(pick));
        }

        return new([.. cells.Select(cell => (JsonNode)cell)]);
    }

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(symbol => (JsonNode)TayDuSymbols.Name(symbol))]);

    // "<symbol>;<amount, two decimals>;<reels>;<ways>;<coins of the table>" (TutorialData9947.json "6;120000.00;3;6;20"); none for no win.
    private static void Lines(JsonObject frame, string key, IReadOnlyList<WayWin> wins, CoinBet bet)
    {
        if (wins.Count > 0)
        {
            frame[key] = new JsonArray([.. LinesOf(wins, bet).Select(line => (JsonNode)line)]);
        }
    }

    private static string LineString(IReadOnlyList<WayWin> wins, CoinBet bet) => string.Concat("[", string.Join(',', LinesOf(wins, bet)), "]");

    private static IEnumerable<string> LinesOf(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        wins.Select(win => string.Create(CultureInfo.InvariantCulture, $"{TayDuSymbols.Name(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"));
}
