using Games.LoDe;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LoDe;

/// <summary>A station of Lô Đề (302) as game.lode_station has it: who it is, the days it draws on, how the sources name it.</summary>
/// <param name="Id">Its number on the generation-B wire (V851): what /lotte/cities answers and an order's city_id names.</param>
/// <param name="Weekdays">The ISO days of the week it draws on, 1 Monday … 7 Sunday.</param>
public sealed record LoDeStation(short Id, string Code, string Name, Region Region, IReadOnlySet<int> Weekdays, int Ord, string XsktName, string MinhNgocName)
{
    public bool DrawsOn(DateOnly day) => Weekdays.Contains(day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek);
}

/// <summary>A station's sheet of a day as game.lode_sheet keeps it, for good.</summary>
public sealed record LoDeKeptSheet(string Station, DateOnly Day, PrizeSheet Sheet, LoDeSheetSource From);

/// <summary>One reading of one source's region page, as game.lode_sheet_fetch logs it.</summary>
/// <param name="Source">1 xskt.com.vn · 2 minhngoc.net.vn.</param>
/// <param name="HttpStatus">The answer's status; 0 when none came.</param>
public sealed record LoDeSheetFetch(short Source, Region Region, int HttpStatus, byte[]? BodySha256, int Sheets, IReadOnlyList<string> Problems, string? Failure);

/// <summary>A sheet to keep for a station's day differs from the one kept: the results read are not the ones recorded (CLAUDE.md rule 16).</summary>
public sealed class LoDeSheetMismatchException(string station, DateOnly day, PrizeSheet kept, PrizeSheet offered)
    : InvalidOperationException($"{station} {day:yyyy-MM-dd}: the kept sheet is {kept}, and {offered} was offered for it; nothing was written.");

/// <summary>
/// What only Lô Đề (302) keeps (docs/THIET-KE-LO-DE.md §5.2, V132): its stations, the state lottery's sheets — one a station a
/// day, kept for good, as the results calendar reaches back without end — and a log of every reading of the two sources.
/// The runtime role inserts sheets and readings and never updates or deletes either (no grant); each statement is bounded by
/// <see cref="Statement"/>.
/// </summary>
public sealed class LoDeClassicStore(NpgsqlDataSource dataSource)
{
    public static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    /// <summary>The most problems of a reading the log keeps: the first few say what changed.</summary>
    public const int LoggedProblems = 10;

