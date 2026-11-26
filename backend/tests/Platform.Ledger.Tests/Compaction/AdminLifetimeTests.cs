using System.Globalization;
using System.Text.Json.Nodes;
using Games.CoUp;
using Games.Slots.MiniPoker;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Chan;
using Platform.Ledger.Tests.CoUp;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// The Chắn and Cờ Úp admin pages' lifetime (V510, docs/THIET-KE-VONG-DOI-DU-LIEU.md §12 step 11): read from report.player_lifetime by
/// the game, it is what the raw rows said while nothing is rolled up — a voided round no round of its players, another game of the same
/// player left out — and stays the same once P7b took them. Cờ Úp's win rate reads the raw rows P7b keeps: their rounds go, and with
/// them the rate's.
/// </summary>
public sealed class AdminLifetimeTests(PostgresFixture fixture)
{
    private const short ChanGame = 408;

    private const short CoUpGame = 402;

    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chans_lifetime_on_its_admin_page_reads_the_same_before_and_after_its_rounds_go()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var chan = await ChanWorld.CreateAsync(db, Ct);

        // A win as dealt; a round voided, every hold back; then the game's newest round at another table, which P7b keeps; and another
        // game for the winner.
        var (owner, other, won) = await ChanRounds.HeavenWinAsync(chan, 2, 1_000);
        var voided = await ChanRounds.VoidedAsync(chan, 2, 5_000);
        await ChanRounds.HeavenWinAsync(chan, 1, 1_000);
        await LoseASpinAsync(db, owner);
        var players = new[] { owner.Id, other.Id }.Concat(await db.ScalarAsync<long[]>($"SELECT player_ids FROM game.chan_round WHERE id = {voided}")).ToArray();
        Assert.Equal(4, players.Distinct().Count());

        var before = await PlayersAsync(db, "chan_admin_players", ChanGame, players);
        // Nothing rolled up yet: the lifetime is the raw rows' — the numbers the page read from them before V510.
        foreach (var player in players)
        {
            Assert.Equal(
                await db.ScalarAsync<string>($"""
                    SELECT coalesce(sum(s.net), 0) || ' ' || count(*) FROM game.chan_round_seat AS s JOIN game.chan_round AS r ON r.id = s.round_id
                     WHERE s.player_id = {player} AND r.game_id = {ChanGame} AND s.net IS NOT NULL
                    """),
                $"{before[player]["chanNet"]} {before[player]["chanRounds"]}");
        }

