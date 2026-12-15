using System.Text;
using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What the frame's core is by STRUCTURE (docs/THIET-KE-P6.md §4.2, §5.2–5.4, checks V2, V20, V26): it knows no game; a
/// table waits for its own round's money and for nothing else; nothing of it runs in a timer's callback; a game's frame is
/// turned into bytes in one file only; and no line it writes takes an exception or an exception's message. Read from the
/// sources, as <see cref="FrozenSeamsTests"/> reads the seams.
/// </summary>
public sealed partial class TableFrameCoreTests
{
    private const string Folder = "backend/src/Platform.GameHost/Tables";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Sources = new(() =>
    {
        var folder = Path.Combine(RepositoryLayout.RepositoryRoot, Folder);
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(file => RepositoryLayout.Relative(file)[(Folder.Length + 1)..], file => WithoutComments(File.ReadAllText(file)));

        // A check that looked at nothing proves nothing.
        Assert.True(files.Count >= 15, $"{files.Count} files under {Folder}");
        Assert.Contains("TableActor.cs", files.Keys);
        Assert.Contains("TableAudience.cs", files.Keys);
        Assert.Contains("Abstractions/TableGame.cs", files.Keys);
        return files;
    });

    private static IEnumerable<KeyValuePair<string, string>> Actor => Sources.Value.Where(file => file.Key.StartsWith("TableActor", StringComparison.Ordinal));

