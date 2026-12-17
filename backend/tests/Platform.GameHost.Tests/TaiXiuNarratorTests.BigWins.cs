using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phiếu A F4: the generation-B lobby's ticker (cmd 10, docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10) as the narrator tells it — once a round is
/// read go from closed to settled, its biggest winners in one frame, to every zone of the host that follows from the lobby, one watching the
/// game included; nothing for a round nobody won enough in, a settlement read late, a wire without the ticker, or a read that fails.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private static readonly TaiXiuRoundWinner[] RoundOfWinners =
    [
        new("smallwin01", TaiXiuBigWins.Threshold - 1),
        new("bigwin0001", 29_595_000),
        new("loser00001", -40_000_000),
        new("odd<name01", 90_000_000),
        new("odd}name02", 80_000_000),
        new("bigwin0002", TaiXiuBigWins.Threshold),
        new("bigwin0003", 7_000_000),
        new("Trần Văn An", 7_000_000),
        new("bigwin0005", 6_000_000),
        new("bigwin0006", 5_500_000),
    ];

    [Fact]
    public async Task A_settled_round_s_big_winners_are_told_once_in_one_frame_to_every_lobby_zone_one_watching_the_game_too()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(4);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        var winners = new ScriptedWinners(open.Id, RoundOfWinners);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuClassicSimmsJsonWire.Instance, winners: winners);
        var lobby = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(lobby);
        Assert.NotEmpty(await LobbyTurnAsync(lobby));
        var playing = new RecordingZone(WebSocketMessageType.Text);
        var watch = harness.Narrator.WatchFromLobby(playing);
        Assert.NotEmpty(await LobbyTurnAsync(playing));

        // The second zone opens the game's window (its 1005): the icon's frames stop for it — the ticker's do not.
        watch.Suspend();
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        Assert.StartsWith("""[5,{"cmd":1015,"d":{"cmd":1004,""", Assert.Single(await lobby.TurnAsync()), StringComparison.Ordinal);
        Assert.Equal(0, winners.Reads);

        // Settled: one frame, the five biggest at the threshold or above, biggest first, equal nets by name; the names that are not letters,
        // digits and spaces left out — whatever they won.
        rounds.Show(Settled(open, new Dice(2, 5, 6), 12_000));
        string[] told =
            ["bigwin0001", "29.595.000", "Trần Văn An", "7.000.000", "bigwin0003", "7.000.000", "bigwin0005", "6.000.000", "bigwin0006", "5.500.000"];
        foreach (var zone in new[] { lobby, playing })
        {
            var frame = JsonNode.Parse(Assert.Single(await zone.TurnAsync()))!.AsArray();
            Assert.Equal(5, frame[0]!.GetValue<int>());
            var body = frame[1]!.AsObject();
            Assert.Equal(["cmd", "mgs", "params"], body.Select(field => field.Key));
            Assert.Equal(10, body["cmd"]!.GetValue<int>());
            Assert.Equal(string.Join('\t', Enumerable.Repeat("Tài Xỉu %c thắng %y", 5)), body["mgs"]!.GetValue<string>());
            Assert.Equal(told, body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
        }

        // Once: read once, and nothing more told.
        Assert.Equal(1, winners.Reads);
        Assert.True(await lobby.QuietAsync(), "The ticker was told twice.");
        Assert.True(await playing.QuietAsync(), "The ticker was told twice.");
    }

    [Fact]
    public async Task A_round_nobody_won_the_threshold_in_is_read_and_tells_nothing()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(5);
        rounds.Show(open);
        var winners = new ScriptedWinners(open.Id, [new("smallwin01", TaiXiuBigWins.Threshold - 1), new("odd<name01", 90_000_000)]);
        await using var harness = await NarratorHarness.StartedAsync(
            rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), wire: TaiXiuClassicSimmsJsonWire.Instance, winners: winners);
        var lobby = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(lobby);
        Assert.NotEmpty(await LobbyTurnAsync(lobby));
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        Assert.Single(await lobby.TurnAsync());

        rounds.Show(Settled(open, new Dice(2, 5, 6), 12_000));
        await winners.ReadOnceAsync();
        Assert.True(await lobby.QuietAsync(), "A round nobody won the threshold in was told.");
    }

    [Fact]
    public async Task A_settlement_read_later_than_it_may_be_told_is_not_read_and_the_narration_goes_on()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(6);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        var winners = new ScriptedWinners(open.Id, RoundOfWinners);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(
            rounds, clock, metrics: metrics, wire: TaiXiuClassicSimmsJsonWire.Instance, winners: winners);
        var lobby = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(lobby);
        Assert.NotEmpty(await LobbyTurnAsync(lobby));
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        Assert.Single(await lobby.TurnAsync());

        // Read just past BigWinsTellableFor after the settlement, on the database's clock: counted late — the narrator saw it —, not read.
        var settled = Settled(open, new Dice(2, 5, 6), 12_000);
        clock.Advance(settled.SettledAt!.Value - clock.GetUtcNow() + TaiXiuNarrator.BigWinsTellableFor + TimeSpan.FromSeconds(1));
        rounds.Show(settled);
        await EventuallyAsync(() => recorder.Sum("taixiu.narrations", "bigwins-late") == 1);
        Assert.True(await lobby.QuietAsync(), "A settlement read late was told.");
        Assert.Equal(0, winners.Reads);

        // The next round is told as ever.
        rounds.Show(OpenRound(7, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1015,"d":{"cmd":1002}}]"""], await lobby.TurnAsync());
    }

    [Fact]
    public async Task A_read_of_the_winners_that_fails_tells_nothing_and_the_narration_goes_on()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(8);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        var winners = new ScriptedWinners(open.Id, RoundOfWinners) { Fails = true };
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, wire: TaiXiuClassicSimmsJsonWire.Instance, winners: winners);
        var lobby = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(lobby);
        Assert.NotEmpty(await LobbyTurnAsync(lobby));
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        Assert.Single(await lobby.TurnAsync());

        rounds.Show(Settled(open, new Dice(2, 5, 6), 12_000));
        await winners.ReadOnceAsync();
        Assert.True(await lobby.QuietAsync(), "A failed read was told something.");
        rounds.Show(OpenRound(9, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1015,"d":{"cmd":1002}}]"""], await lobby.TurnAsync());
    }

    [Fact]
    public async Task A_virtual_tables_winning_guests_are_told_beside_the_rounds_own_winners_in_one_line_up()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(12);
        rounds.Show(open);
        var winners = new ScriptedWinners(open.Id, [new("person0001", 6_000_000), new("person0002", 1_000)]);
        var guests = new ScriptedGuests(open.Sid, [new("guest00001", 20_000_000), new("guest00002", 6_000_000), new("guest00003", TaiXiuBigWins.Threshold - 1)]);
        await using var harness = await BesideGuestsAsync(rounds, winners, guests);
        var lobby = await LobbyOfSettledAsync(harness, rounds, open);

        // One frame: guests and people in one line-up, biggest first, equal nets by name, the threshold for both.
        var body = JsonNode.Parse(Assert.Single(await lobby.TurnAsync()))![1]!.AsObject();
        Assert.Equal(string.Join('\t', Enumerable.Repeat("Tài Xỉu %c thắng %y", 3)), body["mgs"]!.GetValue<string>());
        Assert.Equal(
            ["guest00001", "20.000.000", "guest00002", "6.000.000", "person0001", "6.000.000"],
            body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Equal(1, guests.Asked);
        Assert.True(await lobby.QuietAsync(), "The ticker was told twice.");
    }

    [Fact]
    public async Task A_round_no_person_won_enough_in_tells_its_guests_alone()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(13);
        rounds.Show(open);
        await using var harness = await BesideGuestsAsync(rounds, new ScriptedWinners(open.Id, []), new ScriptedGuests(open.Sid, [new("guest00004", 9_800_000)]));
        var lobby = await LobbyOfSettledAsync(harness, rounds, open);

        var body = JsonNode.Parse(Assert.Single(await lobby.TurnAsync()))![1]!.AsObject();
        Assert.Equal(["guest00004", "9.800.000"], body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
    }

    [Fact]
    public async Task A_read_of_the_winners_that_fails_tells_the_guests_nothing_either()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(14);
        rounds.Show(open);
        var winners = new ScriptedWinners(open.Id, []) { Fails = true };
        var guests = new ScriptedGuests(open.Sid, [new("guest00005", 50_000_000)]);
        await using var harness = await BesideGuestsAsync(rounds, winners, guests);
        var lobby = await LobbyOfSettledAsync(harness, rounds, open);

        await winners.ReadOnceAsync();
        Assert.True(await lobby.QuietAsync(), "The guests were told without the round's own winners.");
    }

    /// <summary>A generation-B narrator reading <paramref name="winners"/> beside a virtual table of <paramref name="guests"/>.</summary>
    private static Task<NarratorHarness> BesideGuestsAsync(ScriptedRounds rounds, ScriptedWinners winners, ScriptedGuests guests) =>
        NarratorHarness.StartedAsync(
            rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), wire: TaiXiuClassicSimmsJsonWire.Instance, winners: winners, guests: guests);

    /// <summary>A lobby zone of the harness, once <paramref name="open"/> is read closed then settled.</summary>
    private static async Task<RecordingZone> LobbyOfSettledAsync(NarratorHarness harness, ScriptedRounds rounds, RoundRecord open)
    {
        var lobby = new RecordingZone(WebSocketMessageType.Text);
        harness.Narrator.WatchFromLobby(lobby);
        Assert.NotEmpty(await LobbyTurnAsync(lobby));
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        Assert.Single(await lobby.TurnAsync());
        rounds.Show(Settled(open, new Dice(2, 5, 6), 12_000));
        return lobby;
    }

    [Fact]
    public async Task Sunwins_narrator_reads_no_winners()
    {
        Assert.Null(((ITaiXiuWire)TaiXiuClassicSunwinWire.Instance).BigWinLine);
        var rounds = new ScriptedRounds();
        var open = OpenRound(10);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        var winners = new ScriptedWinners(open.Id, RoundOfWinners);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat, winners: winners);
        var zone = await harness.SubscribeAsync(9);
        rounds.Positions(open.Id, Position(7, Side.Xiu, 12_000, 0, 23_760, 240));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 12_000));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        rounds.Show(Settled(open, new Dice(2, 5, 6), 12_000));
        await EventuallyAsync(() => harness.View.Current is { Status: RoundStatus.Settled });

        // A line of the chat told after the settle was told by a step that had seen it (TaiXiuNarratorTests.LateBets).
        clock.Advance(TimeSpan.FromSeconds(1));
        chat.Write("probe", "một");
        await zone.UntilAsync("""[5,{"cmd":1011,"fu":"probe","mgs":"một"}]""");
        Assert.Equal(0, winners.Reads);
    }

    /// <summary>A round's winners as a test writes them, for one round; counts its reads, and fails them when told to.</summary>
    /// <summary>A virtual table that shows nothing in the totals and has <paramref name="winners"/> as session <paramref name="sid"/>'s guests who won.</summary>
    private sealed class ScriptedGuests(long sid, IReadOnlyList<TaiXiuRoundWinner> winners) : ITaiXiuShownGuests
    {
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public SideTotals Shown(RoundRecord round, SideTotals positions, TimeSpan sinceOpened) => positions;

        public IReadOnlyList<TaiXiuRoundWinner> WinnersOf(RoundRecord settled)
        {
            Interlocked.Increment(ref _asked);
            return settled.Sid == sid ? winners : [];
        }
    }

    private sealed class ScriptedWinners(long roundId, IReadOnlyList<TaiXiuRoundWinner> winners) : ITaiXiuRoundWinners
    {
        private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public bool Fails { get; init; }

        public int Reads => Volatile.Read(ref _reads);

        public Task<IReadOnlyList<TaiXiuRoundWinner>> ReadAsync(long round, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _reads);
            _read.TrySetResult();
            return Fails
                ? Task.FromException<IReadOnlyList<TaiXiuRoundWinner>>(new InvalidOperationException("The winners could not be read."))
                : Task.FromResult(round == roundId ? winners : []);
        }

        /// <summary>Until the narrator read once.</summary>
        public Task ReadOnceAsync() => _read.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
