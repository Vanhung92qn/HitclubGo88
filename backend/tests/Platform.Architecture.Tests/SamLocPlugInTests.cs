using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What Sâm Lốc is behind the card tables by STRUCTURE (docs/THIET-KE-P6.md §5.4, checks V2 and V26; as
/// <see cref="TienLenPlugInTests"/> reads Tiến Lên): the whole state of a round — every hand — is named in the rules and in
/// the round's own file and nowhere else; a frame for one seat takes its cards from that seat's view of the round, and a
/// frame for everybody holds no view at all; and the game's classes write no log line and reach no socket, no ledger and
/// no account. Read from the sources, Sâm's own files only.
/// <para>
/// What the TYPES forbid: one seat's cards told to another seat, and a frame for everybody made of cards the rules did not
/// put on the table — an event or an outcome is made by the rules alone (the first test below keeps it so). What they do
/// NOT forbid, in the one file that holds every hand: reading a hand into something that is not a card, and asking the
/// rules about a state that is not the round's. Those two are pinned below — a raised bar and not a proof — and behind
/// them are the two scans of every frame of the rounds in Platform.GameHost.Tests (SamLocTableRunTests).
/// </para>
/// </summary>
public sealed partial class SamLocPlugInTests
{
    private const string Rules = "backend/src/Games.SamLoc/";
    private const string Game = "backend/src/Platform.GameHost/Games/SamLoc/";
    private const string Frames = "backend/src/Platform.Protocol/SamLoc/";
    private const string Round = Game + "SamLocRound.cs";

    /// <summary>What a frame for ONE seat may be built from beside its seat's view: who sits where, the table's plain snapshot, a time. No card is in any of them.</summary>
    private static readonly string[] BesideAView = ["ImmutableArray<DealtSeat>", "TableSnapshot", "TimeSpan"];

    /// <summary>
    /// What a frame for EVERYBODY may hold: players, amounts, the rules' events of an answer, of the play's start, of a play
    /// and of a round's end, who sits where, the settlement's rows and the rules' marks — a seat a chop names (<c>int?</c>), and
    /// how the table's wire draws its frames (<c>TableWireKind</c>, docs/cong/go88/THIET-KE-BAN-CHOI.md §3.3).
    /// </summary>
    private static readonly string[] PublicValues =
        ["long", "long?", "int?", "TableWireKind", "SamDeclined", "PlayOpened", "CardsPlayed", "RoundFinished", "PublicView", "ImmutableArray<DealtSeat>", "ImmutableArray<SeatPayout>", "ImmutableArray<SeatMark>", "TableSnapshot", "TimeSpan"];

    /// <summary>What only the rules make: how a round ended, and everything they say happened in one.</summary>
    private static readonly string[] MadeByTheRules =
        ["RoundOutcome", "RoundStarted", "SamDeclined", "SamDeclared", "PlayOpened", "CardsPlayed", "TurnPassed", "TrickReset", "RoundFinished"];

    /// <summary>Every question the round's file asks the rules, in the file's order: each about the deal it was given or about its own state.</summary>
    private static readonly string[] AskedOfTheRules =
    [
        "Start(deal", "Answer(_state", "DeclaringSettled(answered", "Play(_state", "Pass(_state", "DeclaringSettled(_state", "TimeoutMove(_state",
        "Apply(_state", "ViewOf(_state", "PublicOf(_state", "OpenPlay(state", "ViewOf(state",
    ];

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
        Assert.Contains(Game + "SamLocFrameTypes.cs", files.Keys);
        Assert.Contains(Rules + "Round.cs", files.Keys);
        Assert.Contains(Frames + "SamLocFrames.cs", files.Keys);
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
        var rules = Sources.Value[Rules + "Round.cs"];
        foreach (var type in MadeByTheRules)
        {
            var declared = new Regex($@"\bpublic\s+sealed\s+record\s+(?<name>{type})\b(?<head>[^{{;]*)", RegexOptions.CultureInvariant).Match(rules);
            Assert.True(declared.Success && !declared.Groups["head"].Value.Contains('('), $"{type} is a record whose head takes its values: anybody makes one");
            var body = Body(rules, declared);
            Assert.Equal([$"internal {type}("], new Regex($@"(?:\w+\s+)?\b{type}\s*\(", RegexOptions.CultureInvariant).Matches(body).Select(found => found.Value));
            Assert.DoesNotMatch(Settable(), body);
        }

        // The one value that carries a hand out of the rules: made by them alone too.
        var view = Sources.Value[Rules + "RoundView.cs"];
        var viewDeclared = new Regex(@"\bpublic\s+sealed\s+class\s+(?<name>RoundView)\b(?<head>[^{;]*)", RegexOptions.CultureInvariant).Match(view);
        Assert.True(viewDeclared.Success && !viewDeclared.Groups["head"].Value.Contains('('), "RoundView takes its values in its head");
        Assert.Equal(["internal RoundView("], new Regex(@"(?:\w+\s+)?\bRoundView\s*\(", RegexOptions.CultureInvariant).Matches(Body(view, viewDeclared)).Select(found => found.Value));

        // The round as everybody sees it (a watcher's snapshot): made by them alone, with no room for a hand.
        var publicDeclared = new Regex(@"\bpublic\s+sealed\s+class\s+(?<name>PublicView)\b(?<head>[^{;]*)", RegexOptions.CultureInvariant).Match(view);
        Assert.True(publicDeclared.Success && !publicDeclared.Groups["head"].Value.Contains('('), "PublicView takes its values in its head");
        Assert.Equal(["internal PublicView("], new Regex(@"(?:\w+\s+)?\bPublicView\s*\(", RegexOptions.CultureInvariant).Matches(Body(view, publicDeclared)).Select(found => found.Value));
        Assert.DoesNotMatch(Settable(), Body(view, publicDeclared));
        Assert.DoesNotContain("CardSet", Body(view, publicDeclared), StringComparison.Ordinal);

        var project = File.ReadAllText(Path.Combine(RepositoryLayout.BackendRoot, "src", "Games.SamLoc", "Games.SamLoc.csproj"));
        Assert.Equal(["Games.SamLoc.Tests"], OpenedTo().Matches(project).Select(found => found.Groups["to"].Value));
        Assert.DoesNotContain(Sources.Value, file => file.Key.StartsWith(Rules, StringComparison.Ordinal) && file.Value.Contains("InternalsVisibleTo", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_hand_of_a_round_is_named_in_the_rules_and_in_the_rounds_own_file_and_nowhere_else()
    {
        // SamLocRoundState and SamLocRoundTranscript hold every hand of a round. Outside the rules, ONE file may name them —
        // and the admin's round history, which reads a settled round's record (BackofficeReplayTests).
        var named = Sources.Value
            .Where(file => !file.Key.StartsWith(Rules, StringComparison.Ordinal) && file.Key != BackofficeReplayTests.File && WholeRound().IsMatch(file.Value))
            .Select(file => file.Key)
            .ToList();
        Assert.Equal([Round], named);

        // And there they are private: a field, a parameter of the private constructor, a local — nothing a table, a frame
        // or a log line could read a card through.
        var open = Sources.Value[Round].Split('\n')
            .Where(line => WholeRound().IsMatch(line) && Open().IsMatch(line))
            .Select(line => line.Trim())
            .ToList();
        Assert.True(open.Count == 0, "The round shows its state:\n" + string.Join('\n', open));
        Assert.Contains("private readonly SamLocRoundState _state;", Sources.Value[Round], StringComparison.Ordinal);
        Assert.Contains("private readonly SamLocRoundTranscript _transcript;", Sources.Value[Round], StringComparison.Ordinal);
    }

    [Fact]
    public void A_frame_for_one_seat_takes_its_cards_from_that_seats_view_and_a_frame_for_everybody_holds_no_view()
    {
        var code = string.Join('\n', Sources.Value.Where(file => IsSams(file.Key)).Select(file => file.Value));

        // Every type that derives from SeatFrame: a record whose first value is the seat's view, whose seat IS the view's,
        // and which is given nothing else that could hold a card.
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

        // Every type that derives from TableFrame: no view, no hand, no state, no cards of anybody's making — the rules'
        // events of an answer, of the play's start, of a play, and of a round's end.
        var tableFrames = FrameRecords().Matches(code).Where(found => found.Groups["base"].Value == "TableFrame").ToList();
        Assert.Equal(["DeclinedFrame", "OpenedFrame", "PassedFrame", "PlayedFrame", "ResultFrame", "WatchFrame"], tableFrames.Select(found => found.Groups["name"].Value).Order());
        Assert.Equal(tableFrames.Count, DerivedFrom("TableFrame").Count(code));
        foreach (var frame in tableFrames)
        {
            Assert.All(Values(frame.Groups["values"].Value), value => Assert.True(PublicValues.Contains(value.Type), $"{frame.Groups["name"].Value} holds a {value.Type}"));
            Assert.DoesNotMatch(Hidden(), Body(code, frame));
        }

        // The rules' mark of a seat, beside the settlement's rows in a 701: a seat and a mark, no card.
        var mark = Assert.Single(MarkRecord().Matches(code));
        Assert.Equal([("int", "Seat"), ("ResultMark", "Mark")], Values(mark.Groups["values"].Value));
    }

    /// <summary>
    /// The one file that holds every hand reads none of them, and asks the rules about its own round only. The types see to
    /// it that a frame for everybody carries an event the rules raised; they cannot see a hand read into a NUMBER of a
    /// frame, nor an event raised by asking the rules about a state the round is not in. So those two are pinned as the
    /// file is today.
    /// </summary>
    [Fact]
    public void The_rounds_file_reads_no_hand_and_asks_the_rules_about_its_own_round_only()
    {
        var round = Sources.Value[Round];

        var reads = HandsRead().Matches(round).Select(found => found.Value).ToList();
        Assert.True(reads.Count == 0, "The round's file reads a hand: " + string.Join(", ", reads));

        // The two walks over the seats read seat NUMBERS: the deal's against the request's, and the seats to ask a view for.
        Assert.Equal(1, DealtHands().Count(round));
        Assert.Contains("deal.Hands.Select(hand => hand.Seat).SequenceEqual(", round, StringComparison.Ordinal);
        Assert.Equal(1, SeatsOfTheState().Count(round));
        Assert.Contains("foreach (var dealt in state.Seats)", round, StringComparison.Ordinal);
        Assert.Contains("new DealFrame(Round.ViewOf(state, dealt.Seat), _seats)", round, StringComparison.Ordinal);

        // An event is what the rules say of a move: the only moves they are asked about are this round's own.
        Assert.Equal(AskedOfTheRules, Asked().Matches(round).Select(found => $"{found.Groups["what"].Value}({found.Groups["of"].Value}"));
    }

    [Fact]
    public void The_games_classes_write_no_log_line_and_reach_no_socket_no_ledger_and_no_account()
    {
        var own = Sources.Value.Where(file => IsSams(file.Key)).ToList();
        Assert.True(own.Count >= 16, $"{own.Count} files of the game read");

        var logs = own.SelectMany(file => Logging().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(logs.Count == 0, "The game writes a log line, or could:\n" + string.Join('\n', logs));

        // V26: a game plugs in through ITableGame alone — it names no socket, no ledger, no store and no identity type.
        var reaches = own.SelectMany(file => Beyond().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(reaches.Count == 0, "The game reaches past the table's seam:\n" + string.Join('\n', reaches));
    }

    /// <summary>Sâm's own files: its rules, its plug-in, its frames.</summary>
    private static bool IsSams(string key) =>
        key.StartsWith(Rules, StringComparison.Ordinal) || key.StartsWith(Game, StringComparison.Ordinal) || key.StartsWith(Frames, StringComparison.Ordinal);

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

    private static Regex DerivedFrom(string frame) => new($@"\)\s*:\s*{frame}\b|\b(?:class|record)\s+\w+\s*:\s*{frame}\b", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"\bSamLocRoundState\b|\bSamLocRoundTranscript\b", RegexOptions.CultureInvariant)]
    private static partial Regex WholeRound();

    [GeneratedRegex(@"\b(?:public|internal|protected)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Open();

    // A hand taken out of the state, or a card picked from one.
    [GeneratedRegex(@"\.\s*Hand\b|\bHandOf\b|\.\s*Lowest\b|\.\s*Highest\b", RegexOptions.CultureInvariant)]
    private static partial Regex HandsRead();

    // A question to the rules, and the first thing it is asked of.
    [GeneratedRegex(@"\bRound\s*\.\s*(?<what>\w+)\s*\(\s*(?<of>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex Asked();

    // A property anybody may set, at construction or after: "get; set;", "get; init;" — not "get; internal init;".
    [GeneratedRegex(@"\bget\s*;\s*(?:public\s+|protected\s+)?(?:set|init)\s*;", RegexOptions.CultureInvariant)]
    private static partial Regex Settable();

    [GeneratedRegex(@"<InternalsVisibleTo\s+Include\s*=\s*""(?<to>[^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex OpenedTo();

    [GeneratedRegex(@"\.\s*Hands\b", RegexOptions.CultureInvariant)]
    private static partial Regex DealtHands();

    [GeneratedRegex(@"\b_?state\s*\.\s*Seats\b", RegexOptions.CultureInvariant)]
    private static partial Regex SeatsOfTheState();

    [GeneratedRegex(@"\brecord\s+(?<name>\w+)\s*\((?<values>[^)]*)\)\s*:\s*(?<base>SeatFrame|TableFrame)\b", RegexOptions.CultureInvariant)]
    private static partial Regex FrameRecords();

    [GeneratedRegex(@"\brecord\s+struct\s+(?<name>SeatMark)\s*\((?<values>[^)]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkRecord();

    [GeneratedRegex(@"\bRoundView\b|\bSamLocRoundState\b|\bSamLocRoundTranscript\b|\bSeatHand\b\s+\w+\s*[;={]|\bHandOf\b", RegexOptions.CultureInvariant)]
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
