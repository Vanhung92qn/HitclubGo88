using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Volta;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313's bets on a generation-B host (docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W8, §8.1 question 2; step V4), as the page reads their answers:
/// a bet taken is told its <c>stake</c> on top, the one the page adds to its gate — after the money's COMMIT, one bet on the round, its escrow
/// holding the stake; one refused (another match's, more than the balance, over the most, the other side, nothing, a person banned) or whose fate
/// is unknown, an <c>errorCode</c> and the page's words — never a body the page takes for a bet — and not a coin moved.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_volta_bet_taken_is_told_its_stake_and_one_refused_or_unknown_an_error_code_with_its_words_and_no_money_moved()
    {
        await using var host = await HostAsync(
            settings: new Dictionary<string, string> { [Portal.ConfigurationKey] = "hitclub" },
            services: services =>
            {
                services.AddSingleton<IPortalStampReader>(new NamedPortalStamp("hitclub"));
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<LiveBetDesk>();
                services.AddSingleton<ILiveBetDesk>(provider => new UnsureOfOneStake(provider.GetRequiredService<LiveBetDesk>()));
            });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Volta, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("voltabets1", "voltabetsshow1");
        var banned = await host.SignUpAsync("voltabets2", "voltabetsshow2");

        // The admin bans the second from 313 (gate G5); the host reads its bans.
        await using (var ban = host.Db.Admin.CreateCommand(
            $"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({banned.PlayerId}, 2, {Volta}, NULL, 'kiểm tra', 1)"))
        {
            Assert.Equal(1, await ban.ExecuteNonQueryAsync(Ct));
        }

        await host.Services.GetRequiredService<PlayerRestrictions>().ReadAsync(Ct);

        // A match 20 s ahead, our round on it open.
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();
        var matches = new VoltaMatchStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '20 seconds')"), TimeSpan.Zero);
        const long Match = 9_000_000_000_313_600;
        await matches.RecordFrameAsync(Volta, "https://player.example", Ct);
        await matches.RecordMatchAsync(VoltaMatchSighting.Of(Volta, Match, "Portugal", "England", start, null, null, null, null, Md5Of(600), null, null)!, Ct);
        await new LiveRoundStore(host.Db.App).OpenAsync(Volta, Match, DateTimeOffset.UtcNow, start, null, false, "Portugal – England", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: Match }, seconds: 30);
        var round = desk.TableOf(Volta)!.Table.Round!;
        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", player.Tokens.Signature);

        // Taken: the ticket "Active" with its stake on top, a number the page adds; told once the money COMMITTED: one bet transaction on the
        // round, the escrow holding the stake, the stake gone from the balance.
        var before = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        using var taken = VoltaBodyOf(await PlaceVoltaBetAsync(http, $"{Match}a", 50_000));
        Assert.True(VoltaClassicBetTests.TakenByThePage(taken));
        Assert.Equal((JsonValueKind.Number, 50_000L), (taken.RootElement.GetProperty("stake").ValueKind, taken.RootElement.GetProperty("stake").GetInt64()));
        Assert.Equal("Active", taken.RootElement.GetProperty("status").GetString());
        Assert.Matches($"^{round.Id}-[0-9a-f]{{32}}$", taken.RootElement.GetProperty("ticketId").GetString());
        var money = await VoltaRoundMoneyAsync(host, round.Id);
        Assert.Equal((1L, 50_000L), (money.Transactions, money.Escrow));
        var balance = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        Assert.Equal(before - 50_000, balance);

        // Refused, each with the page's words; and one whose fate the desk does not know — told as neither taken nor refused, never "Active".
        var refused = new (string Selection, long Stake, string Words)[]
        {
            ($"{Match + 1}a", 1_000, "Hết giờ đặt cược"),
            ($"{Match}a", 20_000_000, "Tài khoản không đủ để đặt cược"),
            ($"{Match}a", 50_000_000, "Số tiền cược phải nhỏ hơn mức cược tối đa!"),
            ($"{Match}h", 1_000, "Đặt cược thất bại!"),
            ($"{Match}a", 0, "Đặt cược thất bại!"),
            ($"{Match}a", UnsureStake, "Lệnh cược đang được xử lý, vui lòng xem lịch sử cược"),
        };
        foreach (var (selection, stake, words) in refused)
        {
            using var answer = VoltaBodyOf(await PlaceVoltaBetAsync(http, selection, stake));
            Assert.False(VoltaClassicBetTests.TakenByThePage(answer), $"{selection} {stake}");
            Assert.Equal((1, words), (answer.RootElement.GetProperty("errorCode").GetInt32(), answer.RootElement.GetProperty("message").GetString()));
            Assert.False(answer.RootElement.TryGetProperty("status", out _), $"{selection} {stake}");
        }

        using var asBanned = host.Server.CreateClient();
        asBanned.DefaultRequestHeaders.Add("token", banned.Tokens.Signature);
        using var bannedAnswer = VoltaBodyOf(await PlaceVoltaBetAsync(asBanned, $"{Match}a", 1_000));
        Assert.False(VoltaClassicBetTests.TakenByThePage(bannedAnswer));
        Assert.Equal((1, IdentityMessages.GameBanned), (bannedAnswer.RootElement.GetProperty("errorCode").GetInt32(), bannedAnswer.RootElement.GetProperty("message").GetString()));

        // None of them moved a coin.
        Assert.Equal(money, await VoltaRoundMoneyAsync(host, round.Id));
        Assert.Equal(balance, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(before, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, banned.PlayerId, Ct));
    }

    /// <summary>The money on our round <paramref name="roundId"/>: its bet transactions (reference kind 32), their entries, its escrow's balance (kind 73).</summary>
    private static async Task<(long Transactions, long Entries, long Escrow)> VoltaRoundMoneyAsync(GameHostOverDatabase host, long roundId)
    {
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        return (
            await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 32 AND reference_id = {round}"),
            await host.Db.ScalarAsync<long>(
                $"SELECT count(*) FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE t.reference_kind = 32 AND t.reference_id = {round}"),
            await host.Db.ScalarAsync<long>($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = 73 AND owner_id = {round}"));
    }

    private static JsonDocument VoltaBodyOf(JsonObject body) => JsonDocument.Parse(body.ToJsonString());
}
