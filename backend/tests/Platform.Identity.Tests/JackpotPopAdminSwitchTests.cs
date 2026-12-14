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
/// pops: Bầu Cua 16 and 12, Tứ Linh 14 (its Hoàng Kim Long room), Roulette 427, Sun Rồng 501, Aviator 506, Rồng Hổ 507, Kỳ Lân 508
/// and Tài Xỉu 100 (its virtual jackpot, V577: on a side, 1 Tài).
/// Each with a round taking bets, on real PostgreSQL as backoffice_app: switched off (no key, or false) the ask is refused before the
/// game's ask function — Disabled, audited, no jackpot_pop row although its round would take one —, switched on it is asked. And
/// every game production's compose switches on is still asked (Keno's 415 pops through its own page, KenoResultAdmin), Tài Xỉu's
/// written off.
/// </summary>
public sealed partial class JackpotPopAdminSwitchTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The games the panel pops through JackpotPopAdmin: gid, the room (Tứ Linh's jackpot room alone), a gate it pops on.</summary>
    private static readonly (short GameId, int? Room, int Gate)[] Popped =
    [
        (16, null, 0),
        (12, null, 0),
        (14, 0, 0),
        (427, null, 1),
        (501, null, 1),
        (506, null, 0),
        (507, null, 1),
        (508, null, 0),
        (100, null, 1),
    ];

    /// <summary>The one game of <see cref="Popped"/> production's compose writes OFF: Tài Xỉu, whose Sunwin client shows no pool.</summary>
    private const short WrittenOff = 100;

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

    /// <summary>
    /// A gid with no switch written — Tài Xỉu's 100, as a host without its key reads it; a gid no game has — is refused by the switch,
    /// so it never reaches an ask function (a gid no branch names would reach the default one, Bầu Cua's).
    /// </summary>
    [Theory]
    [InlineData((short)100)]
    [InlineData((short)999)]
    public async Task A_gid_without_a_switch_is_refused_before_the_default_ask(short gameId)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "false")));

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Disabled), await pops.AskAsync(gameId, 0, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(1, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:{gameId}' AND detail->>'reason' = 'jackpot_off'"));
        Assert.Equal(0, await CountAsync(db, $"SELECT count(*) FROM audit.event WHERE action IN ('jackpot.pop.asked', 'jackpot.pop.not_asked') AND target = 'game:{gameId}'"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop"));
    }

    /// <summary>Sign-up open says no first, with its own reason, whatever the switch says.</summary>
    [Fact]
    public async Task Sign_up_open_refuses_with_its_own_reason_even_with_the_switch_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        await OpenRoundAsync(db, 508);
        var pops = new JackpotPopAdmin(backoffice, Settings(("Identity:RegistrationOpen", "true"), ("Jackpot:Games:508:Enabled", "true")));

        Assert.Equal(new JackpotPopAsked(JackpotPopAskResult.Disabled), await pops.AskAsync(508, 0, null, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(1, await CountAsync(db, "SELECT count(*) FROM audit.event WHERE action = 'jackpot.pop.refused' AND target = 'game:508' AND detail->>'reason' = 'sign_up_open'"));
        Assert.Equal(0, await CountAsync(db, "SELECT count(*) FROM game.jackpot_pop WHERE game_id = 508"));
    }

    /// <summary>
    /// Production's compose (deploy/compose.yml): the switches in the shared &amp;app-env block, which the admin service merges and does
    /// not override. Every game this panel pops is switched on there and still asked, but Tài Xỉu's, written off and refused.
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
            Assert.Equal(gameId == WrittenOff ? "false" : "true", settings[$"Jackpot:Games:{gameId}:Enabled"]);
        }

        var compose = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        // What the block switches on, read the way the hosts read it: the check below has seen every one of them.
        Assert.Equal([12, 14, 16, 415, 427, 501, 506, 507, 508], JackpotSwitch.On(compose));

        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var actor = await InsertAdminAsync(db);
        var pops = new JackpotPopAdmin(backoffice, compose);
        var asked = new List<short>();
        foreach (var (gameId, room, gate) in Popped)
        {
            await OpenRoundAsync(db, gameId);
            var result = (await pops.AskAsync(gameId, gate, room, actor, "smokeadmin", null, Ip, Ct)).Result;
            if (gameId == WrittenOff)
            {
                Assert.DoesNotContain(gameId, JackpotSwitch.On(compose));
                Assert.Equal(JackpotPopAskResult.Disabled, result);
                continue;
            }

            Assert.Contains(gameId, JackpotSwitch.On(compose));
            Assert.Equal(JackpotPopAskResult.Asked, result);
            asked.Add(gameId);
        }

        Assert.Equal(0, await CountAsync(db, $"SELECT count(*) FROM game.jackpot_pop WHERE game_id = {WrittenOff}"));

        // Every game switched on but Keno's (its own page and its own check, KenoResultAdmin) was asked here.
        Assert.Equal(JackpotSwitch.On(compose).Where(game => game != 415).Order(), asked.Order());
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
            16 or 12 =>
                $"""
                INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3)
                VALUES ({gameId}, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2)
                """,
            14 =>
                """
                INSERT INTO game.xocdia_round (game_id, room, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               coin1, coin2, coin3, coin4, result_key, md5)
                SELECT 14, 0, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                       now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
                  FROM (SELECT repeat('a', 32) AS k) AS v
                """,
            427 =>
                """
                INSERT INTO game.roulette_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, settles_at, ends_at)
                VALUES (427, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '30 seconds', now() + interval '35 seconds')
                """,
            501 =>
                """
                INSERT INTO game.sunrong_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at)
                VALUES (501, 7, 1000, 100000000, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '50 seconds', now() + interval '57 seconds')
                """,
            506 =>
                """
                INSERT INTO game.aviator_round (game_id, gn, opens_at, ends_at, crash_to_end_ms, rest_ms, script_seed,
                                                closes_at, flies_at, status, closed_at, flying_at, crash_ms, crash_rate, crash_at)
                VALUES (506, 7, now() - interval '20 seconds', now() + interval '100 seconds', 2000, 3000, 42,
                        now() + interval '10 seconds', now() + interval '12 seconds', 1, NULL, NULL, NULL, NULL, NULL)
                """,
            507 =>
                """
                INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
                VALUES (507, 7, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 47, 3, 1, 2, 3, 4, 5)
                """,
            100 =>
                """
                INSERT INTO game.round (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at)
                VALUES (100, 7, 22000, 15000, 200, 1000, now() - interval '2 seconds', now() + interval '20 seconds')
                """,
            508 =>
                """
                INSERT INTO game.qilin_round (game_id, gn, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position)
                VALUES (508, 7, 1000, 100000000, now() - interval '2 seconds', now() + interval '20 seconds', now() + interval '50 seconds',
                        now() + interval '57 seconds', 1)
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
