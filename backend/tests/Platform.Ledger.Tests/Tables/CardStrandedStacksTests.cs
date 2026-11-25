using System.Collections.Immutable;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// The statements that name the table stacks nobody uses (docs/THIET-KE-VI-BAN.md §5), with B2's round asked last, after the
/// cheap conditions and their <c>OFFSET 0</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12, item 3), on real PostgreSQL, through
/// the runtime role: they name exactly the sittings the statements before named — by page and by count, in every scope —
/// and they no longer ask B2's round of a stack whose player still sits at a table.
/// </summary>
public sealed class CardStrandedStacksTests(PostgresFixture fixture)
{
    /// <summary>Bots sitting with chips between two rounds: none of their stacks is stranded.</summary>
    private const int SeatedBots = 60;

    /// <summary>Seats each of them was dealt: production's bots with chips had been dealt 946 to 1,296 each (2026-11-25).</summary>
    private const int DealtABot = 1_000;

    /// <summary>
    /// Escrows of rounds settled long ago, at 0, as 95 % of production's accounts are: the statistics then expect almost no
    /// stack above 0 — 8 where there were 172 (2026-11-25) — and the planner, so told, asked B2's round first.
    /// </summary>
    private const int SettledEscrows = 40_000;

    /// <summary>
    /// The statements touch about 1,100 here; the statements before touched about 35,500 here, and 153,492 for one count on
    /// production (2026-11-25).
    /// </summary>
    private const long MostBuffers = 5_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each condition of the predicate a stack can fail on a player of its own (its asset is 1 always: ck_account_asset), every
    /// one of them named, or not, as the statements before named it: by page and by count, in every scope — every slot, a
    /// slot's earlier epochs (asked as the sweep asks, and past its epoch), a slot's own first epoch, another slot — each
    /// against the text the store sent before, word for word (<see cref="StrandedStacksBeforeOffsetZero"/>), and against the
    /// sittings the test knows it left stranded. A player made first sits last, so that no order but the page's own puts the
    /// sittings in order.
    /// </summary>
    [Fact]
    public async Task The_page_and_the_count_name_exactly_the_stacks_they_named_before_the_round_was_asked_last()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var cards = world.Cards;
        var one = cards.Host;
        var names = new Dictionary<long, string>();
        async Task<TestPlayer> PlayerAsync(string name)
        {
            var player = await world.PlayerAsync();
            names.Add(player.Id, name);
            return player;
        }

        // Made first, and stranded last: its stack comes first by account, its sitting last by sitting.
        var rex = await PlayerAsync("rex");

        // Stranded: a sitting a hand ended without its cash-out.
        var ann = await PlayerAsync("ann");
        var annSitting = await SittingAsync(world, ann, 50_000);
        await EndByHandAsync(world, annSitting);

        // Seated: its last sitting is open, and the stack is that sitting's.
        var bob = await PlayerAsync("bob");
        await SittingAsync(world, bob, 30_000);

