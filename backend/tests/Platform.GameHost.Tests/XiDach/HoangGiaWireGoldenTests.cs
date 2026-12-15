using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Games.XiDach;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// 🔴 Sunwin's Xì Hoàng Gia (game 422) on the wire, pinned before the Xì Dách family takes a second variant (docs/cong/THIET-KE-XI-DACH-DOI-B.md
/// §6, step X0). It holds every byte FROM a <see cref="XiDachTableRead"/> on: the views and their events as <c>XiDachHoangGiaWatch.Tell</c> builds them,
/// the frames, the <see cref="Cc30Session"/> envelope (id, ev, ch, svt, sid, eid, da, v) and its version, the XOR of the socket's key and the
/// socket.io binary event — for four rounds played as the store plays them (a solo table; a public one with three players, side and cross bets,
/// a stale draw and a player leaving; a guest and the dealer's Xì Bàng; "chống non" at 17), the lobby's frames, every error code and the REST
/// bodies. It does NOT hold the store's reads and writes (table → read): XiDachGatewayTests (a real host, four tests) and the XiDachRoundStore
/// tests on PostgreSQL hold those. Step X1 keeps all three green WITHOUT touching a TestData file; a step that must change one stops and asks:
/// Sunwin's bytes on the wire change only with the owner's word.
/// <para>
/// The reads are built as the store writes its rows — every moment by <see cref="XiDachTimings"/>'s own functions and the store's own formula,
/// cited at each step; the dealer by <see cref="DealerPlan.Make"/>, "chống non" by <see cref="AutoDraw.Draws"/>, the money by
/// <see cref="XiDachRoundStore.SettlementOf"/> —, the cards the test's. The narrator is played as it runs (XiDachHoangGiaNarrator.cs:240-395): a look
/// <see cref="XiDachHoangGiaNarrator.Tick"/> after the last one, and at once when a command or a step of the driver wakes it, telling a table whose seq
/// moved or whose next moment came; the driver steps at the very moment its step is due; a command's answer goes before the look it wakes. The
/// frames are taken out of each socket's send queue (<see cref="QueuedGroups"/>, the one reflection here) and their XOR undone with the socket's
/// key; only the two random ids of each message — <c>id</c> and <c>eid</c>, <see cref="Cc30Session.NewId"/> — are replaced, by &lt;id&gt; and
/// &lt;eid&gt;.
/// </para>
/// <para>
/// Written only by hand, from code known to be right: set <c>XIDACH_WRITE_HOANGGIA_WIRE_GOLDEN=1</c> and run this class once. Rewriting it to
/// make the test green defeats it.
/// </para>
/// </summary>
public sealed partial class HoangGiaWireGoldenTests
{
    private const string GoldenName = "xidach-hoanggia-wire-golden.txt";

