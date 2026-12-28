using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.Slots.Cleopatra;
using Platform.Infrastructure.Games.Slots.Cc30;
using static Games.Slots.Cleopatra.CleopatraSymbols;

namespace Platform.GameHost.Tests.Slots;

/// <summary>
/// Golden frames (docs/cong/go88/HOP-DONG-BI-MAT-CLEOPATRA.md §5): the five sessions the vendor's server played for Bí Mật
/// Cleopatra's tutorial (ktek_slot_9988/_frompack/TutorialData9988_VND.json, copied byte for byte — a paid win, a paid loss,
/// another paid win, a free game of ten spins that popped the GRAND on its sixth, and a bonus board of twelve respins whose
/// 1,300 coins were then gambled three times), played again through <see cref="CleopatraGame"/> from its recorded grids and
/// framed by <see cref="CleopatraFrames"/> — which must write every key that server wrote, with the same value, and no other,
/// save the keys trial play adds afterwards (<c>trialWallet</c>, <c>trialJpl</c>, <c>updateTrialBet</c>:
/// <see cref="Cc30SlotTrial"/>).
/// </summary>
public sealed class CleopatraFramesTests
{
    private const string Sha256 = "edab6b75ec2a4cc09fc7d96d57f23ccbe02498111cae1e0bdc5b7d1852c5d743";
    private const string UserId = "user167";

    private static readonly CleopatraFrames Frames = new();

    private static readonly byte[] Bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Slots", "TutorialData9988.json"));

    /// <summary>The recording: five sessions, each a list of steps, each step under the service and a <c>data</c> as the file wraps them.</summary>
    private static readonly JsonObject[][] Recorded =
    [
        .. JsonNode.Parse(Bytes)!.AsArray()
            .Select(session => session!.AsArray().Select(step => step!["9988"]!["data"]!.AsObject()).ToArray()),
    ];

    /// <summary>Keys no live step sends: the ones trial play adds after the frame, and the tutorial file's own.</summary>
    private static readonly HashSet<string> NotSent = new(StringComparer.Ordinal)
    {
        "trialWallet", "trialJpl", "updateTrialBet", "isFinishedTutorial",
    };

    [Fact]
    public void The_recording_is_the_clients_own_file_byte_for_byte()
    {
        Assert.Equal(Sha256, Convert.ToHexStringLower(SHA256.HashData(Bytes)));
        Assert.Equal([1, 1, 1, 11, 19], Recorded.Select(session => session.Length).ToList());
        Assert.Equal("40", Recorded[0][0]["betId"]!.GetValue<string>());

        // The last session's nineteen frames are thirteen of the board and six of the gamble — three rounds, the tutorial's
        // player repeating two of them to walk through the reveal (same id, same commandId, same version).
        var gamble = Recorded[4][13..];
        Assert.Equal([14, 14, 14, 15, 15, 16], gamble.Select(step => step["version"]!.GetValue<int>()).ToList());
    }

    /// <summary>The three sessions of a single paid spin: a win that offers the gamble, a loss, and a bigger win.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_recorded_paid_spin_is_framed_key_for_key_as_the_vendors_server_framed_it(int session)
    {
        var recorded = Recorded[session][0];
        var (bet, publicId) = Opening(recorded);
        var step = Paid(recorded, bet);
        AssertFramed(recorded, Frames.Step(Played(publicId, recorded, bet, PlayCommand.NormalSpin, step, step.Won, 0), UserId), $"session {session}");
    }

