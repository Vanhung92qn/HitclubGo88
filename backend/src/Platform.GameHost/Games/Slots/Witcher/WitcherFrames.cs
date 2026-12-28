using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Platform.GameHost.Games.Slots.Witcher;

/// <summary>
/// The Witcher's frames, key for key as the recorded server sent them (ktek_slot_9985/_frompack/TutorialDataSpin9985.json, called
/// TDATA below; docs/cong/go88/HOP-DONG-WITCHER.md). Its client has no USE_SHORT_PARAM, so every name is the long one and a step
/// rides under the service and a <c>data</c> (<see cref="Cc30SlotDialect.Long"/>); a boolean is a real JSON boolean, not "T"/"F";
/// a key the recording leaves out is left out (<c>normalGamePayLines</c> without a win, <c>freeGameRemain</c> at zero,
/// <c>extend.fmbl</c> at zero). W = ktek_slot_9985/scripts.
/// </summary>
internal sealed class WitcherFrames : ICc30SlotFrames
{
    public const string ServiceId = "9985";

    /// <summary>Config9985.js JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "TWITCHER_JP_";

    /// <summary>
    /// 🔴 The one key of the one pool: the prefix and the tier's name, no bet level. Jackpot9985.renderJackpot reads
    /// <c>jackpotData[JP_NAMES[0]]</c> — the bare "GRAND" after the prefix is stripped (T553/Jackpot9985.js:20-31, overriding
    /// T322/Jackpot.js:98-112, which is where the family's levelled key comes from), so a key with a level in it leaves the game's
    /// jackpot label at 0. The recorded frames spell it the same (<c>trialJpl</c> "TWITCHER_JP_GRAND;…"), and so does the lobby: all
    /// four bet tabs of kts_9985 carry <c>mucCuoc: "TWITCHER_JP_GRAND"</c>. Found by e2e/genb-witcher-flow.mjs, 2026-12-27.
    /// </summary>
    public const string PoolKey = Prefix + "GRAND";

    /// <summary>Config9985.js TABLE_FORMAT: the rows of each reel, which every frame with a grid carries.</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>The jackpot's place in Config9985.js JP_NAMES, which <c>jpInfo</c> names it by (W/T552/SlotGameWriter9985.js:235-241).</summary>
    private const string GrandIndex = "0";

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <summary>One key for every bet level: the game has one pool (<see cref="WitcherGame.PoolLevel"/>).</summary>
    public string PoolKeyOf(int betLevel, JackpotTier tier) => tier == JackpotTier.Grand
        ? PoolKey
        : throw new ArgumentOutOfRangeException(nameof(tier), tier, "The Witcher has one jackpot, GRAND.");

