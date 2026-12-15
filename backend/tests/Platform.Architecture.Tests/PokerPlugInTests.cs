using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What Poker is behind the card tables by STRUCTURE (docs/THIET-KE-POKER.md §4; the checks LiengPlugInTests makes of Liêng):
/// the whole state of a round — every hole and the whole board — is named in the rules and in the round's own file and
/// nowhere else; a frame for one seat takes its cards from that seat's view of the round, and a frame for everybody holds no
/// view and no hole — the cards it may carry are those of the rules' own events (the board a street turned, the hands a
/// showdown made public), and the deal's event, which holds every hole, reaches the seats that watch as its seat numbers
/// only; and the game's classes write no log line and reach no socket, no ledger and no account. Read from the sources.
/// Behind these pins are the scans of every frame of hundreds of rounds at real tables, and the same round played with
/// other hidden cards (Platform.GameHost.Tests, PokerTableRunTests).
/// </summary>
public sealed partial class PokerPlugInTests
{
    private const string Rules = "backend/src/Games.Poker/";
    private const string Game = "backend/src/Platform.GameHost/Games/Poker/";
    private const string Frames = "backend/src/Platform.Protocol/Poker/";
    private const string Round = Game + "PokerRound.cs";

    /// <summary>
    /// What a frame for ONE seat may be built from beside its seat's view: who sits where, the table's plain snapshot, a time, and how
    /// the table's wire draws its frames (<c>TableWireKind</c>, docs/cong/go88/HOP-DONG-POKER.md §0). No card is in any of them.
    /// </summary>
    private static readonly string[] BesideAView = ["ImmutableArray<DealtSeat>", "TableSnapshot", "TimeSpan", "TableWireKind"];

    /// <summary>
    /// What a frame for EVERYBODY may hold: who sits where, the settlement's rows, the seat numbers of a deal, the rules' own events of a
    /// move, a street and a round's end, and how the table's wire draws its frames.
    /// </summary>
    private static readonly string[] PublicValues = ["ImmutableArray<DealtSeat>", "ImmutableArray<SeatPayout>", "DealMarks", "SeatActed", "StreetDealt", "RoundFinished", "PublicView", "TableSnapshot", "TimeSpan", "TableWireKind"];

    /// <summary>What only the rules make: how a round ended, and everything they say happened in one.</summary>
    private static readonly string[] MadeByTheRules = ["RoundOutcome", "RoundDealt", "SeatActed", "StreetDealt", "RoundFinished"];

    /// <summary>Every question the round's file asks the rules, in the file's order: each about the setup it was given or about its own state.</summary>
    private static readonly string[] AskedOfTheRules =
        ["Start(setup", "Apply(_state", "RunOut(_state", "TimeoutMove(_state", "Apply(_state", "ViewOf(_state", "PublicOf(_state", "ViewOf(state"];

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Sources = new(() =>
    {
        var root = Path.Combine(RepositoryLayout.BackendRoot, "src");
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(RepositoryLayout.Relative, file => WithoutComments(File.ReadAllText(file)));

        // A check that looked at nothing proves nothing.
        Assert.True(files.Count > 150, $"{files.Count} source files read");
        Assert.Contains(Round, files.Keys);
        Assert.Contains(Game + "PokerFrameTypes.cs", files.Keys);
        Assert.Contains(Rules + "Round.cs", files.Keys);
        Assert.Contains(Rules + "Settlement.cs", files.Keys);
        Assert.Contains(Frames + "PokerFrames.cs", files.Keys);
        return files;
    });