    /// <summary>
    /// The free game: the paid spin whose three Scatters opened ten spins and laid one scarab, then the ten spins themselves,
    /// the sixth of them with the wild on all five reels, which pops the GRAND.
    /// </summary>
    [Fact]
    public void The_recorded_free_game_is_framed_spin_by_spin_as_the_vendors_server_framed_it()
    {
        var recorded = Recorded[3];
        var opening = recorded[0];
        var (bet, publicId) = Opening(opening);
        var step = Paid(opening, bet);
        var won = step.Won;
        AssertFramed(opening, Frames.Step(Played(publicId, opening, bet, PlayCommand.NormalSpin, step, won, 0), UserId), "v 1");

        var session = CleopatraGame.Read(step.State);
        Assert.Equal((10, 10), (session.FreeTotal, session.FreeLeft));
        for (var at = 1; at < recorded.Length; at++)
        {
            var frame = recorded[at];
            var result = frame["lastEvent"]!["freeGameResult"]!.AsObject();
            var spin = CleopatraSpin.Read(Reels(result["matrix"]!), free: true, CleopatraGame.MultiplierOf(session));
            step = CleopatraGame.FreeSpun(session, spin);
            session = CleopatraGame.Read(step.State);
            var jackpot = result["jackpotInfo"] is null ? 0 : 50_002_000L;
            Assert.Equal(jackpot > 0, step.Pop is not null);
            won = checked(won + step.Won + jackpot);
            AssertFramed(frame, Frames.Step(Played(publicId, frame, bet, PlayCommand.FreeSpin, step, won, jackpot), UserId), $"v {at + 1}");
        }

        // The round ended where the recording ends it, and what it paid is what the server said: 729,232,000 over ten spins.
        Assert.Equal(CleopatraPhase.Finished, session.Phase);
        Assert.Equal(Number(recorded[^1]["winAmount"]), won);
    }

    /// <summary>
    /// The bonus game: the paid spin whose five scarabs opened the board, then its twelve respins — the first landing two Ra
    /// that collected the eight scarabs then on the board, three that landed nothing and ran the respins down, and the last,
    /// which paid the whole board at once.
    /// </summary>
    [Fact]
    public void The_recorded_bonus_game_is_framed_respin_by_respin_as_the_vendors_server_framed_it()
    {
        var recorded = Recorded[4][..13];
        var opening = recorded[0];
        var (bet, publicId) = Opening(opening);
        var step = Paid(opening, bet);
        var won = step.Won;
        AssertFramed(opening, Frames.Step(Played(publicId, opening, bet, PlayCommand.NormalSpin, step, won, 0), UserId), "v 1");

        var session = CleopatraGame.Read(step.State);
        Assert.Equal((CleopatraPhase.BonusGame, CleopatraBonus.Respins), (session.Phase, session.BonusLeft));
        for (var at = 1; at < recorded.Length; at++)
        {
            var frame = recorded[at];
            step = CleopatraGame.Respun(session, Respin(session.Board, frame["lastEvent"]!["bonusGameResult"]!.AsObject()));
            session = CleopatraGame.Read(step.State);
            won = checked(won + step.Won);
            AssertFramed(frame, Frames.Step(Played(publicId, frame, bet, PlayCommand.MiniGame, step, won, 0), UserId), $"v {at + 1}");
        }

        // The board ended on its 1,300 coins, which the last respin paid at the session's 5,000 a coin.
        Assert.Equal(CleopatraPhase.Finished, session.Phase);
        Assert.Equal(1_300, session.Board.Total);
        Assert.Equal(6_500_000, won);
    }

    /// <summary>
    /// The three gamble rounds the recording played off that board: two won and the third lost, each a session of its own
    /// where the vendor's server kept one id and counted on from the slot session's version. What the client reads — the win,
    /// the rounds left and the flag — is the same either way.
    /// </summary>
    [Fact]
    public void The_recorded_gamble_rounds_are_framed_round_by_round_as_the_vendors_server_framed_them()
    {
        var recorded = new[] { Recorded[4][14], Recorded[4][16], Recorded[4][18] };
        var bet = CleopatraGame.Ladder.Of(Recorded[4][0]["betId"]!.GetValue<string>())!.Value;
        var random = new Scripted(0, 0, 1);
        var state = Last(bet).State;
        var stake = 6_500_000L;
        for (var at = 0; at < recorded.Length; at++)
        {
            var frame = recorded[at];
            Assert.Equal(stake, CleopatraGame.GambleStakeOf(CleopatraGame.Read(state), stake));
            var step = CleopatraGame.Gamble(bet, stake, state, new Cc30SlotLevers(null, 0), CleopatraGame.RightHand, random)
                       ?? throw new InvalidOperationException($"Round {at + 1} was refused.");
            var ours = Frames.Step(Played(Guid.NewGuid(), frame, bet, PlayCommand.GambleSpin, step, step.Won, 0), UserId);
            AssertKeys(frame, ours, $"round {at + 1}");
            Assert.Equal(Number(frame["winAmount"]), Number(ours["winAmount"]));
            Assert.Equal(frame["isFinished"]!.GetValue<bool>(), ours["isFinished"]!.GetValue<bool>());
            Assert.Equal(
                frame["lastEvent"]!["gambleResult"]!.ToJsonString(),
                ours["lastEvent"]!["gambleResult"]!.ToJsonString());
            Assert.Equal(0, Number(ours["expiredTime"]));
            Assert.Equal(0, Number(ours["savedTimeOfPlaySession"]));
            state = step.State;
            stake = step.Won;
        }

        // The third round lost: it paid nothing and left no round to play, which is what ends the gamble.
        Assert.Equal(0, stake);
        Assert.Equal(0, CleopatraGame.GambleStakeOf(CleopatraGame.Read(state), 26_000_000));
    }

