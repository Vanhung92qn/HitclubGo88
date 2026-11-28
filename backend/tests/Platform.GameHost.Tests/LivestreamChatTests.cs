using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live rooms' own chat (live-core-3; docs/THIET-KE-LIVE.md §6.6; the owner, 2026-11-13), on real PostgreSQL and two hosts over one
/// database: a player's line checked by its room's rules, kept, and told to the room on every host — its sender too; a tip's line, kept in
/// the tip's transaction, told the same way; a line that commits after a newer one still told; a page's history the room's newest lines.
/// </summary>
public sealed class LivestreamChatTests(PostgresFixture fixture)
{
    private static readonly LivestreamChatRules Rules = new(LeastBalance: 20_000, MostLength: 20, MostWordLength: 8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_line_is_checked_by_its_rooms_rules_kept_and_told_to_the_room_on_every_host_its_sender_too()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var poor = await world.Players.PlayerAsync(19_999, Ct);
        await using var hostA = await ChatHost.StartAsync(db);
        await using var hostB = await ChatHost.StartAsync(db);
        var heardOnA = new Ear();
        var heardOnB = new Ear();
        using var onA = hostA.Chat.Listen(GameId, heardOnA);
        using var onB = hostB.Chat.Listen(GameId, heardOnB);

        Assert.Equal(LivestreamChatRefusal.Empty, await hostA.Chat.SayAsync(GameId, SessionOf(alice), "   ", Ct));
        Assert.Equal(LivestreamChatRefusal.TooLong, await hostA.Chat.SayAsync(GameId, SessionOf(alice), new string('x', 21), Ct));
        Assert.Equal(LivestreamChatRefusal.LongWord, await hostA.Chat.SayAsync(GameId, SessionOf(alice), "a abcdefghi", Ct));
        Assert.Equal(LivestreamChatRefusal.InsufficientBalance, await hostA.Chat.SayAsync(GameId, SessionOf(poor), "xin chao", Ct));
        Assert.Equal(LivestreamChatRefusal.NoRoom, await hostA.Chat.SayAsync(305, SessionOf(alice), "xin chao", Ct));

        // Trimmed, kept, told to both hosts' listeners — the sender's host too.
        Assert.Null(await hostA.Chat.SayAsync(GameId, SessionOf(alice), "  xin chào  ", Ct));
        Assert.Equal(($"name{alice.Id}", "xin chào", LivestreamChatKind.Line), Said(await heardOnA.NextAsync()));
        Assert.Equal(($"name{alice.Id}", "xin chào", LivestreamChatKind.Line), Said(await heardOnB.NextAsync()));

        // Three lines, then one every two seconds: the fourth at once is refused.
        Assert.Null(await hostA.Chat.SayAsync(GameId, SessionOf(alice), "hai", Ct));
        Assert.Null(await hostA.Chat.SayAsync(GameId, SessionOf(alice), "ba", Ct));
        Assert.Equal(LivestreamChatRefusal.TooFast, await hostA.Chat.SayAsync(GameId, SessionOf(alice), "bon", Ct));
        Assert.Equal(["hai", "ba"], [Said(await heardOnB.NextAsync()).Text, Said(await heardOnB.NextAsync()).Text]);
        Assert.Equal(3, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_chat WHERE kind = 1"));
    }

    /// <summary>
    /// Part B3, gate C1: a line of a person whose chat the admin closed — everywhere or in this game — is refused before any rule, budget or
    /// balance, nothing kept, nothing told; its words are the owner's (§8). A chat ban of another game closes nothing here.
    /// </summary>
    [Fact]
    public async Task A_line_of_a_person_whose_chat_is_closed_is_refused_kept_nowhere_and_told_to_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var bob = await world.Players.PlayerAsync(100_000, Ct);
        var store = new FakeRestrictionStore();
        store.Mute(bob.Id);
        store.Mute(alice.Id, 305);
        await using var host = await ChatHost.StartAsync(db, store);
        var heard = new Ear();
        using var listening = host.Chat.Listen(GameId, heard);

        // Three of bob's lines: each refused as banned, never as too fast — the budget is never asked.
        for (var line = 0; line < 4; line++)
        {
            Assert.Equal(LivestreamChatRefusal.Banned, await host.Chat.SayAsync(GameId, SessionOf(bob), "xin chào", Ct));
        }

        Assert.Equal(IdentityMessages.ChatBanned, host.Chat.BannedWords(GameId, bob.Id));
        Assert.Null(host.Chat.BannedWords(GameId, alice.Id));

        // Alice is muted in another game only: her line is kept and told — the first the room hears.
        Assert.Null(await host.Chat.SayAsync(GameId, SessionOf(alice), "chào bob", Ct));
        Assert.Equal(($"name{alice.Id}", "chào bob", LivestreamChatKind.Line), Said(await heard.NextAsync()));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id = {bob.Id}"));
    }

