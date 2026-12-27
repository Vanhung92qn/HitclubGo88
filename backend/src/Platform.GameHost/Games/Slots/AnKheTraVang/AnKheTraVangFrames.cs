using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.AnKheTraVang;
using Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Platform.GameHost.Games.Slots.AnKheTraVang;

/// <summary>
/// Ăn Khế Trả Vàng's frames, key for key as the recorded server sent them (ktek_slot_9998/_frompack/TutorialData9998b.json, called
/// TDATA below — two sessions, a free game of sixteen steps and a mini game of eight; docs/cong/go88/HOP-DONG-AN-KHE-TRA-VANG.md).
/// Its client has no USE_SHORT_PARAM, so every name is the long one and a step rides under the service and a <c>data</c>
/// (<see cref="Cc30SlotDialect.Long"/>); a boolean is a real JSON boolean; a key the recording leaves out is left out
/// (<c>payLines</c> without a win, <c>freeSpinRemain</c> at zero, <c>miniGameMatrix</c> before the first coin is opened).
/// 🔴 The wire's <c>matrix</c> is laid out BY ROW — <c>i[reel][row] = t[reel + 5 × row]</c>, T249/utils.js:533-542 — while the
/// history's <c>matrixResult</c> is laid out by reel (T521/SlotTableHistory9998b.js:78-130): two layouts in one game, and the
/// rules keep their cells by reel. A = ktek_slot_9998/scripts.
/// </summary>
internal sealed class AnKheTraVangFrames : ICc30SlotFrames
{
    public const string ServiceId = "9998";

    /// <summary>Config9998b.js:79 JP_PREFIX_EVENT: what the client strips off a pool's key before reading the rest.</summary>
    public const string Prefix = "AKTV_JP_";

    /// <summary>
    /// 🔴 What a pool's key names is NOT the bet level: it is the spin's coin, <c>totalBet / PAY_LINE_LENGTH</c> with the dot taken
    /// out (T523/Jackpot9998b.js:16-24, overriding the family's levelled key in T322/Jackpot.js:98-112). A spin costs 25 coins and
    /// PAY_LINE_LENGTH is 250, so the five bets of 250 · 1,000 · 5,000 · 25,000 · 100,000 are keyed 1 · 4 · 20 · 100 · 400 — the
    /// numbers the recorded <c>trialJpl</c> spells (TDATA, twenty-four entries) and the lobby's jackpot table reads
    /// (<c>AKTV_JP_4_GRAND</c> under 1K, <c>AKTV_JP_20_GRAND</c> under 5K, <c>AKTV_JP_400_GRAND</c> under 100K, both captures).
    /// </summary>
    private static readonly int[] KeyOfLevel = [1, 4, 20, 100, 400];

    /// <summary>Config9998b.js:92 TABLE_FORMAT: the rows of each reel, which the history's grid carries.</summary>
    private static readonly int[] Format = [Rows, Rows, Rows, Rows, Rows];

    /// <summary>
    /// The mini game's board as the history lays it out: twelve coins in four columns of three
    /// (T521/SlotTableHistory9998b.js:152-168 places cell <c>c</c> at column <c>c % 4</c>, row <c>c / 4</c>, and centres by
    /// <c>matrixFormat.length</c> columns and <c>matrixFormat[0]</c> rows; T527/TableMiniGame9998b.js:75-112 hard-codes the same).
    /// </summary>
    private static readonly int[] MiniFormat = [3, 3, 3, 3];

    Cc30SlotDialect ICc30SlotFrames.Dialect => Cc30SlotDialect.Long;

    public string PoolPrefix => Prefix;

    /// <inheritdoc cref="KeyOfLevel"/>
    public string PoolKeyOf(int betLevel, JackpotTier tier) => PoolKeyAt(betLevel, tier);

    /// <inheritdoc cref="KeyOfLevel"/>
    public static string PoolKeyAt(int betLevel, JackpotTier tier) => betLevel >= 1 && betLevel <= KeyOfLevel.Length
        ? string.Create(CultureInfo.InvariantCulture, $"{Prefix}{KeyOfLevel[betLevel - 1]}_{JackpotTiers.Name(tier)}")
        : throw new ArgumentOutOfRangeException(nameof(betLevel), betLevel, "Not a bet level of Ăn Khế Trả Vàng.");