    /// <summary>
    /// The player taking the win instead of gambling it: a <c>gambleResult</c> with no <c>gambleSpin</c>, which is what makes
    /// the client leave the gamble, the win it keeps, and an id of its own.
    /// </summary>
    [Fact]
    public void A_collected_win_is_a_gamble_round_that_moved_nothing()
    {
        var publicId = Guid.NewGuid();
        var frame = Frames.Collected(publicId, 6_500_000, "cmd-collect");

        Assert.Equal(
            ["commandId", "expiredTime", "id", "isFinished", "isTrialMode", "lastEvent", "savedTimeOfPlaySession", "serviceId", "version", "winAmount"],
            frame.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(publicId.ToString("D"), frame["id"]!.GetValue<string>());
        Assert.Equal("9988", frame["serviceId"]!.GetValue<string>());
        Assert.Equal(6_500_000, Number(frame["winAmount"]));
        Assert.True(frame["isFinished"]!.GetValue<bool>());
        Assert.Empty(frame["lastEvent"]!["gambleResult"]!.AsObject());
        Assert.Equal("cmd-collect", frame["lastEvent"]!["commandId"]!.GetValue<string>());

        // Nothing to keep, nothing to say: a collect of a session that paid nothing still answers, without a win.
        Assert.Null(Frames.Collected(publicId, 0, "cmd-collect")["winAmount"]);
    }

    /// <summary>The join: the five bets alone, keyed by the first character of each key, and no extra bet.</summary>
    [Fact]
    public void The_join_tells_the_five_bets_and_nothing_else()
    {
        var extend = ((ICc30SlotFrames)Frames).Extend(Cc30SlotCarries.None);
        Assert.Equal(["mBet"], extend.Select(entry => entry.Key));
        Assert.Equal("1;500,2;1000,3;5000,4;10000,5;100000", extend["mBet"]!.GetValue<string>());
        Assert.Null(((ICc30SlotFrames)Frames).BettingLines);
    }

    /// <summary>
    /// 🔴 The pool keys the vendor's own server wrote, which the frames never send and only the lobby and the ledger name:
    /// every <c>trialJpl</c> of the recording is five entries, <c>AICAP_JP_1_GRAND</c> to <c>AICAP_JP_5_GRAND</c> — one GRAND
    /// a bet level, the family's own shape over this version's prefix, and no other tier. Their amounts are 10,000 coins of
    /// each level to the coin, which is the seed.
    /// </summary>
    [Fact]
    public void The_recorded_trial_pools_name_one_grand_a_bet_level_seeded_at_ten_thousand_coins()
    {
        var keys = CleopatraGame.Ladder.All.Select(level => ((ICc30SlotFrames)Frames).PoolKeyOf(level.BetLevel, JackpotTier.Grand)).ToList();
        Assert.Equal(
            ["AICAP_JP_1_GRAND", "AICAP_JP_2_GRAND", "AICAP_JP_3_GRAND", "AICAP_JP_4_GRAND", "AICAP_JP_5_GRAND"],
            keys);
        Assert.All(
            Recorded.SelectMany(session => session),
            step => Assert.Equal(keys, step["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>().Split(';')[0]).ToList()));

        // The seeds, read off the recording's own first frame: 10,000 coins of the level, the fourth and the fifth a little over
        // from what the tutorial's own spins fed them.
        Assert.Equal(
            [250_000L, 500_000L, 2_500_000L, 5_000_000L, 50_000_000L],
            CleopatraGame.Ladder.All.Select(level => CleopatraGame.Pools.Seed(JackpotTier.Grand, level)).ToList());
        Assert.Equal(
            ["AICAP_JP_1_GRAND;250000", "AICAP_JP_2_GRAND;500000", "AICAP_JP_3_GRAND;2500000", "AICAP_JP_4_GRAND;5000100", "AICAP_JP_5_GRAND;50000000"],
            Recorded[0][0]["trialJpl"]!.AsArray().Select(entry => entry!.GetValue<string>()).ToList());

        // Every pool of that frame stands at its seed but the fourth, which is 100 over: the frame's own spin was at bet level 4,
        // 10,000 a spin, and 100 parts of ten thousand of it went into the pool before the frame was written.
        Assert.Equal(100, Recorded[0][0]["trialJpl"]![3]!.GetValue<string>().Split(';')[1] is var amount
            ? long.Parse(amount, CultureInfo.InvariantCulture) - CleopatraGame.Pools.Seed(JackpotTier.Grand, CleopatraGame.Ladder.Of("40")!.Value)
            : 0);
        Assert.Equal(100, CleopatraGame.Pools.ContributionBp(JackpotTier.Grand) * 10_000 / PayRates.Scale);
    }

    /// <summary>
    /// An open session resumed in its free game: the paid grid it opened on, the free grid played last, the standings, and the
    /// one <c>lastEvent</c> the reader needs — a <c>normalGameResult</c> of the paid spin, which offers no gamble.
    /// </summary>
    [Fact]
    public void An_open_session_is_resumed_from_its_free_game()
    {
        var recorded = Recorded[3];
        var (bet, publicId) = Opening(recorded[0]);
        var step = Paid(recorded[0], bet);
        var session = CleopatraGame.Read(step.State);
        step = CleopatraGame.FreeSpun(session, CleopatraSpin.Read(Reels(recorded[1]["lastEvent"]!["freeGameResult"]!["matrix"]!), free: true, 1));

        var resumed = Frames.Resume(new Cc30OpenSession(1, publicId, bet.BetLevel, bet.ExtraLevel, 2, PlayCommand.FreeSpin, step.State, step.Won), UserId);

        Assert.Equal(recorded[1]["normalGameMatrix"]!.ToJsonString(), resumed["normalGameMatrix"]!.ToJsonString());
        Assert.Equal(recorded[1]["lastEvent"]!["freeGameResult"]!["matrix"]!.ToJsonString(), resumed["freeGameMatrix"]!.ToJsonString());
        Assert.Equal((9L, 10L), (Number(resumed["freeGameRemain"]), Number(resumed["freeGameTotal"])));
        Assert.Equal(Number(recorded[1]["freeGameWinAmount"]), Number(resumed["freeGameWinAmount"]));
        Assert.Equal("50", resumed["betId"]!.GetValue<string>());
        Assert.False(resumed["isFinished"]!.GetValue<bool>());
        Assert.Null(resumed["commandId"]);

        // The one result key the reader needs, and it is the paid spin's: the grid behind both other modes, and no gambleGame
        // (A/T511/DataStore9988.js:34-63 throws without a lastEvent; the gamble is offered by the step that finishes a session).
        var last = resumed["lastEvent"]!.AsObject();
        Assert.Equal(["normalGameResult"], last.Select(entry => entry.Key));
        Assert.Null(last["normalGameResult"]!["gambleGame"]);
        Assert.Equal(recorded[0]["lastEvent"]!["normalGameResult"]!["bonus"]!.ToJsonString(), last["normalGameResult"]!["bonus"]!.ToJsonString());

        // And the board the bonus game is handed, which the resume alone names twice.
        var extend = resumed["extend"]!.AsObject();
        Assert.Equal(extend["bonus"]!.ToJsonString(), extend["bonusTransform"]!.ToJsonString());
        Assert.Equal(recorded[1]["extend"]!["bonusListInNormal"]!.ToJsonString(), extend["bonusListInNormal"]!.ToJsonString());
    }

    /// <summary>
    /// A session of the history: its row, the list of its steps and one step of the detail — the bonus board of the recording,
    /// whose last respin paid, and whose grid the detail paints with the scarabs and Ra it ended on.
    /// </summary>
    [Fact]
    public void A_session_of_the_history_tells_its_totals_lists_its_steps_and_paints_its_board()
    {
        var (record, bet) = BonusRecord();

        var summary = Frames.HistorySummary(record);
        Assert.Equal(record.PublicId.ToString("D"), summary["sessionId"]!.GetValue<string>());
        Assert.Equal(bet.TotalBet, Number(summary["totalBetAmount"]));
        Assert.Equal(bet.Coin, Number(summary["betDenom"]));
        Assert.Equal(0, Number(summary["totalNormalWinAmount"]));
        Assert.Equal(0, Number(summary["totalFreeWinAmount"]));
        Assert.Equal(6_500_000, Number(summary["totalBonusWinAmount"]));
        Assert.Equal(0, Number(summary["totalJpWinAmount"]));
        Assert.Equal(0, Number(summary["freeGameTotal"]));
        Assert.Equal(0, Number(summary["selectedOption"]));
        Assert.Empty(summary["jpInfo"]!.AsArray());

        var scroll = Frames.HistoryScroll(record);
        Assert.Equal(13, scroll.Count);
        Assert.Equal("0:normal:0:0:0:0", scroll[0]!.GetValue<string>());
        Assert.Equal("1:bonus:0:0:0:0", scroll[1]!.GetValue<string>());

        // The last respin, as the detail draws it: the board's own cells, the coin, and the marks on them.
        var item = Frames.HistoryStep(record, 12, UserId)!;
        Assert.Equal("bonus", item["mode"]!.GetValue<string>());
        Assert.Equal(Recorded[4][12]["lastEvent"]!["bonusGameResult"]!["matrix"]!.ToJsonString(), item["matrixResult"]!.ToJsonString());
        Assert.Equal("[3,3,3,3,3]", item["matrixFormat"]!.ToJsonString());
        Assert.Equal(bet.Coin, Number(item["betDenom"]));
        Assert.Equal(0, Number(item["remainingFreeSpins"]));
        Assert.Equal(6_500_000, Number(item["winAmount"]));
        Assert.Equal(
            Recorded[4][12]["lastEvent"]!["bonusGameResult"]!["bonus1"]!.ToJsonString(),
            item["extraData"]!["bonus1"]!.ToJsonString());
        Assert.Null(item["latestWinJackpotInfo"]);
        Assert.Null(Frames.HistoryStep(record, 13, UserId));
        Assert.Null(Frames.HistoryStep(record, -1, UserId));
    }

    /// <summary>
    /// A gamble round in the history: its card reads the win and the hand alone, its scroll entry carries the word the detail
    /// looks for, and its row carries the session it came out of and what it staked — where a spin's row carries no metaData.
    /// </summary>
    [Fact]
    public void A_gamble_round_of_the_history_is_a_card_a_word_and_a_row_of_its_own()
    {
        var bet = CleopatraGame.Ladder.Of("50")!.Value;
        var round = CleopatraGame.Gamble(bet, 6_500_000, Last(bet).State, new Cc30SlotLevers(null, 0), CleopatraGame.LeftHand, new Scripted(0))!;
        var publicId = Guid.NewGuid();
        var record = new Cc30SessionRecord(
            publicId,
            CleopatraGame.Gid,
            6_500_000,
            round.Won,
            false,
            [Played(publicId, Recorded[4][14], bet, PlayCommand.GambleSpin, round, round.Won, 0)]);

        Assert.Equal("""["0:gamble:0:0:0:0"]""", Frames.HistoryScroll(record).ToJsonString());
        var card = Frames.HistoryStep(record, 0, UserId)!;
        Assert.Equal(["totalWinAmount", "extraData"], card.Select(entry => entry.Key));
        Assert.Equal(13_000_000, Number(card["totalWinAmount"]));
        Assert.Equal("LEFT", card["extraData"]!["userSelected"]!.GetValue<string>());

        var previous = Guid.NewGuid();
        var line = new Cc30SessionLine(publicId, DateTimeOffset.UnixEpoch, 6_500_000, 13_000_000, 0, 0, 0, GambleFollows: previous);
        var meta = Frames.HistoryRowMetaData(line)!;
        Assert.Equal(previous.ToString("D"), meta["prevPlaySessionId"]!.GetValue<string>());
        Assert.Equal(6_500_000, Number(meta["gambleUserBet"]));
        Assert.Null(Frames.HistoryRowMetaData(line with { GambleFollows = null }));
    }

    // -------------------------------------------------------------------------------------------------------------------------
    // Reading the recording back
    // -------------------------------------------------------------------------------------------------------------------------

    /// <summary>The bet and the id of a recorded session's opening frame.</summary>
    private static (CoinBet Bet, Guid PublicId) Opening(JsonObject frame) =>
        (CleopatraGame.Ladder.Of(frame["betId"]!.GetValue<string>())!.Value, Guid.Parse(frame["id"]!.GetValue<string>()));

    /// <summary>The paid spin of a recorded frame, with the scarabs it laid worth what the frame says they are worth.</summary>
    private static Cc30SlotStep Paid(JsonObject frame, CoinBet bet)
    {
        var result = frame["lastEvent"]!["normalGameResult"]!.AsObject();
        var matrix = Reels(result["matrix"]!);
        var values = new int[CleopatraSymbols.Cells];
        foreach (var (cell, value) in Marks(result["bonus"]))
        {
            values[cell] = value;
        }

        return CleopatraGame.Opened(
            bet,
            CleopatraSpin.Read(matrix, free: false),
            CleopatraBonus.Opened(matrix, values),
            popsNext: false,
            OutcomeSource.Drawn);
    }

    /// <summary>
    /// A recorded respin: every cell the landed board (<c>matrixTransform</c>) filled that the board before it had empty, each
    /// scarab worth what <c>bonusTransform</c> says and each Ra worth nothing until it collects.
    /// </summary>
    private static CleopatraRespin Respin(CleopatraBoard board, JsonObject result)
    {
        var landed = result["matrixTransform"]!.AsArray().Select(name => Cell(name!.GetValue<string>())).ToArray();
        var worth = Marks(result["bonusTransform"]).ToDictionary(mark => mark.Cell, mark => mark.Value);
        var landing = new List<(int Cell, short Symbol, int Value)>();
        for (var cell = 0; cell < CleopatraSymbols.Cells; cell++)
        {
            if (board.Cells[cell] == Empty && landed[cell] != Empty)
            {
                landing.Add((cell, landed[cell], landed[cell] == Scarab ? worth[cell] : 0));
            }
        }

        return CleopatraBonus.Laid(board, landing);
    }

    /// <summary>A board frame's "cell;coins" list, or nothing where the frame carries none.</summary>
    private static List<(int Cell, int Value)> Marks(JsonNode? list) =>
    [
        .. (list?.AsArray() ?? []).Select(mark =>
        {
            var parts = mark!.GetValue<string>().Split(';');
            return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
        }),
    ];

    /// <summary>A reel grid's names read back to the symbols they stand for: here "J" is the card J, which pays 6, 8 and 12.</summary>
    private static short[] Reels(JsonNode grid) => [.. grid.AsArray().Select(name => Reel(name!.GetValue<string>()))];

    private static short Reel(string name) => name switch
    {
        "2" => Pharaoh,
        "3" => Horus,
        "4" => Anubis,
        "5" => Pyramid,
        "6" => Ankh,
        "7" => AceCard,
        "8" => KingCard,
        "9" => QueenCard,
        "J" => JackCard,
        "10" => TenCard,
        "A" => Scatter,
        "R" => Scarab,
        "K" => Wild,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of a reel."),
    };

    /// <summary>A bonus board's names read back: here "J" is an empty cell, the one place the two meanings of the text part.</summary>
    private static short Cell(string name) => name switch
    {
        "J" => Empty,
        "R" => Scarab,
        "R1" => Ra,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a symbol of a bonus board."),
    };

    /// <summary>The whole recorded bonus session, replayed, as the history holds it.</summary>
    private static (Cc30SessionRecord Record, CoinBet Bet) BonusRecord()
    {
        var recorded = Recorded[4][..13];
        var (bet, publicId) = Opening(recorded[0]);
        var step = Paid(recorded[0], bet);
        var won = step.Won;
        var steps = new List<Cc30SlotPlayed> { Played(publicId, recorded[0], bet, PlayCommand.NormalSpin, step, won, 0) };
        var session = CleopatraGame.Read(step.State);
        for (var at = 1; at < recorded.Length; at++)
        {
            step = CleopatraGame.Respun(session, Respin(session.Board, recorded[at]["lastEvent"]!["bonusGameResult"]!.AsObject()));
            session = CleopatraGame.Read(step.State);
            won = checked(won + step.Won);
            steps.Add(Played(publicId, recorded[at], bet, PlayCommand.MiniGame, step, won, 0));
        }

        return (new Cc30SessionRecord(publicId, CleopatraGame.Gid, bet.TotalBet, won, false, steps), bet);
    }

    /// <summary>The last step of the recorded bonus board: the finished session a gamble round carries on from.</summary>
    private static Cc30SlotStep Last(CoinBet bet)
    {
        var recorded = Recorded[4][..13];
        var step = Paid(recorded[0], bet);
        var session = CleopatraGame.Read(step.State);
        for (var at = 1; at < recorded.Length; at++)
        {
            step = CleopatraGame.Respun(session, Respin(session.Board, recorded[at]["lastEvent"]!["bonusGameResult"]!.AsObject()));
            session = CleopatraGame.Read(step.State);
        }

        return step;
    }

    private static Cc30SlotPlayed Played(Guid publicId, JsonObject frame, CoinBet bet, PlayCommand command, Cc30SlotStep step, long sessionWon, long jackpotWon) =>
        new(
            1,
            publicId,
            CleopatraGame.Gid,
            bet.BetLevel,
            bet.ExtraLevel,
            frame["version"]!.GetValue<int>(),
            frame["commandId"]!.GetValue<string>(),
            command,
            step.Shown,
            step.Won,
            step.Pop?.Tier,
            jackpotWon,
            step.Pop?.Boost ?? 0,
            sessionWon,
            frame["isFinished"]!.GetValue<bool>());

    // -------------------------------------------------------------------------------------------------------------------------
    // Comparing
    // -------------------------------------------------------------------------------------------------------------------------

    private static void AssertFramed(JsonObject recorded, JsonObject ours, string where)
    {
        AssertKeys(recorded, ours, where);
        foreach (var (key, want) in recorded.Where(entry => !NotSent.Contains(entry.Key)))
        {
            var got = ours[key]!;
            switch (key)
            {
                // Trial play's own flag, which a live frame always denies.
                case "isTrialMode":
                    Assert.False(got.GetValue<bool>());
                    break;

                // The id of the session, which is the recording's where the replay opened it and a fresh one elsewhere.
                case "id":
                case "commandId":
                    break;

                case "extend":
                    AssertExtended(want!.AsObject(), got.AsObject(), where);
                    break;

                case "lastEvent":
                    AssertResult(want!.AsObject(), got.AsObject(), where);
                    break;

                case "normalGamePayLines":
                    AssertLines(want!, got, $"{where}: {key}");
                    break;

                default:
                    Assert.True(JsonNode.DeepEquals(want, got), $"{where}: {key} is {got.ToJsonString()}, recorded {want!.ToJsonString()}");
                    break;
            }
        }
    }

    private static void AssertKeys(JsonObject recorded, JsonObject ours, string where)
    {
        var expected = recorded.Select(entry => entry.Key).Where(key => !NotSent.Contains(key)).Order(StringComparer.Ordinal).ToList();
        var actual = ours.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual), $"{where}: keys {string.Join(',', actual)}, recorded {string.Join(',', expected)}");
    }

    /// <summary>
    /// The frame's <c>extend</c>, key for key — save the two times, which this server does not keep and does not need to: the
    /// recording writes a 60,000 ms window and the epoch it opened on where a session ends with a win, and 0 and 0 everywhere
    /// else; the client reads 0 as "no window given" and counts 58 seconds from its own clock instead
    /// (A/T511/SlotGameDirector9988.js:347, A/T511/GambleGameDirector9988.js:87), so the frames carry no clock at all.
    /// </summary>
    private static void AssertExtended(JsonObject recorded, JsonObject ours, string where)
    {
        AssertKeys(recorded, ours, $"{where}: extend");
        foreach (var (key, want) in recorded)
        {
            if (key is "expiredTime" or "savedTimeOfPlaySession")
            {
                Assert.Equal(0, Number(ours[key]));
                continue;
            }

            Assert.True(JsonNode.DeepEquals(want, ours[key]), $"{where}: extend.{key} is {ours[key]!.ToJsonString()}, recorded {want!.ToJsonString()}");
        }
    }

    /// <summary>The step's own result, under the one key that names its mode.</summary>
    private static void AssertResult(JsonObject recorded, JsonObject ours, string where)
    {
        AssertKeys(recorded, ours, $"{where}: lastEvent");
        var key = recorded.Select(entry => entry.Key).Single(name => name != "commandId");
        var want = recorded[key]!.AsObject();
        var got = ours[key]!.AsObject();
        AssertKeys(want, got, $"{where}: {key}");
        foreach (var (field, value) in want)
        {
            switch (field)
            {
                case "payLines":
                    AssertLines(value!, got[field]!, $"{where}: {key}.{field}");
                    break;

                // 🔴 The scarabs the respin landed on, which the recorded server did not always write in order: step 19 of the
                // recording writes "9;88", "4;38", "13;18". The client reads each entry on its own and lays it back out by cell
                // (A/T511/DataStore9988.js:107-122), so the order is no part of the contract — the set is.
                case "bonusTransform":
                    Assert.Equal(
                        value!.AsArray().Select(mark => mark!.GetValue<string>()).Order(StringComparer.Ordinal).ToList(),
                        got[field]!.AsArray().Select(mark => mark!.GetValue<string>()).Order(StringComparer.Ordinal).ToList());
                    break;

                default:
                    Assert.True(
                        JsonNode.DeepEquals(value, got[field]),
                        $"{where}: {key}.{field} is {got[field]!.ToJsonString()}, recorded {value!.ToJsonString()}");
                    break;
            }
        }
    }

    /// <summary>
    /// The ways a spin paid, as texts. 🔴 Compared as a set: the recorded server's order is not a rule that can be read off it
    /// — step 10 of the recording writes the symbols 7, 6, 4, 5 and step 13 writes 7, 2, 6, 5, neither the pay order nor the
    /// amount order — while the client reads each line on its own (A/T511/DataStore9988.js:91-106).
    /// </summary>
    private static void AssertLines(JsonNode recorded, JsonNode ours, string where)
    {
        var want = recorded.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        var got = ours.AsArray().Select(line => line!.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        Assert.True(want.SequenceEqual(got), $"{where}: {string.Join(" | ", got)}, recorded {string.Join(" | ", want)}");
    }

    /// <summary>A frame's number, whichever width the node holds it in: a parsed frame keeps 13,000,000 as an Int32 and ours as an Int64.</summary>
    private static long Number(JsonNode? node) => node is null ? 0 : long.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);

    /// <summary>A source that gives the draws it was told to, in order: here the gamble's one coin a round.</summary>
    private sealed class Scripted(params int[] draws) : IRandomSource
    {
        private int _at;

        public int NextBelow(int exclusiveMax) => _at < draws.Length
            ? draws[_at++] % exclusiveMax
            : throw new InvalidOperationException("The script ran out of draws.");
    }
}