        Assert.NotEqual(0L, before[owner.Id]["chanNet"]!.GetValue<long>());
        Assert.NotEqual(before[owner.Id]["chanNet"]!.GetValue<long>(), before[owner.Id]["pnl"]!.GetValue<long>());
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(2L, summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.ChanRound).Rounds);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.chan_round_seat WHERE round_id IN ({won}, {voided})"));
        var after = await PlayersAsync(db, "chan_admin_players", ChanGame, players);
        foreach (var player in players)
        {
            Assert.Equal(Lifetime(before[player], "chanNet", "chanRounds"), Lifetime(after[player], "chanNet", "chanRounds"));
        }

        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task Co_ups_lifetime_reads_the_same_before_and_after_its_rounds_go_its_win_rate_what_is_left_of_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var coup = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await coup.LeaseAsync(Ct);

        // A checkmate settled; a round voided after one move; the game's newest round (resigned, settled), which P7b keeps; and another
        // game for red.
        var game = RecordedGame.Find(r => r.End!.Reason == EndReason.Checkmate);
        var (_, mated, red, black) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        await coup.PlayAsync(red, black, game.Moves, Ct);
        Assert.True(await coup.Store.SettleAsync(lease, mated, Ct));
        var (_, voided, voidedRed, voidedBlack) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await coup.Store.PlayAsync(voidedRed.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.True(await coup.Store.VoidAsync(voided, Ct));
        var (_, newest, resigner, _) = await coup.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await coup.Store.ResignAsync(resigner.Id, Ct)).Done);
        Assert.True(await coup.Store.SettleAsync(lease, newest, Ct));
        await LoseASpinAsync(db, red);

        var before = await PlayersAsync(db, "coup_admin_players", CoUpGame, red.Id, black.Id, voidedRed.Id, voidedBlack.Id);
        // Nothing rolled up yet: the lifetime is the raw rows' — one settled round each, a net, and one of them won it; the voided round
        // is no round of its players, and no win.
        foreach (var player in new[] { red, black })
        {
            Assert.Equal(1L, before[player.Id]["coupRounds"]!.GetValue<long>());
            Assert.Equal(1L, before[player.Id]["coupRounds30"]!.GetValue<long>());
        }

        foreach (var player in new[] { voidedRed, voidedBlack })
        {
            Assert.Equal("0 0 0 0", Counts(before[player.Id]));
        }

        Assert.Equal(1L, before[red.Id]["coupWins"]!.GetValue<long>() + before[black.Id]["coupWins"]!.GetValue<long>());
        Assert.Equal(0L, before[red.Id]["coupNet"]!.GetValue<long>() + before[black.Id]["coupNet"]!.GetValue<long>() + await RakeOfAsync(db, mated));
        Assert.NotEqual(before[red.Id]["coupNet"]!.GetValue<long>(), before[red.Id]["pnl"]!.GetValue<long>());
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_round WHERE id IN ({mated}, {voided})"));
        var after = await PlayersAsync(db, "coup_admin_players", CoUpGame, red.Id, black.Id, voidedRed.Id, voidedBlack.Id);
        foreach (var player in new[] { red, black, voidedRed, voidedBlack })
        {
            // The lifetime stays; the win rate's rounds went with the raw rows.
            Assert.Equal(Lifetime(before[player.Id], "coupNet", "coupRounds"), Lifetime(after[player.Id], "coupNet", "coupRounds"));
            Assert.Equal((0L, 0L), (after[player.Id]["coupRounds30"]!.GetValue<long>(), after[player.Id]["coupWins"]!.GetValue<long>()));
        }

        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));
    }

    /// <summary>A Mini Poker spin of nothing: another game in the player's lifetime, a loss of 100.</summary>
    private static async Task LoseASpinAsync(TestDatabase db, TestPlayer player)
    {
        var slots = await SlotWorld.CreateAsync(db, Ct);
        await slots.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        Assert.False((await slots.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.Jackpot);
    }

    /// <summary>A round's rake, the house's part of what the players' nets do not sum to.</summary>
    private static Task<long> RakeOfAsync(TestDatabase db, long round) => db.ScalarAsync<long>($"SELECT rake FROM game.coup_round WHERE id = {round}");

    /// <summary>What an admin page reads of these players, by id: one of V510's functions, as the owner.</summary>
    private static async Task<Dictionary<long, JsonObject>> PlayersAsync(TestDatabase db, string function, short game, params long[] players)
    {
        var ids = string.Join(',', players.Select(player => player.ToString(CultureInfo.InvariantCulture)));
        var json = await db.ScalarAsync<string>($"SELECT game.{function}({game}::smallint, ARRAY[{ids}]::bigint[])::text");
        return JsonNode.Parse(json)!.AsArray().ToDictionary(node => node!["id"]!.GetValue<long>(), node => node!.AsObject());
    }

    /// <summary>A player's lifetime as the page shows it: the game's net and rounds, and every game's net.</summary>
    private static string Lifetime(JsonObject player, string net, string rounds) =>
        string.Create(CultureInfo.InvariantCulture, $"{player[net]!.GetValue<long>()} {player[rounds]!.GetValue<long>()} {player["pnl"]!.GetValue<long>()}");

    /// <summary>A Cờ Úp player's numbers on the page: the lifetime's net and rounds, the win rate's rounds and wins.</summary>
    private static string Counts(JsonObject player) => string.Create(
        CultureInfo.InvariantCulture,
        $"{player["coupNet"]!.GetValue<long>()} {player["coupRounds"]!.GetValue<long>()} {player["coupRounds30"]!.GetValue<long>()} {player["coupWins"]!.GetValue<long>()}");
}