    /// <summary>
    /// The join's <c>extendData</c>: the bet levels alone (Director.js:325-331 reads <c>mBet</c> and keys each entry by the FIRST
    /// CHARACTER of its key, so the keys are the server's — the "10-30-50-70-90" of Config9998b.js:132 is only what the client falls
    /// back to when no server answers). The game carries nothing from one session to the next, and its one extra level costs nothing,
    /// so there is no <c>eb</c>: the client reads none (Director.js:300-345).
    /// </summary>
    JsonObject ICc30SlotFrames.Extend(Cc30SlotCarries carries) => new()
    {
        ["mBet"] = Cc30SlotFrame.Ladder([.. AnKheTraVangGame.Ladder.All.Select(bet => bet.TotalBet)]),
    };

    public JsonObject Step(Cc30SlotPlayed played, string userId)
    {
        ArgumentNullException.ThrowIfNull(played);
        var shown = AnKheTraVangGame.ReadShown(played.Shown);
        var bet = AnKheTraVangGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Ăn Khế Trả Vàng.");
        var frame = Head(played.PublicId, played.Version, played.CommandId, bet, played.Finished, userId);
        Body(frame, shown.After, bet, played.SessionWon);
        var last = new JsonObject();
        switch (played.Command)
        {
            case PlayCommand.NormalSpin when shown.Spin is { } spin:
            {
                var result = new JsonObject { ["matrix"] = Wire(spin.Matrix) };
                if (spin.Wins.Count > 0)
                {
                    result["winAmount"] = bet.Pay(spin.WonCoins);
                    result["payLines"] = Lines(spin.Wins, bet);
                }

                // How many mini games the spin opened, which the client reads as a count (A/T526/SlotGameWriter9998b.js:356, 441-443);
                // and the three birds to press, the numbers of Config9998b.js:95-99 FREE_OPTIONS (TDATA session 1 step 1).
                if (spin.OpensMiniGame)
                {
                    result["miniGame"] = MiniGames;
                }

                if (spin.OpensFreeGame)
                {
                    result["freeSpinOption"] = Options();
                }

                last["normalSpinResult"] = result;
                break;
            }

            case PlayCommand.FreeSpinOption when shown.Choice is { } choice:
                last["freeSpinOptionResult"] = new JsonObject
                {
                    ["freeSpin"] = choice.Spins,
                    ["multiplier"] = choice.Multiplier,
                };
                break;

            case PlayCommand.FreeSpin when shown.Free is { } free:
            {
                var result = new JsonObject { ["matrix"] = Wire(free.Matrix) };
                if (free.Wins.Count > 0)
                {
                    result["winAmount"] = bet.Pay(free.WonCoins);
                }

                // The spins this one's own Scatters added (TDATA session 1 steps 5 and 9: "freeSpin": 1 beside a freeSpinCount one higher).
                if (free.Scatters > 0)
                {
                    result["freeSpin"] = free.Scatters * AnKheTraVangFreeSpin.SpinsPerScatter;
                }

                // On every free spin of the free game, the one the chosen bird drew: the client writes it on each wild it shows.
                result["multiplier"] = free.Multiplier;
                if (free.Wins.Count > 0)
                {
                    result["payLines"] = Lines(free.Wins, bet);
                }

                last["freeSpinResult"] = result;
                break;
            }

            case PlayCommand.MiniGame when shown.Pick is { } pick:
            {
                // The coin's jackpot, 1 to 4 — the client takes it as the place of the picture to show (A/T524/JackpotWin9998b.js:26).
                var result = new JsonObject { ["symbolMini"] = (int)pick };
                if (played.JackpotTier is { } tier)
                {
                    result["jackpotId"] = PoolKeyOf(played.BetLevel, tier);
                    result["jackpot"] = checked(played.JackpotWon + played.Boost);
                }

                last["miniGameResult"] = result;
                break;
            }

            default:
                throw new InvalidOperationException($"Step {played.Version} of session {played.SessionId} shows nothing of its command {played.Command}.");
        }

        // The client matches a state-pushed by the step's own commandId and its lastEvent's (GSS:819-821): both are this command.
        last["commandId"] = played.CommandId;
        frame["lastEvent"] = last;
        return frame;
    }

