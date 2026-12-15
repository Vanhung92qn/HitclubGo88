using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Two checks of the table stacks (docs/THIET-KE-VI-BAN.md §9): R1, a stack of the table stack is explained, and R4, a stack
/// of the hold model holds its live holds. Each reads the last sitting of one player at a time now (docs/THIET-KE-VONG-DOI-
/// DU-LIEU.md §12, step 8c), on real PostgreSQL, through the runtime role: they report exactly the players, and say exactly
/// what, the statements before reported and said (<see cref="CardStackChecksBeforeLastSittingOf"/>), and they no longer read
/// every sitting of every player to do it.
/// </summary>
public sealed class CardStackChecksTests(PostgresFixture fixture)
{
    /// <summary>Sittings that came and went before the players sat down: a few days of production's (~24,000 a day).</summary>
    private const int EarlierSittings = 100_000;

    /// <summary>Bots sitting with chips, each with a stack of the table stack.</summary>
    private const int SeatedBots = 60;

    /// <summary>
    /// The last sittings R1 reads cost 4,139 buffers on production now, and R4 8,103 in all, where each check's last sittings
    /// alone cost about 1.14 million before (2026-11-25; R1 still reads about 0.6 million for what its open sittings won).
    /// </summary>
    private const long MostBuffers = 10_000;

    /// <summary>
    /// A probe a stack: the rows a check may read of game.card_seat, two a bot sitting (one probe for each of the bots and the
    /// stranded stack, and a spare).
    /// </summary>
    private const double MostSittingsRead = 2.0 * SeatedBots;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Every case of R1 and R4 on a player of its own — R1: an open sitting that adds up, with chips added or taken by hand, or
    /// all of them taken; a sitting that came back to its table; an ended one never cashed out, or cashed out and credited
    /// after, or held by a round playing or quarantined, or ended just now, or whose last round ended just now; a last sitting
    /// at a table of the hold model; a player made first who sits at a table of the hold model before the table stack's. R4: a
    /// hold that adds up, a stack over its holds, chips left after a last sitting of the hold model, a stack nobody sat for,
    /// holds of a player with no stack at all (last seated at either model). Both checks, before and now, in ONE transaction
    /// (one snapshot, one now()): the same lines, word for word, and the players the test knows they must report.
    /// </summary>
    [Fact]
    public async Task R1_and_R4_report_exactly_what_they_reported_when_they_read_every_last_sitting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var cards = world.Cards;
        var names = new Dictionary<long, string>();
        async Task<TestPlayer> PlayerAsync(string name)
        {
            var player = await world.PlayerAsync();
            names.Add(player.Id, name);
            return player;
        }

        // Made first, so its sittings come first by player too: a sitting at a table of the hold model, then one of the table
        // stack that ended long ago, never cashed out. R1 must read its LAST sitting.
        var moe = await PlayerAsync("moe");
        await EndAsync(cards, await cards.SitAsync(await cards.TableAsync(seats: 2), 0, moe), minutesAgo: 30);
        var moeLast = await SittingAsync(world, moe, 15_000);
        await EndAsync(cards, moeLast, minutesAgo: 10);

