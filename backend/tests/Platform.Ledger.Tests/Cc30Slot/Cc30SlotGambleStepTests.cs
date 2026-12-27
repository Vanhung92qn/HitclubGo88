using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// V1055, the family's gamble (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md §5): a gamble round (<c>gg</c>, command 6) is a
/// session of its OWN — one step, version 1, finished the moment it is answered — so a version-1 step is now the paid spin or a
/// gamble round, and the gamble round is the one version-1 step that feeds no pool, pops nothing and is topped up by nobody.
/// <para>
/// 🔴 The pool check (<c>Cc30SlotPoolMovedByItsTier</c>) used to read the share off <c>version = 1</c>: a gamble round would
/// then be told it owed its bet's share to the pool and had put nothing in. It reads the COMMAND now, and this test is what
/// holds it there.
/// </para>
/// </summary>
public sealed class Cc30SlotGambleStepTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    /// <summary>What a gamble round of the Witcher's dearest bet stakes.</summary>
    private const long Stake = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ReconciliationCheck[] Family =
    [
        ReconciliationCheck.Cc30SlotStepMovedAsItSays, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps,
        ReconciliationCheck.Cc30SlotStepsLeadToTheSession, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions,
        ReconciliationCheck.Cc30SlotPoolHoldsItsSeed, ReconciliationCheck.Cc30SlotPoolMovedByItsTier,
    ];

    /// <summary>
    /// A lost gamble round — the stake out of the wallet, nothing back, nothing to any pool — reconciles under every check of
    /// the family. Its transaction is the step's own, in the session's name, and no pool moved a coin.
    /// </summary>
    [Fact]
    public async Task A_lost_gamble_round_reconciles_and_owes_no_pool_a_share()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var session = await GambleAsync(db, player, Stake);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));

        // 🔴 The check is reading this session at all: told that the round owes what a paid spin owes, it says so. This is the
        // mutation the fix is held by — before it, the live query said exactly this.
        var pool = await db.ScalarAsync<long>(string.Create(
            CultureInfo.InvariantCulture,
            $"SELECT id FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid} AND bet_level = {WitcherGame.PoolLevel} AND tier = {(short)JackpotTier.Grand}"));
        Assert.True(await db.ScalarAsync<int>($"SELECT contribution_bp FROM game.cc30_slot_pool WHERE id = {pool}") > 0);
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET command = {(short)PlayCommand.NormalSpin} WHERE session_id = {session}");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Contains(
            broken.Violations,
            v => v.Check == ReconciliationCheck.Cc30SlotPoolMovedByItsTier && v.Subject == session);
    }

    /// <summary>What the database refuses whatever the code does (V1055).</summary>
    [Fact]
    public async Task A_gamble_round_that_is_not_one_step_that_feeds_nothing_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        var session = await SessionAsync(db, player, Stake);

        // It feeds no pool, pops nothing and the house tops nothing up on it.
        await RefusedAsync(db, StepSql(session, player, contribution: 1), "ck_cc30_slot_step_paid_spin");
        await RefusedAsync(db, StepSql(session, player, tier: (short)JackpotTier.Grand, jackpotWon: 1), "ck_cc30_slot_step_gamble");
        await RefusedAsync(db, StepSql(session, player, topUp: 1), "ck_cc30_slot_step_gamble");

        // And it is the session's first and only step: version 1 is never a later command...
        await RefusedAsync(db, StepSql(session, player, command: (short)PlayCommand.FreeSpin), "ck_cc30_slot_step_command");

        // ...and a later step is never a gamble round. A version its session is not at never reaches the CHECK at all
        // (trg_cc30_slot_step_assert turns it away first, V280), so this is asked of a session that HAS stepped on.
        var stepped = await SessionAsync(db, player, Stake, open: true);
        await ExecuteAsync(db, $"UPDATE game.cc30_slot_session SET version = 2, next_command = 3 WHERE id = {stepped}");
        await RefusedAsync(db, StepSql(stepped, player, version: 2), "ck_cc30_slot_step_command");

        // The one the family means goes in.
        await using var write = db.App.CreateCommand(StepSql(session, player));
        Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>A session of one lost gamble round, with the ledger transaction of its one step.</summary>
    private static async Task<long> GambleAsync(TestDatabase db, TestPlayer player, long stake)
    {
        var session = await SessionAsync(db, player, stake);
        await using (var step = db.App.CreateCommand(StepSql(session, player)))
        {
            Assert.Equal(1, await step.ExecuteNonQueryAsync(Ct));
        }

        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var posted = await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"cc30slot:{session}:1")),
                TransactionKind.Transfer,
                [new Posting(player.Main, -stake), new Posting(house, stake)],
                new LedgerReference(LedgerReferenceKind.Cc30SlotSession, session)),
            Ct);
        Assert.Equal(PostingStatus.Applied, posted.Status);
        return session;
    }

    /// <summary>
    /// The session row a gamble round opens: finished at once, paying nothing, playing for the version's own pool. With
    /// <paramref name="open"/> it is instead a session still playing, which is what a step past version 1 needs.
    /// </summary>
    private static async Task<long> SessionAsync(TestDatabase db, TestPlayer player, long stake, bool open = false)
    {
        await using var command = db.App.CreateCommand(string.Create(
            CultureInfo.InvariantCulture,
            $$"""
              INSERT INTO game.cc30_slot_session
                  (id, public_id, game_id, player_id, login_id, bet_level, extra_level, coin, total_bet, pool_level,
                   version, status, next_command, state, won, outcome_from, business_day, finished_at)
              VALUES (nextval('game.cc30_slot_session_id_seq'), gen_random_uuid(), {{WitcherGame.Gid}}, {{player.Id}},
                      {{player.LoginId}}, 5, 1, 5000, {{stake}}, {{WitcherGame.PoolLevel}}, 1,
                      {{(open ? "1, 3" : "2, NULL")}},
                      '{"gamble": true}'::jsonb, 0, 1, DATE '2026-12-27', {{(open ? "NULL" : "clock_timestamp()")}})
              RETURNING id
              """));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static string StepSql(
        long session,
        TestPlayer player,
        int version = 1,
        short command = (short)PlayCommand.GambleSpin,
        long contribution = 0,
        short? tier = null,
        long jackpotWon = 0,
        long topUp = 0) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""
              INSERT INTO game.cc30_slot_step
                  (session_id, version, player_id, command_id, command, argument, shown, contribution, won, jackpot_tier, jackpot_won, top_up)
              VALUES ({{session}}, {{version}}, {{player.Id}}, '{{Guid.NewGuid():D}}', {{command}}, 0, '{}'::jsonb,
                      {{contribution}}, 0, {{(tier is null ? "NULL" : tier.Value.ToString(CultureInfo.InvariantCulture))}},
                      {{jackpotWon}}, {{topUp}})
              """);

    private static async Task RefusedAsync(TestDatabase db, string sql, string constraint)
    {
        await using var command = db.App.CreateCommand(sql);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal(constraint, refused.ConstraintName);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    /// <summary>A write no role of the game may make, as the owner with the triggers off: what a broken row looks like.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