    /// <summary>
    /// The structure a frame for everybody stands on: an outcome or an event of a round cannot be made outside the rules,
    /// nor copied there with something changed — one constructor, internal; nothing to set from outside; and the rules
    /// open their internals to their own tests and to nobody else.
    /// </summary>
    [Fact]
    public void A_rounds_outcome_and_its_events_are_made_by_the_rules_alone()
    {
        var rules = Sources.Value[Rules + "Round.cs"] + Sources.Value[Rules + "Settlement.cs"];
        foreach (var type in MadeByTheRules)
        {
            var declared = new Regex($@"\bpublic\s+sealed\s+record\s+(?<name>{type})\b(?<head>[^{{;]*)", RegexOptions.CultureInvariant).Match(rules);
            Assert.True(declared.Success && !declared.Groups["head"].Value.Contains('('), $"{type} is a record whose head takes its values: anybody makes one");
            var body = Body(rules, declared);
            Assert.Equal([$"internal {type}("], new Regex($@"(?:\w+\s+)?\b{type}\s*\(", RegexOptions.CultureInvariant).Matches(body).Select(found => found.Value));
            Assert.DoesNotMatch(Settable(), body);
        }

        // The one value that carries a hole out of the rules while a round is played: made by the rules alone, of the seat asked.
        var view = Sources.Value[Rules + "RoundView.cs"];
        Assert.Matches(@"\bpublic\s+sealed\s+class\s+RoundView\b", view);
        Assert.Equal(["internal RoundView("], new Regex(@"(?:\w+\s+)?\bRoundView\s*\(", RegexOptions.CultureInvariant).Matches(view).Select(found => found.Value));
        Assert.DoesNotMatch(Settable(), view);

        var project = File.ReadAllText(Path.Combine(RepositoryLayout.BackendRoot, "src", "Games.Poker", "Games.Poker.csproj"));
        Assert.Equal(["Games.Poker.Tests"], OpenedTo().Matches(project).Select(found => found.Groups["to"].Value));
        Assert.DoesNotContain(Sources.Value, file => file.Key.StartsWith(Rules, StringComparison.Ordinal) && file.Value.Contains("InternalsVisibleTo", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_card_of_a_round_is_named_in_the_rules_and_in_the_rounds_own_file_and_nowhere_else()
    {
        var named = Sources.Value.Where(file => WholeRound().IsMatch(file.Value)).Select(file => file.Key).ToList();
        Assert.Contains(Round, named);
        // The admin's round history reads a settled round's record by name (BackofficeReplayTests): the one file let through.
        var leaked = named.Where(file => !file.StartsWith(Rules, StringComparison.Ordinal) && file != Round && file != BackofficeReplayTests.File).ToList();
        Assert.True(leaked.Count == 0, "Poker's round state is named outside its rules and its round:\n" + string.Join('\n', leaked));

        // And there they are private: a field, a parameter of a private member, a local — nothing a table, a frame or a log
        // line could read a card through.
        var open = Sources.Value[Round].Split('\n')
            .Where(line => WholeRound().IsMatch(line) && Open().IsMatch(line))
            .Select(line => line.Trim())
            .ToList();
        Assert.True(open.Count == 0, "The round shows its state:\n" + string.Join('\n', open));
        Assert.Contains("private readonly PokerRoundState _state;", Sources.Value[Round], StringComparison.Ordinal);
        Assert.Contains("private readonly PokerRoundTranscript _transcript;", Sources.Value[Round], StringComparison.Ordinal);
    }

    [Fact]
    public void A_frame_for_one_seat_takes_its_cards_from_that_seats_view_and_a_frame_for_everybody_holds_no_view_and_no_hole()
    {
        var code = string.Join('\n', Sources.Value.Where(file => IsPokers(file.Key)).Select(file => file.Value));

        var seatFrames = FrameRecords().Matches(code).Where(found => found.Groups["base"].Value == "SeatFrame").ToList();
        Assert.Equal(["DealFrame", "ResumeFrame"], seatFrames.Select(found => found.Groups["name"].Value).Order());
        Assert.Equal(seatFrames.Count, DerivedFrom("SeatFrame").Count(code));
        foreach (var frame in seatFrames)
        {
            var values = Values(frame.Groups["values"].Value);
            Assert.True(values[0] == ("RoundView", "View"), $"{frame.Groups["name"].Value} is built from {values[0]}");
            Assert.All(values.Skip(1), value => Assert.True(BesideAView.Contains(value.Type), $"{frame.Groups["name"].Value} is given a {value.Type}"));
            Assert.Contains("public override int Seat => View.Seat;", Body(code, frame), StringComparison.Ordinal);
        }

        var tableFrames = FrameRecords().Matches(code).Where(found => found.Groups["base"].Value == "TableFrame").ToList();
        Assert.Equal(["ActedFrame", "ResultFrame", "StreetFrame", "UndealtFrame", "WatchFrame"], tableFrames.Select(found => found.Groups["name"].Value).Order());
        Assert.Equal(tableFrames.Count, DerivedFrom("TableFrame").Count(code));
        foreach (var frame in tableFrames)
        {
            Assert.All(Values(frame.Groups["values"].Value), value => Assert.True(PublicValues.Contains(value.Type), $"{frame.Groups["name"].Value} holds a {value.Type}"));
            Assert.DoesNotMatch(Hidden(), Body(code, frame));
        }

        // The seat numbers of a deal are numbers: no card, no view, no event in them.
        var marks = new Regex(@"\brecord\s+DealMarks\s*\((?<values>[^)]*)\)", RegexOptions.CultureInvariant).Match(code);
        Assert.True(marks.Success, "DealMarks is a record of its values");
        Assert.Equal(["int", "int", "int", "int?"], Values(marks.Groups["values"].Value).Select(value => value.Type));

        // The 752's hands are the outcome's shown hands — the showdown's — and nothing else of the round; a 753's board is its
        // event's.
        Assert.Contains("foreach (var hand in Finished.Outcome.Shown)", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "ResultFrame")), StringComparison.Ordinal);
        Assert.Contains("PokerWireValues.Codes(Dealt.Board)", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "StreetFrame")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The one file that holds every card reads none of them, and asks the rules about its own round only: the types see to
    /// it that a frame for everybody carries an event the rules raised; they cannot see a card read into a NUMBER of a
    /// frame, nor an event raised by asking the rules about a state the round is not in. So those two are pinned.
    /// </summary>
    [Fact]
    public void The_rounds_file_reads_no_card_and_asks_the_rules_about_its_own_round_only()
    {
        var round = Sources.Value[Round];

        var reads = CardsRead().Matches(round).Select(found => found.Value).ToList();
        Assert.True(reads.Count == 0, "The round's file reads a card: " + string.Join(", ", reads));

        // The two walks over the seats read seat NUMBERS: the setup's against the request's, and the seats to ask a view for.
        Assert.Contains("setup.Deal.Seats.SequenceEqual(request.Seats.Select(dealt => dealt.Seat))", round, StringComparison.Ordinal);
        Assert.Equal(1, SeatsOfTheState().Count(round));
        Assert.Contains("foreach (var dealt in state.Seats)", round, StringComparison.Ordinal);
        Assert.Contains("new DealFrame(Round.ViewOf(state, dealt.Seat), _seats, _wire)", round, StringComparison.Ordinal);
        Assert.Contains("new DealMarks(deal.Button, deal.SmallBlindSeat, deal.BigBlindSeat, deal.TurnSeat)", round, StringComparison.Ordinal);

        Assert.Equal(AskedOfTheRules, Asked().Matches(round).Select(found => $"{found.Groups["what"].Value}({found.Groups["of"].Value}"));
    }

    [Fact]
    public void The_games_classes_write_no_log_line_and_reach_no_socket_no_ledger_and_no_account()
    {
        // Poker AOF's host (Games/Poker/Aof, gid 426) is the family's cc30 version: its driver, session and narrator log and reach the
        // ledger as every cc30 game does. Its rules (Games.Poker/Aof) stay in scope.
        var own = Sources.Value.Where(file => IsPokers(file.Key) && !file.Key.StartsWith(Game + "Aof/", StringComparison.Ordinal)).ToList();
        Assert.True(own.Count >= 14, $"{own.Count} files of the game read");

        var logs = own.SelectMany(file => Logging().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(logs.Count == 0, "The game writes a log line, or could:\n" + string.Join('\n', logs));

        var reaches = own.SelectMany(file => Beyond().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(reaches.Count == 0, "The game reaches past the table's seam:\n" + string.Join('\n', reaches));
    }

    private static List<(string Type, string Name)> Values(string list) =>
        [.. SplitTopLevel(list).Select(value => value.Trim()).Select(value => (value[..value.LastIndexOf(' ')].Trim(), value[(value.LastIndexOf(' ') + 1)..]))];

    // "A a, B<C, D> b" at the commas that are not inside angle brackets.
    private static IEnumerable<string> SplitTopLevel(string list)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < list.Length; i++)
        {
            depth += list[i] == '<' ? 1 : list[i] == '>' ? -1 : 0;
            if (list[i] == ',' && depth == 0)
            {
                yield return list[start..i];
                start = i + 1;
            }
        }

        yield return list[start..];
    }

    // The braces of the type declared at a match: from its first "{" to the "}" that closes it.
    private static string Body(string code, Match declared)
    {
        var open = code.IndexOf('{', declared.Index + declared.Length);
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            depth += code[i] == '{' ? 1 : code[i] == '}' ? -1 : 0;
            if (depth == 0)
            {
                return code[open..(i + 1)];
            }
        }

        throw new Xunit.Sdk.XunitException($"The body of {declared.Groups["name"].Value} does not end.");
    }

    /// <summary>Poker's own files: its rules, its plug-in, its frames. This test reads Poker's structure, not a sibling game's.</summary>
    private static bool IsPokers(string key) =>
        key.StartsWith(Rules, StringComparison.Ordinal) || key.StartsWith(Game, StringComparison.Ordinal) || key.StartsWith(Frames, StringComparison.Ordinal);

    private static Regex DerivedFrom(string frame) => new($@"\)\s*:\s*{frame}\b|\b(?:class|record)\s+\w+\s*:\s*{frame}\b", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"\bPokerRoundState\b|\bPokerRoundTranscript\b", RegexOptions.CultureInvariant)]
    private static partial Regex WholeRound();

