using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's Lô Đề page, connected as backoffice_app (docs/THIET-KE-LO-DE.md §20; owner 2026-10-29: "theo dõi thống
/// kê trên admin"): the board — Lô Đề's draws of a span of business days, as V133's game.lode_admin_board builds it — and, for
/// 302, the money of each draw not settled yet number by number (V852's groups of alike tickets, mapped by the rules
/// themselves, <see cref="Exposure"/>, as 2303's page is). Lô Đề's results are the state's: none is set here.
/// </summary>
public sealed class LoDeResultAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Lô Đề (the state lottery's results): the game whose board carries the exposure. 2303 has a page of its own.</summary>
    public const short ClassicGameId = 302;

    /// <summary>The most groups of alike tickets read of ONE draw (V852's <c>p_rows</c>), the dearest first.</summary>
    private const int MostGroups = 500;

    /// <summary>
    /// The most tickets of one draw the exposure is worked out over. The mapping settles the draw's tickets against a hundred sheets, so
    /// what it costs grows with them: past this the draw is marked <c>partial</c> instead of holding the page.
    /// </summary>
    private const int MostTickets = 2_000;

    /// <summary>The most 3 càng numbers kept of a draw, the dearest first: the page shows a handful of them.</summary>
    private const int MostTriples = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The board of <paramref name="gameId"/> (302) over the business days [<paramref name="from"/>, <paramref name="to"/>], one JSON
    /// document. For 302, each draw of <c>live</c> that has a ticket carries <c>exposure</c> as well: its money number by number.
    /// </summary>
    public async Task<string> BoardAsync(short gameId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.lode_admin_board($1, $2, $3)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
        if (gameId != ClassicGameId || JsonNode.Parse(text) is not JsonObject board)
        {
            return text;
        }

        await ExposeAsync(connection, board, cancellationToken).ConfigureAwait(false);
        return board.ToJsonString();
    }

    /// <summary>
    /// Puts on each draw of <c>live</c> that has a ticket what its tickets stake and stand to pay number by number (V852, read on the same
    /// connection). A draw with more groups or more tickets than are read is marked <c>partial</c>: what it shows is its dearest money,
    /// not all of it.
    /// </summary>
    private static async Task ExposeAsync(NpgsqlConnection connection, JsonObject board, CancellationToken cancellationToken)
    {
        if (board["live"] is not JsonArray live || live.Count == 0)
        {
            return;
        }

        var draws = await GroupsAsync(connection, cancellationToken).ConfigureAwait(false);
        foreach (var node in live)
        {
            if (node is not JsonObject draw
                || draw["stream"]?.GetValue<string>() is not { } stream
                || draw["drawKey"]?.GetValue<string>() is not { } drawKey
                || !draws.TryGetValue((stream, drawKey), out var groups))
            {
                continue;
            }

            // A group is N tickets alike: what they are exposed to is the sum of each one's, so they are counted out one by one — up to
            // the cap, which the page is told of rather than handed a part as the whole.
            var tickets = new List<Ticket>();
            var cut = false;
            foreach (var group in groups.Rows)
            {
                for (var n = 0; n < group.Tickets && !cut; n++)
                {
                    cut = tickets.Count == MostTickets;
                    if (!cut)
                    {
                        tickets.Add(group.Ticket with { TicketId = tickets.Count + 1 });
                    }
                }
            }

            if (tickets.Count == 0 || JsonSerializer.SerializeToNode(Exposure.Of(SheetLayout.Of(groups.Region), tickets), Json) is not JsonObject written)
            {
                continue;
            }

            if (written["triples"] is JsonArray triples)
            {
                while (triples.Count > MostTriples)
                {
                    triples.RemoveAt(triples.Count - 1);
                }
            }

            written["partial"] = cut || groups.Groups > groups.Rows.Count;
            draw["exposure"] = written;
        }
    }

    /// <summary>Every draw of 302 not settled yet that has a ticket, its groups of alike tickets, by (station, draw key).</summary>
    private static async Task<Dictionary<(string Stream, string DrawKey), DrawGroups>> GroupsAsync(
        NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var draws = new Dictionary<(string Stream, string DrawKey), DrawGroups>();
        await using var command = new NpgsqlCommand(
            """
            SELECT stream, draw_key, region, bet_kind, numbers, unit_stake, pay_count, rate_bp, tickets, cost, draw_groups
              FROM game.lode_admin_exposure_classic($1)
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MostGroups });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var key = (reader.GetString(0), reader.GetString(1));
            if (!draws.TryGetValue(key, out var groups))
            {
                draws[key] = groups = new DrawGroups((Region)reader.GetInt16(2), reader.GetInt64(10), []);
            }

            var alike = reader.GetInt64(8);
            groups.Rows.Add(new TicketGroup(
                new Ticket(
                    0,
                    0,
                    (BetKind)reader.GetInt16(3),
                    reader.GetFieldValue<string[]>(4),
                    reader.GetInt64(5),
                    new Price(reader.GetInt16(6), reader.GetInt64(7)),
                    reader.GetInt64(9) / Math.Max(1, alike)),
                alike));
        }

        return draws;
    }

    /// <summary>One draw's groups: the layout of its region, how many groups it has in all, and the ones read.</summary>
    private sealed record DrawGroups(Region Region, long Groups, List<TicketGroup> Rows);

    /// <summary>Tickets alike — same kind, numbers and price — as one row: the ticket each of them is, and how many there are.</summary>
    private sealed record TicketGroup(Ticket Ticket, long Tickets);
}
