using System.Globalization;
using System.Text.RegularExpressions;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Every foreign key into a table P7b deletes from (docs/THIET-KE-VONG-DOI-DU-LIEU.md §16.4, B2). The two compaction functions —
/// ledger.compact_rounds and ledger.compact_card_tables — delete a batch's rows children first, each table in one statement; a key
/// from a table a batch leaves behind refuses the batch whole (23503) the night a row it names comes under the 30 days. That is how
/// P7b stopped at Lô Đề for 11 nights (lode_result_override_draw_id_fkey, 2026-11-29 to 12-09, fixed by V555): nothing read the keys
/// against the functions until production did.
/// <para>
/// The keys are read from pg_constraint and the deletes from the functions as the database holds them (pg_get_functiondef), batch kind
/// by batch kind: wherever a function deletes the table a key names, it deletes the key's own table in the same batch, before it. A
/// key it does not handle so — ON DELETE CASCADE or SET NULL among them: P7b counts every row it deletes and changes none — is named
/// in <see cref="Kept"/> with what keeps its rows out of every batch, read from the functions too, or this test is red, naming it.
/// </para>
/// </summary>
public sealed class CompactionForeignKeyTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The keys P7b's deletes meet, all handled. The scan sees them: at least the 54 keys into a batch's rounds, its transactions and
    /// its accounts that V555's review counted on production by hand, and one known key of each sort — into a round, into a round's
    /// child, between two children of one batch, into the ledger, into the card tables and the two kept ones.
    /// </summary>
    [Fact]
    public async Task Every_foreign_key_into_what_P7b_deletes_is_handled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var functions = await FunctionsAsync(db);
        var (seen, problems) = Check(functions, await KeysAsync(db));

        Assert.True(seen.Count >= 54, $"the scan saw {seen.Count} keys into what P7b deletes: fewer than V555's review counted on production");
        foreach (var known in new[]
                 {
                     "lode_result_override_draw_id_fkey", "lode_ticket_draw_id_fkey", "fk_bet_position", "fk_banca_kill_bullet",
                     "entry_transaction_id_fkey", "entry_account_id_fkey", "card_seat_table_id_fkey", "card_buy_in_seat_row_id_fkey",
                     "card_report_table_id_fkey", "compaction_account_account_id_fkey", "taixiu_md5_round_round_id_fkey",
                     "house_fund_account_id_fkey",
                 })
        {
            Assert.Contains(known, seen);
        }

        Assert.True(problems.Count == 0, "keys P7b's deletes do not handle:\n" + string.Join('\n', problems));
    }

    /// <summary>
    /// The check reads the functions it is given: V509's ledger.compact_rounds, the definition production ran from 2026-11-25 to V555,
    /// is red with the key it forgot (Lô Đề's set results) and the ones later tables brought (V581: MD5's commitments; V1009: the gates
    /// a Sicbo Super round raised), and no other.
    /// </summary>
    [Fact]
    public async Task The_definition_before_V555_is_caught_by_the_key_it_forgot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var v509 = KeptJackpotPopTests.CompactRoundsDefinitions().Single(d => d.Id == "20261125109000_KeptJackpotPops");
        var functions = await FunctionsAsync(db) with { Rounds = KeptJackpotPopTests.FunctionOf(v509.Sql, KeptJackpotPopTests.CompactRoundsDefinition) };

        var (_, problems) = Check(functions, await KeysAsync(db));

        Assert.Equal(
            ["lode_result_override_draw_id_fkey", "sicbo_round_rich_gate_round_id_fkey", "taixiu_md5_round_round_id_fkey"],
            problems.Select(p => p[..p.IndexOf(':', StringComparison.Ordinal)]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The order and the keepers count too. A child the loop deletes after its parent (Bắn Cá's catches after their bullets) is red with
    /// the key between them; a reported card table offered to a batch is red with the report's key.
    /// </summary>
    [Fact]
    public async Task A_child_deleted_after_its_parent_and_a_kept_key_without_its_keeper_are_caught()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var functions = await FunctionsAsync(db);
        var keys = await KeysAsync(db);

        const string kill = "WHEN 'game.banca_kill' THEN 1";
        Assert.Single(Regex.Matches(functions.Rounds, Regex.Escape(kill)));
        var late = functions with { Rounds = functions.Rounds.Replace(kill, "WHEN 'game.banca_kill' THEN 7", StringComparison.Ordinal) };
        var (_, lateProblems) = Check(late, keys);
        Assert.Contains(lateProblems, p => p.StartsWith("fk_banca_kill_bullet: ", StringComparison.Ordinal));
        Assert.All(lateProblems, p => Assert.Contains("game.banca_kill", p, StringComparison.Ordinal));

        Assert.Single(Regex.Matches(functions.CompactableCardTables, Regex.Escape(ReportKeepsATable)));
        var reported = functions with { CompactableCardTables = functions.CompactableCardTables.Replace(ReportKeepsATable, "true", StringComparison.Ordinal) };
        var (_, reportedProblems) = Check(reported, keys);
        var problem = Assert.Single(reportedProblems);
        Assert.StartsWith("card_report_table_id_fkey: ", problem, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------------------------------------------------------------
    // The check
    // -----------------------------------------------------------------------------------------------------------------------------

    /// <summary>A reported table stays whole (V506, ledger.compactable_card_tables' rule 5).</summary>
    private const string ReportKeepsATable = "NOT EXISTS (SELECT 1 FROM game.card_report AS p WHERE p.table_id = t.id)";

    /// <summary>What a batch records of each account (V016) leaves out the batch's own escrows, the only accounts it deletes.</summary>
    private const string EscrowsLeftOut = "AND NOT (a.kind IS NOT DISTINCT FROM escrow_kind AND a.owner_id = ANY (p_round_ids))";

    /// <summary>The only accounts ledger.compact_rounds deletes: the batch's escrows, of its kind's escrow kind.</summary>
    private const string EscrowsDeleted = "DELETE FROM ledger.account AS a WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);";

    /// <summary>The escrow kind of each kind of batch, as ledger.compact_rounds declares it.</summary>
    private static readonly Regex EscrowKinds = new(@"escrow_kind\s+smallint := CASE p_reference_kind(?<cases>[^;]*?) END;", RegexOptions.CultureInvariant);

    /// <summary>
    /// The keys no batch deletes the rows of, by name, with their two tables and what keeps their rows out of every batch: null while it
    /// holds, the reason it no longer does.
    /// </summary>
    private static readonly Dictionary<string, Keeper> Kept = new(StringComparer.Ordinal)
    {
        // A report is evidence (V013): ledger.compactable_card_tables never offers a reported table, so no batch deletes one.
        ["card_report_table_id_fkey"] = new("game.card_report", "game.card_table", f =>
            f.CompactableCardTables.Contains(ReportKeepsATable, StringComparison.Ordinal)
                ? null
                : "ledger.compactable_card_tables no longer keeps a reported table whole"),

        // The record of what left each account stays; ledger.compact_rounds deletes only the batch's escrows and records every account
        // but those, ledger.compact_card_tables deletes no account.
        ["compaction_account_account_id_fkey"] = new("ledger.compaction_account", "ledger.account", f =>
            !f.Rounds.Contains(EscrowsLeftOut, StringComparison.Ordinal)
                ? "ledger.compact_rounds no longer leaves the escrows it deletes out of what it records"
                : f.CardTables.Contains("DELETE FROM ledger.account", StringComparison.Ordinal)
                    ? "ledger.compact_card_tables deletes accounts, which what it records may name"
                    : null),

        // A house fund (V581) stays: ledger.compact_rounds deletes only the batch's escrows, by kinds none of which is a fund's (75), and
        // ledger.compact_card_tables deletes no account.
        ["house_fund_account_id_fkey"] = new("game.house_fund", "ledger.account", f =>
            !f.Rounds.Contains(EscrowsDeleted, StringComparison.Ordinal) || Regex.Count(f.Rounds, @"DELETE FROM ledger\.account\b") != 1
                ? "ledger.compact_rounds deletes accounts other than the batch's escrows"
                : EscrowKinds.Match(f.Rounds) is not { Success: true } kinds
                    ? "ledger.compact_rounds no longer declares its escrow kinds as this reads them"
                    : Regex.Matches(kinds.Groups["cases"].Value, @"THEN (\d+)").Any(m => m.Groups[1].Value == ((short)AccountKind.HouseFund).ToString(CultureInfo.InvariantCulture))
                        ? "an escrow kind of ledger.compact_rounds is a house fund's"
                        : f.CardTables.Contains("DELETE FROM ledger.account", StringComparison.Ordinal)
                            ? "ledger.compact_card_tables deletes accounts, a fund among them maybe"
                            : null),
    };

    /// <summary>A batch's game rows in ledger.compact_rounds: one jsonb object per kind of batch, each table with what it counts.</summary>
    private static readonly Regex GameRows = new(@"jsonb_build_object\((?<list>.*?)\)\s*INTO game_rows",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>A table named in a string literal.</summary>
    private static readonly Regex Literal = new(@"'(?<table>(?:game|ledger)\.[a-z0-9_]+)'", RegexOptions.CultureInvariant);

    /// <summary>The tables the loop leaves for after the ledger's rows: a batch's rounds.</summary>
    private static readonly Regex SkippedByTheLoop = new(@"IF game_table IN \((?<list>[^)]*)\) THEN\s+CONTINUE",
        RegexOptions.CultureInvariant);

    /// <summary>The order the loop deletes its tables in: a rank each, the rest one rank.</summary>
    private static readonly Regex OrderOfTheLoop = new(@"ORDER BY CASE k\b(?<cases>.*?)\bELSE (?<else>\d+) END",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex RankOfATable = new(@"WHEN '(?<table>game\.[a-z0-9_]+)' THEN (?<rank>\d+)", RegexOptions.CultureInvariant);

    /// <summary>A delete the function names its table in (the loop's is dynamic: DELETE FROM %s).</summary>
    private static readonly Regex StaticDelete = new(@"DELETE FROM (?<table>(?:game|ledger)\.[a-z0-9_]+)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The keys into what the functions delete, by name, and what is wrong with each that is not handled: a key's table deleted in every
    /// batch that deletes the table it names, and before it — a key within one table goes in one statement — or the key kept.
    /// </summary>
    private static (List<string> Seen, List<string> Problems) Check(Functions functions, IReadOnlyList<Key> keys)
    {
        var batches = RoundsBatches(functions.Rounds).Append(CardTablesBatch(functions.CardTables)).ToList();
        var deleted = batches.SelectMany(b => b.Deletes.Keys).ToHashSet(StringComparer.Ordinal);
        var seen = new List<string>();
        var problems = new List<string>();
        foreach (var key in keys.Where(k => deleted.Contains(k.Referenced)))
        {
            seen.Add(key.Name);
            var at = $"{key.Name}: {key.Referencing} → {key.Referenced}";
            if (Kept.TryGetValue(key.Name, out var keeper) && keeper.Referencing == key.Referencing && keeper.Referenced == key.Referenced)
            {
                if (keeper.Broken(functions) is { } broken)
                {
                    problems.Add($"{at}: kept, but {broken}");
                }

                continue;
            }

            if (key.OnDelete is not ("a" or "r"))
            {
                problems.Add($"{at}: ON DELETE {key.OnDelete} deletes or changes rows no batch counts");
                continue;
            }

            if (key.Referencing == key.Referenced)
            {
                continue;
            }

            foreach (var batch in batches.Where(b => b.Deletes.ContainsKey(key.Referenced)))
            {
                if (!batch.Deletes.TryGetValue(key.Referencing, out var child))
                {
                    problems.Add($"{at}: {batch.Function} deletes {key.Referenced} in a batch of {batch.Rounds}, never {key.Referencing}");
                }
                else if (!child.IsBefore(batch.Deletes[key.Referenced]))
                {
                    problems.Add($"{at}: {batch.Function} deletes {key.Referencing} in a batch of {batch.Rounds} after {key.Referenced}, or with no order between them");
                }
            }
        }

        return (seen, problems);
    }

    /// <summary>
    /// ledger.compact_rounds' batches, one per kind: the game rows its loop deletes (in the loop's order), then the ledger's (entries,
    /// transactions, escrows) and the rounds, each by its own statement, in the body's order.
    /// </summary>
    private static List<Batch> RoundsBatches(string body)
    {
        var loop = body.IndexOf("FOR game_table, counted IN", StringComparison.Ordinal);
        Assert.True(loop > 0, "ledger.compact_rounds deletes a batch's game rows in one loop");
        var order = OrderOfTheLoop.Match(body, loop);
        Assert.True(order.Success, "the loop orders its tables by one CASE");
        var ranks = RankOfATable.Matches(order.Groups["cases"].Value)
            .ToDictionary(m => m.Groups["table"].Value, m => int.Parse(m.Groups["rank"].Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
        var otherwise = int.Parse(order.Groups["else"].Value, CultureInfo.InvariantCulture);
        var skipped = SkippedByTheLoop.Match(body, loop);
        Assert.True(skipped.Success, "the loop leaves a batch's rounds for after the ledger's rows");
        var rounds = Literals(skipped.Groups["list"].Value).ToHashSet(StringComparer.Ordinal);
        var statics = StaticDeletes(body);

        var batches = new List<Batch>();
        foreach (Match list in GameRows.Matches(body))
        {
            var deletes = new Dictionary<string, Step>(StringComparer.Ordinal);
            string? round = null;
            foreach (var table in Literals(list.Groups["list"].Value))
            {
                if (rounds.Contains(table))
                {
                    Assert.True(statics.TryGetValue(table, out var at), $"ledger.compact_rounds counts {table} but never deletes it");
                    deletes[table] = new Step(at, 0);
                    round = table;
                }
                else
                {
                    deletes[table] = new Step(loop, ranks.GetValueOrDefault(table, otherwise));
                }
            }

            foreach (var ledger in new[] { "ledger.entry", "ledger.transaction", "ledger.account" })
            {
                if (statics.TryGetValue(ledger, out var at))
                {
                    deletes[ledger] = new Step(at, 0);
                }
            }

            Assert.NotNull(round);
            batches.Add(new Batch("ledger.compact_rounds", round, deletes));
        }

        // The parse sees the batches: a kind per game family, Lô Đề's draws with their tickets.
        Assert.True(batches.Count >= 20, $"ledger.compact_rounds read as {batches.Count} kinds of batch");
        var draws = Assert.Single(batches, b => b.Rounds == "game.lode_draw");
        Assert.Contains("game.lode_ticket", draws.Deletes.Keys);
        return batches;
    }

    /// <summary>ledger.compact_card_tables' one batch: each table by its own statement, in the body's order.</summary>
    private static Batch CardTablesBatch(string body)
    {
        var deletes = StaticDeletes(body).ToDictionary(d => d.Key, d => new Step(d.Value, 0), StringComparer.Ordinal);
        Assert.Contains("game.card_table", deletes.Keys);
        return new Batch("ledger.compact_card_tables", "game.card_table", deletes);
    }

    private static IEnumerable<string> Literals(string text) => Literal.Matches(text).Select(m => m.Groups["table"].Value);

    /// <summary>Each table a function deletes by name, at its first such statement.</summary>
    private static Dictionary<string, int> StaticDeletes(string body) =>
        StaticDelete.Matches(body)
            .GroupBy(m => m.Groups["table"].Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Min(m => m.Index), StringComparer.Ordinal);

    private static async Task<Functions> FunctionsAsync(TestDatabase db) => new(
        await db.ScalarAsync<string>("SELECT pg_get_functiondef('ledger.compact_rounds(bigint, smallint, bigint[])'::regprocedure)"),
        await db.ScalarAsync<string>("SELECT pg_get_functiondef('ledger.compact_card_tables(bigint, bigint[])'::regprocedure)"),
        await db.ScalarAsync<string>("SELECT pg_get_functiondef('ledger.compactable_card_tables(timestamptz)'::regprocedure)"));

    /// <summary>Every foreign key, as declared (a partition's copy of its parent's key left out), with its two tables.</summary>
    private static async Task<List<Key>> KeysAsync(TestDatabase db)
    {
        const string sql = """
            SELECT c.conname::text, rn.nspname || '.' || r.relname, fn.nspname || '.' || f.relname, c.confdeltype::text
              FROM pg_catalog.pg_constraint AS c
              JOIN pg_catalog.pg_class AS r ON r.oid = c.conrelid
              JOIN pg_catalog.pg_namespace AS rn ON rn.oid = r.relnamespace
              JOIN pg_catalog.pg_class AS f ON f.oid = c.confrelid
              JOIN pg_catalog.pg_namespace AS fn ON fn.oid = f.relnamespace
             WHERE c.contype = 'f' AND c.conparentid = 0
             ORDER BY 1, 2
            """;
        await using var command = db.Admin.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var keys = new List<Key>();
        while (await reader.ReadAsync(Ct))
        {
            keys.Add(new Key(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }

        return keys;
    }

    /// <summary>The two compaction functions and the one that picks the card tables, as the database holds them.</summary>
    private sealed record Functions(string Rounds, string CardTables, string CompactableCardTables);

    /// <summary>A foreign key: its name, its table, the table it names and its ON DELETE action (pg_constraint.confdeltype).</summary>
    private sealed record Key(string Name, string Referencing, string Referenced, string OnDelete);

    private sealed record Keeper(string Referencing, string Referenced, Func<Functions, string?> Broken);

    /// <summary>One kind of batch of a function: its rounds' table and where it deletes each table.</summary>
    private sealed record Batch(string Function, string Rounds, IReadOnlyDictionary<string, Step> Deletes);

    /// <summary>
    /// Where a batch deletes a table: the statement's place in the body, then — within the loop — the table's rank. Two tables of one
    /// rank have no order between them.
    /// </summary>
    private readonly record struct Step(int At, int Rank)
    {
        public bool IsBefore(Step other) => At != other.At ? At < other.At : Rank < other.Rank;
    }
}
