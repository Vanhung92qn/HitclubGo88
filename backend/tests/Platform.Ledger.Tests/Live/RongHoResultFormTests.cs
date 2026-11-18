using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// Rồng Hổ C5 (320) keeps its results in ONE form (docs/THIET-KE-LIVE.md §4.3): the winning gate alone, whichever path brought
/// it — the live result frame, or a connection's history, which names the two cards too —, with what the upstream sent verbatim
/// beside it. Every other table keeps the upstream's string as it is (its two paths agree: measured on prod, 2026-11-12). And V354:
/// the rows the history wrote with the cards rewritten to the gate, the conflicts that were only the two forms of one winner
/// dropped, everything else left, and the write-once trigger back on.
/// </summary>
public sealed class RongHoResultFormTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    private static readonly IHttpClientFactory Clients =
        new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();

    /// <summary>
    /// A Rồng Hổ table's frames: the history names round 7 with its cards; round 8 bets, then its live result names the gate
    /// alone; the next initial state's history names both rounds with their cards — as a reconnect brings it.
    /// </summary>
    private static readonly string[] TableFrames =
    [
        """{"code":100,"history":[{"roundNumber":7,"roundId":"77784-7","result":"dragon-s1v10:s1v9"}]}""",
        """{"code":101,"roundNumber":8,"roundId":"77784-8","state":"betting","timer":30}""",
        """{"code":104,"roundNumber":8,"roundId":"77784-8","result":"tiger"}""",
        """{"code":100,"history":[{"roundNumber":8,"roundId":"77784-8","result":"tiger-s2v3:s4v5"},{"roundNumber":7,"roundId":"77784-7","result":"dragon-s1v10:s1v9"}]}""",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("dragon", "dragon")]
    [InlineData("tiger", "tiger")]
    [InlineData("tie", "tie")]
    [InlineData("suited_tie", "suited_tie")]
    [InlineData("dragon-s1v10:s1v9", "dragon")]
    [InlineData("tiger-s2v3:s4v5", "tiger")]
    [InlineData("suited_tie-s1v5:s1v5", "suited_tie")]
    public void Both_forms_of_a_Rong_Ho_result_are_kept_as_its_winning_gate(string upstream, string kept) =>
        Assert.Equal(kept, C5Results.Canonical(C5Results.RongHoGameId, upstream));

    [Theory]
    [InlineData("")]
    [InlineData("Dragon")]
    [InlineData(" dragon")]
    [InlineData("phoenix-s1v1:s1v2")]
    [InlineData("-s1v10:s1v9")]
    public void A_string_that_names_no_Rong_Ho_gate_is_no_result(string upstream) =>
        Assert.Null(C5Results.Canonical(C5Results.RongHoGameId, upstream));

    [Theory]
    [InlineData(321, "0")]
    [InlineData(322, "111")]
    [InlineData(323, "chicken-chicken-crab")]
    [InlineData(324, "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-")]
    [InlineData(327, "1,1,3")]
    [InlineData(329, "4")]
    public void Every_other_table_keeps_the_upstreams_string_as_it_is(int gameId, string upstream) =>
        Assert.Equal(upstream, C5Results.Canonical(gameId, upstream));

    [Fact]
    public async Task The_live_frame_and_the_history_record_one_result_for_a_round_and_the_history_keeps_its_cards_verbatim()
    {
        // The history names round 7 with its cards; round 8 bets, then its live result names the gate alone; the next initial
        // state's history names both rounds with their cards — as a reconnect brings it.
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, cancellationToken) =>
        {
            using var sending = new SemaphoreSlim(1, 1);
            _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the client's 211 ask
            ready();
            foreach (var frame in TableFrames)
            {
                await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
            }

            while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
            {
                // Open until the feed goes.
            }
        });
        var results = new RecordedResults();
        var feed = new C5FeedClient(results, SunwinProxy.From(null), new LiveConfigResolver(Clients, NullLogger<LiveConfigResolver>.Instance), TimeProvider.System, NullLogger<C5FeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var serving = feed.ServeAsync(new C5GameOptions(320, "RongHo", "t1", "g1", upstream.Url.ToString(), "http://127.0.0.1:9/never", "s", "g", "p", VideoHasStreamName: false), "agent", stop.Token);

        await results.WaitForAsync(4);
        await stop.CancelAsync();
        try
        {
            await serving.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        }
        catch (OperationCanceledException)
        {
            // The feed ends with its cancellation.
        }

        Assert.Equal(["dragon", "dragon"], results.Of(7).Select(r => r.Raw));
        Assert.Equal(["tiger", "tiger"], results.Of(8).Select(r => r.Raw));
        Assert.Equal("""{"result":"tiger"}""", results.Of(8)[0].Json);
        Assert.Equal("""{"result":"tiger-s2v3:s4v5"}""", results.Of(8)[1].Json);
    }

    [Fact]
    public async Task V354_rewrites_the_historys_form_to_the_gate_drops_the_conflicts_of_one_winner_and_leaves_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        // As the feed wrote them before the one form, through the runtime role: round 1 first by the history (cards), then live
        // (gate) — a conflict of one winner; round 2 the other way round — another; round 3 a real contradiction; round 4 a string
        // that names no gate; a Baccarat round, whose result has dashes too.
        foreach (var (game, round, raw) in new (int, long, string)[]
                 {
                     (320, 1, "dragon-s1v10:s1v9"), (320, 1, "dragon"),
                     (320, 2, "tiger"), (320, 2, "tiger-s2v3:s4v5"),
                     (320, 3, "dragon"), (320, 3, "tiger-s2v3:s4v5"),
                     (320, 4, "phoenix-s1v1:s1v2"),
                     (324, 5, "1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-"),
                 })
        {
            _ = await store.SettleAsync(game, round, raw, $$"""{"result":"{{raw}}"}""", null, null, false, At, Ct);
        }

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round_conflict WHERE game_id = 320"));

        await ApplyAsOwnerAsync(db.Admin, EmbeddedSql.Read("V354_live_rongho_result_form.sql"));

        Assert.Equal(
            "1 dragon dragon-s1v10:s1v9|2 tiger tiger|3 dragon dragon|4 phoenix-s1v1:s1v2 phoenix-s1v1:s1v2|5 1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5- 1-0-s1v7:s4v6:s3v5-s3v11:s4v1:s2v5-",
            await db.ScalarAsync<string>(
                "SELECT string_agg(session_id || ' ' || result_raw || ' ' || (result->>'result'), '|' ORDER BY session_id) FROM game.live_round"));
        Assert.Equal("3", await db.ScalarAsync<string>("SELECT string_agg(session_id::text, ',') FROM game.live_round_conflict"));

        // The write-once trigger is back on: the runtime role still cannot rewrite a result.
        Assert.Equal("O", await db.ScalarAsync<string>("SELECT tgenabled::text FROM pg_trigger WHERE tgname = 'trg_live_round_assert_result_once'"));
        await using var rewrite = db.App.CreateCommand("UPDATE game.live_round SET result_raw = 'tiger' WHERE game_id = 320 AND session_id = 1");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => rewrite.ExecuteNonQueryAsync(Ct));
        Assert.Equal("GAM02", refused.SqlState);
    }

    /// <summary>The migration's SQL in one transaction of the owner, as the migrator runs it.</summary>
    private static async Task ApplyAsOwnerAsync(NpgsqlDataSource owner, string sql)
    {
        await using var connection = await owner.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A round mirror that records every result it is told, in order.</summary>
    private sealed class RecordedResults : ILiveRoundStore
    {
        private readonly ConcurrentQueue<(long Session, string Raw, string? Json)> _results = new();

        public IReadOnlyList<(long Session, string Raw, string? Json)> Of(long session) => [.. _results.Where(r => r.Session == session)];

        public async Task WaitForAsync(int count)
        {
            for (var waited = 0; _results.Count < count; waited += 10)
            {
                if (waited > 10_000)
                {
                    throw new TimeoutException($"{_results.Count} of {count} result(s) in 10 s.");
                }

                await Task.Delay(10, Ct);
            }
        }

        public Task OpenAsync(
            int gameId, long sessionId, DateTimeOffset? betOpenAt, DateTimeOffset? betCloseAt, int? timeBet, bool isJackpot, string? dealerName,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<LiveSettleOutcome> SettleAsync(
            int gameId, long sessionId, string resultRaw, string? resultJson, string? betTypeResult, string? jackpotRaw, bool isJackpot,
            DateTimeOffset resultAt, CancellationToken cancellationToken)
        {
            _results.Enqueue((sessionId, resultRaw, resultJson));
            return Task.FromResult(new LiveSettleOutcome(LiveSettleResult.Settled, resultRaw));
        }
    }
}
