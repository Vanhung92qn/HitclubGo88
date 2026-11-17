using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live rooms' bot lines kept across a deploy (docs/THIET-KE-QUAN-LY-BOT.md §7.2), on real PostgreSQL: a host reads its rooms' lines back as it
/// starts — each at its own time, under its own origin, the last hour only — and a page that comes is told them once among the players' kept lines;
/// a bot's line gets an origin (never an id) and its room's tail keeps what makes it again; a page is told as many lines as the settings say.
/// </summary>
public sealed class LivestreamChatTailTests(PostgresFixture fixture)
{
    private static readonly LivestreamChatRules Rules = new(LeastBalance: 20_000, MostLength: 20, MostWordLength: 8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_reads_its_rooms_bot_lines_back_at_their_own_time_and_a_page_is_told_them_once_among_the_players_lines()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var now = TimeProvider.System.GetUtcNow();
        await SayAtAsync(db, alice.Id, "thirty", now.AddMinutes(-30));
        await SayAtAsync(db, alice.Id, "ten", now.AddMinutes(-10));

        // What the room's tail kept before this host began: a line too old to come back, two bot lines and a tip around the players', and one
        // that cannot be made again.
        var store = new Store();
        store.Kept[GameId] =
        [
            Line("blue:1", now.AddHours(-2), Told("old", "gone")),
            Line("blue:2", now.AddMinutes(-40), Told("khach1", "forty")),
            Line("blue:3", now.AddMinutes(-20), new JsonObject { ["k"] = (short)LivestreamChatKind.Tip, ["n"] = "khach2", ["a"] = 5_000L, ["d"] = "Linh" }),
            Line("blue:4", now.AddMinutes(-5), Told("khach3", "five")),
            Line("blue:5", now.AddMinutes(-4), new JsonObject { ["k"] = (short)LivestreamChatKind.Line, ["n"] = "nobody", ["m"] = "a player's" }),
        ];
        await using var host = await ChatHost.StartAsync(db, store);

        var history = await host.Chat.RecentAsync(GameId, Ct);
        Assert.Equal(new string?[] { "forty", "thirty", null, "ten", "five" }, history.Select(line => line.Text));
        Assert.Equal([now.AddMinutes(-40), now.AddMinutes(-20), now.AddMinutes(-5)], history.Where(line => line.Id is null).Select(line => line.At));
        Assert.Equal(["blue:2", "blue:3", "blue:4"], history.Where(line => line.Id is null).Select(line => line.Origin));
        Assert.Equal((LivestreamChatKind.Tip, "khach2", (long?)5_000, "Linh"), (history[2].Kind, history[2].SenderName, history[2].TipAmount, history[2].DealerName));

        // Asked again, and the same lines read back again (the other colour wrote them meanwhile): each once.
        host.Chat.Preload(GameId, await host.Tails.ReadBackAsync(GameId, LivestreamChat.TailRoom, Ct));
        Assert.Equal(history.Select(Said), (await host.Chat.RecentAsync(GameId, Ct)).Select(Said));

        // A line said now comes last, under this host's origin.
        host.Chat.Tell(GameId, "khach4", "now");
        var told = (await host.Chat.RecentAsync(GameId, Ct))[^1];
        Assert.Equal(("now", (long?)null), (told.Text, told.Id));
        Assert.StartsWith("green:", told.Origin, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bot_line_gets_an_origin_never_an_id_and_its_rooms_tail_keeps_what_makes_it_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new Store();
        await using var host = await ChatHost.StartAsync(db, store);
        var heard = new List<LivestreamChatLine>();
        using var listening = host.Chat.Listen(GameId, new Ear(heard));

        host.Chat.Tell(GameId, "khach1", "xin chao");
        host.Chat.TellTip(GameId, "khach2", 10_000, "Miao");
        Assert.Equal(2, heard.Count);
        Assert.All(heard, line => Assert.Null(line.Id));
        Assert.All(heard, line => Assert.StartsWith("green:", line.Origin, StringComparison.Ordinal));
        Assert.NotEqual(heard[0].Origin, heard[1].Origin);

        // The tails write the room: its lines as told, at their time, under their origin.
        await host.Tails.WriteAsync(Ct);
        var written = Assert.Single(store.Merges);
        Assert.Equal((GameId, LivestreamChat.TailRoom), (written.GameId, written.Room));
        Assert.Equal(heard.Select(line => (line.Origin, line.At)), written.Lines.Select(line => ((string?)line.Origin, line.At)));

        // Another host reads them back as the very lines.
        var other = await ChatHost.StartAsync(db, new Store());
        await using (other)
        {
            other.Chat.Preload(GameId, written.Lines);
            Assert.Equal(heard.Select(Said), (await other.Chat.RecentAsync(GameId, Ct)).Select(Said));
        }
    }

    [Fact]
    public async Task A_page_that_comes_is_told_as_many_lines_as_the_settings_say_and_a_room_is_heard_while_someone_listens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var knobs = new TestBotKnobs();
        await using var host = await ChatHost.StartAsync(db, new Store(), knobs);
        for (var i = 1; i <= 60; i++)
        {
            host.Chat.Tell(GameId, "khach", "line " + i.ToString(CultureInfo.InvariantCulture));
        }

        Assert.Equal(LivestreamChat.HistoryLines, (await host.Chat.RecentAsync(GameId, Ct)).Count);
        knobs.InForce[GameId] = TestBotKnobs.Seed(GameId) with { HistoryLines = 3 };
        Assert.Equal(["line 58", "line 59", "line 60"], (await host.Chat.RecentAsync(GameId, Ct)).Select(line => line.Text));
        knobs.InForce[GameId] = TestBotKnobs.Seed(GameId) with { HistoryLines = 80 };
        Assert.Equal(LivestreamChat.HistoryLines, (await host.Chat.RecentAsync(GameId, Ct)).Count);

        Assert.False(host.Chat.IsHeard(GameId));
        using (host.Chat.Listen(GameId, new Ear([])))
        {
            Assert.True(host.Chat.IsHeard(GameId));
        }

        Assert.False(host.Chat.IsHeard(GameId));
    }

