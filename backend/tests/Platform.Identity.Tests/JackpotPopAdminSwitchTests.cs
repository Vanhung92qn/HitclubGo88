using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's "nổ hũ" (JackpotPopAdmin) asks a pop only of a game whose jackpot runs — its switch
/// (Jackpot:Games:&lt;gid&gt;:Enabled, read by JackpotSwitch as the game's host reads it) on and sign-up closed — for every game it
/// pops: Bầu Cua 2012 and Bầu Cua Mini 4012 (V910: on gate 0 alone, its shares by each player's whole stake), Tứ Linh 14 (its Hoàng Kim
/// Long room), Aviator Classic 2506, Tài Xỉu 100 (its virtual jackpot, V577: on a side,
/// 1 Tài), Bát Môn 601 (V752: on a gate 0..7), Tam Hoa 602 (V792: on a gate 1..3), Cò Quay Nga 611 (V932: on a chamber 1..6),
/// Xóc Đĩa 2009 (V803: its Phoenix room 9, on gate 7, "the bowl's gate"), Live Tài Xỉu 2305 (V811: on a side, 1..2) and Live Xóc Đĩa 2306
/// (V811: on a gate, 1..7). A gid of no game it pops is refused before all of that.
/// Each with a round taking bets, on real PostgreSQL as backoffice_app: switched off (no key, or false) the ask is refused before the
/// game's ask function — Disabled, audited, no jackpot_pop row although its round would take one —, switched on it is asked. And
/// every game production's compose switches on is still asked, Tài Xỉu's written off.
/// </summary>
public sealed partial class JackpotPopAdminSwitchTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The games the panel pops through JackpotPopAdmin: gid, the room (Tứ Linh's and 2009's jackpot rooms alone), a gate it pops on.</summary>
    private static readonly (short GameId, int? Room, int Gate)[] Popped =
    [
        (2012, null, 0),
        (4012, null, 0),
        (14, 0, 0),
        (2506, null, 0),
        (100, null, 1),
        (601, null, 3),
        (602, null, 3),
        (610, null, 5),
        (611, null, 3),
        (2009, 9, 7),
        (2305, null, 1),
        (2306, null, 7),
    ];

    /// <summary>The one game of <see cref="Popped"/> production's compose writes OFF: Tài Xỉu, whose Sunwin client shows no pool.</summary>
    private const short WrittenOff = 100;

    /// <summary>
    /// The games of <see cref="Popped"/> production's compose writes no switch for — off, as their hosts read it: Tam Hoa (602), whose jackpot
    /// waits for the owner; Tứ Linh (14), whose host is gone and whose room ask stays until step 4 of docs/KE-HOACH-DON-SUNWIN.md drops it;
    /// Bát Môn (601), Hắc Hồng (610), Cò Quay Nga (611), Xóc Đĩa 2009, Bầu Cua 2012, Bầu Cua Mini 4012, Aviator Classic 2506 and the Live tables
    /// 2305 and 2306, whose switches the portals' own file writes (deploy/compose.portal.yml, held by DeployConsistencyTests).
    /// </summary>
    private static readonly short[] NotWritten = [14, 2012, 2506, 601, 602, 610, 611, 2009, 2305, 2306, 4012];

    /// <summary>
    /// The pools of games this repository no longer has — Bầu Cua 16 and 12, Roulette 3D 427, Sun Rồng 501, Aviator Sun Phụng 506, Rồng
    /// Hổ 507, Kỳ Lân 508, and Keno 415's two jackpots, JP6 and JP8 (V243_keno_jackpot.sql:24-26) —, which no page pops: their rows stay in
    /// the database until its cleanup step drops them (docs/KE-HOACH-DON-SUNWIN.md, step 4), and then leave this list.
    /// </summary>
    private static readonly short[] RetiredPools = [12, 16, 427, 501, 506, 507, 508, 4156, 4158];

    /// <summary>
    /// The pools of games whose admin page is not written yet, popped meanwhile by the worker's <c>jackpot-pop</c> alone: none today. A page
    /// that pops one takes it off this list and adds it to <see cref="Popped"/>: the test below fails until then.
    /// </summary>
    private static readonly short[] WaitingForTheirPage = [];

    public static TheoryData<short, int?, int> Games
    {
        get
        {
            var data = new TheoryData<short, int?, int>();
            foreach (var (gameId, room, gate) in Popped)
            {
                data.Add(gameId, room, gate);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Games))]
    public async Task A_game_whose_switch_is_off_is_refused_before_its_ask_and_asked_once_it_is_on(short gameId, int? room, int gate)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, gameId);

        // Off: no key at all, then the key written false. Sign-up closed both times: only the switch says no.
        foreach (var off in new[] { (string?)null, "false" })
        {
            var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false"), ($"Jackpot:Games:{gameId}:Enabled", off)));
            Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Disabled), await pops.AskAsync(gameId, gate, room, actor, "smokeadmin", null, Ip, Ct));
        }

        Assert.Equal(2, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:{gameId}' AND detail->>'reason' = 'jackpot_off'"));
        Assert.Equal(0, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action IN ('jackpot.pop.asked', 'jackpot.pop.not_asked') AND target = 'game:{gameId}'"));
        Assert.Equal(0, await CountAsync(db, $"SELECT count(*) FROM game.jackpot_pop WHERE game_id = {gameId}"));

        // On: the same round takes the ask.
        var on = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false"), ($"Jackpot:Games:{gameId}:Enabled", "true")));
        Assert.Equal(JackpotPopAskResult.Asked, (await on.AskAsync(gameId, gate, room, actor, "smokeadmin", "switch on", Ip, Ct)).Result);
        Assert.Equal(1, await CountAsync(db, $"SELECT count(*) FROM game.jackpot_pop WHERE game_id = {gameId} AND status = 1 AND gate = {gate} AND note = 'switch on'"));
        Assert.Equal(1, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.asked' AND target = 'game:{gameId}'"));
    }

    /// <summary>A game it pops with no switch written — Tài Xỉu's 100, as a host without its key reads it — is refused by the switch.</summary>
    [Fact]
    public async Task A_game_without_a_switch_written_is_refused_by_the_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, 100);
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false")));

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Disabled), await pops.AskAsync(100, 1, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:100' AND detail->>'reason' = 'jackpot_off'"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM audit.event WHERE action IN ('jackpot.pop.asked', 'jackpot.pop.not_asked') AND target = 'game:100'"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>
    /// A gid this panel does not pop — no game has it (999), or a game this repository no longer has (Xóc Đĩa Classic 9, Aviator Sun
    /// Phụng 506); a game with no pool, its round taking bets (Bầu Cua Bonus 3012); a game asked the other way, with a room or without one (14 and 2009 without their room, 2012, 2506 and 2305 with one), its round
    /// taking bets — is refused first, whatever its switch says (on here), sign-up closed: its audit row alone, no ask function reached,
    /// no jackpot_pop row. It used to reach Bầu Cua's ask, the default one.
    /// </summary>
    [Theory]
    [InlineData((short)999, null)]
    [InlineData((short)3012, null)]
    [InlineData((short)9, null)]
    [InlineData((short)506, null)]
    [InlineData((short)14, null)]
    [InlineData((short)2012, 0)]
    [InlineData((short)2506, 0)]
    [InlineData((short)2305, 0)]
    [InlineData((short)2009, null)]
    public async Task A_gid_this_panel_does_not_pop_is_refused_first_whatever_its_switch_with_its_audit_alone(short gameId, int? room)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        if (gameId is not (999 or 9 or 506))
        {
            await OpenRoundAsync(db, gameId);
        }

        Assert.False(JackpotPopAdmin.Pops(gameId, room is not null));
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false"), ($"Jackpot:Games:{gameId}:Enabled", "true")));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.UnknownGame), await pops.AskAsync(gameId, 0, room, actor, "smokeadmin", "unknown", Ip, Ct));

        Assert.Equal(1, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:{gameId}' AND detail->>'reason' = 'unknown_game'"));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM audit.event"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>
    /// An audit row that cannot be written fails the call — for a gid refused as much as for an ask — and nothing is asked: the refusal
    /// is never answered without its row (a brake fails closed, CLAUDE.md rule 16), and the ask's row is in the ask's transaction.
    /// </summary>
    [Fact]
    public async Task An_audit_that_cannot_be_written_fails_the_call_and_nothing_is_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, 2506);
        await using (var broken = db.Admin.CreateCommand(
            """
            CREATE FUNCTION audit.test_refuse_event() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'the audit is down' USING ERRCODE = 'XX001';
            END
            $$;
            CREATE TRIGGER trg_test_refuse_event BEFORE INSERT ON audit.event FOR EACH ROW EXECUTE FUNCTION audit.test_refuse_event();
            """))
        {
            await broken.ExecuteNonQueryAsync(Ct);
        }

        var pops = new JackpotPopAdmin(
            backoffice, Settings(("Identity:RegistrationOpen", "false"), ("Jackpot:Games:999:Enabled", "true"), ("Jackpot:Games:2506:Enabled", "true")));
        foreach (var gameId in new short[] { 999, 2506 })
        {
            var failed = await Assert.ThrowsAsync<PostgresException>(() => pops.AskAsync(gameId, 0, null, actor, "smokeadmin", null, Ip, Ct));
            Assert.Equal("XX001", failed.SqlState);
        }

        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// Bầu Cua's versions with a jackpot, pinned: a new one is added to <see cref="JackpotPopAdmin.BauCuaGameIds"/> on purpose. Every
    /// pool of the migrated database is popped by this panel, is a retired game's or waits for its page, and every Bầu Cua version it
    /// pops has one; Bầu Cua Bonus (3012) has none, and is not popped.
    /// </summary>
    [Fact]
    public async Task Bau_Cua_versions_with_a_jackpot_are_pinned_and_every_pool_is_popped_somewhere()
    {
        Assert.Equal(new short[] { 2012, 4012 }, JackpotPopAdmin.BauCuaGameIds.Order());

        await using var db = await fixture.CreateDatabaseAsync();
        var pools = new List<short>();
        await using (var read = db.Admin.CreateCommand("SELECT game_id FROM game.jackpot_pool ORDER BY game_id"))
        await using (var reader = await read.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                pools.Add(reader.GetInt16(0));
            }
        }

        // The read saw the pools: those of the games named here among them.
        Assert.Subset(pools.ToHashSet(), new HashSet<short> { 14, 100, 427, 507, 601, 602, 610, 2009, 2012, 2305, 2306, 2506, 4012 });
        short[] unpopped = [.. RetiredPools, .. WaitingForTheirPage];
        Assert.Subset(pools.ToHashSet(), unpopped.ToHashSet());
        foreach (var gameId in pools)
        {
            Assert.True(
                JackpotPopAdmin.Pops(gameId, room: false) || JackpotPopAdmin.Pops(gameId, room: true) || unpopped.Contains(gameId),
                $"game.jackpot_pool has game {gameId}, which no admin page pops.");
        }

        Assert.All(unpopped, gameId => Assert.False(JackpotPopAdmin.Pops(gameId, room: false) || JackpotPopAdmin.Pops(gameId, room: true)));

        Assert.All(JackpotPopAdmin.BauCuaGameIds, gameId => Assert.Contains(gameId, pools));
        Assert.DoesNotContain((short)3012, pools);
        Assert.False(JackpotPopAdmin.Pops(3012, room: false));
    }

    /// <summary>
    /// Xóc Đĩa 2009's ask (V803), its switch on: another room, or a gate other than 7 ("the bowl's gate"), is refused by its function with
    /// its reason and nothing written; gate 7 of the Phoenix room is asked on 7; asked again, the ask standing is told; a round that takes
    /// bets for less than a second more is closed to it.
    /// </summary>
    [Fact]
    public async Task Xoc_Dia_2009_is_asked_only_of_its_Phoenix_room_on_the_bowl_s_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, 2009);
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false"), ("Jackpot:Games:2009:Enabled", "true")));

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "room"), await pops.AskAsync(2009, 7, 6, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "gate"), await pops.AskAsync(2009, 6, 9, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop"));

        var asked = await pops.AskAsync(2009, 7, 9, actor, "smokeadmin", "phoenix", Ip, Ct);
        Assert.Equal((JackpotPopAskResult.Asked, (long?)7), (asked.Result, asked.Gn));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop WHERE game_id = 2009 AND gn = 7 AND gate = 7 AND status = 1 AND origin = 1 AND note = 'phoenix'"));
        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "standing", 7), await pops.AskAsync(2009, 7, 9, actor, "smokeadmin", null, Ip, Ct));

        // The ask set aside, and the round's betting moved to end in half a second (as the owner, triggers off).
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var late = new NpgsqlCommand(
                "SET LOCAL session_replication_role = replica; "
                + "UPDATE game.jackpot_pop SET status = 3, decided_at = now(), reason = 'the tests' WHERE game_id = 2009; "
                + "UPDATE game.xocdia_round SET closes_at = now() + interval '0.5 seconds' WHERE game_id = 2009",
                connection,
                transaction))
            {
                await late.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.NotAsked, "closed"), await pops.AskAsync(2009, 7, 9, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(5, await CountAsync(db, "SELECT count(*) FROM audit.event WHERE target = 'game:2009' AND action IN ('jackpot.pop.asked', 'jackpot.pop.not_asked')"));
    }

    /// <summary>Sign-up open says no first, with its own reason, whatever the switch says.</summary>
    [Fact]
    public async Task Sign_up_open_refuses_with_its_own_reason_even_with_the_switch_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, 100);
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "true"), ("Jackpot:Games:100:Enabled", "true")));

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Disabled), await pops.AskAsync(100, 1, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:100' AND detail->>'reason' = 'sign_up_open'"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop WHERE game_id = 100"));
    }

    /// <summary>
    /// Production's compose (deploy/compose.yml): the switches in the shared &amp;app-env block, which the admin service merges and does
    /// not override. It switches on no game this panel pops: Tài Xỉu's is written off and the others have no switch there, and each is
    /// refused. A game switched on there is asked.
    /// </summary>
    [Fact]
    public async Task Every_game_productions_compose_switches_on_is_still_asked()
    {
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), "deploy", "compose.yml"));

        // The anchor block only: its keys sit four spaces in, and it ends at the first line back at two (`depends_on:`).
        var settings = new Dictionary<string, string?>();
        foreach (var line in Block(lines, "  environment: &app-env", 4))
        {
            if (ComposeSetting().Match(line) is { Success: true } match)
            {
                settings[match.Groups["key"].Value.Replace("__", ":", StringComparison.Ordinal)] = match.Groups["value"].Value;
            }
        }

        // The admin service brings that block in whole and writes none of these keys over it (its block is read, not skipped: it
        // holds its own TOTP key line).
        var admin = Block(lines, "  admin:", 4);
        Assert.Contains(admin, line => line.Trim() == "<<: *app-env");
        Assert.Contains(admin, line => line.TrimStart().StartsWith("Admin__TotpKey:", StringComparison.Ordinal));
        Assert.DoesNotContain(admin, line => ComposeKey().IsMatch(line));

        Assert.Equal("false", settings["Identity:RegistrationOpen"]);
        foreach (var (gameId, _, _) in Popped)
        {
            if (NotWritten.Contains(gameId))
            {
                Assert.False(settings.ContainsKey($"Jackpot:Games:{gameId}:Enabled"));
                continue;
            }

            Assert.Equal(gameId == WrittenOff ? "false" : "true", settings[$"Jackpot:Games:{gameId}:Enabled"]);
        }

        var compose = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        // What the block switches on, read the way the hosts read it: no game. One switched on there is asked by the check below.
        Assert.Empty(JackpotSwitch.On(compose));

        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        var pops = new JackpotPopAdmin(backoffice, compose);
        var asked = new List<short>();
        foreach (var (gameId, room, gate) in Popped)
        {
            await OpenRoundAsync(db, gameId);
            var result = (await pops.AskAsync(gameId, gate, room, actor, "smokeadmin", null, Ip, Ct)).Result;
            if (gameId == WrittenOff || NotWritten.Contains(gameId))
            {
                Assert.DoesNotContain(gameId, JackpotSwitch.On(compose));
                Assert.Equal(JackpotPopAskResult.Disabled, result);
                continue;
            }

            Assert.Contains(gameId, JackpotSwitch.On(compose));
            Assert.Equal(JackpotPopAskResult.Asked, result);
            asked.Add(gameId);
        }

        Assert.Equal(0, await CountAsync(db, $"SELECT count(*) FROM game.jackpot_pop WHERE game_id IN ({WrittenOff}, {string.Join(", ", NotWritten)})"));

        // Every game switched on was asked here.
        Assert.Equal(JackpotSwitch.On(compose).Order(), asked.Order());
    }

    private static IConfiguration Settings(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Where(setting => setting.Value is not null).Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();

    private static Task<long> CountAsync(TestDatabase db, string sql) => db.ScalarAsync<long>(sql);

    /// <summary>A round of the game taking bets for another 20 s or so, written as the OWNER around the database's clock.</summary>
    private static async Task OpenRoundAsync(TestDatabase db, short gameId)
    {
        var sql = gameId switch
        {
            3012 =>
                $"""
                INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3)
                VALUES ({gameId}, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2)
                """,
            // Mini: a round of it always carries a lucky number (V910), and never a slot cell.
            4012 =>
                """
                INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3,
                                               jp_ticket)
                VALUES (4012, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2, 123456)
                """,
            // FourReels: its four slot cells drawn at the open, never four alike while it takes bets (V640).
            2012 =>
                """
                INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3,
                                               reel1, reel2, reel3, reel4)
                VALUES (2012, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2, 0, 1, 2, 3)
                """,
            14 =>
                """
                INSERT INTO game.xocdia_round (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               coin1, coin2, coin3, coin4, result_key, md5)
                SELECT 14, 0, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                       now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
                  FROM (SELECT repeat('a', 32) AS k) AS v
                """,
            2506 =>
                $"""
                INSERT INTO game.aviator_round (game_id, gn, opens_at, ends_at, crash_to_end_ms, rest_ms, script_seed,
                                                closes_at, flies_at, status, closed_at, flying_at, crash_ms, crash_rate, crash_at)
                VALUES ({gameId}, 7, now() - interval '20 seconds', now() + interval '100 seconds', 2000, 3000, 42,
                        now() + interval '10 seconds', now() + interval '12 seconds', 1, NULL, NULL, NULL, NULL, NULL)
                """,
            100 =>
                """
                INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                VALUES (100, 7, 22000, 15000, 200, 1000, now() - interval '2 seconds', now() + interval '20 seconds')
                """,
            601 =>
                """
                INSERT INTO game.batmon_round (game_id, counter, opens_at, closes_at, settles_at, ends_at)
                VALUES (601, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '23 seconds', now() + interval '41 seconds')
                """,
            610 =>
                """
                INSERT INTO game.hachong_round (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn, result_key, md5)
                VALUES (610, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '25 seconds', now() + interval '55 seconds',
                        ARRAY[0, 5, 14]::smallint[], repeat('A', 32),
                        encode(sha256(convert_to('#7{0,5,14}' || repeat('A', 32), 'UTF8')), 'hex'))
                """,
            // Its Phoenix room (9), whose jackpot it is.
            2009 =>
                """
                INSERT INTO game.xocdia_round (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               coin1, coin2, coin3, coin4, result_key, md5)
                SELECT 2009, 9, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                       now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
                  FROM (SELECT repeat('a', 32) AS k) AS v
                """,
            602 =>
                """
                INSERT INTO game.tamhoa_round (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn, result_key, md5)
                VALUES (602, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '25 seconds', now() + interval '53 seconds',
                        2, repeat('A', 32), encode(sha256(convert_to('#7{2}' || repeat('A', 32), 'UTF8')), 'hex'))
                """,
            // Its commitment is the hash of the result string the database itself builds (V930): no round opens without one.
            611 =>
                """
                INSERT INTO game.russianroulette_round (game_id, counter, opens_at, closes_at, settles_at, drawn_starter, drawn_chamber, result_key, md5)
                SELECT 611, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '23 seconds', 10, 2, k,
                       encode(sha256(convert_to(game.russianroulette_result_text(7::bigint, 10::smallint, 2::smallint, k), 'UTF8')), 'hex')
                  FROM (SELECT repeat('A', 32) AS k) AS v
                """,
            // Ours on the Dealer's round: both in one statement, whose count is ours alone.
            2305 or 2306 =>
                $"""
                WITH dealer AS (
                    INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet)
                    VALUES ({gameId}, 7, 1, now() - interval '2 seconds', now() + interval '25 seconds', 27))
                INSERT INTO game.live_bet_round (game_id, session_id, opens_at, closes_at, dealer_closes_at)
                VALUES ({gameId}, 7, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '25 seconds')
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A game the panel pops through JackpotPopAdmin."),
        };
        await using var insert = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    // The repository from the test binary (CLAUDE.md beside backend/), on a workstation and in the CI container alike.
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")) && Directory.Exists(Path.Combine(dir.FullName, "backend")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Repository root (CLAUDE.md + backend/) not found above {AppContext.BaseDirectory}.");
    }

    // The lines under `header` (an exact line of the file) that sit at least `indent` spaces in, blank lines included; it ends at the
    // first line back out. A header that is not there fails here, never reads as an empty block.
    private static List<string> Block(string[] lines, string header, int indent)
    {
        var start = Array.IndexOf(lines, header);
        Assert.True(start >= 0, $"compose.yml has no line '{header}'.");
        var prefix = new string(' ', indent);
        var block = lines.Skip(start + 1).TakeWhile(line => line.Trim().Length == 0 || line.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(block);
        return block;
    }

    [GeneratedRegex("""^\s+(?<key>Jackpot__\w+|Identity__RegistrationOpen):\s+"(?<value>[^"$]*)"\s*$""")]
    private static partial Regex ComposeSetting();

    // Any line that sets one of the keys, whatever its value (an override in a service's own block).
    [GeneratedRegex("""^\s+(Jackpot__\w+|Identity__RegistrationOpen)\s*:""")]
    private static partial Regex ComposeKey();
}