    /// <summary>
    /// The join's <c>extendData</c>: the bet levels alone (Director.js:325-330 reads <c>mBet</c> and keys each entry by the first
    /// character of its key). The Witcher carries nothing from one session to the next, and has one extra level, which its client
    /// does not offer.
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. WitcherGame.Ladder.All.Select(bet => bet.TotalBet)]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = WitcherGame.ReadShown(played.Shown);
        var bet = WitcherGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of the Witcher.");
        var session = shown.After;
        var frame = Head(played.PublicId, played.Version, played.CommandId, played.BetId, played.Finished, userId);
        var last = new JsonObject();

        // The paid spin's grid rides on every step of the session, as the recording has it (TDATA, all thirteen steps).
        frame["normalGameMatrix"] = Names(session.Matrix);
        frame["normalGameTableFormat"] = Rows3();
        if (session.Wins.Count > 0)
        {
            frame["normalGamePayLines"] = Lines(session.Wins, bet, null);
            frame["normalGameWinAmount"] = bet.Pay(session.Wins.Sum(win => win.Coins));
        }

        if (session.FreeTotal > 0)
        {
            frame["freeGameTotal"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["freeGameRemain"] = session.FreeLeft;
            }
        }

        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { } spin:
            {
                var result = new JsonObject { ["matrix"] = Names(spin.Matrix) };
                var jackpot = played.JackpotTier is null ? 0 : checked(played.JackpotWon + played.Boost);
                if (spin.Wins.Count > 0)
                {
                    result["payLines"] = Lines(spin.Wins, bet, null);
                }

                // The result's own winAmount is the ways AND the jackpot (TDATA session 2: jpInfo 50,001,600 with no payLines, winAmount
                // the same 50,001,600) — the frame's normalGameWinAmount above is the ways alone, which that session leaves out.
                var paid = checked(bet.Pay(spin.WonCoins) + jackpot);
                if (paid > 0)
                {
                    result["winAmount"] = paid;
                }

                if (spin.Swords.Count > 0)
                {
                    result["subSym1"] = Cells(spin.Swords);
                    frame["extend"] = new JsonObject { ["subSym1"] = Cells(spin.Swords) };
                }

                if (played.JackpotTier is not null)
                {
                    // The tier's place and what it paid, with two decimals (W/T552/SlotGameWriter9985.js:235-241, 296-300).
                    result["jpInfo"] = GrandIndex + ";" + Cc30SlotFrame.Decimals(jackpot);
                }

                if (spin.OpensFreeGame)
                {
                    result["freeGame"] = WitcherSpin.FreeSpins;
                }

                last["normalGameResult"] = result;
                break;
            }

            case PlayCommand.FreeSpin when shown.Free is { } free:
            {
                var extend = new JsonObject { ["fwm"] = free.MultiplierAfter };
                if (free.BarAfter > 0)
                {
                    extend["fmbl"] = free.BarAfter;
                }

                frame["extend"] = extend;
                frame["freeGameMatrix"] = Names(free.Matrix);
                frame["freeGameTableFormat"] = Rows3();
                if (free.Wins.Count > 0)
                {
                    frame["freeGamePayLines"] = Lines(free.Wins, bet, free);
                }

                frame["freeGameWinAmount"] = bet.Pay(session.FreeWonCoins);
                last["freeGameResult"] = Result(free, bet);
                break;
            }

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        frame["lastEvent"] = last;
        if (played.SessionWon > 0)
        {
            frame["winAmount"] = played.SessionWon;
        }

        if (played.JackpotTier is not null)
        {
            frame["winJackpotAmount"] = checked(played.JackpotWon + played.Boost);
        }

        frame["extend"] ??= new JsonObject();
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it: the client resumes it from the paid spin's grid, its ways,
    /// the free spins left and the last free grid (W/T552/SlotGameWriter9985.js:23-120 reads exactly these).
    /// <para>
    /// 🔴 And a <c>lastEvent</c> with exactly one result: before that writer runs, the family's (T310/Writer.js:10-15) hands the frame to
    /// <c>formatData</c>, which reads a result off <c>t.lastEvent</c> (W/T550/DataStore9985.js:38-78). Without it the scene died on the
    /// way back into a round: "Cannot read properties of undefined (reading 'normalGameResult')", the spin button grey for good.
    /// </para>
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = WitcherGame.Read(open.State);
        var bet = WitcherGame.Ladder.At(open.BetLevel, open.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of the Witcher.");
        var frame = Head(open.PublicId, open.Version, null, bet.Id, finished: false, userId);
        frame["normalGameMatrix"] = Names(session.Matrix);
        frame["normalGameTableFormat"] = Rows3();
        if (session.Wins.Count > 0)
        {
            frame["normalGamePayLines"] = Lines(session.Wins, bet, null);
            frame["normalGameWinAmount"] = bet.Pay(session.Wins.Sum(win => win.Coins));
        }

        if (open.Won > 0)
        {
            frame["winAmount"] = open.Won;
        }

        var extend = new JsonObject();
        if (session.Swords.Count > 0)
        {
            extend["subSym1"] = Cells(session.Swords);
        }

        if (session.FreeTotal > 0)
        {
            frame["freeGameTotal"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["freeGameRemain"] = session.FreeLeft;
            }

            extend["fwm"] = session.Multiplier;
            if (session.Bar > 0)
            {
                extend["fmbl"] = session.Bar;
            }

            if (session.LastFree is { } free)
            {
                frame["freeGameMatrix"] = Names(free.Matrix);
                frame["freeGameTableFormat"] = Rows3();
                frame["freeGameWinAmount"] = bet.Pay(session.FreeWonCoins);
            }
        }

        frame["extend"] = extend;
        frame["lastEvent"] = session.LastFree is { } last
            ? new JsonObject { ["freeGameResult"] = Result(last, bet) }
            : new JsonObject { ["normalGameResult"] = Paid(session, bet) };
        return frame;
    }

    /// <summary>
    /// The paid spin of an open session as a result. Neither its jackpot nor the free spins it opened: the client played both when the
    /// spin landed, and how many are left is <c>freeGameRemain</c>.
    /// </summary>
    private static JsonObject Paid(WitcherSession session, CoinBet bet)
    {
        var result = new JsonObject { ["matrix"] = Names(session.Matrix) };
        if (session.Wins.Count > 0)
        {
            result["payLines"] = Lines(session.Wins, bet, null);
            result["winAmount"] = bet.Pay(session.Wins.Sum(win => win.Coins));
        }

        return result;
    }

    /// <summary>A free spin as a result: <c>freeGameResult</c> of its own step, and of the session resumed after it.</summary>
    private static JsonObject Result(WitcherFreeSpin free, CoinBet bet)
    {
        var result = new JsonObject { ["matrix"] = Names(free.Matrix) };
        if (free.Wins.Count > 0)
        {
            result["winAmount"] = bet.Pay(free.WonCoins);
            result["payLines"] = Lines(free.Wins, bet, free);
        }

        // fwm is the multiplier the NEXT spin uses, fmbl the bar after this one (TDATA session 4, steps 1-8).
        result["fwm"] = free.MultiplierAfter;
        if (free.BarAfter > 0)
        {
            result["fmbl"] = free.BarAfter;
        }

        if (free.Landed > 0)
        {
            result["flwc"] = free.Landed;
        }

        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): W/T549/SlotTableHistory9985.js, cc-common T328/BetDetailHistory.js and
    // T328/SlotHistorySummary.js read it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (BetDetailHistory.js:279-300): "index:mode:option", the index the one the
    /// detail is asked with. The paid spin is "normal" and every free spin "free"; the Witcher has no free option, so the third
    /// field is 0 and the client numbers the free tabs itself.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            var mode = played.Command == PlayCommand.NormalSpin ? "normal" : "free";
            scroll.Add(string.Create(CultureInfo.InvariantCulture, $"{played.Version - 1}:{mode}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>The session as its detail opens it (SlotHistorySummary.js:51-105).</summary>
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
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            jackpot += played.JackpotWon + played.Boost;
            total = Math.Max(total, WitcherGame.ReadShown(played.Shown).After.FreeTotal);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["id"] = PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = played.JackpotWon + played.Boost,
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("A Witcher session of no step.");
        var bet = WitcherGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of the Witcher.");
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
    /// A step of the session as its detail shows it (SlotTableHistory.js:33-58, W/T549/SlotTableHistory9985.js:30-100): the grid, the
    /// mode, the coin, the ways as the text of a list, and the Witcher's own extras — the twin swords of a paid spin, the multiplier
    /// and the marks of the bar of a free spin.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = WitcherGame.ReadShown(played.Shown);
        var bet = WitcherGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of the Witcher.");
        var free = shown.Free;
        var cells = free?.Matrix ?? shown.Spin!.Matrix;
        var wins = free?.Wins ?? shown.Spin!.Wins;
        var extra = new JsonObject();
        if (free is null)
        {
            extra["subSym"] = Cells(shown.Spin!.Swords);
        }
        else
        {
            extra["nextWildFreeMulplier"] = free.MultiplierAfter;
            extra["freeGameWildCount"] = free.BarAfter;
        }

        var item = new JsonObject
        {
            ["mode"] = free is null ? "normal" : "free",
            ["matrixResult"] = Names(cells),
            ["matrixFormat"] = Rows3(),
            ["betDenom"] = bet.Coin,
            ["bettingLines"] = 1,
            ["paylines"] = "[" + string.Join(", ", Texts(wins, bet, free)) + "]",
            ["winAmount"] = played.Won,
            ["extraData"] = extra,
        };
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 448-452).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyOf(played.BetLevel, tier),
                ["jackpotAmount"] = played.JackpotWon + played.Boost,
            };
        }

        return item;
    }

    private static JsonObject Head(Guid publicId, int version, string? commandId, string betId, bool finished, string userId)
    {
        var frame = new JsonObject
        {
            ["id"] = publicId.ToString("D"),
            ["userId"] = userId,
            ["serviceId"] = ServiceId,
        };
        if (commandId is not null)
        {
            frame["commandId"] = commandId;
        }

        frame["version"] = version;
        frame["betId"] = betId;
        frame["isFinished"] = finished;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    private static JsonArray Rows3() => new([.. Format.Select(rows => (JsonNode)rows)]);

    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    private static JsonArray Cells(IReadOnlyList<int> cells) => new([.. cells.Select(cell => (JsonNode)cell)]);

    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet, WitcherFreeSpin? free) =>
        new([.. Texts(wins, bet, free).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A way's win as the client parses it (T249/utils.js:543-564 convertPayLineAllways): the symbol, the money with two decimals,
    /// the reels of the run, the ways it takes and the coins of the table — and, on a free spin, a sixth field with the multiplier
    /// the wilds of Triss and Yennefer stood for in it, which the client shows beside them (W/T549/SlotTableHistory9985.js:64-76).
    /// </summary>
    private static IEnumerable<string> Texts(IReadOnlyList<WayWin> wins, CoinBet bet, WitcherFreeSpin? free) =>
        wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}{(free is null ? string.Empty : $";{(free.Multiplied(win) ? free.Multiplier : 1)}.0")}"));
}
