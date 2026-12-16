using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Live;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Live.Money;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live shell end to end on the real game host and a real database (docs/THIET-KE-LIVE.md §6.1, C3a.3): a fake Dealer opens a round of
/// a live game, the host's driver opens ours on it, a live page logs in on /ws/tx-live and bets through a game's command at the desk, the
/// driver closes the round, the Dealer gives its result and the driver pays it — in JSON and in MessagePack. The game is this test's own
/// (<see cref="DeskGame"/>): the lane's commands and frames are the lane's; what is proven here is the core's way through.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>This test's game's one command: a bet of {gate, amount}, answered with what became of it.</summary>
    private const long DeskBet = 9_001;

    /// <summary>This test's game: Sicbo Live's gid, whose switch the database has, with the lane's real game taken out.</summary>
    private const short DeskGameId = 322;

    /// <summary>This test's game's plugin on the live page's zone.</summary>
    private const string DeskPlugin = "DeskLivestreamPlugin";

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_live_page_bets_at_the_desk_on_the_round_the_driver_opened_and_is_paid_on_the_dealers_result(bool json)
    {
        await using var host = await HostAsync(services: services =>
        {
            // Not the lanes' real games: this test's game takes Sicbo Live's gid.
            services.WithoutTheLanesGames();

            // The drivers' and the tables' loops on real time: this test moves no clock.
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<ILiveRulesCatalog>(new LiveWorld.TestCatalog(new LiveWorld.TestRules(0, DeskGameId)));
            services.AddSingleton<IDualGame>(provider => new DeskGame(provider.GetRequiredService<ILiveBetDesk>()));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(DeskGameId, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("live001", "liveshow1");
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();

        var session = feed.NextSessionId();
        await feed.OpenAsync(DeskGameId, session, TimeSpan.FromMinutes(1), Ct);
        var round = (await UntilLiveAsync(() => desk.TableOf(DeskGameId)?.Table.Round is { Status: LiveBetRoundStatus.Open } open && open.SessionId == session ? open : null)).Id;

        await using var page = await host.ConnectAsync("tx-live", player.Tokens.WsToken, json);
        await page.SendAsync(Frame(1, LiveWire.Zone, "", "", new JsonObject
        {
            ["info"] = """{"username":"x"}""",
            ["signature"] = player.Tokens.Signature,
            ["pid"] = 4,
            ["subi"] = true,
        }));
        Assert.Equal("""[1,true]""", (await page.ReceiveAsync()).ToJsonString());
        // A live page is told its SET_USER_INFO (cmd 100) right after its LogIn (SocketProtocolTests.Live; the owner, 2026-11-16): read
        // here, or it stands where the desk's answer is awaited.
        Assert.Equal(100L, (await page.ReceiveAsync())[1]!["cmd"]!.GetValue<long>());
        await page.SendAsync(Frame(6, LiveWire.Zone, DeskPlugin, new JsonObject { ["cmd"] = DeskBet, ["gate"] = (int)LiveWorld.A, ["amount"] = 10_000 }));
        Assert.Equal($$"""[5,{"cmd":9001,"fate":"Taken","round":{{round}},"gid":322}]""", (await page.ReceiveAsync()).ToJsonString());
        Assert.Equal(Grant - 10_000, await MainBalanceAsync(host, "live001"));

        // Our close: the round's window moved into the past, as the owner; the driver closes it. Then the Dealer's result: it settles it.
        await ShiftLiveRoundAsync(host, round, TimeSpan.FromMinutes(2));
        await UntilLiveAsync(() => desk.TableOf(DeskGameId)?.Table.Round is { Status: LiveBetRoundStatus.Closed } closed && closed.Id == round ? closed : null);
        await feed.RevealAsync(DeskGameId, session, "A", Ct);
        await UntilLiveAsync(() => desk.TableOf(DeskGameId)?.Table.Round is { Status: LiveBetRoundStatus.Settled } settled && settled.Id == round ? settled : null);

        Assert.Equal(Grant - 10_000 + 19_500, await MainBalanceAsync(host, "live001"));
    }

    private static async Task<T> UntilLiveAsync<T>(Func<T?> read)
        where T : class
    {
        for (var waited = TimeSpan.Zero; ; waited += TimeSpan.FromMilliseconds(100))
        {
            if (read() is { } value)
            {
                return value;
            }

            Assert.True(waited < TimeSpan.FromSeconds(30), "Waited 30 s for the live table.");
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }
    }

    /// <summary>How long a crowd's guests may take to stand at a table: a quiet machine's few seconds, with room for a loaded one's (its settings and its roster read late).</summary>
    private static readonly TimeSpan GuestsStandWithin = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Until a crowd's guests stand at the table (<paramref name="standing"/>) three checks in a row, a second apart — known again
    /// (<paramref name="knowAgain"/>) whenever none stand: the roster's own first read, made when the host started with no names yet, may
    /// land after the test's and wipe them. Bounded by the clock (<see cref="GuestsStandWithin"/>), not by a count of checks.
    /// </summary>
    private static async Task UntilGuestsStandAsync(Func<bool> standing, Action knowAgain)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (var inARow = 0; inARow < 3;)
        {
            Assert.True(waited.Elapsed < GuestsStandWithin, $"the crowd's names never stood at the table three checks in a row in {GuestsStandWithin}");
            if (standing())
            {
                inARow++;
            }
            else
            {
                inARow = 0;
                knowAgain();
            }

            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        }
    }

    /// <summary>
    /// A guest test's crowd split, registered in place of the host's (the last registration is the one resolved): <paramref name="names"/>
    /// in reserve, <paramref name="guests"/> standing at <paramref name="game"/>'s table for their whole stint, on a FULL day — every hour at
    /// the room's fullest. The host's own split goes by the shared day (<see cref="CrowdDay.Shared"/>, ~28 % of the peak at 04–05h VN), so a
    /// test's guests, and its chance of a round with no chip, hung on the hour the test ran.
    /// </summary>
    private static void AddFullDayGuests(IServiceCollection services, long game, long names, long guests, long racers = 0) =>
        services.AddSingleton<CrowdTimeline>(CrowdUses.Of(
            names,
            [new CrowdUse(game, CrowdPlace.None, new CrowdPlace(guests, CrowdNames.StintMinutes), racers)],
            new Dictionary<long, IReadOnlyList<short>> { [game] = [.. Enumerable.Repeat((short)CrowdDay.Full, CrowdDay.Hours)] },
            []));

    /// <summary>
    /// The split the HOST resolved (its container, not the test's own object) fills <paramref name="game"/>'s guests at every hour of
    /// today in its business zone: the test's full day beat the host's registration. The host's own would fail at 00:00 (620 ‰).
    /// </summary>
    private static void AssertGuestsFullAllDay(GameHostOverDatabase host, long game)
    {
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        var uses = host.Services.GetRequiredService<CrowdTimeline>().Newest;
        var today = calendar.StartOf(calendar.BusinessDayOf(DateTimeOffset.UtcNow));
        for (var hour = 0; hour < CrowdDay.Hours; hour++)
        {
            var at = today.AddHours(hour);
            Assert.True(
                uses.Fullness(game, CrowdUseKind.Guests, at, calendar.TimeZone) == 1,
                $"game {game}'s guests at {calendar.LocalTimeOf(at):HH:mm}: {uses.Fullness(game, CrowdUseKind.Guests, at, calendar.TimeZone)} of the peak, not all of it");
        }
    }

    private static Task<long> MainBalanceAsync(GameHostOverDatabase host, string username) =>
        host.Db.ScalarAsync<long>(
            $"SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE a.kind = 1 AND p.username = '{username}'");

    /// <summary>Moves a round of ours, its bets and its Dealer round back in time, as the owner with the triggers off.</summary>
    private static async Task ShiftLiveRoundAsync(GameHostOverDatabase host, long roundId, TimeSpan back)
    {
        await using var connection = await host.Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        foreach (var sql in new[]
                 {
                     "SET LOCAL session_replication_role = replica",
                     $"UPDATE game.live_bet_round SET opens_at = opens_at - $1, closes_at = closes_at - $1, dealer_closes_at = dealer_closes_at - $1 WHERE id = {roundId}",
                     $"UPDATE game.live_bet SET placed_at = placed_at - $1 WHERE round_id = {roundId}",
                     $"UPDATE game.live_bet_player SET first_bet_at = first_bet_at - $1 WHERE round_id = {roundId}",
                     $"""
                      UPDATE game.live_round AS l
                         SET first_seen_at = l.first_seen_at - $1, bet_open_at = l.bet_open_at - $1, bet_close_at = l.bet_close_at - $1
                        FROM game.live_bet_round AS r
                       WHERE r.id = {roundId} AND l.game_id = r.game_id AND l.session_id = r.session_id
                      """,
                 })
        {
            await using var command = new Npgsql.NpgsqlCommand(sql, connection, transaction);
            if (sql.Contains("$1", StringComparison.Ordinal))
            {
                command.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Interval, Value = back });
            }

            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>A live game of this test's own on its own plugin: one command, a bet at the core's desk.</summary>
    private sealed class DeskGame(ILiveBetDesk desk) : IDualGame
    {
        public long GameId => DeskGameId;

        public IReadOnlyList<string> Plugins { get; } = [DeskPlugin];

        public IReadOnlyList<DualCommand> Commands =>
            [new DualCommand(DeskPlugin, DeskBet, QueueClass.Ordered, null, RequiresLogin: true, new Bet(desk))];

        private sealed class Bet(ILiveBetDesk desk) : IZoneCommandHandler
        {
            public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
            {
                var session = request.Session!;
                Assert.True(FrameValues.TryInteger(request.Body["gate"], out var gate));
                Assert.True(FrameValues.TryInteger(request.Body["amount"], out var amount));
                var answer = await desk.BetAsync(DeskGameId, session.PlayerId, session.LoginId, [new LiveBetLine((short)gate, amount)], cancellationToken);
                return request.Reply(DualFrames.Extension(DeskGameId, new JsonObject
                {
                    ["cmd"] = DeskBet,
                    ["fate"] = answer.Placement.Answer?.Fate.ToString() ?? (answer.NoRound ? "NoRound" : "Unanswered"),
                    ["round"] = answer.RoundId,
                }));
            }
        }
    }
}
