using Npgsql;
using Platform.Core.Cluster;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// Part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§4; the owner's Q4, Q5): a person banned from games, one row per game, through V542's
/// functions on real PostgreSQL — refused when it names no game or a past time, a ban replaced and its history kept, a lift, a closed
/// account; what the game hosts read (only the bans in force) and the one condition the card tables' hold and deal carry.
/// </summary>
public sealed partial class PlayerAccountAdminTests
{
    [Fact]
    public async Task A_ban_of_games_is_one_row_a_game_replaced_lifted_told_and_read_by_the_hosts_as_it_stands()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.H.SignUpAsync("banme0001", "banshow001", "secret123");
        var other = await w.H.SignUpAsync("banme0002", "banshow002", "secret123");
        var until = DateTimeOffset.UtcNow.AddDays(1);

        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanGamesAsync(player.PlayerId, [], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanGamesAsync(player.PlayerId, [12, 12], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanGamesAsync(player.PlayerId, [0], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanGamesAsync(player.PlayerId, [.. Enumerable.Range(1, 65).Select(g => (short)g)], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadReason, (await w.Accounts.BanGamesAsync(player.PlayerId, [12], until, " ", w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadUntil, (await w.Accounts.BanGamesAsync(player.PlayerId, [12], DateTimeOffset.UtcNow.AddMinutes(-1), Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.NotFound, (await w.Accounts.BanGamesAsync(player.PlayerId + 1_000_000, [12], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId}"));

        // The family of Bầu Cua at once (12, 16, 323): three rows, one audit row, the hosts told after COMMIT; its logins untouched.
        var banned = await w.Accounts.BanGamesAsync(player.PlayerId, [323, 12, 16], until, Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 3), (banned.Outcome, banned.Games));
        Assert.Equal(3, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId} AND what = 2 AND lifted_at IS NULL"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action = 'player.game.ban'"));
        Assert.Contains(new PlayerRestricted(player.PlayerId), w.H.Bus.Published);
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NOT NULL"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT status::bigint FROM identity.player WHERE id = {player.PlayerId}"));

        // A ban of one of them for good replaces it, the first kept as history.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.BanGamesAsync(player.PlayerId, [12], null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId} AND game_id = 12 AND lifted_at IS NULL AND until IS NULL"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId} AND game_id = 12 AND lifted_at IS NOT NULL"));

        // A ban past its time, as a row written long ago: not in force anywhere, lifted by nothing.
        await w.OwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by, set_at) VALUES ({player.PlayerId}, 2, 77, now() - interval '1 minute', 'cũ', {w.Actor}, now() - interval '2 minutes')");

        // What a game host reads: the bans in force, the other person's none.
        var store = new PlayerRestrictionStore(w.H.Db.App);
        var read = await store.ReadGameBansAsync(Ct);
        Assert.Equal(
            [(player.PlayerId, (short)12, (DateTimeOffset?)null), (player.PlayerId, (short)16, TruncateToMicroseconds(until)), (player.PlayerId, (short)323, TruncateToMicroseconds(until))],
            read.Where(ban => ban.PlayerId == player.PlayerId).OrderBy(ban => ban.GameId).Select(ban => (ban.PlayerId, ban.GameId, ban.Until)));
        Assert.DoesNotContain(read, ban => ban.PlayerId == other.PlayerId || ban.GameId == 77);

        // The one condition the card tables' hold and deal carry, as the runtime role asks it.
        Assert.False(await MayPlayAsync(w.H.Db.App, player.PlayerId, 12));
        Assert.False(await MayPlayAsync(w.H.Db.App, player.PlayerId, 323));
        Assert.True(await MayPlayAsync(w.H.Db.App, player.PlayerId, 400));
        Assert.True(await MayPlayAsync(w.H.Db.App, player.PlayerId, 77));
        Assert.True(await MayPlayAsync(w.H.Db.App, other.PlayerId, 12));

        // A lift: of 16 (and of 999, never banned); again, nothing to lift.
        var lifted = await w.Accounts.LiftGameBansAsync(player.PlayerId, [16, 999], Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (lifted.Outcome, lifted.Games));
        Assert.True(await MayPlayAsync(w.H.Db.App, player.PlayerId, 16));
        Assert.Equal(PlayerAccountOutcome.NotBanned, (await w.Accounts.LiftGameBansAsync(player.PlayerId, [16], Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action = 'player.game.lift'"));

        // A closed account takes no new ban; its bans are lifted all the same.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.CloseAsync(player.PlayerId, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Closed, (await w.Accounts.BanGamesAsync(player.PlayerId, [9], until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.LiftGameBansAsync(player.PlayerId, [12, 323], Reason, w.Actor, Ip, Ct)).Outcome);
    }

    [Fact]
    public async Task A_bot_is_never_banned_and_only_the_admin_host_runs_the_bans()
    {
        await using var w = await World.CreateAsync(fixture);
        const long bot = 990_000_001;
        await w.OwnerAsync(
            $"INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ({bot}, 2, 'botbanned1', 'botbanshow1', repeat('h', 20), 'detabcdf', text2ltree('{bot}'))");
        Assert.Equal(PlayerAccountOutcome.NotFound, (await w.Accounts.BanGamesAsync(bot, [12], null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal("player_admin", await w.H.Db.ScalarAsync<string>(
            "SELECT string_agg(DISTINCT pg_get_userbyid(p.proowner), ',') FROM pg_proc AS p WHERE p.proname IN ('admin_ban_games', 'admin_lift_game_bans')"));

        // The runtime role reads the bans in force; it never writes one.
        await using var command = w.H.Db.App.CreateCommand("SELECT identity.admin_ban_games($1, ARRAY[12]::smallint[], NULL, 'x', 1)");
        command.Parameters.AddWithValue(bot);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    private static async Task<bool> MayPlayAsync(NpgsqlDataSource app, long playerId, short gameId)
    {
        await using var command = app.CreateCommand($"SELECT {PlayerRestrictionSql.MayPlay("$1", "$2", "clock_timestamp()")}");
        command.Parameters.AddWithValue(playerId);
        command.Parameters.AddWithValue(gameId);
        return (bool)(await command.ExecuteScalarAsync(Ct))!;
    }
}
