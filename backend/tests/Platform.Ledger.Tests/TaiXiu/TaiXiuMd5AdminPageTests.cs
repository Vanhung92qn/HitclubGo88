using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// What Tài Xỉu MD5's admin page reads (V970, V971), as backoffice_app on real PostgreSQL: a round taking bets shows its md5 and never what
/// it hides; a closed one the string it was made from, and whether a lever changed it.
/// </summary>
public sealed class TaiXiuMd5AdminPageTests(PostgresFixture fixture)
{
    private const short GameId = TaiXiuMd5World.GameId;

    private static readonly Dice Fifteen = new(4, 5, 6);
    private static readonly Dice Six = new(1, 2, 3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_shows_the_md5_while_bets_are_open_and_the_string_only_once_the_round_has_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuMd5World(db, new StackedDraws(Fifteen, Fifteen));
        var lease = await world.StartAsync(Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new TaiXiuMd5Admin(backoffice);
        var a = await world.Family.PlayerAsync(1_000_000, Ct);
        var b = await world.Family.PlayerAsync(1_000_000, Ct);

        // Nothing steers the first round: Tài's 1,001 alone is paid, floored, and Xỉu's 30,000 is the house's.
        var fair = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(fair.Id, TaiXiuMd5World.Bet(a, Side.Tai, 1_001), TaiXiuMd5World.Bet(b, Side.Xiu, 30_000)), Ct);
        var (_, key, md5) = await world.CommitmentAsync(fair.Id, Ct);

        // The crowd is what a host told of its virtual table (V975), of this round.
        await world.AdminAsync(
            $$"""
            INSERT INTO game.virtual_table_shown (game_id, room, round_id, people, gates, told_at)
            VALUES ({{GameId}}, '', {{fair.Id}}, 20, '[{"gate": 1, "stake": 700000, "people": 9}, {"gate": 2, "stake": 50000, "people": 1}]', clock_timestamp())
            """, Ct);
        var text = await admin.PageAsync(GameId, Ct);
        Assert.DoesNotContain(key, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"strings\"", text, StringComparison.Ordinal);
        var open = JsonNode.Parse(text)!;
        Assert.Equal((fair.Sid, 1, md5), ((long)open["live"]!["sid"]!, (int)open["live"]!["status"]!, (string?)open["live"]!["md5"]));
        Assert.True(open["live"]!["rs"] is null && open["live"]!["matches"] is null && open["live"]!["bets"] is null && open["round"]!["die1"] is null);
        Assert.Equal((31_001L - 1_981L, 31_001L - 59_400L), ((long)open["live"]!["house"]!["tai"]!, (long)open["live"]!["house"]!["xiu"]!));

        Assert.True((bool?)open["live"]!["crowdKnown"]);
        Assert.Equal("1:1001:1:700000:9,2:30000:1:50000:1", Gates(open["live"]!));

        // Nor does the role the page's functions run as: the key's column is not granted to it, and its view has no row of the round.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.taixiu_md5_round', 'key', 'SELECT')"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.taixiu_md5_closed"));

        await world.CloseAsync(lease, fair.Id, Ct);
        var closed = JsonNode.Parse(await admin.PageAsync(GameId, Ct))!;
        var rs = Md5Commitment.ResultString(fair.Sid, Fifteen, key);
        Assert.Equal((2, rs, true, 29_020L), ((int)closed["live"]!["status"]!, (string?)closed["live"]!["rs"], (bool?)closed["live"]!["matches"], (long?)closed["live"]!["net"]));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.taixiu_md5_closed"));
        Assert.True(await world.Store.SettleAsync(lease, fair.Id, Ct));

        // The second is set: its string has the dice shown, and is not the md5's.
        var set = await world.OpenAsync(lease, Ct);
        await world.AdminAsync($"INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES ({GameId}, 1, 2, 3, 'admin:tester')", Ct);
        await world.CloseAsync(lease, set.Id, Ct);
        Assert.True(await world.Store.SettleAsync(lease, set.Id, Ct));
        var (_, setKey, setMd5) = await world.CommitmentAsync(set.Id, Ct);
        var last = JsonNode.Parse(await admin.PageAsync(GameId, Ct))!["last"]!;
        Assert.Equal(
            (set.Sid, Md5Commitment.ResultString(set.Sid, Six, setKey), setMd5, false),
            ((long)last["sid"]!, (string?)last["rs"], (string?)last["md5"], (bool?)last["matches"]));
        Assert.Equal((false, "1:0:0:0:0,2:0:0:0:0"), ((bool?)last["crowdKnown"], Gates(last)));

        var first = JsonNode.Parse((await admin.RoundAsync(GameId, fair.Sid, Ct))!)!;
        Assert.Equal((rs, md5, true), ((string?)first["rs"], (string?)first["md5"], (bool?)first["matches"]));
        Assert.Equal(
            $"{b.Id}:2:30000:0:0,{a.Id}:1:1001:0:1981",
            string.Join(',', first["people"]!.AsArray().Select(p => $"{p!["id"]}:{p["side"]}:{p["stake"]}:{p["refund"]}:{p["payout"]}")));
        Assert.Null(await admin.RoundAsync(GameId, set.Sid + 1, Ct));
    }

    private static string Gates(JsonNode round) => string.Join(
        ',', round["gates"]!.AsArray().Select(g => $"{g!["side"]}:{g["realStake"]}:{g["realPlayers"]}:{g["crowdStake"]}:{g["crowdPlayers"]}"));
}