    [Fact]
    public async Task A_tips_line_kept_in_its_transaction_is_told_and_a_line_committed_after_a_newer_one_is_told_too()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await using var host = await ChatHost.StartAsync(db);
        var heard = new Ear();
        using var listening = host.Chat.Listen(GameId, heard);

        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var order = new LiveTipOrder(Guid.NewGuid(), await tips.NextTipIdAsync(Ct), GameId, alice.Id, alice.LoginId, $"name{alice.Id}", 10_000, 7, "Dealer A");
        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);
        var tip = await heard.NextAsync();
        Assert.Equal((LivestreamChatKind.Tip, $"name{alice.Id}", (long?)10_000, "Dealer A"), (tip.Kind, tip.SenderName, tip.TipAmount, tip.DealerName));

        // A line whose transaction is still open when a newer one commits: read under what was read, told once it commits.
        await using var late = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await late.BeginTransactionAsync(Ct);
        await using (var insert = new Npgsql.NpgsqlCommand(
            $"INSERT INTO game.live_chat (game_id, kind, player_id, sender_name, text) VALUES ({GameId}, 1, {alice.Id}, 'late', 'cham')", late, holding))
        {
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
        }

        Assert.Null(await host.Chat.SayAsync(GameId, SessionOf(alice), "moi", Ct));
        Assert.Equal("moi", Said(await heard.NextAsync()).Text);
        await holding.CommitAsync(Ct);
        Assert.Equal(("late", "cham", LivestreamChatKind.Line), Said(await heard.NextAsync()));
    }

    [Fact]
    public async Task A_rooms_history_is_its_newest_lines_and_the_hosts_own_oldest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await using var host = await ChatHost.StartAsync(db);
        await using (var many = db.Admin.CreateCommand(
            $"INSERT INTO game.live_chat (game_id, kind, player_id, sender_name, text) SELECT {GameId}, 1, {alice.Id}, 'old', 'line ' || n FROM generate_series(1, 60) AS n"))
        {
            Assert.Equal(60, await many.ExecuteNonQueryAsync(Ct));
        }

        host.Chat.Tell(GameId, "bot", "hello");
        var history = await host.Chat.RecentAsync(GameId, Ct);

        Assert.Equal(LivestreamChat.HistoryLines, history.Count);
        Assert.Equal(("old", "line 12"), (history[0].SenderName, history[0].Text));
        Assert.Equal(("bot", "hello", LivestreamChatKind.Told), Said(history[^1]));
        Assert.Empty(await host.Chat.RecentAsync(305, Ct));
    }

    [Fact]
    public async Task A_virtual_tip_is_told_as_a_tip_kept_in_memory_only_never_the_ledger_or_the_chat_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = await ChatHost.StartAsync(db);
        var heard = new Ear();
        using var listening = host.Chat.Listen(GameId, heard);

        host.Chat.TellTip(GameId, "khach7", 50_000);

        // Told as a Tip line (the narrators render it as a tip frame): its amount, its sender, no dealer, not written (Id null).
        var line = await heard.NextAsync();
        Assert.Equal((LivestreamChatKind.Tip, "khach7", (long?)50_000, (string?)null, (long?)null, (string?)null),
            (line.Kind, line.SenderName, line.TipAmount, line.DealerName, line.Id, line.Text));
        // Kept in this host's memory (its history), like a Told line.
        var history = await host.Chat.RecentAsync(GameId, Ct);
        Assert.Equal((LivestreamChatKind.Tip, 50_000L), (history[^1].Kind, history[^1].TipAmount ?? 0));
        // No money and no row: the real tips (LiveTipStore, game.live_tip) and the kept chat lines (game.live_chat) are untouched.
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE game_id = {GameId}"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_tip"));
        // Owner 2026-11-17: a virtual tip that names its dealer carries it (the frame reads "<User> đã tip <dealer>"); a blank name stays null.
        host.Chat.TellTip(GameId, "khach8", 1_000, "Miao");
        var named = await heard.NextAsync();
        Assert.Equal((LivestreamChatKind.Tip, "khach8", (long?)1_000, "Miao"), (named.Kind, named.SenderName, named.TipAmount, named.DealerName));
        host.Chat.TellTip(GameId, "khach9", 1_000, "   ");
        Assert.Null((await heard.NextAsync()).DealerName);
        // A tip for a game with no room here is ignored.
        host.Chat.TellTip(306, "nobody", 1_000);
        Assert.Empty(await host.Chat.RecentAsync(306, Ct));
    }

    private static Session SessionOf(TestPlayer player) => new(player.Id, player.LoginId, $"user{player.Id}", $"name{player.Id}");

    private static (string Sender, string? Text, LivestreamChatKind Kind) Said(LivestreamChatLine line) => (line.SenderName, line.Text, line.Kind);

    /// <summary>One host's chat over the test's database: its own door, its own budgets, its pump running.</summary>
    private sealed class ChatHost : IAsyncDisposable
    {
        private readonly RealtimeMetrics _metrics;
        private readonly DatabaseGate _gate;

        private ChatHost(TestDatabase db, FakeRestrictionStore? bans)
        {
            _metrics = new RealtimeMetrics(TestMeterFactory.Shared);
            _gate = new DatabaseGate(_metrics, TimeProvider.System);
            var work = new DatabaseWork(db.Ledger, TimeProvider.System, _gate);
            Restrictions = bans is null
                ? null
                : new PlayerRestrictions(bans, work, null!, TimeProvider.System, NullLogger<PlayerRestrictions>.Instance, []);
            Chat = new LivestreamChat(
                [new LivestreamChatRoom(GameId, "test_77777", Rules)],
                new LivestreamChatStore(db.App),
                work,
                db.Ledger,
                new PlayerBudgets(TimeProvider.System),
                TimeProvider.System,
                NullLogger<LivestreamChat>.Instance,
                restrictions: Restrictions);
        }

        public LivestreamChat Chat { get; }

        /// <summary>The host's read of the admin's bans (part B3), when the test gives one: read once, at the start.</summary>
        public PlayerRestrictions? Restrictions { get; }

        public static async Task<ChatHost> StartAsync(TestDatabase db, FakeRestrictionStore? bans = null)
        {
            var host = new ChatHost(db, bans);
            if (host.Restrictions is { } restrictions)
            {
                await restrictions.ReadAsync(Ct);
            }

            await host.Chat.StartAsync(Ct);
            await host.Chat.Begun.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            return host;
        }

        public async ValueTask DisposeAsync()
        {
            await Chat.StopAsync(CancellationToken.None);
            Chat.Dispose();
            _gate.Dispose();
            _metrics.Dispose();
        }
    }

    /// <summary>A listener that keeps what it hears, in order.</summary>
    private sealed class Ear : ILivestreamChatListener
    {
        private readonly Channel<LivestreamChatLine> _lines = Channel.CreateUnbounded<LivestreamChatLine>();

        public void Heard(LivestreamChatLine line) => _lines.Writer.TryWrite(line);

        public async Task<LivestreamChatLine> NextAsync() => await _lines.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }
}