    /// <summary>
    /// An open session as the join's <c>&lt;userId&gt;</c> carries it. The client resumes it from the frame's own keys
    /// (A/T526/SlotGameWriter9998b.js:11-33 reads <c>matrix</c>, <c>payLines</c>, <c>winAmount</c>, <c>betDenom</c>,
    /// <c>miniGameRemain</c>, <c>miniGameMatrix</c>, <c>freeSpinOption</c>, <c>freeSpinRemain</c> and <c>matrixFreeSpin</c>),
    /// which is why a step carries them too: its client replaces the whole session with each frame it is sent
    /// (T523/DataStore9998b.js:22).
    /// <para>
    /// 🔴 It must carry a <c>lastEvent</c> all the same, with ONE of the three result keys. The resume runs through the same
    /// reader as a step (T310/Writer.makeScriptResume → DataStore9998b.formatData:19-66), which reads <c>t.lastEvent</c> and
    /// then <c>miniGameResult</c> / <c>freeSpinResult</c> / <c>normalSpinResult</c>, and sets <c>type</c> on whichever it finds
    /// — with none, it throws on <c>undefined</c> and the scene dies on the way back in. The key chosen is also what puts the
    /// client back in the right mode. The free spin's own <c>freeSpin</c> is left out: it is what the client counts a retrigger
    /// by, and the spin that gave it is long over.
    /// </para>
    /// </summary>
    public JsonObject Resume(Cc30OpenSession open, string userId)
    {
        ArgumentNullException.ThrowIfNull(open);
        var session = AnKheTraVangGame.Read(open.State);
        var bet = AnKheTraVangGame.Ladder.At(open.BetLevel, open.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {open.SessionId} is of no bet of Ăn Khế Trả Vàng.");
        var frame = Head(open.PublicId, open.Version, null, bet, finished: false, userId);
        Body(frame, session, bet, open.Won);
        frame["lastEvent"] = Resumed(session, bet);
        return frame;
    }

    /// <summary>The <c>lastEvent</c> of a resume: the step the session stands on, read from the session itself.</summary>
    private static JsonObject Resumed(AnKheTraVangSession session, CoinBet bet)
    {
        if (session.Phase == AnKheTraVangPhase.MiniGame && session.Picks.Count > 0)
        {
            return new JsonObject
            {
                ["miniGameResult"] = new JsonObject { ["symbolMini"] = (int)session.Picks[^1] },
            };
        }

        if (session.Phase == AnKheTraVangPhase.FreeGame && session.LastFree is { } free)
        {
            var spin = new JsonObject { ["matrix"] = Wire(free.Matrix), ["multiplier"] = free.Multiplier };
            if (free.Wins.Count > 0)
            {
                spin["winAmount"] = bet.Pay(free.WonCoins);
                spin["payLines"] = Lines(free.Wins, bet);
            }

            return new JsonObject { ["freeSpinResult"] = spin };
        }

        // The paid spin is where the session still stands: the birds are not pressed yet, the first coin is not opened yet, or the
        // bird was pressed and no free spin has been played.
        var paid = new JsonObject { ["matrix"] = Wire(session.Matrix) };
        if (session.Wins.Count > 0)
        {
            paid["winAmount"] = bet.Pay(session.Wins.Sum(win => win.Coins));
            paid["payLines"] = Lines(session.Wins, bet);
        }

        if (session.Phase == AnKheTraVangPhase.FreeOption)
        {
            paid["freeSpinOption"] = Options();
        }

        if (session.Phase == AnKheTraVangPhase.MiniGame)
        {
            paid["miniGame"] = MiniGames;
        }

        return new JsonObject { ["normalSpinResult"] = paid };
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // The history's detail (docs/HOP-DONG-SLOT-CC30.md §13): A/T521/SlotTableHistory9998b.js and A/T521/BetDetailHistory9998b.js
    // over cc-common T328/BetDetailHistory.js and T328/SlotHistorySummaryImagesv2.js read it.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The steps of the session as its detail lists them (BetDetailHistory.js:279-315): "index:mode:…", the index the one …Details is
    /// asked with. The bird pressed is <c>free_option</c>, which the client makes no tab of and pages over (:375-390); the free spins
    /// are numbered Free1, Free2 … because this game's BetHistory.prefab sets <c>hasFreespinOption</c> true (:5151), which is also why
    /// the third field is not read and is 0; a pick is <c>bonus</c>, numbered Bonus1, Bonus2 … by the client.
    /// </summary>
    public JsonArray HistoryScroll(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var scroll = new JsonArray();
        foreach (var played in session.Steps)
        {
            scroll.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{played.Version - 1}:{ModeOf(played.Command)}:0:0:0:{(played.JackpotTier is null ? 0 : 1)}"));
        }

        return scroll;
    }

    /// <summary>
    /// The session as its detail opens it. This game's summary is the picture one (SlotHistorySummaryImages9998.js over
    /// SlotHistorySummaryImagesv2.js:44-70), which reads <c>totalNormalWinAmount</c>, <c>totalFreeWinAmount</c>,
    /// <c>totalJpWinAmount</c>, <c>totalBonusWinAmount</c> and <c>freeSummary</c> — the last naming which bird was pressed, so the
    /// free total lands on that bird's line (FREE_1, FREE_2, FREE_3 of its prefab, :6034-6244). The rest is what every version of
    /// the family tells.
    /// </summary>
    public JsonObject HistorySummary(Cc30SessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        long normal = 0;
        long free = 0;
        long bonus = 0;
        long jackpot = 0;
        var spins = 0;
        var option = 0;
        var pops = new JsonArray();
        foreach (var played in session.Steps)
        {
            var after = AnKheTraVangGame.ReadShown(played.Shown).After;
            normal += played.Command == PlayCommand.NormalSpin ? played.Won : 0;
            free += played.Command == PlayCommand.FreeSpin ? played.Won : 0;
            bonus += played.Command == PlayCommand.MiniGame ? checked(played.Won + played.JackpotWon + played.Boost) : 0;
            jackpot += checked(played.JackpotWon + played.Boost);
            spins = Math.Max(spins, after.FreeTotal);
            option = Math.Max(option, after.Option);
            if (played.JackpotTier is { } tier)
            {
                pops.Add(new JsonObject
                {
                    ["mode"] = ModeOf(played.Command),
                    ["id"] = PoolKeyOf(played.BetLevel, tier),
                    ["amt"] = checked(played.JackpotWon + played.Boost),
                });
            }
        }

        var first = session.Steps.Count > 0 ? session.Steps[0] : throw new InvalidOperationException("An Ăn Khế Trả Vàng session of no step.");
        var bet = AnKheTraVangGame.Ladder.At(first.BetLevel, first.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {first.SessionId} is of no bet of Ăn Khế Trả Vàng.");
        var summary = new JsonObject
        {
            ["sessionId"] = session.PublicId.ToString("D"),
            ["totalBetAmount"] = bet.TotalBet,
            ["betDenom"] = bet.Coin,
            ["totalWinAmount"] = session.Won,
            ["totalNormalWinAmount"] = normal,
            ["totalFreeWinAmount"] = free,
            ["totalBonusWinAmount"] = bonus,
            ["totalJpWinAmount"] = jackpot,
            ["freeGameTotal"] = spins,
            ["selectedOption"] = option,
            ["jpInfo"] = pops,
        };
        if (option > 0)
        {
            summary["freeSummary"] = new JsonArray(new JsonObject { ["selectOption"] = option, ["winAmount"] = free });
        }

        return summary;
    }

    /// <summary>
    /// A step of the session as its detail shows it (SlotTableHistory.js:33-58, A/T521/SlotTableHistory9998b.js:21-168): the grid by
    /// reel, the mode, the coin, the ways as the text of a list — and, on a free spin, the multiplier it wrote on each wild and the
    /// bird whose wild it was; on a pick, the board of twelve coins and the key of the jackpot that came out.
    /// </summary>
    public JsonObject? HistoryStep(Cc30SessionRecord session, int index, string userId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (index < 0 || index >= session.Steps.Count)
        {
            return null;
        }

        var played = session.Steps[index];
        var shown = AnKheTraVangGame.ReadShown(played.Shown);
        var after = shown.After;
        var bet = AnKheTraVangGame.Ladder.At(played.BetLevel, played.ExtraLevel)
            ?? throw new InvalidOperationException($"Session {played.SessionId} is of no bet of Ăn Khế Trả Vàng.");
        var item = played.Command == PlayCommand.MiniGame
            ? new JsonObject
            {
                ["mode"] = ModeOf(played.Command),
                ["matrixResult"] = Board(after.Picks),
                ["matrixFormat"] = Shape(MiniFormat),
                ["betDenom"] = bet.Coin,
                ["bettingLines"] = Ways,
                ["winAmount"] = played.Won,
            }
            : Table(played, shown, bet);
        if (played.JackpotTier is { } tier)
        {
            // One object, not a list: the detail reads latestWinJackpotInfo.jackpotAmount (BetDetailHistory.js:265-266, 446-452), and
            // the board dims every coin whose jackpot the key does not name (A/T521/SlotTableHistory9998b.js:155-165).
            item["latestWinJackpotInfo"] = new JsonObject
            {
                ["jackpotId"] = PoolKeyOf(played.BetLevel, tier),
                ["jackpotAmount"] = checked(played.JackpotWon + played.Boost),
            };
        }

        return item;
    }

    /// <summary>A spin's step: the paid spin, the bird pressed (which shows the paid grid again), or a free spin.</summary>
    private static JsonObject Table(Cc30SlotPlayed played, AnKheTraVangShown shown, CoinBet bet)
    {
        var free = shown.Free;
        var cells = free?.Matrix ?? shown.Spin?.Matrix ?? shown.After.Matrix;
        var wins = free?.Wins ?? shown.Spin?.Wins ?? shown.After.Wins;
        return new JsonObject
        {
            ["mode"] = ModeOf(played.Command),
            ["matrixResult"] = Names(cells),
            ["matrixFormat"] = Shape(Format),
            ["betDenom"] = bet.Coin,
            ["bettingLines"] = Ways,
            ["multiplier"] = free?.Multiplier ?? 1,
            ["selectedOption"] = shown.After.Option,
            ["paylines"] = "[" + string.Join(", ", Texts(wins, bet)) + "]",
            ["winAmount"] = played.Won,
        };
    }

    // ---------------------------------------------------------------------------------------------------------------------------
    // What a frame carries of the session itself, the same on a step and on a resume.
    // ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>How many mini games a paid spin opens: one, the only number this game's client is ever sent.</summary>
    private const int MiniGames = 1;

    private static JsonObject Head(Guid publicId, int version, string? commandId, CoinBet bet, bool finished, string userId)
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

        // The coin, not a bet id: this client is told what one line costs and multiplies by 25 itself (A/T526/SlotGameWriter9998b.js:40).
        frame["betDenom"] = bet.Coin;
        frame["isFinished"] = finished;
        frame["isTrialMode"] = false;
        frame["stateType"] = ServiceId;
        return frame;
    }

    private static void Body(JsonObject frame, AnKheTraVangSession session, CoinBet bet, long won)
    {
        // The paid spin's grid and its ways ride on every step of the session, as the recording has it (TDATA, all twenty-four steps).
        frame["matrix"] = Wire(session.Matrix);
        if (session.Wins.Count > 0)
        {
            frame["payLines"] = Lines(session.Wins, bet);
        }

        if (won > 0)
        {
            frame["winAmount"] = won;
        }

        if (session.Phase == AnKheTraVangPhase.FreeOption)
        {
            frame["freeSpinOption"] = Options();
        }

        if (session.Option > 0)
        {
            // sfo is the bird pressed, which the client reads for the free game's art (A/T524/IntroFreeGame9998b.js:31,
            // A/T528/SlotSymbol9998b.js:38); freeSpinCount every spin the free game has given, retriggers counted.
            frame["sfo"] = session.Option;
            frame["freeSpinCount"] = session.FreeTotal;
            if (session.FreeLeft > 0)
            {
                frame["freeSpinRemain"] = session.FreeLeft;
            }

            if (session.LastFree is { } free)
            {
                frame["matrixFreeSpin"] = Wire(free.Matrix);
            }
        }

        if (session.Phase == AnKheTraVangPhase.MiniGame || session.Picks.Count > 0)
        {
            frame["miniGameCount"] = MiniGames;
            if (session.Phase == AnKheTraVangPhase.MiniGame)
            {
                frame["miniGameRemain"] = MiniGames;
            }

            if (session.Picks.Count > 0)
            {
                frame["miniGameMatrix"] = Board(session.Picks);
            }
        }
    }

    /// <summary>The three birds, as the spin that opened the free game offers them (Config9998b.js:95-99 FREE_OPTIONS).</summary>
    private static JsonArray Options() => new([.. AnKheTraVangFreeOptions.All.Select(option => (JsonNode)option)]);

    /// <summary>
    /// The mini game's twelve coins: the jackpots opened so far in the order they were opened, then a 0 for each coin still shut —
    /// the board fills from its FIRST slot however the player clicks (TDATA session 2: [2], [2,4], [2,4,4] …), and the client fills
    /// the shut ones itself when the game ends (A/T527/TableMiniGame9998b.js:75-112).
    /// </summary>
    private static JsonArray Board(IReadOnlyList<short> picks)
    {
        var board = new JsonArray();
        for (var at = 0; at < AnKheTraVangMiniGame.Coins; at++)
        {
            board.Add(at < picks.Count ? (int)picks[at] : 0);
        }

        return board;
    }

    private static string ModeOf(PlayCommand command) => command switch
    {
        PlayCommand.NormalSpin => "normal",
        PlayCommand.FreeSpinOption => "free_option",
        PlayCommand.FreeSpin => "free",
        PlayCommand.MiniGame => "bonus",
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Not a command of Ăn Khế Trả Vàng."),
    };

    private static JsonArray Shape(int[] format) => new([.. format.Select(rows => (JsonNode)rows)]);

    /// <summary>The cells as the wire lays them out: by ROW (<see cref="AnKheTraVangFrames"/>).</summary>
    private static JsonArray Wire(IReadOnlyList<short> cells)
    {
        var wire = new JsonArray();
        for (var row = 0; row < Rows; row++)
        {
            for (var reel = 0; reel < Reels; reel++)
            {
                wire.Add(NameOf(cells[(reel * Rows) + row]));
            }
        }

        return wire;
    }

    /// <summary>The cells as the history lays them out: by reel, the order the rules keep them in.</summary>
    private static JsonArray Names(IReadOnlyList<short> cells) => new([.. cells.Select(cell => (JsonNode)NameOf(cell))]);

    private static JsonArray Lines(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        new([.. Texts(wins, bet).Select(text => (JsonNode)text)]);

    /// <summary>
    /// A way's win as the client parses it (T249/utils.js:544-565 convertPayLineAllways): the symbol, the money with two decimals, the
    /// reels of the run, the ways it takes and the coins of the table — five fields, no sixth. The multiplier of a free spin's wild is
    /// already inside the ways: the recorded 324-ways win of TDATA session 1 step 14 (1 × 2 × 9 × 9 × 2 cells, the two wilds standing
    /// for eight each) paid 388 × 324 coins, which a multiplier applied afterwards could not give.
    /// </summary>
    private static IEnumerable<string> Texts(IReadOnlyList<WayWin> wins, CoinBet bet) =>
        wins.Select(win => string.Create(
            CultureInfo.InvariantCulture,
            $"{NameOf(win.Symbol)};{Cc30SlotFrame.Decimals(bet.Pay(win.Coins))};{win.Reels};{win.Ways};{win.Pay}"));
}