        // Open sittings: one that adds up after rounds settled and voided, one with chips added by hand, one with chips taken,
        // one with every chip taken — a stack at 0 under an open sitting that bought some is a violation too.
        var (ann, ben) = (await PlayerAsync("ann"), await PlayerAsync("ben"));
        var (annTable, annRows) = await world.TableOfAsync(ann, ben);
        await world.BuyAsync(annTable, annRows[0], 0, ann, 0, 50_000);
        await world.BuyAsync(annTable, annRows[1], 1, ben, 0, 30_000);
        var (won, _) = await world.DealtAsync(annTable, ann, ben);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(cards.SettlementOf(won, 10_000, 10_000, -10_000), Ct));
        var (voided, _) = await world.DealtAsync(annTable, ann, ben);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var bob = await PlayerAsync("bob");
        await SittingAsync(world, bob, 30_000);
        await cards.StrandAsync(bob, 7_000);
        var cho = await PlayerAsync("cho");
        await SittingAsync(world, cho, 40_000);
        await cards.StrandAsync(cho, -5_000);
        var tom = await PlayerAsync("tom");
        await SittingAsync(world, tom, 20_000);
        await cards.StrandAsync(tom, -20_000);

        // Ended long ago: never cashed out; cashed out, then credited by something else than a round.
        var dan = await PlayerAsync("dan");
        await EndAsync(cards, await SittingAsync(world, dan, 25_000), minutesAgo: 10);
        var eve = await PlayerAsync("eve");
        var eveSitting = await SittingAsync(world, eve, 25_000);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(eveSitting, Ct)).Value);
        await cards.StrandAsync(eve, 7_000);
        await EndAsync(cards, eveSitting, minutesAgo: 10);

        // Ended long ago, held: by a round still playing (gus sits on), by a quarantined one (its quarantine ended both).
        var (fay, gus) = (await PlayerAsync("fay"), await PlayerAsync("gus"));
        var (fayTable, fayRows) = await world.TableOfAsync(fay, gus);
        await world.BuyAsync(fayTable, fayRows[0], 0, fay, 0, 40_000);
        await world.BuyAsync(fayTable, fayRows[1], 1, gus, 0, 40_000);
        await world.DealtAsync(fayTable, fay, gus);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(fayRows[0], Ct)).Value);
        await EndAsync(cards, fayRows[0], minutesAgo: 10);
        var (hal, ian) = (await PlayerAsync("hal"), await PlayerAsync("ian"));
        var (halTable, halRows) = await world.TableOfAsync(hal, ian);
        await world.BuyAsync(halTable, halRows[0], 0, hal, 0, 40_000);
        await world.BuyAsync(halTable, halRows[1], 1, ian, 0, 40_000);
        var (quarantined, _) = await world.DealtAsync(halTable, hal, ian);
        Assert.Equal(
            CardRoundStatus.Quarantined,
            Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(quarantined, CardTableWorld.UnderReview, Ct)).Value);
        await EndAsync(cards, halRows[0], minutesAgo: 10);
        await EndAsync(cards, halRows[1], minutesAgo: 10);

        // Ended just now; ended long ago, but its last round of the table stack settled just now (kai sits on).
        var ivy = await PlayerAsync("ivy");
        await EndAsync(cards, await SittingAsync(world, ivy, 20_000), minutesAgo: 0);
        var (jon, kai) = (await PlayerAsync("jon"), await PlayerAsync("kai"));
        var (jonTable, jonRows) = await world.TableOfAsync(jon, kai);
        await world.BuyAsync(jonTable, jonRows[0], 0, jon, 0, 40_000);
        await world.BuyAsync(jonTable, jonRows[1], 1, kai, 0, 40_000);
        var (lately, _) = await world.DealtAsync(jonTable, jon, kai);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(cards.SettlementOf(lately, 5_000, 5_000, -5_000), Ct));
        await EndAsync(cards, jonRows[0], minutesAgo: 10);

        // Back at its table: nat won in a first sitting there and was cashed out; its second sitting counts its own rounds only.
        var (nat, oz) = (await PlayerAsync("nat"), await PlayerAsync("oz"));
        var (natTable, natRows) = await world.TableOfAsync(nat, oz);
        await world.BuyAsync(natTable, natRows[0], 0, nat, 0, 40_000);
        await world.BuyAsync(natTable, natRows[1], 1, oz, 0, 40_000);
        var (natWon, _) = await world.DealtAsync(natTable, nat, oz);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(cards.SettlementOf(natWon, 6_000, 6_000, -6_000), Ct));
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(natRows[0], Ct)).Value);
        var natAgain = await cards.SitAsync(natTable, 0, nat);
        await world.BuyAsync(natTable, natAgain, 0, nat, 0, 10_000);

        // Chips left in a stack whose last sitting is at a table of the hold model (R4's), and a stack nobody ever sat for.
        var kim = await PlayerAsync("kim");
        await EndAsync(cards, await SittingAsync(world, kim, 20_000), minutesAgo: 20);
        await EndAsync(cards, await cards.SitAsync(await cards.TableAsync(seats: 2), 0, kim), minutesAgo: 10);
        var lea = await PlayerAsync("lea");
        await cards.StrandAsync(lea, 7_000);

        // The hold model: a stack holding exactly its live hold, and one holding a thousand more.
        var (oli, pat) = (await PlayerAsync("oli"), await PlayerAsync("pat"));
        await cards.HeldAsync(oli, pat);
        var (pia, sue) = (await PlayerAsync("pia"), await PlayerAsync("sue"));
        await cards.HeldAsync(pia, sue);
        await cards.StrandAsync(pia, 1_000);

        // Holds of players with no stack at all — what no statement of the store leaves: a seat opens its player's stack before
        // its row is written, so these sittings are written by hand. quinn last sat at a table of the table stack, rex at one of
        // the hold model; R4 reads them from the holds alone.
        var (quinn, rex) = (await PlayerAsync("quinn"), await PlayerAsync("rex"));
        var quinnTable = await cards.TableAsync(seats: 2, stake: CardTableStackWorld.Stake, game: CardTableStackWorld.Game);
        var rexTable = await cards.TableAsync(seats: 2);
        await cards.AsOwnerAsync(
            $"""
            INSERT INTO game.card_seat (table_id, seat, player_id, seated_at, left_at)
            VALUES ({quinnTable}, 0, {quinn.Id}, now() - interval '20 minutes', now() - interval '10 minutes'),
                   ({rexTable}, 0, {rex.Id}, now() - interval '20 minutes', now() - interval '10 minutes');
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, status, stake, hold, dealt, rake_bp, rules_version, parameters)
            VALUES (3000001, {rexTable}, 1, 1, {cards.Host.Epoch}, 1, 1000, 5000, 2, 200, 1, jsonb_build_object());
            INSERT INTO game.card_round_seat (round_id, seat, player_id, actor_kind, login_id, hold)
            VALUES (3000001, 0, {quinn.Id}, 2, NULL, 5000), (3000001, 1, {rex.Id}, 2, NULL, 5000);
            """);
        Assert.Equal(0L, await cards.CountAsync($"ledger.account WHERE kind = 3 AND owner_id IN ({quinn.Id}, {rex.Id})"));

        await using var connection = await db.App.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Ct);
        var r1Before = await CheckAsync(connection, transaction, CardStackChecksBeforeLastSittingOf.R1);
        var r1 = await CheckAsync(connection, transaction, CardTablesReconciliation.CardStackStrandedSql);
        var r4Before = await CheckAsync(connection, transaction, CardStackChecksBeforeLastSittingOf.R4);
        var r4 = await CheckAsync(connection, transaction, CardTablesReconciliation.CardTableStackSql);

        // What the statements before reported, as the test knows it must be: each case reached.
        Assert.Equal("bob, cho, dan, eve, moe, tom", Who(r1Before, names));
        Assert.Contains("never ran", r1Before.Single(line => line.Subject == dan.Id).Detail, StringComparison.Ordinal);
        Assert.Contains("is applied", r1Before.Single(line => line.Subject == eve.Id).Detail, StringComparison.Ordinal);
        Assert.Equal("kim, lea, pia, rex", Who(r4Before, names));

        // Now: the same lines, word for word, and the same count on each.
        Assert.Equal(r1Before, r1);
        Assert.Equal(r4Before, r4);
    }

    /// <summary>
    /// A hundred thousand sittings came and went before sixty bots sat down with chips, and after a stack was stranded long
    /// ago: R1 and R4 read the last sitting of each stack, one probe and a few buffers each — the stranded one's too, whose
    /// sitting is the oldest of all — where the statements before, measured on the same data, read the sittings there are.
    /// </summary>
    [Fact]
    public async Task R1_and_R4_read_one_last_sitting_a_stack_however_many_sittings_came_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var bots = new List<TestPlayer>(SeatedBots);
        for (var i = 0; i < SeatedBots; i++)
        {
            bots.Add(await world.PlayerAsync());
        }

        // A stack stranded days ago: its sitting is the oldest of all. A probe that walked the sittings newest first, looking
        // for its player, would read every one of them to reach it.
        var stranded = await world.PlayerAsync();
        var (strandedTable, strandedRows) = await world.TableOfAsync(stranded);
        await world.BuyAsync(strandedTable, strandedRows[0], 0, stranded, 0, CardTableStackWorld.Least);
        await EndAsync(world.Cards, strandedRows[0], minutesAgo: 3 * 24 * 60);

        // The sittings before, at a table of the table stack, every one ended: they come first by id, as they came first.
        var before = await world.Cards.TableAsync(seats: 2, stake: CardTableStackWorld.Stake, game: CardTableStackWorld.Game);
        await world.Cards.AsOwnerAsync(
            $"""
            INSERT INTO game.card_seat (table_id, seat, player_id, seated_at, left_at)
            SELECT {before}, 0, (ARRAY[{string.Join(", ", bots.Select(bot => bot.Id))}]::bigint[])[(g % {bots.Count}) + 1],
                   now() - (g + 10) * interval '1 minute', now() - g * interval '1 minute'
              FROM generate_series(1, {EarlierSittings}) AS g
            """);
        for (var first = 0; first < bots.Count; first += 4)
        {
            TestPlayer[] four = [.. bots.Skip(first).Take(4)];
            var (table, rows) = await world.TableOfAsync(four);
            for (var seat = 0; seat < four.Length; seat++)
            {
                await world.BuyAsync(table, rows[seat], seat, four[seat], 0, CardTableStackWorld.Least);
            }
        }

        await using (var analyze = db.Admin.CreateCommand("ANALYZE game.card_seat, game.card_table, ledger.account, game.card_round, game.card_round_seat"))
        {
            await analyze.ExecuteNonQueryAsync(Ct);
        }

        foreach (var (check, then, now) in new[]
                 {
                     ("R1", CardStackChecksBeforeLastSittingOf.R1, CardTablesReconciliation.CardStackStrandedSql),
                     ("R4", CardStackChecksBeforeLastSittingOf.R4, CardTablesReconciliation.CardTableStackSql),
                 })
        {
            // The data leads the statements before as production's did: they read every sitting. Were they cheap here, this test
            // would measure nothing.
            var old = await PlanBuffers.OfAsync(db.App, then, [Most()], Ct);
            Assert.True(old > MostBuffers, $"{check} before touched {old} buffers over {EarlierSittings} sittings: the data no longer makes it read every sitting, and this test measures nothing");
            var oldRead = await PlanRows.ReadOfAsync(db.App, then, [Most()], "card_seat", Ct);
            Assert.True(oldRead >= EarlierSittings / 2, $"{check} before read {oldRead} sittings of {EarlierSittings}");

            // Now: few buffers, and one probe a stack — not one pass, however cheap, over the sittings, and not a walk down to
            // the stranded stack's sitting.
            var buffers = await PlanBuffers.OfAsync(db.App, now, [Most()], Ct);
            Assert.True(buffers < MostBuffers, $"{check} touched {buffers} buffers over {EarlierSittings} sittings and {SeatedBots} bots sitting (at most {MostBuffers})");
            var read = await PlanRows.ReadOfAsync(db.App, now, [Most()], "card_seat", Ct);
            Assert.True(read <= MostSittingsRead, $"{check} read {read} sittings with {SeatedBots} bots sitting (at most {MostSittingsRead}: one probe a stack)");
        }
    }

    /// <summary>A table of the stack game with the player at place 0, its chips bought: the sitting.</summary>
    private static async Task<long> SittingAsync(CardTableStackWorld world, TestPlayer player, long chips)
    {
        var (table, rows) = await world.TableOfAsync(player);
        await world.BuyAsync(table, rows[0], 0, player, 0, chips);
        return rows[0];
    }

    /// <summary>A sitting that ended some minutes ago — by a hand when it is still open, without its cash-out.</summary>
    private static Task EndAsync(CardTableWorld cards, long sitting, int minutesAgo) =>
        cards.AsOwnerAsync(
            $"UPDATE game.card_seat SET seated_at = least(seated_at, now() - interval '{minutesAgo + 5} minutes'), left_at = now() - interval '{minutesAgo} minutes' WHERE id = {sitting}");

    /// <summary>A check's lines, as the reconciler reads them: subject, detail, and the count on each.</summary>
    private static async Task<List<(long Subject, string Detail, long Count)>> CheckAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(Most());
        var lines = new List<(long Subject, string Detail, long Count)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return lines;
    }

    // $1: the most lines a check lists, as the reconciler binds it.
    private static NpgsqlParameter Most() => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = LedgerReconciler.MaxListedPerCheck };

    private static string Who(List<(long Subject, string Detail, long Count)> lines, Dictionary<long, string> names) =>
        string.Join(", ", lines.Select(line => names.GetValueOrDefault(line.Subject, line.Subject.ToString(System.Globalization.CultureInfo.InvariantCulture))).Order(StringComparer.Ordinal));
}
