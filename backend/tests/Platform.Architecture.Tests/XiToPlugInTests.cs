using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What Xì Tố is behind the card tables by STRUCTURE (docs/THIET-KE-XI-TO.md §4, §7 step 4; the checks LiengPlugInTests
/// makes of Liêng): the whole state of a round — every seat's five cards, the hole cards and the cards of the streets not
/// yet played — is named in the rules and in the round's own file and nowhere else; a frame for one seat takes its cards
/// from that seat's view of the round, and a frame for everybody holds no view and no deal — the cards it may carry are
/// those of the rules' own events (the cards turned up at once, the cards face up of a street, the hands a showdown made
/// public); and the game's classes write no log line and reach no socket, no ledger and no account. Read from the
/// sources. Behind these pins are the scans of every frame of hundreds of rounds at real tables (Platform.GameHost.Tests,
/// XiToTableRunTests).
/// </summary>
public sealed partial class XiToPlugInTests
{
    private const string Rules = "backend/src/Games.XiTo/";
    private const string Game = "backend/src/Platform.GameHost/Games/XiTo/";
    private const string Frames = "backend/src/Platform.Protocol/XiTo/";
    private const string Round = Game + "XiToRound.cs";

    /// <summary>What a frame for ONE seat may be built from beside its seat's view: who sits where, the table's plain snapshot, a time. No card is in any of them.</summary>
    private static readonly string[] BesideAView = ["ImmutableArray<DealtSeat>", "TableSnapshot", "TimeSpan"];

    /// <summary>
    /// What a frame for EVERYBODY may hold: who sits where, the settlement's rows, the rules' own events of the cards turned up, a bet, a
    /// street dealt and a round's end, and how the table's wire draws its frames (<c>TableWireKind</c>, docs/cong/go88/HOP-DONG-XI-TO.md).
    /// </summary>
    private static readonly string[] PublicValues = ["ImmutableArray<DealtSeat>", "ImmutableArray<SeatPayout>", "CardsRevealed", "SeatActed", "StreetDealt", "RoundFinished", "PublicView", "TableSnapshot", "TimeSpan", "TableWireKind"];

    /// <summary>What only the rules make: how a round ended, and everything they say happened in one.</summary>
    private static readonly string[] MadeByTheRules = ["RoundOutcome", "RoundDealt", "RevealChosen", "CardsRevealed", "SeatActed", "StreetDealt", "RoundFinished"];

    /// <summary>Every question the round's file asks the rules, in the file's order: each about the setup it was given or about its own state.</summary>
    private static readonly string[] AskedOfTheRules =
        ["Start(setup", "Reveal(_state", "Apply(_state", "RevealTimeout(_state", "TimeoutMove(_state", "Apply(_state", "ViewOf(_state", "PublicOf(_state", "ViewOf(state"];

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
        Assert.Contains(Game + "XiToFrameTypes.cs", files.Keys);
        Assert.Contains(Game + "XiToGame.cs", files.Keys);
        Assert.Contains(Rules + "Round.cs", files.Keys);
        Assert.Contains(Rules + "RoundView.cs", files.Keys);
        Assert.Contains(Rules + "Settlement.cs", files.Keys);
        Assert.Contains(Rules + "XiToRoundTranscript.cs", files.Keys);
        Assert.Contains(Frames + "XiToFrames.cs", files.Keys);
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

        // A view of one seat is made by the rules alone, of the seat they are asked for.
        var view = Sources.Value[Rules + "RoundView.cs"];
        var viewDeclared = new Regex(@"\bpublic\s+sealed\s+class\s+(?<name>RoundView)\b(?<head>[^{;]*)", RegexOptions.CultureInvariant).Match(view);
        Assert.True(viewDeclared.Success && !viewDeclared.Groups["head"].Value.Contains('('), "RoundView is a class whose head takes its values: anybody makes one");
        var viewBody = Body(view, viewDeclared);
        Assert.Equal(["internal RoundView("], new Regex(@"(?:\w+\s+)?\bRoundView\s*\(", RegexOptions.CultureInvariant).Matches(viewBody).Select(found => found.Value));
        Assert.DoesNotMatch(Settable(), viewBody);

        var project = File.ReadAllText(Path.Combine(RepositoryLayout.BackendRoot, "src", "Games.XiTo", "Games.XiTo.csproj"));
        Assert.Equal(["Games.XiTo.Tests"], OpenedTo().Matches(project).Select(found => found.Groups["to"].Value));
        Assert.DoesNotContain(Sources.Value, file => file.Key.StartsWith(Rules, StringComparison.Ordinal) && file.Value.Contains("InternalsVisibleTo", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_card_of_a_round_is_named_in_the_rules_and_in_the_rounds_own_file_and_nowhere_else()
    {
        var named = Sources.Value.Where(file => WholeRound().IsMatch(file.Value)).Select(file => file.Key).ToList();
        Assert.Contains(Round, named);
        // The admin's round history reads a settled round's record by name (BackofficeReplayTests): the one file let through.
        var leaked = named.Where(file => !file.StartsWith(Rules, StringComparison.Ordinal) && file != Round && file != BackofficeReplayTests.File).ToList();
        Assert.True(leaked.Count == 0, "Xì Tố's round state is named outside its rules and its round:\n" + string.Join('\n', leaked));

        // And there they are private: a field, a parameter of a private member, a local — nothing a table, a frame or a log
        // line could read a card through.
        var open = Sources.Value[Round].Split('\n')
            .Where(line => WholeRound().IsMatch(line) && Open().IsMatch(line))
            .Select(line => line.Trim())
            .ToList();
        Assert.True(open.Count == 0, "The round shows its state:\n" + string.Join('\n', open));
        Assert.Contains("private readonly XiToRoundState _state;", Sources.Value[Round], StringComparison.Ordinal);
        Assert.Contains("private readonly XiToRoundTranscript _transcript;", Sources.Value[Round], StringComparison.Ordinal);

        // Outside the rules, five files use them: the game, its round, its frames and its bots, which see no more than their
        // seats are told (CardBotSightTests). Of those, the deal of a round — five
        // cards a seat, the streets' too — is drawn and handed to the round in the game's file, and read there for nothing
        // but a seat's strength and its named hands (the dealer's levers).
        var users = Sources.Value.Where(file => !file.Key.StartsWith(Rules, StringComparison.Ordinal) && UsesTheRules().IsMatch(file.Value)).Select(file => file.Key).Order().ToList();
        Assert.Equal([Game + "XiToBotGame.cs", Game + "XiToBotPlayer.cs", Game + "XiToFrameTypes.cs", Game + "XiToGame.cs", Round], users);
        var deals = users.Where(file => DealOfXiTo().IsMatch(Sources.Value[file])).ToList();
        Assert.Equal([Game + "XiToGame.cs"], deals);
        Assert.Equal(2, CardsOfADeal().Count(Sources.Value[Game + "XiToGame.cs"]));
    }

    [Fact]
    public void A_frame_for_one_seat_takes_its_cards_from_that_seats_view_and_a_frame_for_everybody_holds_no_view_and_no_deal()
    {
        var code = string.Join('\n', Sources.Value.Where(file => IsXiTos(file.Key)).Select(file => file.Value));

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
        Assert.Equal(["ActedFrame", "CardsRevealedFrame", "ResultFrame", "StreetFrame", "UndealtFrame", "WatchFrame"], tableFrames.Select(found => found.Groups["name"].Value).Order());
        Assert.Equal(tableFrames.Count, DerivedFrom("TableFrame").Count(code));
        foreach (var frame in tableFrames)
        {
            Assert.All(Values(frame.Groups["values"].Value), value => Assert.True(PublicValues.Contains(value.Type), $"{frame.Groups["name"].Value} holds a {value.Type}"));
            Assert.DoesNotMatch(Hidden(), Body(code, frame));
        }

        // The cards a frame for everybody carries are its event's own: the 802's the cards turned, the 803's of a street
        // the cards face up of the seats still in, the 804's the outcome's shown hands — the showdown's — and nothing else.
        Assert.Contains("Turned.Cards", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "CardsRevealedFrame")), StringComparison.Ordinal);
        Assert.Contains("XiToWireValues.Codes(seat.UpCards)", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "StreetFrame")), StringComparison.Ordinal);
        Assert.Contains("foreach (var hand in Finished.Outcome.Shown)", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "ResultFrame")), StringComparison.Ordinal);
        Assert.DoesNotContain("Codes(", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "ActedFrame")), StringComparison.Ordinal);
        Assert.DoesNotContain("Codes(", Body(code, tableFrames.Single(found => found.Groups["name"].Value == "UndealtFrame")), StringComparison.Ordinal);

        // A seat's own cards go into the frames of that seat as its view holds them: the cards it was dealt so far, and —
        // once it chose — its hole card first, then its cards face up.
        Assert.Contains("XiToWireValues.Codes(View.Dealt)", Body(code, seatFrames.Single(found => found.Groups["name"].Value == "DealFrame")), StringComparison.Ordinal);
        Assert.Contains("View.Hole is { } hole ? [hole, .. View.UpCards] : View.Dealt", Body(code, seatFrames.Single(found => found.Groups["name"].Value == "ResumeFrame")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The one file that holds every card reads none of them but the one it must — the card a seat just chose, into the
    /// round's own record — and asks the rules about its own round only: the types see to it that a frame for everybody
    /// carries an event the rules raised; they cannot see a card read into a NUMBER of a frame, nor an event raised by asking
    /// the rules about a state the round is not in. So those two are pinned.
    /// </summary>
    [Fact]
    public void The_rounds_file_reads_no_card_but_the_one_it_records_and_asks_the_rules_about_its_own_round_only()
    {
        var round = Sources.Value[Round];

        // Every card read in the file, as the line that reads it: the card a seat chose, into the transcript; of the cards
        // turned at once (a public event), which seats the machine chose for; and the seat NUMBERS of the deal.
        var reads = CardsRead().Matches(round).Select(found => LineAt(round, found.Index)).ToList();
        Assert.Equal(
        [
            "if (!setup.Deal.SeatNumbers.SequenceEqual(request.Seats.Select(dealt => dealt.Seat)))",
            "var transcript = _transcript.With(RecordedStep.Revealing(seat, chosen.State.SeatOf(seat).Revealed!.Value));",
            "return Told(timedOut.State, timedOut.Events, _transcript.With(RecordedStep.Timeout), [.. turned.Cards.Where(card => card.ByMachine).Select(card => card.Seat)]);",
        ], reads);

        // The one walk over the seats of the state asks a view for each seat, and builds that seat's deal from it.
        Assert.Equal(1, SeatsOfTheState().Count(round));
        Assert.Contains("foreach (var dealt in state.Seats)", round, StringComparison.Ordinal);
        Assert.Contains("new DealFrame(Round.ViewOf(state, dealt.Seat), _seats)", round, StringComparison.Ordinal);
        Assert.Contains("new ResumeFrame(Round.ViewOf(_state, seat), _seats, table, XiToClock.BarLeft(clockLeft))", round, StringComparison.Ordinal);

        Assert.Equal(AskedOfTheRules, Asked().Matches(round).Select(found => $"{found.Groups["what"].Value}({found.Groups["of"].Value}"));
    }

    [Fact]
    public void The_games_classes_write_no_log_line_and_reach_no_socket_no_ledger_and_no_account()
    {
        var own = Sources.Value.Where(file => IsXiTos(file.Key)).ToList();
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

    // The whole line a match stands on, trimmed.
    private static string LineAt(string code, int index)
    {
        var start = code.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        var end = code.IndexOf('\n', index);
        return code[start..(end < 0 ? code.Length : end)].Trim();
    }

    /// <summary>Xì Tố's own files: its rules, its plug-in, its frames. This test reads Xì Tố's structure, not a sibling game's.</summary>
    private static bool IsXiTos(string key) =>
        key.StartsWith(Rules, StringComparison.Ordinal) || key.StartsWith(Game, StringComparison.Ordinal) || key.StartsWith(Frames, StringComparison.Ordinal);

    private static Regex DerivedFrom(string frame) => new($@"\)\s*:\s*{frame}\b|\b(?:class|record)\s+\w+\s*:\s*{frame}\b", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"\bXiToRoundState\b|\bXiToRoundTranscript\b", RegexOptions.CultureInvariant)]
    private static partial Regex WholeRound();

    [GeneratedRegex(@"\b(?:public|internal|protected)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Open();

    // A file that uses Xì Tố's rules: "using Games.XiTo;" or an alias of it.
    [GeneratedRegex(@"\busing\s+(?:\w+\s*=\s*)?Games\s*\.\s*XiTo\s*;", RegexOptions.CultureInvariant)]
    private static partial Regex UsesTheRules();

    // The rules' deal of Xì Tố outside the rules: its type by name, or a seat's cards taken out of one.
    [GeneratedRegex(@"\bXiToRules\s*\.\s*Deal\b|\bGames\s*\.\s*XiTo\s*\.\s*Deal\b|\bCardsOf\s*\(|\(\s*Deal\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex DealOfXiTo();

    [GeneratedRegex(@"\bCardsOf\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex CardsOfADeal();

    // A card, or cards, taken out of a seat, a view, a deal or an event: anything named after the cards a seat holds.
    [GeneratedRegex(@"\.\s*(?:Cards|Hole|Revealed|Dealt|DealtBy|UpCards|ShowdownCards|Hand|Deal|CardsOf|First|Second)\b|\bMachineReveal\b", RegexOptions.CultureInvariant)]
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

    // What a frame for everybody must not reach: a view, the state, the record, a seat's state or setup, a deal or a
    // seat's five cards, a seat's hole card or the cards it got so far.
    [GeneratedRegex(
        @"\bRoundView\b|\bXiToRoundState\b|\bXiToRoundTranscript\b|\bSeatState\b|\bRoundSetup\b|\bSeatCards\b|\bCardsOf\b|\bViewOf\b|\bShowdownCards\b|\bDealtBy\b"
        + @"|\bDeal\b\s+\w+\s*[;={]|\.\s*Hole\b|\.\s*Dealt\b|\bFirstCards\b|\bRoundDealt\b",
        RegexOptions.CultureInvariant)]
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
