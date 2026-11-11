using System.Text.Json.Nodes;
using Games.CoUp;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.CoUp;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// Cờ Úp's admin page on a real PostgreSQL (docs/THIET-KE-CO-UP.md §11.2, step D3), as backoffice_app: the board and a round in full, read
/// through V335's definer functions — which the runtime role may not call — and played again with the pure rules: every piece where it
/// stands, the face-down ones as what they really are (Q18, the admin's page only).
/// </summary>
public sealed class CoUpAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_and_a_round_in_full_show_every_piece_as_played_and_only_the_admin_reads_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new CoUpAdmin(backoffice);

        // A round played two moves, then resigned and settled; another still played, two moves in.
        var ended = Arrangement.Shuffle(new CryptoRandomSource());
        var (_, settled, red, black) = await world.PlayingAsync(lease, ended, cancellationToken: Ct);
        await world.PlayAsync(red, black, [CoUpWorld.M("h2", "e2"), CoUpWorld.M("h7", "e7")], Ct);
        Assert.True((await world.Store.ResignAsync(black.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));

        var truth = Arrangement.Shuffle(new CryptoRandomSource());
        var (table, live, liveRed, liveBlack) = await world.PlayingAsync(lease, truth, cancellationToken: Ct);
        await world.PlayAsync(liveRed, liveBlack, [CoUpWorld.M("b2", "e2"), CoUpWorld.M("b7", "e7")], Ct);

        var board = JsonNode.Parse(await admin.BoardAsync(DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        Assert.Equal(0, board["bias"]!["biasPercent"]!.GetValue<int>());
        Assert.False(board["bots"]!["enabled"]!.GetValue<bool>());
        var shown = board["tables"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == table)!["round"]!;
        Assert.Equal(live, shown["id"]!.GetValue<long>());
        Assert.Null(shown["moves"]);
        Assert.Null(shown["arrangement"]);
        var view = shown["view"]!;
        var letters = view["board"]!.GetValue<string>();
        var hidden = view["hidden"]!.GetValue<string>();
        Assert.Equal((90, 90), (letters.Length, hidden.Length));

        // The moved cannon-square piece stands face up as what it was; a piece never moved is face down, shown as what it really is.
        var e2 = Notation.Square("e2");
        Assert.Equal(('0', Letter(truth.KindAt(Notation.Square("b2")))), (hidden[e2], letters[e2]));
        var h2 = Notation.Square("h2");
        Assert.Equal(('1', Letter(truth.KindAt(h2))), (hidden[h2], letters[h2]));
        var a9 = Notation.Square("a9");
        Assert.Equal(('1', char.ToLowerInvariant(Letter(truth.KindAt(a9)))), (hidden[a9], letters[a9]));
        Assert.Equal((int)Side.Red, view["toMove"]!.GetValue<int>());
        Assert.Equal(2, shown["lines"]!.AsArray().Count);
        Assert.Equal(ArrangementLevers.Edge(truth, Side.Red), shown["edges"]!["redEdge"]!.GetValue<int>());

        var history = board["history"]!.AsArray().Single(node => node!["id"]!.GetValue<long>() == settled)!;
        Assert.Equal((int)Side.Red, history["winner"]!.GetValue<int>());
        Assert.Empty(history["levers"]!.AsArray());
        Assert.Equal(1, board["day"]!["rounds"]!.GetValue<int>());
        var parts = board["players"]!.AsArray().ToDictionary(node => node!["playerId"]!.GetValue<long>(), node => node!["net"]!.GetValue<long>());
        Assert.Equal(-10 * CoUpWorld.Stake, parts[black.Id]);
        Assert.Equal(await world.HouseRakeAsync(), 10 * CoUpWorld.Stake - parts[red.Id]);

        // The round in full: the opening, each move and the board after it.
        var round = JsonNode.Parse((await admin.RoundAsync(settled, Ct))!)!;
        Assert.Null(round["arrangement"]);
        Assert.Equal('1', round["opening"]!["hidden"]!.GetValue<string>()[h2]);
        var steps = round["steps"]!.AsArray();
        Assert.Equal(2, steps.Count);
        Assert.Equal(Letter(ended.KindAt(h2)), steps[0]!["view"]!["board"]!.GetValue<string>()[e2]);
        Assert.StartsWith("h2-e2", steps[0]!["notation"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(await admin.RoundAsync(999_999, Ct));

        // The runtime role reads no board.
        await using var command = db.App.CreateCommand("SELECT game.coup_admin_table(402::smallint, now())");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync(Ct))).SqlState);
    }

    private static char Letter(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => 'P',
        PieceKind.Advisor => 'A',
        PieceKind.Elephant => 'E',
        PieceKind.Horse => 'H',
        PieceKind.Cannon => 'C',
        PieceKind.Chariot => 'R',
        _ => 'K',
    };
}