    /// <summary>Every station, by region then its place among a day's.</summary>
    public async Task<IReadOnlyList<LoDeStation>> ReadStationsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, code, name, region, weekdays, ord, xskt_name, minhngoc_name FROM game.lode_station ORDER BY region, ord, code",
            Statement);
        var stations = new List<LoDeStation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            stations.Add(new LoDeStation(
                reader.GetInt16(0),
                reader.GetString(1),
                reader.GetString(2),
                (Region)reader.GetInt16(3),
                reader.GetFieldValue<short[]>(4).Select(day => (int)day).ToHashSet(),
                reader.GetInt16(5),
                reader.GetString(6),
                reader.GetString(7)));
        }

        return stations;
    }

    /// <summary>The kept sheet of <paramref name="station"/>'s <paramref name="day"/>; null when none is kept yet.</summary>
    public async Task<LoDeKeptSheet?> ReadSheetAsync(string station, DateOnly day, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT station, day, region, sheet, sheet_from FROM game.lode_sheet WHERE station = $1 AND day = $2",
            Statement);
        command.Parameters.Add(Text(station));
        command.Parameters.Add(Date(day));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? KeptOf(reader) : null;
    }

    /// <summary>Every sheet kept for <paramref name="day"/>, by station.</summary>
    public async Task<IReadOnlyList<LoDeKeptSheet>> ReadSheetsOfDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT station, day, region, sheet, sheet_from FROM game.lode_sheet WHERE day = $1 ORDER BY station",
            Statement);
        command.Parameters.Add(Date(day));
        var sheets = new List<LoDeKeptSheet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sheets.Add(KeptOf(reader));
        }

        return sheets;
    }

    /// <summary>
    /// The sheets kept for <paramref name="station"/>, newest day first, at most <paramref name="count"/>: what the numbers'
    /// statistics are counted from (/lotte/stats, contract §3.6).
    /// </summary>
    public async Task<IReadOnlyList<PrizeSheet>> ReadRecentSheetsAsync(string station, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        await using var command = dataSource.CreateCommand(
            "SELECT station, day, region, sheet, sheet_from FROM game.lode_sheet WHERE station = $1 ORDER BY day DESC LIMIT $2",
            Statement);
        command.Parameters.Add(Text(station));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = count });
        var sheets = new List<PrizeSheet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sheets.Add(KeptOf(reader).Sheet);
        }

        return sheets;
    }

    /// <summary>The newest day a sheet is kept for, any station; null when none is.</summary>
    public async Task<DateOnly?> ReadLastSheetDayAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT max(day) FROM game.lode_sheet", Statement);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && !reader.IsDBNull(0) ? reader.GetFieldValue<DateOnly>(0) : null;
    }

    /// <summary>
    /// Keeps <paramref name="sheet"/> as <paramref name="station"/>'s <paramref name="day"/> — once: kept already, the kept one is
    /// returned when it is the same, and <see cref="LoDeSheetMismatchException"/> thrown when it is not (nothing written).
    /// </summary>
    public async Task<LoDeKeptSheet> KeepSheetAsync(string station, Region region, DateOnly day, PrizeSheet sheet, LoDeSheetSource from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (from is not (LoDeSheetSource.Sources or LoDeSheetSource.Confirmed))
        {
            throw new ArgumentOutOfRangeException(nameof(from), from, "Lô Đề keeps only the state's results: read from the sources or confirmed by hand.");
        }

        await using var command = dataSource.CreateCommand(
            """
            WITH kept AS (
                INSERT INTO game.lode_sheet (station, region, day, sheet, sheet_from)
                VALUES ($1, $2, $3, $4, $5)
                ON CONFLICT (station, day) DO NOTHING
                RETURNING station, day, region, sheet, sheet_from)
            SELECT station, day, region, sheet, sheet_from FROM kept
            UNION ALL
            SELECT s.station, s.day, s.region, s.sheet, s.sheet_from FROM game.lode_sheet AS s
             WHERE s.station = $1 AND s.day = $3 AND NOT EXISTS (SELECT FROM kept)
            """,
            Statement);
        command.Parameters.Add(Text(station));
        command.Parameters.Add(Smallint((short)region));
        command.Parameters.Add(Date(day));
        command.Parameters.Add(Texts(sheet.Numbers));
        command.Parameters.Add(Smallint((short)from));
        LoDeKeptSheet kept;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // Neither inserted nor there: a delete in between, which no role may do. Say it, never take it for kept.
                throw new InvalidOperationException($"{station} {day:yyyy-MM-dd}: the sheet was neither kept nor found.");
            }

            kept = KeptOf(reader);
        }

        return kept.Sheet.Equals(sheet) ? kept : throw new LoDeSheetMismatchException(station, day, kept.Sheet, sheet);
    }

    /// <summary>Logs one reading of a source: its first <see cref="LoggedProblems"/> problems.</summary>
    public async Task LogFetchAsync(LoDeSheetFetch fetch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.lode_sheet_fetch (source, region, http_status, body_sha256, sheets, problems, failure)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            """,
            Statement);
        command.Parameters.Add(Smallint(fetch.Source));
        command.Parameters.Add(Smallint((short)fetch.Region));
        command.Parameters.Add(Smallint((short)Math.Clamp(fetch.HttpStatus, 0, 999)));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)fetch.BodySha256 ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = fetch.Sheets });
        command.Parameters.Add(Texts(fetch.Problems.Take(LoggedProblems)));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)fetch.Failure ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LoDeKeptSheet KeptOf(NpgsqlDataReader reader) => new(
        reader.GetString(0),
        reader.GetFieldValue<DateOnly>(1),
        new PrizeSheet(SheetLayout.Of((Region)reader.GetInt16(2)), reader.GetFieldValue<string[]>(3)),
        (LoDeSheetSource)reader.GetInt16(4));

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Date(DateOnly value) => new() { NpgsqlDbType = NpgsqlDbType.Date, Value = value };

    private static NpgsqlParameter Texts(IEnumerable<string> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = values.ToArray() };
}
