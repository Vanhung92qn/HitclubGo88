using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin page's window onto Tài Xỉu MD5 (V770, <c>game.taixiu_md5_admin</c>): the live round's sid, md5 and book — what Tài and Xỉu
/// would return, its reserve and stakes — and what the house won over the settled rounds of the business day and of the seven business
/// days to today. The house pays the game out of its capital (the owner, 2026-12-17): no fund, nothing to move. And the page's round on the
/// table and rounds whole: V970's reads, with the md5 and — once a round has closed, never before (V971) — the string it was made from; the virtual table's
/// chips are its crowd (V975).
/// Read-only; which portal pages it is the endpoint's (PortalGames), never this class's.
/// </summary>
public sealed class TaiXiuMd5Admin(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// The board of <paramref name="gameId"/> as JSON, the house's takings counted from <paramref name="day"/> and from
    /// <paramref name="week"/>: the starts of business days, which the caller computes with the business calendar (CLAUDE.md rule 14).
    /// </summary>
    public async Task<string> BoardAsync(short gameId, DateTimeOffset day, DateTimeOffset week, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.taixiu_md5_admin($1, $2, $3)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = week });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException($"game.taixiu_md5_admin({gameId}) answered nothing: it builds an object for every game.");
    }

    /// <summary>
    /// The page's one poll, as Tài Xỉu 100's (<see cref="GameResultAdmin.BoardAsync"/>) without a jackpot, which this game has not: the
    /// live table and, of one snapshot with it, the gates' real and crowd money, what the house keeps of the real money on each side's
    /// win, and the last round ended; the live round and the last one with their strings and the virtual table's chips.
    /// </summary>
    public async Task<string> PageAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH page AS MATERIALIZED (SELECT game.taixiu_admin_table($1) || game.taixiu_admin_board($1) AS board)
            SELECT (board || jsonb_build_object('guests', game.taixiu_md5_admin_guests($1), 'strings', game.taixiu_md5_admin_strings(
                       $1, ARRAY[(board #>> '{live,sid}')::bigint, (board #>> '{last,sid}')::bigint])))::text
              FROM page
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var board = Read(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string)
            ?? throw new InvalidOperationException($"The board of game {gameId} answered nothing: it builds an object for every game.");
        GameResultAdmin.PutHouse(board, (_, bets) => RealMoney.HouseKeepsWhole(bets));
        var strings = Take(board, "strings")!;
        var guests = Take(board, "guests");
        PutCrowd(board["live"] as JsonObject, guests);
        PutCrowd(board["last"] as JsonObject, guests);
        // The live round's dice are the table's, there once it has closed.
        Tell(board["live"] as JsonObject, board["round"] as JsonObject, strings);
        Tell(board["last"] as JsonObject, board["last"] as JsonObject, strings);
        return board.ToJsonString();
    }

    /// <summary>One round whole with its string, by its session; null when the game has none of that number.</summary>
    public async Task<string?> RoundAsync(short gameId, long sid, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT (game.taixiu_admin_round($1, $2) || jsonb_build_object(
                       'guests', game.taixiu_md5_admin_guests($1), 'strings', game.taixiu_md5_admin_strings($1, ARRAY[$2])))::text
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = sid });
        if (Read(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string) is not { } round)
        {
            return null;
        }

        PutCrowd(round, Take(round, "guests"));
        Tell(round, round, Take(round, "strings")!);
        return round.ToJsonString();
    }

    private static JsonObject? Read(string? json) => json is null ? null : JsonNode.Parse(json)!.AsObject();

    private static JsonObject? Take(JsonObject document, string key)
    {
        var taken = document[key] as JsonObject;
        document.Remove(key);
        return taken;
    }

    /// <summary>
    /// The virtual table's chips as the crowd's of <paramref name="round"/>'s gates, when the table shows that session; its row holds one, so
    /// <c>crowdKnown</c> is false for an older one, whose gates have the players' money alone.
    /// </summary>
    private static void PutCrowd(JsonObject? round, JsonObject? guests)
    {
        if (round is null)
        {
            return;
        }

        var shown = guests is not null && guests["sid"]!.GetValue<long>() == round["sid"]!.GetValue<long>();
        round["crowdKnown"] = shown;
        foreach (var chips in shown ? guests!["gates"]!.AsArray() : [])
        {
            var gate = round["gates"]!.AsArray().First(g => g!["side"]!.GetValue<int>() == chips!["gate"]!.GetValue<int>())!;
            gate["crowdStake"] = checked(gate["crowdStake"]!.GetValue<long>() + chips!["stake"]!.GetValue<long>());
            gate["crowdPlayers"] = checked(gate["crowdPlayers"]!.GetValue<int>() + chips["people"]!.GetValue<int>());
        }
    }

    /// <summary>
    /// <c>md5</c>, what the players were shown before the bets; <c>rs</c>, the string of the dice shown, once the round has closed; and
    /// <c>matches</c>, whether the one is of the other: false when a lever changed the dice drawn.
    /// </summary>
    private static void Tell(JsonObject? round, JsonObject? shown, JsonObject strings)
    {
        if (round is null)
        {
            return;
        }

        var sid = round["sid"]!.GetValue<long>();
        var told = strings[sid.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        var md5 = told?["md5"]?.GetValue<string>();
        var key = told?["key"]?.GetValue<string>();
        var rs = key is not null && shown?["die1"] is { } die1
            ? Md5Commitment.ResultString(sid, new Dice(die1.GetValue<int>(), shown["die2"]!.GetValue<int>(), shown["die3"]!.GetValue<int>()), key)
            : null;
        round["md5"] = md5;
        round["rs"] = rs;
        round["matches"] = rs is null ? null : Md5Commitment.Md5Of(rs) == md5;
    }
}