    private const string WriteVariable = "XIDACH_WRITE_HOANGGIA_WIRE_GOLDEN";

    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);

    private static readonly (bool Enabled, int Score) NoAutoDraw = (false, AutoDraw.LeastTarget);

    /// <summary>The six public tables V260 seeds (V260_xihoanggia.sql:529-535), ids 1-6 in their order: what the lobby lists.</summary>
    private static readonly XiDachTableRow[] PublicTables =
    [
        Public(1, 1_000, 2_000, 200_000, 1_000, 20_000, alwaysOn: true),
        Public(2, 1_000, 2_000, 200_000, 1_000, 20_000, alwaysOn: false),
        Public(3, 100_000, 200_000, 20_000_000, 1_000, 2_000_000, alwaysOn: false),
        Public(4, 100_000, 200_000, 20_000_000, 1_000, 2_000_000, alwaysOn: false),
        Public(5, 1_000_000, 2_000_000, 200_000_000, 1_000, 20_000_000, alwaysOn: false),
        Public(6, 1_000_000, 2_000_000, 200_000_000, 1_000, 20_000_000, alwaysOn: false),
    ];

    [Fact]
    public void Every_frame_of_the_Sunwin_variant_is_the_bytes_it_was_before()
    {
        var lines = new List<string>
        {
            "# Xi Hoang Gia (Sunwin, game 422) on the wire - HoangGiaWireGoldenTests, step X0 of docs/cong/THIET-KE-XI-DACH-DOI-B.md.",
            "# Holds every byte FROM XiDachTableRead on: XiDachWatch.Tell -> Cc30Session envelope and version -> XOR of the socket's key -> socket.io binary event.",
            "# Table -> read (the store) is held by XiDachGatewayTests and the XiDachRoundStore tests on PostgreSQL. Step X1 edits no TestData file.",
            "# Replaced: the envelope's \"id\" and \"eid\" (Cc30Session.NewId, a random uuid) by \"<id>\" and \"<eid>\", exactly once each per message. Nothing else.",
            "# A line: <scenario> <socket> +<seconds since the scenario's start> <socket.io text header> <the message, its XOR undone>.",
        };
        var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);

        SoloRound(lines, tally);
        PublicRound(lines, tally);
        GuestAndXiBang(lines, tally);
        AutoDrawAt17(lines, tally);
        LobbyAndErrors(lines, tally);
        RestBodies(lines);

        // What the record holds, as its last line: pinned with the rest.
        lines.Add("seen " + string.Join(", ", tally.Select(x => Inv($"{x.Key} {x.Value}"))));

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        for (var i = 0; i < Math.Min(golden.Length, lines.Count); i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: Sunwin's wire was\n{golden[i]}\nand is now\n{lines[i]}");
        }

        Assert.Equal(golden.Length, lines.Count);
    }

    /// <summary>
    /// The golden reads what it should: the solo round alone puts at least <see cref="SoloFramesAtLeast"/> messages in its socket's queue — a
    /// reading of the queue that finds nothing (a field renamed, a queue of another kind) is red here, never a golden of nothing.
    /// </summary>
    [Fact]
    public void The_solo_round_puts_its_frames_in_the_sockets_queue()
    {
        var lines = new List<string>();
        var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
        SoloRound(lines, tally);

        var frames = lines.Count(line => line.StartsWith("solo an ", StringComparison.Ordinal));
        Assert.True(frames >= SoloFramesAtLeast, $"The solo round queued {frames} messages, fewer than {SoloFramesAtLeast}.");
        Assert.Contains(lines, line => line.Contains("\"ev\":\"jtr\"", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("\"ev\":\"png\"", StringComparison.Ordinal));
    }

    private const int SoloFramesAtLeast = 20;

    // ---------------------------------------------------------------------------------------------------------------------
    // The rounds
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A solo table (docs/THIET-KE-XI-HOANG-GIA.md §7.5): An sits, bets three hands, a dealer's pair on the middle one and a pair on the left,
    /// starts the deal at once; the middle hand draws and stands, the left one's turn runs out ("chống non" to 16), the right one stands; the
    /// dealer plays, the round settles, "Ván mới" opens the next one.
    /// </summary>
    private static void SoloRound(List<string> lines, SortedDictionary<string, int> tally)
    {
        const long An = 1001;
        var limits = XiDachRoundStore.SoloLimits;
        var stage = new Stage("solo", lines, tally, new XiDachTableRead(
            T0,
            new XiDachTableRow(7, XiDachVariants.HoangGiaGameId, XiDachTableKind.Solo, An, limits.Stake, XiDachRoundStore.SoloEntry, limits.MainMost, limits.SideLeast, limits.SideMost, 1, false, 40),
            [],
            null));
        stage.Wallets[An] = 5_000_000;
        var an = stage.Connect("an", An, "an");

        // join-private-table: the solo table and a seat, jtr naming the command (XiDachHoangGiaSession.JoinSoloAsync, SeatedAsync).
        stage.Sit(An, "an", 0);
        stage.JoinTable(an, "j-1", NoAutoDraw);

        // The driver opens its round at its next look.
        stage.After(XiDachDriver.Tick);
        stage.Open(501, 9_001);
        var betting = stage.Round.BettingAt;

        stage.At(betting + TimeSpan.FromSeconds(2));
        stage.Bets(An, (0, BetGate.Main, null, 10_000), (1, BetGate.Main, null, 5_000), (2, BetGate.Main, null, 2_000));
        stage.Answer(an, XiDachHoangGiaWire.SoloBetResult, "b-1");

        stage.At(betting + TimeSpan.FromSeconds(4));
        stage.Bets(An, (0, BetGate.DealerPair, null, 1_000), (1, BetGate.PlayerPair, null, 2_000));
        stage.Answer(an, XiDachHoangGiaWire.SoloSideBetResult, "s-1");

        stage.At(betting + TimeSpan.FromSeconds(5));
        stage.Confirm();
        stage.Answer(an, XiDachHoangGiaWire.ConfirmBetResult, "c-1");

        // The deal, at the driver's first look past closes_at: 9♥ 5♦, 3♠ 3♣ (a pair), K♣ 8♦; the dealer 8♣ 6♠.
        stage.At(stage.Round.ClosesAt + XiDachDriver.Tick);
        stage.Deal(["8H", "6B"], (new HandKey(An, 0), ["9C", "5R"]), (new HandKey(An, 1), ["3B", "3H"]), (new HandKey(An, 2), ["KH", "8R"]));
        var drawAt = stage.Round.DrawAt!.Value;

        stage.At(drawAt + TimeSpan.FromSeconds(3));
        stage.Draw(An, 0, "5C");
        stage.Answer(an, XiDachHoangGiaWire.SoloDrawResult, "d-1");

        stage.At(drawAt + TimeSpan.FromSeconds(5));
        stage.Stand(An, 0);
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "s-2");

        // The left hand's turn runs out: "chống non" draws it to 16 and it stands (EndSoloTurnAsync).
        stage.At(stage.Round.TurnEndsAt!.Value);
        stage.EndSoloTurn(Scripted("KC"));

        // The right hand stands two seconds into its turn: the draw phase ends SoloAfterStand later.
        stage.At(stage.Round.TurnEndsAt!.Value - XiDachTimings.HoangGia.SoloTurn + TimeSpan.FromSeconds(2));
        stage.Stand(An, 2);
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "s-3");

        stage.At(stage.Round.HostAt!.Value);
        stage.Plan(Scripted("2B", "QC", "4R", "AR"), NoSettings);

        stage.At(stage.Round.FinishAt!.Value);
        stage.Settle();

        // "Ván mới" before the round's last second: the next round opens now (OpenNextSoloAsync), the driver's own open not due yet.
        stage.At(stage.Round.EndAt!.Value + TimeSpan.FromMilliseconds(500));
        stage.OpenNextSolo(502, 9_002);
        stage.Answer(an, XiDachHoangGiaWire.NextGameResult, "n-1");
        stage.At(stage.Round.BettingAt + TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// A public table of 1,000 (table 2): An sits by its id from the lobby, Chi — seated before, idle two rounds — comes back by glt, the round
    /// opens, Bình sits by its level; main, dealer's pair, own pair and cross bets, one sent again; An draws, sends a draw of the round before,
    /// Bình comes back by glt; both stand, the draw phase ends early; the dealer plays, the round settles, Chi leaves, the next round opens.
    /// </summary>
    private static void PublicRound(List<string> lines, SortedDictionary<string, int> tally)
    {
        const long An = 1001;
        const long Binh = 1002;
        const long Chi = 1003;
        var stage = new Stage("public", lines, tally, new XiDachTableRead(
            T0,
            PublicTables[1] with { Seq = 70 },
            [new XiDachSeatRow(Chi, T0.AddSeconds(-40), T0, XiDachRoundStore.IdleWarningFrom)],
            null,
            new Dictionary<long, string> { [Chi] = "chi" }));
        stage.Wallets[An] = 500_000;
        stage.Wallets[Binh] = 300_000;
        stage.Wallets[Chi] = 100_000;
        var an = stage.Connect("an", An, "an");
        var binh = stage.Connect("binh", Binh, "binh");
        var chi = stage.Connect("chi", Chi, "chi");

        // client-join-game: An sits nowhere, the lobby (XiDachHoangGiaSession.JoinGameAsync).
        stage.Lobby(an, "g-0", NoAutoDraw);

        stage.After(TimeSpan.FromMilliseconds(100));
        stage.Sit(An, "an", 0);
        stage.JoinTable(an, "j-1", NoAutoDraw);

        stage.After(TimeSpan.FromMilliseconds(200));
        stage.Latest(chi, "g-1", NoAutoDraw);

        stage.After(TimeSpan.FromMilliseconds(100));
        stage.Open(601, 7_001);
        var betting = stage.Round.BettingAt;

        // cqpr {betAmount 1000}: the table of that level with the most players and a seat free.
        stage.At(betting + TimeSpan.FromSeconds(1));
        stage.Sit(Binh, "binh", 0);
        stage.JoinTable(binh, "q-1", NoAutoDraw);

        stage.At(betting + TimeSpan.FromSeconds(2));
        stage.Bets(Binh, (0, BetGate.Main, null, 8_000));
        stage.Answer(binh, XiDachHoangGiaWire.StateUpdated, "b-2");

        stage.At(betting + TimeSpan.FromSeconds(3));
        stage.Bets(An, (0, BetGate.Main, null, 5_000));
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "b-1");

        stage.At(betting + TimeSpan.FromSeconds(4));
        stage.Bets(An, (0, BetGate.DealerPair, null, 1_000), (0, BetGate.Cross, Binh, 1_000));
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "x-1");

        stage.At(betting + TimeSpan.FromSeconds(5));
        stage.Bets(Binh, (0, BetGate.PlayerPair, null, 2_000));
        stage.Answer(binh, XiDachHoangGiaWire.StateUpdated, "x-2");

        // An's bet sent again under its id: nothing new is written, the state answers it all the same.
        stage.At(betting + TimeSpan.FromSeconds(6));
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "b-1");

        // The deal: 10♦ 4♥ for An, 8♥ 8♠ for Bình (a pair), the dealer 9♣ 7♣; Chi bet nothing — one idle round more.
        stage.At(stage.Round.ClosesAt + XiDachDriver.Tick);
        stage.Deal(["9H", "7H"], (new HandKey(An, 0), ["MR", "4C"]), (new HandKey(Binh, 0), ["8C", "8B"]));
        var drawAt = stage.Round.DrawAt!.Value;

        stage.At(drawAt + TimeSpan.FromSeconds(2));
        stage.Draw(An, 0, "3C");
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "d-1");

        // A draw sent for the round before (its gn): nothing drawn, the state answers it (XiDachHoangGiaSession.DrawAsync, review 2026-11-06 L2).
        stage.At(drawAt + TimeSpan.FromSeconds(3));
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "d-old");

        stage.At(drawAt + TimeSpan.FromSeconds(4));
        stage.Latest(binh, "g-2", NoAutoDraw);

        stage.At(drawAt + TimeSpan.FromSeconds(5));
        stage.Stand(An, 0);
        stage.Answer(an, XiDachHoangGiaWire.StateUpdated, "s-1");

        stage.At(drawAt + TimeSpan.FromSeconds(7));
        stage.Stand(Binh, 0);
        stage.Answer(binh, XiDachHoangGiaWire.StateUpdated, "s-2");

        stage.At(stage.Round.HostAt!.Value);
        stage.Plan(Scripted("5B", "2R", "6H", "AB"), NoSettings);

        stage.At(stage.Round.FinishAt!.Value);
        stage.Settle();

        stage.At(stage.Round.FinishAt!.Value + TimeSpan.FromSeconds(1));
        stage.Leave(chi, "l-1", NoAutoDraw);

        // The driver opens the next round at ends_at: the table has players.
        stage.At(stage.Round.EndsAt!.Value);
        stage.Open(602, 7_002);
        stage.At(stage.Round.BettingAt + TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// The table that always plays (table 1), Dũng and a guest seated (docs/THIET-KE-XI-HOANG-GIA.md §19): the guest's bet shows 3 s into the
    /// betting; the dealer's A♥ A♣ (Xì Bàng) ends every hand at the deal; the settlement asks the double loss, the guest's shown wallet moves.
    /// </summary>
    private static void GuestAndXiBang(List<string> lines, SortedDictionary<string, int> tally)
    {
        const long Dung = 1004;
        const long Guest = 2001;
        var stage = new Stage("guest", lines, tally, new XiDachTableRead(
            T0,
            PublicTables[0] with { Seq = 90 },
            [new XiDachSeatRow(Dung, T0.AddSeconds(-20), T0, 0)],
            null,
            new Dictionary<long, string> { [Dung] = "dung", [Guest] = "thanhtung" })
        {
            Guests = [new XiDachGuestRow(Guest, T0.AddSeconds(-10), 5_000_000)],
        });
        stage.Wallets[Dung] = 200_000;
        var dung = stage.Connect("dung", Dung, "dung");

        stage.Latest(dung, "g-1", NoAutoDraw);

        stage.After(XiDachDriver.Tick);
        stage.Open(701, 7_101, (Guest, 2_000, TimeSpan.FromSeconds(3)));
        var betting = stage.Round.BettingAt;

        stage.At(betting + TimeSpan.FromSeconds(5));
        stage.Bets(Dung, (0, BetGate.Main, null, 3_000));
        stage.Answer(dung, XiDachHoangGiaWire.StateUpdated, "b-1");

        stage.At(stage.Round.ClosesAt + XiDachDriver.Tick);
        stage.Deal(["AC", "AH"], (new HandKey(Dung, 0), ["7B", "9R"]), (new HandKey(Guest, 0), ["5C", "6C"]));

        stage.At(stage.Round.HostAt!.Value);
        stage.Plan(Scripted(), NoSettings);

        stage.At(stage.Round.FinishAt!.Value);
        stage.Settle();

        stage.At(stage.Round.EndsAt!.Value);
        stage.Open(702, 7_102);
        stage.At(stage.Round.BettingAt + TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// A public table of 100,000 (table 4): Em turns "chống non" on at 17 (ust), sits, bets; dealt 6♥ 5♣ against K♠ 7♥, it waits — at auto_draw_at
    /// the hand draws to 17 —, a draw by hand after it is refused (0039); the hand stands at the dealer's turn.
    /// </summary>
    private static void AutoDrawAt17(List<string> lines, SortedDictionary<string, int> tally)
    {
        const long Em = 1005;
        (bool Enabled, int Score) seventeen = (true, 17);
        var stage = new Stage("autodraw", lines, tally, new XiDachTableRead(T0, PublicTables[3] with { Seq = 30 }, [], null));
        stage.Wallets[Em] = 1_000_000;
        var em = stage.Connect("em", Em, "em");

        stage.Setting(em, "a-1", seventeen);

        stage.After(TimeSpan.FromMilliseconds(100));
        stage.Sit(Em, "em", 0);
        stage.JoinTable(em, "j-1", seventeen);

        stage.After(TimeSpan.FromMilliseconds(200));
        stage.Open(801, 7_201);

        stage.At(stage.Round.BettingAt + TimeSpan.FromSeconds(2));
        stage.Bets(Em, (0, BetGate.Main, null, 100_000));
        stage.Answer(em, XiDachHoangGiaWire.StateUpdated, "b-1");

        stage.At(stage.Round.ClosesAt + XiDachDriver.Tick);
        stage.Deal(["KB", "7C"], (new HandKey(Em, 0), ["6C", "5H"]));

        var settings = new Dictionary<long, (bool Enabled, int Score)> { [Em] = seventeen };
        stage.At(stage.Round.AutoDrawAt!.Value);
        stage.AutoDrawPublic(Scripted("2R", "4B"), settings);

        // A draw by hand once "chống non" drew for the hand: 0039 alone (XiDachHoangGiaSession.DrawAsync).
        stage.At(stage.Round.AutoDrawAt!.Value + TimeSpan.FromSeconds(1));
        stage.Refuse(em, "d-1", XiDachHoangGiaWire.AutoDrawn);

        stage.At(stage.Round.HostAt!.Value);
        stage.Plan(Scripted("9B", "3H", "QR"), settings);

        stage.At(stage.Round.FinishAt!.Value);
        stage.Settle();
        stage.At(stage.Round.EndAt!.Value);
    }

    /// <summary>
    /// What a socket is told outside a round, each as the session builds it (XiDachHoangGiaSession.cs): the lobby on joining the game, qpr with a level
    /// and without one, mst at no table, ltb, lg, ust both ways, and ep with every code the session sends — words where it shows words.
    /// </summary>
    private static void LobbyAndErrors(List<string> lines, SortedDictionary<string, int> tally)
    {
        const long Pham = 1006;
        var stage = new Stage("lobby", lines, tally, new XiDachTableRead(T0, PublicTables[0] with { Seq = 1 }, [], null));
        stage.Wallets[Pham] = 150_000;
        var pham = stage.Connect("pham", Pham, "pham");

        stage.Lobby(pham, "g-0", (true, 17));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Private(pham, XiDachHoangGiaWire.QuickPlayResult, XiDachHoangGiaFrames.QuickPlay(new XiDachHoangGiaLevel(1_000, 2_000), "q-1"));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Private(pham, XiDachHoangGiaWire.QuickPlayResult, XiDachHoangGiaFrames.QuickPlay(null, null));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Private(pham, XiDachHoangGiaWire.MultiState, XiDachHoangGiaFrames.MultiState(pham.Session.UserId, stage.Room(150_000, NoAutoDraw), null, "g-1"));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Private(pham, XiDachHoangGiaWire.LeaveTableResult, XiDachHoangGiaFrames.LeaveTable(stage.Room(150_000, NoAutoDraw), "l-1"));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Private(pham, XiDachHoangGiaWire.LeaveGameResult, XiDachHoangGiaFrames.LeaveGame("lg-1"));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Setting(pham, "a-1", (true, 18));
        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Setting(pham, null, NoAutoDraw);

        string[] codes =
        [
            XiDachHoangGiaWire.BetFailed, XiDachHoangGiaWire.WalletTooLow, XiDachHoangGiaWire.NotEnoughToPlay, XiDachHoangGiaWire.BettingOver, XiDachHoangGiaWire.AutoDrawn,
            XiDachHoangGiaWire.KeepForDoubleLoss, XiDachHoangGiaWire.CrossNeedsMain, XiDachHoangGiaWire.SentAway, XiDachHoangGiaWire.TableNotThere, XiDachHoangGiaWire.Maintenance,
            Cc30Wire.ServerMaintain, "0016",
        ];
        foreach (var code in codes)
        {
            stage.After(TimeSpan.FromMilliseconds(10));
            stage.Refuse(pham, "e-" + code, code);
        }

        // 2021 shows its words: a full table, a bet at another table (XiDachHoangGiaSession.cs:496-499), a ban's (XiDachHoangGiaGame.RefuseBanned).
        string[] sayings = ["Bàn đã đủ người", "Bạn đang có cược ở bàn khác, xin chờ ván đó kết thúc.", "Tài khoản bị khoá game này."];
        foreach (var words in sayings)
        {
            stage.After(TimeSpan.FromMilliseconds(10));
            stage.Private(pham, XiDachHoangGiaWire.Error, XiDachHoangGiaFrames.Error(XiDachHoangGiaWire.Message, "w-1", words));
        }

        stage.After(TimeSpan.FromMilliseconds(10));
        stage.Refuse(pham, null, XiDachHoangGiaWire.BetFailed);

        // lu, on the lobby's channel: the bytes of its data.
        lines.Add("lobby lu " + XiDachHoangGiaFrames.RoomUpdate(stage.Room(150_000, NoAutoDraw)).ToJsonString());
    }

    /// <summary>The REST bodies under API_URL (docs/HOP-DONG-XI-HOANG-GIA.md §10): a page of history of each kind of table, the top winners.</summary>
    private static void RestBodies(List<string> lines)
    {
        var dealer = new XiDachHoangGiaHistoryCards(["9H", "7H", "5B"], "21", XiDachHoangGiaWire.Point);
        XiDachHoangGiaHistoryRound[] rounds =
        [
            new(false, 7_001, T0.ToUnixTimeMilliseconds(), dealer,
                [new XiDachHoangGiaHistoryHand(0, new(["MR", "4C", "3C"], "17", XiDachHoangGiaWire.Point), XiDachHoangGiaRestBodies.HistoryLose, new(0, 5_000, -5_000), [new(1, 1_000, -1_000)])],
                [new XiDachHoangGiaHistoryCross("binh", 1_000, 15_000, ["8C", "8B"])]),
            new(true, 9_001, T0.ToUnixTimeMilliseconds(), new(["8H", "6B", "2B"], "16", XiDachHoangGiaWire.Point),
                [
                    new XiDachHoangGiaHistoryHand(0, new(["9C", "5R", "5C"], "19", XiDachHoangGiaWire.Point), XiDachHoangGiaRestBodies.HistoryWin, new(0, 10_000, 10_000), [new(1, 1_000, -1_000)]),
                    new XiDachHoangGiaHistoryHand(1, new(["3B", "3H", "KC"], "16", XiDachHoangGiaWire.Point), XiDachHoangGiaRestBodies.HistoryTie, new(0, 5_000, 0), [new(2, 2_000, 30_000)]),
                ],
                []),
            new(false, 7_002, T0.ToUnixTimeMilliseconds(), dealer, [], [new XiDachHoangGiaHistoryCross("an", 1_000, -1_000, ["2C", "9B"])]),
        ];
        foreach (var round in rounds)
        {
            lines.Add("rest history " + XiDachHoangGiaRestBodies.UserHistory([round], 1, 3).ToJsonString());
        }

        lines.Add("rest top " + XiDachHoangGiaRestBodies.TopWinners([new XiDachHoangGiaWinner("an", 1_250_000, "avatar_03"), new XiDachHoangGiaWinner("thanhtung", 900_000, "avatar_11")]).ToJsonString());
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The stage: the table as the store holds it, the narrator, the driver, the sockets
    // ---------------------------------------------------------------------------------------------------------------------

    private static readonly IReadOnlyDictionary<long, (bool Enabled, int Score)> NoSettings = new Dictionary<long, (bool Enabled, int Score)>();

    private sealed class Socket(string name, long playerId, Cc30Connection connection, Cc30Session session)
    {
        public string Name => name;

        public long PlayerId => playerId;

        public Cc30Connection Connection => connection;

        public Cc30Session Session => session;

        public XiDachHoangGiaWatch? Watch { get; set; }
    }

    /// <summary>A cc30 game for the sockets' sake: Xì Dách's service id and gid; its seat is never asked for.</summary>
    private sealed class XiDachService : ICc30Game
    {
        public string ServiceId => XiDachHoangGiaWire.ServiceId;

        public short GameId => XiDachVariants.HoangGiaGameId;

        public ICc30Seat Seat(Cc30Session socket) => throw new InvalidOperationException("The golden tells the frames itself: no seat is made.");

        public void Offer(PlayerBalances balances)
        {
        }
    }

    private sealed class Stage
    {
        private readonly string _scenario;
        private readonly List<string> _lines;
        private readonly SortedDictionary<string, int> _tally;
        private readonly List<Socket> _sockets = [];
        private readonly List<XiDachHoangGiaWatch> _watches = [];
        private long? _toldSeq;
        private DateTimeOffset? _next;
        private DateTimeOffset _lastLook;

        public Stage(string scenario, List<string> lines, SortedDictionary<string, int> tally, XiDachTableRead read)
        {
            _scenario = scenario;
            _lines = lines;
            _tally = tally;
            Time = new FakeTimeProvider(T0);
            Services = new Cc30Services(null!, null!, new Cc30Clock(Time), Time, null!);
            Read = read;
            Now = T0;
            _lastLook = T0;
        }

        public FakeTimeProvider Time { get; }

        public Cc30Services Services { get; }

        public DateTimeOffset Now { get; private set; }

        /// <summary>The table, its seats and its newest round as the store holds them now (its clock is set as it is read).</summary>
        public XiDachTableRead Read { get; private set; }

        public XiDachRoundRow Round => Read.Round ?? throw new InvalidOperationException("The table has no round.");

        /// <summary>Every player's wallet as the ledger holds it.</summary>
        public Dictionary<long, long> Wallets { get; } = [];

        public Socket Connect(string name, long playerId, string displayName)
        {
            // An engine.io sid of the live length; its characters 9-12 make the socket's key (GN:1578-1584).
            var sessionId = Inv($"golden{_sockets.Count}--{name.PadRight(4, '_')[..4]}xyzw");
            var connection = new Cc30Connection(null!, sessionId, Time, NullLogger.Instance);
            var session = new Cc30Session(connection, new Session(playerId, playerId + 50_000, "golden" + Inv($"{playerId}"), displayName), "golden-token", Services, [new XiDachService()], NullLogger.Instance);
            var socket = new Socket(name, playerId, connection, session);
            _sockets.Add(socket);
            _lines.Add($"key {_scenario} {name} {Convert.ToHexString(connection.Key.Bytes)}");
            return socket;
        }

        /// <summary>Time runs to <paramref name="moment"/>: the narrator looks at its ticks on the way, the last one before it.</summary>
        public void At(DateTimeOffset moment)
        {
            if (moment < Now)
            {
                throw new InvalidOperationException($"The {_scenario} scenario goes back from {Now:O} to {moment:O}.");
            }

            for (var tick = _lastLook + XiDachHoangGiaNarrator.Tick; tick < moment; tick = _lastLook + XiDachHoangGiaNarrator.Tick)
            {
                Look(tick);
            }

            Move(moment);
        }

        public void After(TimeSpan span) => At(Now + span);

        private void Move(DateTimeOffset moment)
        {
            if (moment > Now)
            {
                Time.SetUtcNow(moment);
                Now = moment;
            }
        }

        /// <summary>The table changed in the store: one bump of its seq (BumpAsync), what the narrator looks for.</summary>
        private void Write(Func<XiDachTableRead, XiDachTableRead> change)
        {
            var changed = change(Read);
            Read = changed with { Table = changed.Table with { Seq = Read.Table.Seq + 1 } };
        }

        private void WriteRound(XiDachRoundRow round) => Write(read => read with { Round = round });

        /// <summary>The narrator woken by a command or the driver: it looks now.</summary>
        private void Wake() => Look(Now);

        /// <summary>
        /// One look (XiDachHoangGiaNarrator.TellAsync, TellTableAsync): a table whose seq moved, or whose next moment came, is read whole and told to
        /// every socket watching it, in the order they came; the next moment is taken from the round's timeline.
        /// </summary>
        private void Look(DateTimeOffset at)
        {
            Move(at);
            _lastLook = at;
            if (_watches.Count == 0)
            {
                return;
            }

            if (_toldSeq == Read.Table.Seq && !(_next is { } next && next <= at))
            {
                return;
            }

            var read = Read with { Clock = at };
            _toldSeq = read.Table.Seq;
            _next = read.Round is { } round ? XiDachHoangGiaTimeline.Of(round).NextChange(at) : null;
            var wallets = WalletsOf(read);
            foreach (var watch in _watches)
            {
                watch.Tell(read, at, wallets);
            }

            Drain();
        }

        /// <summary>The wallets of everyone seated or in the round of a public table, none for a solo one (XiDachHoangGiaNarrator.WalletsAsync).</summary>
        private Dictionary<long, long> WalletsOf(XiDachTableRead read)
        {
            if (read.Table.Solo)
            {
                return [];
            }

            return read.Seats.Select(seat => seat.PlayerId)
                .Concat(read.Round?.Positions.Select(position => position.PlayerId) ?? [])
                .Distinct()
                .ToDictionary(player => player, player => Wallets[player]);
        }

        /// <summary>A player's balance moved: its watches show it from their next frame (XiDachHoangGiaNarrator.Offer).</summary>
        private void Offer(long player)
        {
            foreach (var watch in _watches.Where(watch => watch.PlayerId == player))
            {
                watch.Wallet = Wallets[player];
            }
        }

        /// <summary>Every message queued on every socket since the last drain, in the sockets' order, as golden lines.</summary>
        private void Drain()
        {
            foreach (var socket in _sockets)
            {
                foreach (var group in QueuedGroups(socket.Connection))
                {
                    var (header, message) = Decode(socket.Connection, group);
                    var seconds = (Now - T0).TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);
                    _lines.Add($"{_scenario} {socket.Name} +{seconds} {header} {message}");
                    var eventName = JsonNode.Parse(message)!["da"]!["ev"]!.GetValue<string>();
                    var key = $"{_scenario}/{socket.Name}/{eventName}";
                    _tally[key] = _tally.GetValueOrDefault(key) + 1;
                }
            }
        }

        // -----------------------------------------------------------------------------------------------------------------
        // The session's answers (XiDachHoangGiaSession.cs), each as it builds it
        // -----------------------------------------------------------------------------------------------------------------

        /// <summary>The lobby's room for a player (XiDachHoangGiaSession.RoomAsync, XiDachHoangGiaSession.cs:618-631): the public tables, ordered by stake and id.</summary>
        public XiDachHoangGiaRoom Room(long wallet, (bool Enabled, int Score) setting)
        {
            var tables = PublicTables
                .Select(table => (Table: table, Seated: table.Id == Read.Table.Id ? Read.Seats.Count + Read.Guests.Count : 0))
                .OrderBy(listed => listed.Table.Stake).ThenBy(listed => listed.Table.Id)
                .ToList();
            var reachable = tables.Where(t => t.Table.Entry <= wallet).OrderByDescending(t => t.Table.Stake).Select(t => t.Table).FirstOrDefault();
            return new XiDachHoangGiaRoom(
                [.. tables.Select(t => new XiDachHoangGiaListedTable(XiDachHoangGiaWire.TableId(t.Table.Id), t.Table.Stake, t.Table.Entry, t.Seated, t.Table.Capacity))],
                Replay: null,
                QuickPlay: reachable is null ? null : new XiDachHoangGiaLevel(reachable.Stake, reachable.Entry),
                Solo: new XiDachHoangGiaLevel(XiDachRoundStore.SoloLimits.Stake, XiDachRoundStore.SoloLimits.MainMost),
                AutoDraw: XiDachHoangGiaFrames.AutoDraw(setting.Enabled, setting.Score));
        }

        /// <summary>The table as jtr and mst carry it (XiDachHoangGiaSession.TableFrame, XiDachHoangGiaSession.cs:607-617).</summary>
        private static JsonObject TableFrame(XiDachTableRead read, XiDachHoangGiaPhase phase)
        {
            var table = read.Table;
            return XiDachHoangGiaFrames.Table(
                new XiDachHoangGiaTableInfo(XiDachHoangGiaWire.TableId(table.Id), table.Id, table.Solo, table.Capacity, table.Stake, table.MainMost, table.SideMost, read.Seats.Count),
                phase.Number,
                phase.Starts.ToUnixTimeMilliseconds(),
                phase.Ends.ToUnixTimeMilliseconds());
        }

        /// <summary>The socket's watch of the table (XiDachHoangGiaSession.WatchAtAsync, XiDachHoangGiaSession.cs:556-588): a solo table always draws at 16.</summary>
        private XiDachHoangGiaWatch WatchAt(Socket socket, (bool Enabled, int Score) setting)
        {
            if (socket.Watch is { } kept && kept.TableId == Read.Table.Id)
            {
                kept.Wallet = Wallets[socket.PlayerId];
                return kept;
            }

            var (enabled, score) = Read.Table.Solo ? (true, AutoDraw.LeastTarget) : setting;
            var watch = new XiDachHoangGiaWatch(
                socket.Session,
                Read.Table.Id,
                new XiDachHoangGiaViewer(socket.PlayerId, socket.Session.DisplayName, Cc30Rest.AvatarOf(socket.PlayerId), Wallets[socket.PlayerId], enabled, score));
            socket.Watch = watch;
            _watches.Add(watch);
            return watch;
        }

        /// <summary>client-join-game-result at no table (XiDachHoangGiaSession.JoinGameAsync): the lobby.</summary>
        public void Lobby(Socket socket, string commandId, (bool Enabled, int Score) setting)
        {
            var wallet = Wallets[socket.PlayerId];
            Private(socket, XiDachHoangGiaWire.JoinGameResult, XiDachHoangGiaFrames.JoinGameResult(
                Room(wallet, setting), socket.Session.UserId, socket.Session.DisplayName, Cc30Rest.AvatarOf(socket.PlayerId), wallet, null, commandId));
        }

        /// <summary>jtr naming the command (XiDachHoangGiaSession.SeatedAsync), then the look it woke.</summary>
        public void JoinTable(Socket socket, string commandId, (bool Enabled, int Score) setting)
        {
            var watch = WatchAt(socket, setting);
            var read = Read with { Clock = Now };
            watch.Tell(read, read.Clock, WalletsOf(read), XiDachHoangGiaWire.JoinTableResult, commandId, (player, phase) =>
                XiDachHoangGiaFrames.JoinTableResult(socket.Session.UserId, XiDachHoangGiaWire.TableId(read.Table.Id), player, TableFrame(read, phase), commandId));
            Drain();
            Wake();
        }

        /// <summary>glt ⇒ mst at the player's table (XiDachHoangGiaSession.LatestAsync): it wakes nobody.</summary>
        public void Latest(Socket socket, string commandId, (bool Enabled, int Score) setting)
        {
            var watch = WatchAt(socket, setting);
            var read = Read with { Clock = Now };
            var room = Room(Wallets[socket.PlayerId], setting);
            watch.Tell(read, read.Clock, WalletsOf(read), XiDachHoangGiaWire.MultiState, commandId, (player, phase) =>
                XiDachHoangGiaFrames.MultiState(socket.Session.UserId, room, (XiDachHoangGiaWire.TableId(read.Table.Id), player, TableFrame(read, phase)), commandId));
            Drain();
        }

        /// <summary>A command's answer: the table read again and the socket's state naming the command (XiDachHoangGiaSession.AnswerAsync).</summary>
        public void Answer(Socket socket, string answerName, string commandId)
        {
            var read = Read with { Clock = Now };
            (socket.Watch ?? throw new InvalidOperationException($"{socket.Name} watches no table.")).Tell(read, read.Clock, WalletsOf(read), answerName, commandId);
            Drain();
            Wake();
        }

        /// <summary>client-leave-table: the seat ends, the watch with it, ltb with the lobby (XiDachHoangGiaSession.LeaveAsync).</summary>
        public void Leave(Socket socket, string commandId, (bool Enabled, int Score) setting)
        {
            Write(read => read with { Seats = [.. read.Seats.Where(seat => seat.PlayerId != socket.PlayerId)] });
            _watches.Remove(socket.Watch!);
            socket.Watch = null;
            Private(socket, XiDachHoangGiaWire.LeaveTableResult, XiDachHoangGiaFrames.LeaveTable(Room(Wallets[socket.PlayerId], setting), commandId));
            Wake();
        }

        /// <summary>ust (XiDachHoangGiaSession.SetAutoDrawAsync): the setting, and the watch's from its next frame.</summary>
        public void Setting(Socket socket, string? commandId, (bool Enabled, int Score) setting)
        {
            if (socket.Watch is { } watch)
            {
                watch.Viewer = watch.Viewer with { AutoDraw = setting.Enabled, AutoDrawScore = setting.Score };
            }

            var answer = new JsonObject { ["adc"] = XiDachHoangGiaFrames.AutoDraw(setting.Enabled, setting.Score) };
            if (commandId is not null)
            {
                answer["cId"] = commandId;
                answer["commandId"] = commandId;
            }

            Private(socket, XiDachHoangGiaWire.SettingResult, answer);
        }

        /// <summary>ep with one code (XiDachHoangGiaSession.Refuse).</summary>
        public void Refuse(Socket socket, string? commandId, string code) => Private(socket, XiDachHoangGiaWire.Error, XiDachHoangGiaFrames.Error(code, commandId));

        public void Private(Socket socket, string eventName, JsonNode data)
        {
            socket.Session.SendPrivate(eventName, data, XiDachHoangGiaWire.ServiceId);
            Drain();
        }

        // -----------------------------------------------------------------------------------------------------------------
        // The store's writes (XiDachRoundStore*.cs), each as it writes them
        // -----------------------------------------------------------------------------------------------------------------

        /// <summary>A seat (SitAsync): the player, seated now, no round missed; its name as the reads join it.</summary>
        public void Sit(long player, string name, short idleRounds)
        {
            Write(read => read with
            {
                Seats = [.. read.Seats, new XiDachSeatRow(player, Now, Now, idleRounds)],
                Names = new Dictionary<long, string>(read.Names ?? new Dictionary<long, string>()) { [player] = name },
            });
        }

        /// <summary>
        /// A round opened at the clock (OpenAsync, XiDachRoundStore.Play.cs:44-58): the betting Start(solo) later, closing Betting after it; the
        /// guests' bets each shown its time after the betting opens. The driver's step: it wakes the narrator.
        /// </summary>
        public void Open(long roundId, long gn, params (long Guest, long Amount, TimeSpan ShownAfter)[] guests)
        {
            var table = Read.Table;
            var betting = Now + XiDachTimings.HoangGia.Start(table.Solo);
            WriteRound(new XiDachRoundRow(
                roundId, table.Id, gn, XiDachRoundStatus.Betting, table.Solo, table.Stake, table.MainMost, table.SideLeast, table.SideMost,
                Now, betting, betting + XiDachTimings.HoangGia.Betting, null, null, null, null, null, null, null, null, null, null, [], false, [], [], [])
            {
                GuestBets = [.. guests.Select(guest => new XiDachGuestBet(guest.Guest, guest.Amount, betting + guest.ShownAfter))],
            });
            Wake();
        }

        /// <summary>"Ván mới" at a solo table (OpenNextSoloAsync, XiDachRoundStore.Play.cs:100-120): as an opening, now.</summary>
        public void OpenNextSolo(long roundId, long gn)
        {
            if (Round.Status is XiDachRoundStatus.Betting or XiDachRoundStatus.Drawing or XiDachRoundStatus.Dealer)
            {
                throw new InvalidOperationException("A solo round opens only past the last one's settlement.");
            }

            var table = Read.Table;
            var betting = Now + XiDachTimings.HoangGia.Start(solo: true);
            WriteRound(new XiDachRoundRow(
                roundId, table.Id, gn, XiDachRoundStatus.Betting, true, table.Stake, table.MainMost, table.SideLeast, table.SideMost,
                Now, betting, betting + XiDachTimings.HoangGia.Betting, null, null, null, null, null, null, null, null, null, null, [], false, [], [], []));
        }

        /// <summary>
        /// Bets taken whole (PlaceBetsAsync): each gate's total, the player's position the sum of them, its wallet less what is new — read back
        /// in the store's order (by player, hand, gate, target; positions by player).
        /// </summary>
        public void Bets(long player, params (int HandNo, BetGate Gate, long? Target, long Total)[] asks)
        {
            var round = Round;
            if (round.Status != XiDachRoundStatus.Betting || Now >= round.ClosesAt || Now < round.BettingAt)
            {
                throw new InvalidOperationException("Bets are taken only while the round takes bets.");
            }

            var bets = round.Bets.ToList();
            foreach (var ask in asks)
            {
                var old = bets.SingleOrDefault(b => b.PlayerId == player && b.HandNo == ask.HandNo && b.Gate == ask.Gate && b.TargetId == ask.Target);
                Wallets[player] -= ask.Total - (old?.Total ?? 0);
                bets.Remove(old!);
                bets.Add(new XiDachBetTotal(player, ask.HandNo, ask.Gate, ask.Target, ask.Total));
            }

            var stake = bets.Where(b => b.PlayerId == player).Sum(b => b.Total);
            WriteRound(round with
            {
                Bets = [.. bets.OrderBy(b => b.PlayerId).ThenBy(b => b.HandNo).ThenBy(b => (int)b.Gate).ThenBy(b => b.TargetId ?? long.MaxValue)],
                Positions = [.. round.Positions.Where(p => p.PlayerId != player).Append(new XiDachPosition(player, stake, null, null, null)).OrderBy(p => p.PlayerId)],
            });
            Offer(player);
        }

        /// <summary>confirm-bet at a solo table (ConfirmBetsAsync, XiDachRoundStore.Play.cs:293): closes_at = greatest(clock, betting_at).</summary>
        public void Confirm() => WriteRound(Round with { ClosesAt = Later(Now, Round.BettingAt) });

        /// <summary>
        /// The deal (DealAsync, WriteDealAsync: XiDachRoundStore.Play.cs:345-510) of the test's cards: a hand for every main stake and every guest's
        /// shown bet, by player and hand; dealt at Later(closes_at + EndBetting, clock); the draw phase's times by who has a natural; the seats'
        /// idle rounds counted (CountIdleAsync). The driver's step: it wakes the narrator.
        /// </summary>
        public void Deal(string[] dealer, params (HandKey Key, string[] Cards)[] hands)
        {
            var round = Round;
            var keys = round.Bets
                .Where(bet => bet.Gate == BetGate.Main && bet.Total > 0)
                .Select(bet => new HandKey(bet.PlayerId, bet.HandNo))
                .Concat(round.GuestBets.Select(bet => new HandKey(bet.PlayerId, 0)))
                .Distinct()
                .OrderBy(key => key.PlayerId).ThenBy(key => key.HandNo)
                .ToList();
            if (!keys.SequenceEqual(hands.Select(hand => hand.Key)))
            {
                throw new InvalidOperationException($"The {_scenario} scenario deals {string.Join(", ", hands.Select(h => h.Key))}; the store deals {string.Join(", ", keys)}.");
            }

            var cards = hands.ToDictionary(hand => hand.Key, hand => Cards(hand.Cards));
            IReadOnlyList<Card> dealerCards = Cards(dealer);
            var dealtAt = Later(round.ClosesAt + XiDachTimings.HoangGia.EndBetting(round.Solo), Now);
            var dealerNatural = Hand.Of(dealerCards).IsNatural;
            var playable = dealerNatural ? [] : keys.Where(key => !Hand.Of(cards[key]).IsNatural).ToList();
            var drawAt = dealtAt + XiDachTimings.HoangGia.Deal(keys.Count + 1, round.Solo);
            DateTimeOffset hostAt;
            DateTimeOffset autoDrawAt;
            int? turnHand = null;
            DateTimeOffset? turnEndsAt = null;
            if (playable.Count == 0)
            {
                hostAt = autoDrawAt = drawAt + XiDachTimings.HoangGia.NaturalDraw;
            }
            else if (!round.Solo)
            {
                hostAt = drawAt + XiDachTimings.HoangGia.Draw;
                autoDrawAt = hostAt - XiDachTimings.HoangGia.AutoDrawLead;
            }
            else
            {
                hostAt = autoDrawAt = drawAt + XiDachTimings.HoangGia.SoloDrawMost(playable.Count);
                turnHand = playable.Min(key => key.HandNo);
                turnEndsAt = drawAt + XiDachTimings.HoangGia.SoloTurn;
            }

            var bettors = round.Positions.Select(position => position.PlayerId).ToHashSet();
            Write(read => read with
            {
                Seats = [.. read.Seats.Select(seat => seat with { IdleRounds = bettors.Contains(seat.PlayerId) ? (short)0 : (short)(seat.IdleRounds + 1) })],
                Round = round with
                {
                    Status = XiDachRoundStatus.Drawing,
                    DealtAt = dealtAt,
                    DrawAt = drawAt,
                    AutoDrawAt = autoDrawAt,
                    HostAt = hostAt,
                    DealerCards = dealerCards,
                    TurnHand = turnHand,
                    TurnEndsAt = turnEndsAt,
                    Hands = [.. keys.Select(key => new XiDachHandRow(key, cards[key], false, false, dealerNatural || Hand.Of(cards[key]).IsNatural ? 2 : null))],
                },
            });
            Distinct();
            Wake();
        }

        /// <summary>A card by hand (DrawAsync, XiDachRoundStore.Play.cs:522-545): the turn's hand at a solo table, hand 0 at a public one.</summary>
        public void Draw(long player, int handNo, string card)
        {
            var round = Round;
            var hand = OpenHand(round, player, handNo);
            var drawn = hand with { Cards = [.. hand.Cards, ClientCard(card)] };
            WriteRound(AfterHand(round, Replace(round.Hands, drawn), XiDachTimings.HoangGia.SoloAfterDraw));
            Distinct();
        }

        /// <summary>"Dằn" (StandAsync, XiDachRoundStore.Play.cs:551-575).</summary>
        public void Stand(long player, int handNo)
        {
            var round = Round;
            var hand = OpenHand(round, player, handNo);
            WriteRound(AfterHand(round, Replace(round.Hands, hand with { Stood = true }), XiDachTimings.HoangGia.SoloAfterStand));
        }

        private XiDachHandRow OpenHand(XiDachRoundRow round, long player, int handNo)
        {
            var hand = round.Hands.Single(h => h.Key == new HandKey(player, handNo));
            if (round.Status != XiDachRoundStatus.Drawing || Now < round.DrawAt || Now >= round.HostAt || hand.IsDone || hand.AutoDrawn
                || (round.Solo && (round.TurnHand != handNo || Now >= round.TurnEndsAt || Now < round.TurnEndsAt - XiDachTimings.HoangGia.SoloTurn)))
            {
                throw new InvalidOperationException($"Hand {hand.Key} is not open to its player at {Now:O}.");
            }

            return hand;
        }

        /// <summary>
        /// After a hand moved (AfterHandAsync, XiDachRoundStore.Play.cs:1436-1480): at a solo table the turn passes to the next open hand after
        /// the delay, or the draw phase ends then; at a public one, every hand done ends it early, never before the squeeze.
        /// </summary>
        private XiDachRoundRow AfterHand(XiDachRoundRow round, IReadOnlyList<XiDachHandRow> hands, TimeSpan soloDelay)
        {
            var moved = round with { Hands = hands };
            if (round.Solo)
            {
                if (round.TurnHand is not { } turn || !hands.Single(h => h.Key.HandNo == turn).IsDone)
                {
                    return moved;
                }

                var next = hands.Where(h => h.Key.HandNo > turn && !h.IsDone).OrderBy(h => h.Key.HandNo).FirstOrDefault();
                return next is null
                    ? moved with { TurnHand = null, TurnEndsAt = null, HostAt = Earlier(round.HostAt!.Value, Now + soloDelay) }
                    : moved with { TurnHand = next.Key.HandNo, TurnEndsAt = Now + soloDelay + XiDachTimings.HoangGia.SoloTurn };
            }

            if (hands.All(h => h.IsDone))
            {
                var end = Later(Now + XiDachTimings.HoangGia.DrawQuiet, round.DrawAt!.Value + XiDachTimings.HoangGia.DrawEarliestEnd);
                if (end < round.HostAt)
                {
                    return moved with { HostAt = end };
                }
            }

            return moved;
        }

        /// <summary>
        /// A solo hand's turn runs out (EndSoloTurnAsync, XiDachRoundStore.Play.cs:710-752): "chống non" draws it to 16, it stands, the turn moves
        /// on after SoloAfterDraw a card. The driver's step: it wakes the narrator.
        /// </summary>
        public void EndSoloTurn(Func<IReadOnlyList<Card>, Card> drawer)
        {
            var round = Round;
            if (round.TurnHand is not { } turn || round.TurnEndsAt > Now)
            {
                throw new InvalidOperationException("No solo turn is due.");
            }

            var hands = round.Hands;
            var delay = XiDachTimings.HoangGia.SoloAfterStand;
            var hand = round.Hands.Single(h => h.Key.HandNo == turn);
            if (!hand.IsDone)
            {
                var cards = hand.AutoDrawn ? [] : AutoDraw.Draws(hand.Cards, AutoDraw.LeastTarget, XiDachVariants.HoangGia.AutoDrawMost, drawer);
                var drawn = Hand.Of([.. hand.Cards, .. cards]);
                hands = Replace(hands, hand with { Cards = drawn.Cards, AutoDrawn = hand.AutoDrawn || cards.Count > 0, Stood = drawn.CanDraw });
                delay = cards.Count == 0 ? XiDachTimings.HoangGia.SoloAfterStand : XiDachTimings.HoangGia.SoloAfterDraw * cards.Count;
            }

            WriteRound(AfterHand(round, hands, delay));
            Distinct();
            Wake();
        }

        /// <summary>
        /// "Chống non" at a public table at auto_draw_at (AutoDrawAsync, XiDachRoundStore.Play.cs:634-703): every open hand whose player turned
        /// it on draws to its target; a guest to 16, then stands. The driver's step: it wakes the narrator when a hand drew.
        /// </summary>
        public void AutoDrawPublic(Func<IReadOnlyList<Card>, Card> drawer, Dictionary<long, (bool Enabled, int Score)> settings)
        {
            var round = Round;
            if (round.Solo || Now < round.AutoDrawAt || Now >= round.HostAt)
            {
                throw new InvalidOperationException("No auto-draw is due.");
            }

            var hands = round.Hands;
            var drew = 0;
            foreach (var hand in round.Hands.Where(h => !h.IsDone && !h.AutoDrawn))
            {
                if (round.IsGuest(hand.Key))
                {
                    var drawn = AutoDraw.Draws(hand.Cards, GuestBrain.AutoDrawTarget, XiDachVariants.HoangGia.AutoDrawMost, drawer);
                    var held = Hand.Of([.. hand.Cards, .. drawn]);
                    hands = Replace(hands, hand with { Cards = held.Cards, AutoDrawn = drawn.Count > 0, Stood = held.CanDraw });
                    drew++;
                    continue;
                }

                if (!settings.TryGetValue(hand.Key.PlayerId, out var setting) || !setting.Enabled)
                {
                    continue;
                }

                var cards = AutoDraw.Draws(hand.Cards, setting.Score, XiDachVariants.HoangGia.AutoDrawMost, drawer);
                if (cards.Count > 0)
                {
                    hands = Replace(hands, hand with { Cards = [.. hand.Cards, .. cards], AutoDrawn = true });
                    drew++;
                }
            }

            if (drew > 0)
            {
                WriteRound(AfterHand(round, hands, TimeSpan.Zero));
                Distinct();
                Wake();
            }
        }

        /// <summary>
        /// The dealer's turn at host_at (LayPlanAsync, WritePlanAsync: XiDachRoundStore.Play.cs:771-962): "chống non" not got to draws, the open
        /// hands stand, the plan is made — none after a dealer's natural —, each hand fixed against the dealer's count at its check; the dealer's
        /// phase from Later(host_at, clock), its steps, the result, the settlement and the end by the clock's lengths. The driver's step.
        /// </summary>
        public void Plan(Func<IReadOnlyList<Card>, Card> drawer, IReadOnlyDictionary<long, (bool Enabled, int Score)> settings)
        {
            var round = Round;
            var hostAt = round.HostAt!.Value;
            if (round.Status != XiDachRoundStatus.Drawing || Now < hostAt)
            {
                throw new InvalidOperationException("No plan is due.");
            }

            IReadOnlyList<Card> firstTwo = [round.DealerCards[0], round.DealerCards[1]];
            var natural = Hand.Of(firstTwo).IsNatural;
            var hands = round.Hands;
            foreach (var hand in natural ? [] : round.Hands.Where(h => !h.IsDone && !h.AutoDrawn).ToList())
            {
                int target;
                if (round.Solo)
                {
                    target = AutoDraw.LeastTarget;
                }
                else if (round.IsGuest(hand.Key))
                {
                    target = GuestBrain.AutoDrawTarget;
                }
                else if (settings.TryGetValue(hand.Key.PlayerId, out var setting) && setting.Enabled)
                {
                    target = setting.Score;
                }
                else
                {
                    continue;
                }

                var cards = AutoDraw.Draws(hand.Cards, target, XiDachVariants.HoangGia.AutoDrawMost, drawer);
                if (cards.Count > 0)
                {
                    hands = Replace(hands, hand with { Cards = [.. hand.Cards, .. cards], AutoDrawn = true });
                }
            }

            foreach (var open in hands.Where(h => !h.IsDone).ToList())
            {
                hands = Replace(hands, open with { Stood = true });
            }

            var plan = natural ? null : DealerPlan.Make(firstTwo, XiDachRoundRow.PlannedHands(hands), drawer);
            var dealer = plan?.DealerCards ?? firstTwo;
            var counts = hands.ToDictionary(h => h.Key, h => h.DealerCount ?? plan!.CheckedAt[h.Key]);
            var doubleLoss = hands.Any(h => Showdown.Of(h.Hand, Hand.Of([.. dealer.Take(counts[h.Key])])) == HandResult.LoseDouble);
            var start = Later(hostAt, Now);
            var resultAt = start + XiDachTimings.HoangGia.Host(plan, round.Solo);
            var finishAt = resultAt + XiDachTimings.HoangGia.Result;
            var endAt = finishAt + XiDachTimings.HoangGia.Finish(round.Solo, doubleLoss);
            WriteRound(round with
            {
                Status = XiDachRoundStatus.Dealer,
                HostAt = start,
                DealerCards = dealer,
                ResultAt = resultAt,
                FinishAt = finishAt,
                EndAt = endAt,
                EndsAt = endAt + XiDachTimings.HoangGia.End,
                TurnHand = null,
                TurnEndsAt = null,
                Hands = [.. hands.Select(h => h with { DealerCount = counts[h.Key] })],
            });
            Distinct();
            Wake();
        }

        /// <summary>
        /// The settlement at finish_at (SettleAsync, XiDachRoundStore.Play.cs:970-1068): the plan played again, the money by SettlementOf, each
        /// position its return, its extra due and what was paid of it; the guests' shown wallets by their results. The driver's step.
        /// </summary>
        public void Settle()
        {
            var round = Round;
            if (round.Status != XiDachRoundStatus.Dealer || Now < round.FinishAt)
            {
                throw new InvalidOperationException("No settlement is due.");
            }

            _ = round.Plan();
            var settled = XiDachRoundStore.SettlementOf(round);
            var positions = new List<XiDachPosition>();
            foreach (var position in round.Positions)
            {
                var owed = settled.Players.Single(p => p.PlayerId == position.PlayerId);
                var paid = Math.Min(owed.ExtraDue, Wallets[position.PlayerId] + owed.Returned);
                Wallets[position.PlayerId] += owed.Returned - paid;
                positions.Add(position with { Returned = owed.Returned, ExtraDue = owed.ExtraDue, ExtraPaid = paid });
            }

            Write(read => read with
            {
                Round = round with { Status = XiDachRoundStatus.Settled, Positions = positions },
                Guests =
                [
                    .. read.Guests.Select(guest => round.GuestBetOf(guest.PlayerId) is { } bet && settled.Results.TryGetValue(new HandKey(guest.PlayerId, 0), out var result)
                        ? guest with { WalletShown = Math.Clamp(guest.WalletShown + XiDachRoundStore.ShownNet(bet.Amount, result), 0, 9_007_199_254_740_991) }
                        : guest),
                ],
            });
            foreach (var position in positions)
            {
                Offer(position.PlayerId);
            }

            Wake();
        }

        /// <summary>No card comes out twice in a round: the test's cards are one deck's.</summary>
        private void Distinct()
        {
            var round = Round;
            var all = round.DealerCards.Concat(round.Hands.SelectMany(hand => hand.Cards)).ToList();
            if (all.Distinct().Count() != all.Count)
            {
                throw new InvalidOperationException($"The {_scenario} scenario deals a card twice: {string.Join(" ", all.Select(card => card.Code))}.");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The socket's queue
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The ONE reflection here: every message group queued on <paramref name="connection"/> since the last call, taken out of its private send
    /// queue as its write loop would take them (Cc30Connection._outbox). A field gone or of another kind THROWS — never an empty list, which
    /// would read as "no frames" and pass.
    /// </summary>
    private static List<Cc30WireMessage[]> QueuedGroups(Cc30Connection connection)
    {
        var field = typeof(Cc30Connection).GetField("_outbox", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Cc30Connection has no _outbox any more: the wire golden reads the frames there — point it at the new queue.");
        if (field.FieldType != typeof(Channel<Cc30WireMessage[]>))
        {
            throw new InvalidOperationException($"Cc30Connection._outbox is a {field.FieldType} now, not a Channel<Cc30WireMessage[]>: the wire golden cannot read it.");
        }

        var queue = (Channel<Cc30WireMessage[]>?)field.GetValue(connection) ?? throw new InvalidOperationException("Cc30Connection._outbox is null.");
        var groups = new List<Cc30WireMessage[]>();
        while (queue.Reader.TryRead(out var group))
        {
            groups.Add(group);
        }

        return groups;
    }

    /// <summary>
    /// A private message as the client reads it (SocketIo.cs:127-141, Cc30Envelope.cs:161-165): a socket.io text header and a binary attachment,
    /// back to back, the attachment one engine.io byte (4) and the message XOR the socket's key. The random ids replaced, each exactly once.
    /// </summary>
    private static (string Header, string Message) Decode(Cc30Connection connection, Cc30WireMessage[] group)
    {
        if (group.Length != 2 || group[0].IsBinary || !group[1].IsBinary)
        {
            throw new InvalidOperationException($"A private message is a text and a binary, back to back; this group has {group.Length} messages.");
        }

        var attachment = group[1].Payload.Span;
        if (attachment[0] != (byte)EngineIoPacketType.Message)
        {
            throw new InvalidOperationException($"The attachment starts with {attachment[0]}, not engine.io's message type.");
        }

        var message = Encoding.UTF8.GetString(connection.Key.Xor(attachment[1..]));
        var replaced = 0;
        message = RandomIds().Replace(message, match =>
        {
            replaced++;
            return $"\"{match.Groups[1].Value}\":\"<{match.Groups[1].Value}>\"";
        });
        if (replaced != 2)
        {
            throw new InvalidOperationException($"A message holds {replaced} random ids, not its id and its eid: {message}");
        }

        return (Encoding.UTF8.GetString(group[0].Payload.Span), message);
    }

    [GeneratedRegex("\"(id|eid)\":\"[0-9a-f]{32}\"")]
    private static partial Regex RandomIds();

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    private static XiDachTableRow Public(long id, long stake, long entry, long mainMost, long sideLeast, long sideMost, bool alwaysOn) =>
        new(id, XiDachVariants.HoangGiaGameId, XiDachTableKind.Public, null, stake, entry, mainMost, sideLeast, sideMost, 5, alwaysOn, 0);

    /// <summary>
    /// A card by the CLIENT's code (CARDS_CODE, Config3966.ts:393: ranks A 2-9 M J Q K, suits C R H B), read here by the client's own table
    /// and not by <see cref="Card.Parse"/>: the codes the frames carry are then the rules' own, held against the client's.
    /// </summary>
    private static Card ClientCard(string code) => Card.Of("A23456789MJQK".IndexOf(code[0], StringComparison.Ordinal) + 1, "CRHB".IndexOf(code[1], StringComparison.Ordinal));

    private static Card[] Cards(string[] codes) => [.. codes.Select(ClientCard)];

    /// <summary>The cards the test deals from here, in order; one more than it holds is the scenario's mistake.</summary>
    private static Func<IReadOnlyList<Card>, Card> Scripted(params string[] codes)
    {
        var queue = new Queue<Card>(codes.Select(ClientCard));
        return _ => queue.TryDequeue(out var card) ? card : throw new InvalidOperationException($"The scenario deals no card after {string.Join(" ", codes)}.");
    }

    private static IReadOnlyList<XiDachHandRow> Replace(IReadOnlyList<XiDachHandRow> hands, XiDachHandRow changed) =>
        [.. hands.Select(hand => hand.Key == changed.Key ? changed : hand)];

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one >= other ? one : other;

    private static DateTimeOffset Earlier(DateTimeOffset one, DateTimeOffset other) => one <= other ? one : other;

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);
}