    [GeneratedRegex(@"\b(?:public|internal|protected)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Open();

    // A hole taken out of the state or the deal, or the board.
    [GeneratedRegex(@"\.\s*Hole\b|\bHoleOf\b|\.\s*Holes\b|\.\s*Board\b", RegexOptions.CultureInvariant)]
    private static partial Regex CardsRead();

    // A question to the rules, and the first thing it is asked of.
    [GeneratedRegex(@"\bRound\s*\.\s*(?<what>\w+)\s*\(\s*(?<of>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex Asked();

    // A property anybody may set, at construction or after: "get; set;", "get; init;" — not "get; internal init;".
    [GeneratedRegex(@"\bget\s*;\s*(?:public\s+|protected\s+)?(?:set|init)\s*;", RegexOptions.CultureInvariant)]
    private static partial Regex Settable();

    [GeneratedRegex(@"<InternalsVisibleTo\s+Include\s*=\s*""(?<to>[^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex OpenedTo();

    [GeneratedRegex(@"\b_?state\s*\.\s*Seats\b", RegexOptions.CultureInvariant)]
    private static partial Regex SeatsOfTheState();

    [GeneratedRegex(@"\brecord\s+(?<name>\w+)\s*\((?<values>[^)]*)\)\s*:\s*(?<base>SeatFrame|TableFrame)\b", RegexOptions.CultureInvariant)]
    private static partial Regex FrameRecords();

    [GeneratedRegex(@"\bRoundView\b|\bPokerRoundState\b|\bPokerRoundTranscript\b|\bSeatState\b|\bRoundSetup\b|\bRoundDealt\b|\bHoles\b|\bHoleOf\b|\bHole\b\s+\w+\s*[;={]", RegexOptions.CultureInvariant)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"\bILogger\b|\bLoggerMessage\b|\.\s*Log(?:Error|Warning|Information|Critical|Debug|Trace)?\s*\(|\bConsole\s*\.|\bDebug\s*\.\s*Write|\bTrace\s*\.\s*Write", RegexOptions.CultureInvariant)]
    private static partial Regex Logging();

    [GeneratedRegex(
        @"\bSocketSession\b|\bSocketConnection\b|\bISeatWatch\b|\bRoomBinding\b|\bPostgresLedger\b|\bILedger\b|\bITableMoney\b|\bISeatRegistry\b|\bITableSlots\b"
        + @"|\bNpgsql\w*|\bDbContext\b|Platform\s*\.\s*Infrastructure\b|Platform\s*\.\s*Core\s*\.\s*Identity\b|\bSession\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Beyond();

    /// <summary>Line and block comments removed; a string or character literal is copied whole. (As <see cref="FrozenSeamsTests"/> reads the seams.)</summary>
    private static string WithoutComments(string source)
    {
        var code = new System.Text.StringBuilder(source.Length);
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