    [Fact]
    public void The_frames_core_knows_no_game()
    {
        // Not Tiến Lên, not Tài Xỉu, no game's rules, frames or host code: a game reaches the core through ITableGame alone.
        var offenders = Sources.Value
            .SelectMany(file => GameNames().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}"))
            .ToList();

        Assert.True(offenders.Count == 0, "The frame's core must not name a game:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void A_table_waits_for_its_own_rounds_money_for_its_mail_and_for_nothing_else()
    {
        // TableActor.cs and its parts: Round, Seats, Closing — and Policy (the idle policy of a waiting table, P6.4b),
        // Countdown (the second way a round starts: the p6-framework pack), Stack (the table stack's buy-in and short
        // seats: the p6-framework-2 pack), Staging (a round staged for a person: docs/THIET-KE-BOT-GAME-BAI.md §4.8) and Live
        // (the round's record so far for the admin's live view, asked of the table on its lane: docs/THIET-KE-ADMIN-GAME-BAI.md §7).
        var actor = Actor.ToList();
        Assert.Equal(9, actor.Count);
        var code = string.Join('\n', actor.Select(file => file.Value));

        // Everything a table's loop awaits: its mail, a request of its round's money (and the pause before it is sent
        // again), and its own methods.
        var own = OwnAsyncMethods().Matches(code).Select(found => found.Groups[1].Value).ToHashSet();
        string[] outside = ["_mailbox.WaitAsync", "send", "Task.Delay", "_money.QuarantineAsync"];
        var awaited = Awaits().Matches(code).Select(found => found.Groups[1].Value).ToList();
        Assert.True(awaited.Count >= 20, $"{awaited.Count} awaits read");
        Assert.Contains("send", awaited);
        var strangers = awaited.Where(target => !own.Contains(target) && !outside.Contains(target)).Distinct().ToList();
        Assert.True(strangers.Count == 0, "A table awaits something that is neither its mail nor its round's money: " + string.Join(", ", strangers));

        // The pause is the one before a money request is sent again, on the injected clock; the money is these five calls
        // (a buy-in: a seat's own money at a table of the table stack, in the table's turn).
        Assert.All(Delays().Matches(code), found => Assert.Equal("Task.Delay(_jitter.Spread(pause), _time, stop)", found.Value));
        Assert.Equal(
            ["BuyInAsync", "HoldAsync", "QuarantineAsync", "SettleAsync", "VoidAsync"],
            MoneyCalls().Matches(code).Select(found => found.Groups[1].Value).Distinct().Order());

        // And it is HANDED nothing else of the store: no seat registry, no slots, no ledger, no database, no bus.
        var handed = Forbidden().Matches(code).Select(found => found.Value).Distinct().ToList();
        Assert.True(handed.Count == 0, "A table is handed more than its round's money: " + string.Join(", ", handed));
        Assert.Contains("ITableMoney Money", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_of_the_frames_core_runs_in_a_timers_callback()
    {
        // A deadline is a message on a table's internal lane, written from a supervised loop: no timer, no token source
        // with a delay, no registered callback anywhere under Tables/.
        var offenders = Sources.Value
            .SelectMany(file => TimerCallbacks().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}"))
            .ToList();

        Assert.True(offenders.Count == 0, "A callback that runs when time is up:\n" + string.Join('\n', offenders));
        Assert.Contains("Task.Delay(WholeMilliseconds(until), time, woken.Token)", Sources.Value["TableClock.cs"], StringComparison.Ordinal);
    }

    [Fact]
    public void A_games_frame_is_turned_into_bytes_in_one_file_only()
    {
        // TableAudience decides who hears a narration, and takes a seat frame's recipient from the frame itself: no other
        // file may take a game's frame apart.
        var callers = Sources.Value.Where(file => file.Value.Contains(".ToWire()", StringComparison.Ordinal)).Select(file => file.Key).ToList();

        Assert.Equal(["TableAudience.cs"], callers);
    }

    [Fact]
    public void No_line_the_tables_write_takes_an_exception_or_an_exceptions_message()
    {
        // A game's rules name cards in their exceptions' messages; a round in progress leaves no card in a log.
        var log = Sources.Value["TableLog.cs"];
        var lines = LogMethods().Matches(log);
        Assert.True(lines.Count >= 8, $"{lines.Count} log lines read");
        Assert.All(lines, line => Assert.DoesNotContain("Exception", line.Groups[1].Value, StringComparison.Ordinal));

        var offenders = Sources.Value
            .SelectMany(file => ExceptionText().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}"))
            .ToList();
        Assert.True(offenders.Count == 0, "An exception's own words, or a line written past TableLog:\n" + string.Join('\n', offenders));
    }

    [GeneratedRegex(@"TienLen|TaiXiu|\bGames\s*\.|Platform\.GameHost\.Games|Platform\.Protocol\.(?!Tables\b)\w+", RegexOptions.CultureInvariant)]
    private static partial Regex GameNames();

    [GeneratedRegex(@"\b(?:private|internal|public)\s+(?:static\s+)?(?:async\s+)?(?:Value)?Task(?:<.*?>)?\s+(\w+)\s*[<(]", RegexOptions.CultureInvariant)]
    private static partial Regex OwnAsyncMethods();

    [GeneratedRegex(@"\bawait\s+([\w.]+)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex Awaits();

    [GeneratedRegex(@"Task\s*\.\s*Delay\s*\([^;]*\)(?=;)", RegexOptions.CultureInvariant)]
    private static partial Regex Delays();

    [GeneratedRegex(@"_money\s*\.\s*(\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyCalls();

    [GeneratedRegex(@"\bISeatRegistry\b|\bITableSlots\b|\bILedger\b|\bNpgsql\w*|\bDbContext\b|\bIClusterBus\b|\bDatabaseWork\b|\bDatabaseGate\b", RegexOptions.CultureInvariant)]
    private static partial Regex Forbidden();

    [GeneratedRegex(@"\bnew\s+Timer\b|\bCreateTimer\s*\(|\bCancelAfter\s*\(|new\s+CancellationTokenSource\s*\(\s*[^)\s]|\.\s*Register\s*\(|\bPeriodicTimer\b", RegexOptions.CultureInvariant)]
    private static partial Regex TimerCallbacks();

    [GeneratedRegex(@"\[LoggerMessage[^\]]*\]\s*public\s+static\s+partial\s+void\s+\w+\s*\(([^)]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex LogMethods();

    [GeneratedRegex(@"\.\s*Message\b|\.\s*Log(?:Error|Warning|Information|Critical|Debug|Trace)?\s*\(|\bex(?:ception)?\s*\.\s*ToString\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex ExceptionText();

    /// <summary>
    /// Line comments (documentation comments among them) and block comments removed; a string or character literal is
    /// copied whole, so that a "//" inside one stays code. (As <see cref="FrozenSeamsTests"/> reads the seams.)
    /// </summary>
    private static string WithoutComments(string source)
    {
        var code = new StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }

                code.Append('\n');
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 1;
                code.Append(' ');
            }
            else if (c is '"' or '\'')
            {
                var start = i++;
                while (i < source.Length && source[i] != c)
                {
                    i += source[i] == '\\' ? 2 : 1;
                }

                code.Append(source, start, Math.Min(i, source.Length - 1) - start + 1);
            }
            else
            {
                code.Append(c);
            }
        }

        return code.ToString();
    }
}