        // Held by a round still playing: cho's sitting ended while the round holds her chips — alone (InRound); dan sits on.
        var (cho, dan) = (await PlayerAsync("cho"), await PlayerAsync("dan"));
        var (choTable, choRows) = await world.TableOfAsync(cho, dan);
        await world.BuyAsync(choTable, choRows[0], 0, cho, 0, 40_000);
        await world.BuyAsync(choTable, choRows[1], 1, dan, 0, 40_000);
        await world.DealtAsync(choTable, cho, dan);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(choRows[0], Ct)).Value);

        // Held by a quarantined round: its quarantine ended both sittings.
        var (eve, fay) = (await PlayerAsync("eve"), await PlayerAsync("fay"));
        var (eveTable, eveRows) = await world.TableOfAsync(eve, fay);
        await world.BuyAsync(eveTable, eveRows[0], 0, eve, 0, 40_000);
        await world.BuyAsync(eveTable, eveRows[1], 1, fay, 0, 40_000);
        var (quarantined, _) = await world.DealtAsync(eveTable, eve, fay);
        Assert.Equal(
            CardRoundStatus.Quarantined,
            Assert.IsType<StoreAnswer<CardRoundStatus>.Done>(await world.Store.QuarantineAsync(quarantined, CardTableWorld.UnderReview, Ct)).Value);

        // Their round settled — a round that has ended holds nothing: gil's sitting ended by a hand; hal sits on.
        var (gil, hal) = (await PlayerAsync("gil"), await PlayerAsync("hal"));
        var (gilTable, gilRows) = await world.TableOfAsync(gil, hal);
        await world.BuyAsync(gilTable, gilRows[0], 0, gil, 0, 40_000);
        await world.BuyAsync(gilTable, gilRows[1], 1, hal, 0, 40_000);
        var (settled, _) = await world.DealtAsync(gilTable, gil, hal);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(cards.SettlementOf(settled, 10_000, 10_000, -10_000), Ct));
        await EndByHandAsync(world, gilRows[0]);

        // Their round voided, and both sittings ended by a hand.
        var (ivo, jan) = (await PlayerAsync("ivo"), await PlayerAsync("jan"));
        var (ivoTable, ivoRows) = await world.TableOfAsync(ivo, jan);
        await world.BuyAsync(ivoTable, ivoRows[0], 0, ivo, 0, 40_000);
        await world.BuyAsync(ivoTable, ivoRows[1], 1, jan, 0, 40_000);
        var (voided, _) = await world.DealtAsync(ivoTable, ivo, jan);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        await EndByHandAsync(world, ivoRows[0]);
        await EndByHandAsync(world, ivoRows[1]);

        // Its sitting's cash-out applied, then the stack credited by something else than a round (R1): a person's.
        var kim = await PlayerAsync("kim");
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(await SittingAsync(world, kim, 25_000), Ct)).Value);
        await cards.StrandAsync(kim, 7_000);

        // A stack at 0 — drained by hand — under a sitting a hand ended.
        var mia = await PlayerAsync("mia");
        var miaSitting = await SittingAsync(world, mia, 10_000);
        await cards.StrandAsync(mia, -10_000);
        await EndByHandAsync(world, miaSitting);

        // Its last sitting at a table of the hold model.
        var nat = await PlayerAsync("nat");
        await EndByHandAsync(world, await SittingAsync(world, nat, 20_000));
        await EndByHandAsync(world, await cards.SitAsync(await cards.TableAsync(seats: 2), 0, nat));

        // An open seat older than its last sitting — what no statement of the store leaves.
        var oli = await PlayerAsync("oli");
        var oliFirst = await SittingAsync(world, oli, 15_000);
        await EndByHandAsync(world, oliFirst);
        var (_, oliLast) = await world.TableOfAsync(oli);
        await EndByHandAsync(world, oliLast[0]);
        await cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = NULL WHERE id = {oliFirst}");

        var rexSitting = await SittingAsync(world, rex, 11_000);
        await EndByHandAsync(world, rexSitting);

        // Stranded at a table of slot 2, whose next start ends the epoch of that table.
        var two = await cards.ClaimAsync(slot: 2);
        cards.HostIs(two);
        var pia = await PlayerAsync("pia");
        var piaSitting = await SittingAsync(world, pia, 20_000);
        await EndByHandAsync(world, piaSitting);
        var twoAgain = await cards.ClaimAsync(slot: 2);

        // Slot 1 starts again: quinn is stranded at a table of its new epoch.
        var next = await cards.ClaimAsync();
        cards.HostIs(next);
        var quinn = await PlayerAsync("quinn");
        var quinnSitting = await SittingAsync(world, quinn, 12_000);
        await EndByHandAsync(world, quinnSitting);

        var earlier = ImmutableArray.Create((annSitting, ann.Id), (gilRows[0], gil.Id), (ivoRows[0], ivo.Id), (ivoRows[1], jan.Id), (rexSitting, rex.Id));
        var scopes = new (string Name, short? Slot, long? Epoch, ImmutableArray<(long Sitting, long Player)> Named)[]
        {
            ("every slot", null, null, [.. earlier, (piaSitting, pia.Id), (quinnSitting, quinn.Id)]),
            ("slot 1 before its new epoch", 1, next.Epoch, earlier),
            ("slot 1 asked past its epoch", 1, next.Epoch + 5, earlier),
            ("slot 1 before its first epoch", 1, one.Epoch, []),
            ("slot 2 before its new epoch", 2, twoAgain.Epoch, [(piaSitting, pia.Id)]),
        };
        foreach (var (name, slot, epoch, named) in scopes)
        {
            var expected = named.Sort();
            var before = await PageAsync(db, StrandedStacksBeforeOffsetZero.PageSql, slot, epoch, after: 0);
            Assert.Equal(Show(name, expected, names), Show(name, before, names));
            Assert.Equal(Show(name, before, names), Show(name, await PageAsync(db, CardTableStore.StrandedPageSql, slot, epoch, after: 0), names));

            var after = expected.IsEmpty ? 0 : expected[0].Sitting;
            Assert.Equal(
                Show(name, await PageAsync(db, StrandedStacksBeforeOffsetZero.PageSql, slot, epoch, after), names),
                Show(name, await PageAsync(db, CardTableStore.StrandedPageSql, slot, epoch, after), names));

            long[] handed = expected.IsEmpty ? [long.MaxValue] : [expected[0].Sitting, long.MaxValue];
            var counts = (
                All: await CountAsync(db, StrandedStacksBeforeOffsetZero.CountSql, slot, epoch, []),
                Handed: await CountAsync(db, StrandedStacksBeforeOffsetZero.CountSql, slot, epoch, handed));
            Assert.Equal((name, (long)expected.Length, expected.IsEmpty ? 0L : expected.Length - 1L), (name, counts.All, counts.Handed));
            Assert.Equal(
                (name, counts.All, counts.Handed),
                (name, await CountAsync(db, CardTableStore.StrandedCountSql, slot, epoch, []), await CountAsync(db, CardTableStore.StrandedCountSql, slot, epoch, handed)));
        }
    }

    /// <summary>
    /// Bots sitting with chips between two rounds, each dealt as many seats as production's, and one stranded stack among
    /// them: the statements touch a few buffers a bot — asking B2's round of the one stack every other condition leaves, and
    /// of no bot — where the statements before, measured on the same data, touch thousands: B2's round asked first, of every
    /// bot. Both scopes the store asks in: every slot (the cash-out of stacks nobody uses) and a slot's earlier epochs (its
    /// sweep).
    /// </summary>
    [Fact]
    public async Task The_stranded_stack_is_named_without_asking_a_round_of_any_bot_that_still_sits_with_chips()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableStackWorld.CreateAsync(db);
        var bots = new List<TestPlayer>(SeatedBots);
        for (var table = 0; table < SeatedBots / 4; table++)
        {
            TestPlayer[] four = [await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync()];
            var (id, rows) = await world.TableOfAsync(four);
            for (var seat = 0; seat < four.Length; seat++)
            {
                await world.BuyAsync(id, rows[seat], seat, four[seat], 0, CardTableStackWorld.Least);
            }

            bots.AddRange(four);
        }

        var person = await world.PlayerAsync();
        var sitting = await SittingAsync(world, person, 20_000);
        await EndByHandAsync(world, sitting);
        await SeedHistoryAsync(world, bots);
        await using (var analyze = db.Admin.CreateCommand("ANALYZE ledger.account, ledger.transaction, game.card_seat, game.card_table, game.card_round, game.card_round_seat"))
        {
            await analyze.ExecuteNonQueryAsync(Ct);
        }

        var next = await world.Cards.ClaimAsync();
        foreach (var (slot, epoch) in new (short?, long?)[] { (null, null), (1, next.Epoch) })
        {
            var page = await PlanBuffers.OfAsync(db.App, CardTableStore.StrandedPageSql, Scope(slot, epoch, After(0)), Ct);
            var count = await PlanBuffers.OfAsync(db.App, CardTableStore.StrandedCountSql, Scope(slot, epoch, Handed()), Ct);
            Assert.True(
                page < MostBuffers && count < MostBuffers,
                $"slot {slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "every"}: the page touched {page} buffers and the count {count} with {SeatedBots} bots sitting with chips (at most {MostBuffers})");

            // The data leads the planner as production's did: the statements before ask B2's round of every bot first. Were they
            // cheap here, this test would measure nothing, and losing the OFFSET 0 would go unnoticed.
            var pageBefore = await PlanBuffers.OfAsync(db.App, StrandedStacksBeforeOffsetZero.PageSql, Scope(slot, epoch, After(0)), Ct);
            var countBefore = await PlanBuffers.OfAsync(db.App, StrandedStacksBeforeOffsetZero.CountSql, Scope(slot, epoch, Handed()), Ct);
            Assert.True(
                pageBefore > MostBuffers && countBefore > MostBuffers,
                $"slot {slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "every"}: the statements before touched {pageBefore} and {countBefore} buffers — the data no longer leads the planner to ask B2's round first, and this test measures nothing");

            // What was measured asked B2's round, of the one stack left to ask it of: it named that stack, and only it.
            Assert.Equal([(sitting, person.Id)], await PageAsync(db, CardTableStore.StrandedPageSql, slot, epoch, after: 0));
            Assert.Equal(1L, await CountAsync(db, CardTableStore.StrandedCountSql, slot, epoch, []));
        }
    }

    /// <summary>A table of the stack game with the player at place 0, its chips bought: the sitting.</summary>
    private static async Task<long> SittingAsync(CardTableStackWorld world, TestPlayer player, long chips)
    {
        var (table, rows) = await world.TableOfAsync(player);
        await world.BuyAsync(table, rows[0], 0, player, 0, chips);
        return rows[0];
    }

    /// <summary>A sitting ended by a hand that did not cash it out — what no statement of the store leaves, and a fault may.</summary>
    private static Task EndByHandAsync(CardTableStackWorld world, long sitting) =>
        world.Cards.AsOwnerAsync($"UPDATE game.card_seat SET left_at = now() WHERE id = {sitting}");

    /// <summary>
    /// What the bots were dealt — every round settled long ago, two bots a round, <see cref="DealtABot"/> seats a bot — and
    /// the escrows of production's settled rounds, as the owner writes them with the triggers off.
    /// </summary>
    private static Task SeedHistoryAsync(CardTableStackWorld world, List<TestPlayer> bots)
    {
        var rounds = bots.Count * DealtABot / 2;
        return world.Cards.AsOwnerAsync(
            $"""
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, status, stake, hold, dealt, rake_bp, rules_version,
                                         parameters, held_at, ended_at, collected, rake, record_format, record)
            SELECT 2000000 + g, 1, 1, 1, 1, 2, 1000, 1000, 2, 0, 1, jsonb_build_object(),
                   clock_timestamp() - interval '1 day', clock_timestamp() - interval '1 day', 0, 0, 1, '\x00'::bytea
              FROM generate_series(1, {rounds}) AS g;
            INSERT INTO game.card_round_seat (round_id, seat, player_id, actor_kind, login_id, hold, net, rake, balance_after, turns, machine_turns)
            SELECT 2000000 + g, s.seat, (ARRAY[{string.Join(", ", bots.Select(bot => bot.Id))}]::bigint[])[((2 * g + s.seat) % {bots.Count}) + 1],
                   2, NULL, 1000, 0, 0, 1000, 1, 0
              FROM generate_series(1, {rounds}) AS g
             CROSS JOIN (VALUES (0::smallint), (1::smallint)) AS s (seat);
            INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset, balance)
            SELECT 20, false, false, 900000000 + g, 1, 0 FROM generate_series(1, {SettledEscrows}) AS g;
            """);
    }

    private static async Task<ImmutableArray<(long Sitting, long Player)>> PageAsync(TestDatabase db, string sql, short? slot, long? epoch, long after)
    {
        await using var command = db.App.CreateCommand(sql);
        foreach (var parameter in Scope(slot, epoch, After(after)))
        {
            command.Parameters.Add(parameter);
        }

        var page = ImmutableArray.CreateBuilder<(long Sitting, long Player)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            page.Add((reader.GetInt64(0), reader.GetInt64(1)));
        }

        return page.ToImmutable();
    }

    private static async Task<long> CountAsync(TestDatabase db, string sql, short? slot, long? epoch, long[] handed)
    {
        await using var command = db.App.CreateCommand(sql);
        foreach (var parameter in Scope(slot, epoch, Handed(handed)))
        {
            command.Parameters.Add(parameter);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    // $1 slot · $2 epoch — as the store binds them (AddStrandedScope) — · $3 the page's or the count's own.
    private static NpgsqlParameter[] Scope(short? slot, long? epoch, NpgsqlParameter third) =>
    [
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = slot is { } s ? s : DBNull.Value },
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = epoch is { } e ? e : DBNull.Value },
        third,
    ];

    private static NpgsqlParameter After(long sitting) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sitting };

    private static NpgsqlParameter Handed(params long[] sittings) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = sittings };

    /// <summary>A page as a line a failure can be read by: the scope, then each named player and its sitting.</summary>
    private static string Show(string scope, ImmutableArray<(long Sitting, long Player)> page, Dictionary<long, string> names) =>
        $"{scope}: {string.Join(", ", page.Select(row => $"{names.GetValueOrDefault(row.Player, row.Player.ToString(System.Globalization.CultureInfo.InvariantCulture))}@{row.Sitting}"))}";
}
