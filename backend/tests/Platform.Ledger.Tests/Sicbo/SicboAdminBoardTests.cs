using System.Net;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// The admin page's reads (SicboResultAdmin over V301), as backoffice_app — which reads no round or bet table itself — through a
/// whole round of the real store: the round, its gates and people while it takes bets with its dice hidden, what a result would
/// leave the house, the set result pending, the round once its close steered it (the laid dice, which lever, what was drawn),
/// settled into the history, and the house's net of the day. Amounts worked out by hand from the rules image.
/// </summary>
public sealed class SicboAdminBoardTests(PostgresFixture fixture)
{
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int DoubleSix = 10;

    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId("Asia/Ho_Chi_Minh");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_follows_a_round_from_its_bets_through_a_set_result_to_its_settlement_and_the_day()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await SicboWorld.CreateAsync(db, Ct, SicboWorld.SignUpClosed);
        var admin = new SicboResultAdmin(backoffice, SicboWorld.SignUpClosed, Calendar);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(new Dice(2, 3, 5)), Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 10_000), (DoubleSix, 1_000)));

        // Taking bets: the money, the person, the house's best — and no die, no key.
        var text = await admin.TableAsync(Ct);
        Assert.DoesNotContain(new string('a', Commitment.KeyLength), text, StringComparison.Ordinal);
        var open = JsonNode.Parse(text)!;
        Assert.Equal((round.Gn, 1, 1L, 11_000L), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!, (long)open["round"]!["players"]!, (long)open["round"]!["staked"]!));
        Assert.Null(open["round"]!["dice"]);
        Assert.Null(open["round"]!["bonus"]);
        // Its settle and end times would say whether the drawn result has a bonus (22 s against 10): not before the close.
        Assert.Null(open["round"]!["settlesAt"]);
        Assert.Null(open["round"]!["endsAt"]);
        Assert.NotNull(open["round"]!["revealsAt"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.True((bool)open["open"]!);
        // The % is set and shown on the auto-lose page alone (V302).
        Assert.Null(open["autoLosePercent"]);
        // No round has ended yet; no set result was ever written.
        Assert.Null(open["last"]);
        Assert.Empty(open["log"]!.AsArray());
        var gates = open["gates"]!.AsArray();
        Assert.Equal(52, gates.Count);
        Assert.Equal(("Tài", 2, 10_000L, 1L), ((string)gates[Tai - 1]!["name"]!, (int)gates[Tai - 1]!["rate"]!, (long)gates[Tai - 1]!["stake"]!, (long)gates[Tai - 1]!["players"]!));
        Assert.Equal(("Đôi(6)", 11, 1_000L), ((string)gates[DoubleSix - 1]!["name"]!, (int)gates[DoubleSix - 1]!["rate"]!, (long)gates[DoubleSix - 1]!["stake"]!));
        Assert.Equal(0L, (long)gates[Xiu - 1]!["stake"]!);
        var bettor = Assert.Single(open["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 11_000L, 989_000L, 2L), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["balance"]!, (long)bettor["bets"]!));
        Assert.Equal("[{\"gate\":3,\"stake\":10000},{\"gate\":10,\"stake\":1000}]", bettor["gates"]!.ToJsonString());
        Assert.NotNull(bettor["firstBetAt"]);
        Assert.Null(bettor["returned"]);

        // The round opened from the history while it takes bets: its schedule and money, never a die, a bonus or its settle time.
        var opened = JsonNode.Parse((await admin.RoundAsync(round.Gn, Ct))!)!;
        Assert.DoesNotContain(new string('a', Commitment.KeyLength), opened.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal((1, (JsonNode?)null, (JsonNode?)null, (JsonNode?)null), ((int)opened["round"]!["status"]!, opened["round"]!["dice"], opened["round"]!["bonus"], opened["round"]!["settlesAt"]));
        Assert.Equal(2, opened["gates"]!.AsArray().Count);
        Assert.Single(opened["players"]!.AsArray());
        Assert.Null(await admin.RoundAsync(round.Gn + 1000, Ct));
        // A Xỉu roll without two sixes keeps all 11,000; 6-6-5 pays Tài 20,000 and Đôi 6 11,000.
        var combos = open["combos"]!.AsArray();
        Assert.Equal(56, combos.Count);
        Assert.Equal(11_000L, (long)open["bestNet"]!);
        Assert.Equal(11_000L - 31_000L, (long)combos.Single(c => c!["dice"]!.ToJsonString() == "[5,6,6]")!["houseNet"]!);
        Assert.Empty(open["history"]!.AsArray());
        Assert.Null(open["pending"]);

        // What a result would leave the house: 6-6-5, Đôi 6 ×88 — 1,000 × 11 × 88 = 968,000 and Tài 20,000 back.
        var preview = await admin.PreviewAsync(ResultOrder.Of(new Dice(6, 6, 5), new RoundBonus(DoubleSix, 88)), Ct);
        Assert.Equal((17, 3, 11_000L, 988_000L, -977_000L), (preview.Total, preview.Type, preview.Staked, preview.Returned, preview.HouseNet));
        Assert.Contains(DoubleSix, preview.Winning);
        var best = await admin.BestAsync(new CryptoRandomSource(), Ct);
        Assert.Equal((11_000L, (SicboBonusView?)null), (best.HouseNet, best.Bonus));

        // The set result, pending for this round.
        Assert.Equal(SicboResultSetResult.Ok, (await admin.SetAsync(ResultOrder.Of(new Dice(6, 6, 5), new RoundBonus(DoubleSix, 88)), actor, "smokeadmin", null, Ip, Ct)).Result);
        var set = JsonNode.Parse(await admin.TableAsync(Ct))!;
        Assert.Equal((round.Gn, "[6,6,5]", 10, 88), ((long)set["pending"]!["gn"]!, set["pending"]!["dice"]!.ToJsonString(), (int)set["pending"]!["bonus"]!["gate"]!, (int)set["pending"]!["bonus"]!["multiple"]!));
        Assert.Equal(1, (int)set["lastOrder"]!["status"]!);
        var logged = Assert.Single(set["log"]!.AsArray())!;
        Assert.Equal((round.Gn, 1, "[6,6,5]", "admin:smokeadmin"), ((long)logged["gn"]!, (int)logged["status"]!, logged["dice"]!.ToJsonString(), (string)logged["createdBy"]!));

        // Closed: the laid dice and bonus, by the set result, what was drawn — and what they leave the house.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, RoundSchedule.Measured, Ct)).Lever!.Steered);
        var locked = JsonNode.Parse(await admin.TableAsync(Ct))!["round"]!;
        Assert.Equal(("[6,6,5]", 10, 88, true, "set"), (locked["dice"]!.ToJsonString(), (int)locked["bonus"]!["gate"]!, (int)locked["bonus"]!["multiple"]!, (bool)locked["steered"]!, (string)locked["lever"]!));
        Assert.Equal(("[2,3,5]", true), (locked["drawn"]!["dice"]!.ToJsonString(), locked["drawn"]!["bonus"] is null));
        Assert.Equal((17, 3, -977_000L), ((int)locked["total"]!, (int)locked["type"]!, (long)locked["houseNet"]!));
        Assert.NotNull(locked["settlesAt"]);

        // Settled: the history, the person's return, the day.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = JsonNode.Parse(await admin.TableAsync(Ct))!;
        Assert.Null(settled["pending"]);
        Assert.Equal(2, (int)settled["lastOrder"]!["status"]!);
        Assert.Equal(988_000L, (long)Assert.Single(settled["bettors"]!.AsArray())!["returned"]!);
        var first = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, "[6,6,5]", 11_000L, 988_000L, -977_000L, true, "set", "[2,3,5]"),
            ((long)first["gn"]!, first["dice"]!.ToJsonString(), (long)first["staked"]!, (long)first["returned"]!, (long)first["houseNet"]!,
             (bool)first["steered"]!, (string)first["lever"]!, first["drawn"]!["dice"]!.ToJsonString()));
        Assert.Equal(2, (int)Assert.Single(settled["log"]!.AsArray())!["status"]!);

        // The round that ended last: its result, its lever, what was drawn, its person with what they got back.
        var last = settled["last"]!;
        Assert.Equal(
            (round.Gn, 3, "[6,6,5]", 10, 88, "set", "[2,3,5]"),
            ((long)last["gn"]!, (int)last["status"]!, last["dice"]!.ToJsonString(), (int)last["bonus"]!["gate"]!, (int)last["bonus"]!["multiple"]!,
             (string)last["lever"]!, last["drawn"]!["dice"]!.ToJsonString()));
        Assert.NotNull(last["endedAt"]);
        Assert.Equal((player.Id, 988_000L), ((long)Assert.Single(last["players"]!.AsArray())!["id"]!, (long)last["players"]![0]!["returned"]!));

        // The same round opened from the history: the laid dice and bonus, what was drawn, its gates, its person, its set result.
        var detail = JsonNode.Parse((await admin.RoundAsync(round.Gn, Ct))!)!;
        Assert.Equal(
            (3, "[6,6,5]", 88, true, "set", "[2,3,5]"),
            ((int)detail["round"]!["status"]!, detail["round"]!["dice"]!.ToJsonString(), (int)detail["round"]!["bonus"]!["multiple"]!,
             (bool)detail["round"]!["steered"]!, (string)detail["round"]!["lever"]!, detail["round"]!["drawn"]!["dice"]!.ToJsonString()));
        Assert.Equal("[{\"gate\":3,\"stake\":10000,\"players\":1},{\"gate\":10,\"stake\":1000,\"players\":1}]", detail["gates"]!.ToJsonString());
        Assert.Equal(988_000L, (long)Assert.Single(detail["players"]!.AsArray())!["returned"]!);
        var applied = Assert.Single(detail["levers"]!.AsArray())!;
        Assert.Equal((2, "[6,6,5]", 10), ((int)applied["status"]!, applied["dice"]!.ToJsonString(), (int)applied["bonus"]!["gate"]!));
        Assert.NotNull(applied["appliedAt"]);

        var today = Calendar.BusinessDayOf(DateTimeOffset.UtcNow);
        var period = JsonNode.Parse(await admin.PeriodAsync(today.AddDays(-1), today, Ct))!;
        var totals = period["totals"]!;
        Assert.Equal((1L, 1L, 11_000L, 988_000L, 1L, 1L), ((long)totals["plays"]!, (long)totals["players"]!, (long)totals["staked"]!, (long)totals["returned"]!, (long)totals["rounds"]!, (long)totals["steered"]!));
        var days = period["days"]!.AsArray();
        Assert.Equal(2, days.Count);
        Assert.Equal((0L, 0L), ((long)days[0]!["staked"]!, (long)days[0]!["rounds"]!));
        Assert.Equal((11_000L, 988_000L, 1L, 1L), ((long)days[1]!["staked"]!, (long)days[1]!["returned"]!, (long)days[1]!["rounds"]!, (long)days[1]!["steered"]!));
        var who = Assert.Single(period["players"]!.AsArray())!;
        Assert.Equal((player.Id, 1L, 977_000L), ((long)who["playerId"]!, (long)who["rounds"]!, (long)who["returned"]! - (long)who["staked"]!));

        // The business day so far: one settled round, steered by its set result, its dice and bonus, its person, its point on the curve.
        var day = JsonNode.Parse(await admin.DayAsync(Calendar.StartOf(today), Ct))!;
        var sums = day["totals"]!;
        Assert.Equal(
            (1L, 0L, 1L, 1L, 11_000L, 988_000L, 0L, 1L, 1L, 0L, 1L),
            ((long)sums["rounds"]!, (long)sums["voided"]!, (long)sums["roundsWithBets"]!, (long)sums["players"]!, (long)sums["stake"]!,
             (long)sums["returned"]!, (long)sums["refunded"]!, (long)sums["steered"]!, (long)sums["setResults"]!, (long)sums["autoLost"]!,
             (long)sums["bonuses"]!));
        Assert.Equal(
            "[{\"face\":1,\"count\":0},{\"face\":2,\"count\":0},{\"face\":3,\"count\":0},{\"face\":4,\"count\":0},{\"face\":5,\"count\":1},{\"face\":6,\"count\":2}]",
            day["faces"]!.ToJsonString());
        Assert.Equal("[{\"total\":17,\"rounds\":1}]", day["sums"]!.ToJsonString());
        Assert.Equal("{\"bao\":0,\"tai\":1,\"xiu\":0}", day["types"]!.ToJsonString());
        // jsonb orders an object's keys by length, then bytes.
        Assert.Equal("[{\"rounds\":1,\"multiple\":88}]", day["bonuses"]!.ToJsonString());
        var player0 = Assert.Single(day["players"]!.AsArray())!;
        Assert.Equal((player.Id, 1L, 1L, 0L, 11_000L, 988_000L), ((long)player0["id"]!, (long)player0["rounds"]!, (long)player0["wins"]!, (long)player0["losses"]!, (long)player0["stake"]!, (long)player0["returned"]!));
        var point = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal((round.Gn, "[6,6,5]", "set", false, 11_000L, 988_000L), ((long)point["gn"]!, point["dice"]!.ToJsonString(), (string)point["lever"]!, (bool)point["voided"]!, (long)point["stake"]!, (long)point["returned"]!));
        // A day that starts after the round: nothing in it.
        var later = JsonNode.Parse(await admin.DayAsync(DateTimeOffset.UtcNow.AddMinutes(5), Ct))!;
        Assert.Equal((0L, 0L), ((long)later["totals"]!["rounds"]!, (long)later["totals"]!["stake"]!));
        Assert.Empty(later["rounds"]!.AsArray());

        // The next round, forced by auto-lose: steered without a set result.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var next = await world.BettingAsync(lease, SicboWorld.Draw(new Dice(2, 3, 5)), Ct);
        await world.BetAsync(next.Id, Ct, SicboWorld.Request(player, 2, (Xiu, 10_000)));
        await world.ShiftAsync(next.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True((await world.Store.CloseAsync(lease, next.Id, RoundSchedule.Measured, Ct)).Lever!.Steered);
        var forced = JsonNode.Parse(await admin.TableAsync(Ct))!;
        Assert.Equal((next.Gn, true, "auto"), ((long)forced["round"]!["gn"]!, (bool)forced["round"]!["steered"]!, (string)forced["round"]!["lever"]!));
        Assert.Equal(10_000L, (long)forced["round"]!["houseNet"]!);
        // The round that ended last is still the settled one: the forced round is closed, not ended.
        Assert.Equal(round.Gn, (long)forced["last"]!["gn"]!);
        Assert.Equal("auto", (string)JsonNode.Parse((await admin.RoundAsync(next.Gn, Ct))!)!["round"]!["lever"]!);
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
}