    private static async Task SayAtAsync(TestDatabase db, long playerId, string text, DateTimeOffset at)
    {
        await using var insert = db.Admin.CreateCommand(
            "INSERT INTO game.live_chat (game_id, kind, player_id, sender_name, text, said_at) VALUES ($1, 1, $2, 'alice', $3, $4)");
        insert.Parameters.AddWithValue(GameId);
        insert.Parameters.AddWithValue(playerId);
        insert.Parameters.AddWithValue(text);
        insert.Parameters.AddWithValue(at);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    private static ChatTailLine Line(string origin, DateTimeOffset at, JsonObject body) => new(origin, at, body);

    private static JsonObject Told(string name, string text) => new() { ["k"] = (short)LivestreamChatKind.Told, ["n"] = name, ["m"] = text };

    private static (LivestreamChatKind, string, string?, long?, string?, DateTimeOffset, string?) Said(LivestreamChatLine line) =>
        (line.Kind, line.SenderName, line.Text, line.TipAmount, line.DealerName, line.At, line.Origin);

    /// <summary>One host's chat over the test's database, its rooms' tails over a store of the test's, its pump running.</summary>
    private sealed class ChatHost : IAsyncDisposable
    {
        private readonly RealtimeMetrics _metrics;
        private readonly DatabaseGate _gate;

        private ChatHost(TestDatabase db, Store store, IBotKnobs? knobs)
        {
            _metrics = new RealtimeMetrics(TestMeterFactory.Shared);
            _gate = new DatabaseGate(_metrics, TimeProvider.System);
            Tails = new BotChatTails(store, TimeProvider.System, NullLogger<BotChatTails>.Instance, "green");
            Chat = new LivestreamChat(
                [new LivestreamChatRoom(GameId, "test_77777", Rules)],
                new LivestreamChatStore(db.App),
                new DatabaseWork(db.Ledger, TimeProvider.System, _gate),
                db.Ledger,
                new PlayerBudgets(TimeProvider.System),
                TimeProvider.System,
                NullLogger<LivestreamChat>.Instance,
                Tails,
                knobs);
        }

        public LivestreamChat Chat { get; }

        public BotChatTails Tails { get; }

        public static async Task<ChatHost> StartAsync(TestDatabase db, Store store, IBotKnobs? knobs = null)
        {
            var host = new ChatHost(db, store, knobs);
            await host.Chat.StartAsync(Ct);
            await host.Chat.Begun.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            return host;
        }

        public async ValueTask DisposeAsync()
        {
            await Chat.StopAsync(CancellationToken.None);
            Chat.Dispose();
            Tails.Dispose();
            _gate.Dispose();
            _metrics.Dispose();
        }
    }

    /// <summary>The rooms' tails a test holds: what it kept for each game, and every merge asked of it.</summary>
    private sealed class Store : IChatTailStore
    {
        public Dictionary<short, IReadOnlyList<ChatTailLine>> Kept { get; } = [];

        public List<(short GameId, string Room, IReadOnlyList<ChatTailLine> Lines)> Merges { get; } = [];

        public Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken) =>
            Task.FromResult(Kept.GetValueOrDefault(gameId) ?? []);

        public Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken)
        {
            Merges.Add((gameId, room, lines));
            return Task.CompletedTask;
        }
    }

    /// <summary>A listener that keeps what it hears, in order (told on the caller's thread).</summary>
    private sealed class Ear(List<LivestreamChatLine> heard) : ILivestreamChatListener
    {
        public void Heard(LivestreamChatLine line) => heard.Add(line);
    }
}
