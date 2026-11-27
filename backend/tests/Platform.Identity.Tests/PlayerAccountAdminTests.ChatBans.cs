using Npgsql;
using Platform.Core.Cluster;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// Part B3 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md (§5; the owner's Q6): a person whose chat is closed, through V543's functions on real
/// PostgreSQL — everywhere (one row, its game NULL) or game by game; refused when it names both or neither, or a past time; a ban of the
/// same reach replaced and its history kept; a lift of the everywhere row and/or of games; a closed account; only the admin host runs them.
/// </summary>
public sealed partial class PlayerAccountAdminTests
{
    // The chat bans in force: not lifted, not past their time.
    private const string ChatRows = "SELECT count(*) FROM identity.player_restriction WHERE what = 3 AND lifted_at IS NULL AND (until IS NULL OR until > now()) AND player_id = ";

    [Fact]
    public async Task A_chat_ban_reaches_everywhere_or_its_games_is_replaced_lifted_and_told()
    {
        await using var w = await World.CreateAsync(fixture);
        var player = await w.H.SignUpAsync("mutechat01", "muteshow01", "secret123");
        var until = DateTimeOffset.UtcNow.AddDays(1);

        // Both everywhere and games, neither, bad games, no reason, a past time, nobody: nothing written.
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, [12]), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(false, []), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(false, [12, 12]), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.BanChatAsync(player.PlayerId, null, until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadReason, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, null), until, " ", w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.BadUntil, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, null), DateTimeOffset.UtcNow.AddMinutes(-1), Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.NotFound, (await w.Accounts.BanChatAsync(player.PlayerId + 1_000_000, new ChatScope(true, null), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId}"));

        // Everywhere: one row, its game NULL; then the family of Xóc Đĩa (9, 14, 306): three more. Audited, told after COMMIT.
        var everywhere = await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, null), until, Reason, w.Actor, Ip, Ct);
        Assert.Equal((PlayerAccountOutcome.Done, 1), (everywhere.Outcome, everywhere.Games));
        Assert.Equal(1, await w.H.CountAsync(ChatRows + player.PlayerId + " AND game_id IS NULL"));
        Assert.Equal(3, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(false, [306, 9, 14]), null, Reason, w.Actor, Ip, Ct)).Games);
        Assert.Equal(4, await w.H.CountAsync(ChatRows + player.PlayerId));
        Assert.Equal(2, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action = 'player.chat.ban'"));
        Assert.Contains(new PlayerRestricted(player.PlayerId), w.H.Bus.Published);
        Assert.Equal(0, await w.H.CountAsync($"SELECT count(*) FROM identity.login WHERE player_id = {player.PlayerId} AND revoked_at IS NOT NULL"));

        // Everywhere again, for good: the everywhere row replaced (kept as history), the games' rows untouched.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, null), null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(1, await w.H.CountAsync(ChatRows + player.PlayerId + " AND game_id IS NULL AND until IS NULL"));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId} AND what = 3 AND game_id IS NULL AND lifted_at IS NOT NULL"));
        Assert.Equal(3, await w.H.CountAsync(ChatRows + player.PlayerId + " AND game_id IS NOT NULL"));

        // What a game host reads: the everywhere row (no game) and the family's rows — not a chat ban past its time, nor anybody else's.
        await w.OwnerAsync(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by, set_at) VALUES ({player.PlayerId}, 3, 77, now() - interval '1 minute', 'cũ', {w.Actor}, now() - interval '2 minutes')");
        var read = await new PlayerRestrictionStore(w.H.Db.App).ReadInForceAsync(Ct);
        Assert.Equal(
            [((short?)null, (DateTimeOffset?)null), (9, null), (14, null), (306, null)],
            read.ChatBans.Where(ban => ban.PlayerId == player.PlayerId).OrderBy(ban => ban.GameId ?? 0).Select(ban => (ban.GameId, ban.Until)));
        Assert.DoesNotContain(read.GameBans, ban => ban.PlayerId == player.PlayerId);

        // A lift of the everywhere row only: the games' rows stay; then of 14 (and 999, never banned); then nothing to lift.
        Assert.Equal(PlayerAccountOutcome.BadGames, (await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(false, []), Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal((PlayerAccountOutcome.Done, 1), Of(await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(true, null), Reason, w.Actor, Ip, Ct)));
        Assert.Equal(0, await w.H.CountAsync(ChatRows + player.PlayerId + " AND game_id IS NULL"));
        Assert.Equal((PlayerAccountOutcome.Done, 1), Of(await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(false, [14, 999]), Reason, w.Actor, Ip, Ct)));
        Assert.Equal(PlayerAccountOutcome.NotBanned, (await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(true, [14]), Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(2, await w.H.CountAsync(ChatRows + player.PlayerId));
        Assert.Equal(2, await w.H.CountAsync($"SELECT count(*) FROM audit.event WHERE target = 'player:{player.PlayerId}' AND action = 'player.chat.lift'"));

        // A game ban is not a chat ban: the lifts of chat never touched it, nor it them.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.BanGamesAsync(player.PlayerId, [9], null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal((PlayerAccountOutcome.Done, 2), Of(await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(true, [9, 306]), Reason, w.Actor, Ip, Ct)));
        Assert.Equal(1, await w.H.CountAsync($"SELECT count(*) FROM identity.player_restriction WHERE player_id = {player.PlayerId} AND what = 2 AND lifted_at IS NULL"));

        // A closed account takes no new chat ban; its chat bans are lifted all the same.
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(false, [13]), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.CloseAsync(player.PlayerId, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Closed, (await w.Accounts.BanChatAsync(player.PlayerId, new ChatScope(true, null), until, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal(PlayerAccountOutcome.Done, (await w.Accounts.LiftChatBansAsync(player.PlayerId, new ChatScope(false, [13]), Reason, w.Actor, Ip, Ct)).Outcome);

        static (PlayerAccountOutcome, int) Of(PlayerAccountResult result) => (result.Outcome, result.Games);
    }

    [Fact]
    public async Task A_bot_is_never_muted_and_only_the_admin_host_runs_the_chat_bans()
    {
        await using var w = await World.CreateAsync(fixture);
        const long bot = 990_000_002;
        await w.OwnerAsync(
            $"INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ({bot}, 2, 'botmuted01', 'botmuteshow1', repeat('h', 20), 'detabcdg', text2ltree('{bot}'))");
        Assert.Equal(PlayerAccountOutcome.NotFound, (await w.Accounts.BanChatAsync(bot, new ChatScope(true, null), null, Reason, w.Actor, Ip, Ct)).Outcome);
        Assert.Equal("player_admin", await w.H.Db.ScalarAsync<string>(
            "SELECT string_agg(DISTINCT pg_get_userbyid(p.proowner), ',') FROM pg_proc AS p WHERE p.proname IN ('admin_ban_chat', 'admin_lift_chat_bans')"));

        // The runtime role never writes one.
        foreach (var sql in new[]
                 {
                     "SELECT identity.admin_ban_chat($1, true, NULL, NULL, 'x', 1)",
                     "SELECT identity.admin_lift_chat_bans($1, true, NULL, 'x', 1)",
                 })
        {
            await using var command = w.H.Db.App.CreateCommand(sql);
            command.Parameters.AddWithValue(bot);
            var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }
}
