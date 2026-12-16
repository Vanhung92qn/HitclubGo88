using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// What Phỏm is behind the card tables by STRUCTURE — the checks <see cref="TienLenPlugInTests"/> makes of Tiến Lên,
/// made of Phỏm's own files (docs/THIET-KE-P6.md §5.4, checks V2 and V26; docs/HOP-DONG-PHOM.md §9): the round's whole
/// state — every hand and the stock — is private to the round's own file; a frame for one seat takes its cards from that
/// seat's view of the round, and a frame for everybody holds no view and no event that carries a hidden card (a card
/// drawn is the rules' <c>CardDrawn</c>, which only the drawer's frame may be built from — and that one from the view);
/// and the game's classes write no log line and reach no socket, no ledger and no account. The shared layers are
/// guarded for every game by <see cref="TienLenPlugInTests"/>; behind all of it are the scans of every frame of hundreds
/// of rounds at real tables (Platform.GameHost.Tests, PhomTableRunTests).
/// </summary>
public sealed partial class PhomPlugInTests
{
    private const string Rules = "backend/src/Games.Phom/";
    private const string Game = "backend/src/Platform.GameHost/Games/Phom/";
    private const string Frames = "backend/src/Platform.Protocol/Phom/";
    private const string Round = Game + "PhomRound.cs";
    private const string Tables = "backend/src/Platform.GameHost/Tables/";
    private const string Dealer = Tables + "TableDealer.cs";
    private const string TableRound = Tables + "TableActor.Round.cs";

    /// <summary>
    /// What a frame for ONE seat may be built from beside its seat's view: who sits where, the table's plain snapshot, a time, a flag,
    /// an amount — one there may not be (a balance the generation-B wire alone shows) —, the wire.
    /// </summary>
    private static readonly string[] BesideAView = ["ImmutableArray<DealtSeat>", "TableSnapshot", "TimeSpan", "bool", "long", "long?", "TableWireKind"];

    /// <summary>
    /// What a frame for EVERYBODY may hold: players, amounts, flags, who sits where, the settlement's rows, the wire, and the rules'
    /// events of what every seat sees happen — an eat, a lay, a send, a discard, a round's end. Not <c>CardDrawn</c>, not
    /// <c>RoundStarted</c>: they carry cards of one seat.
    /// </summary>
    private static readonly string[] PublicValues =
        ["long", "long?", "bool", "CardEaten", "MeldsLaid", "CardsSent", "CardDiscarded", "RoundFinished", "PublicView", "ImmutableArray<DealtSeat>", "ImmutableArray<SeatPayout>", "TableSnapshot", "TimeSpan", "TableWireKind"];

    /// <summary>What only the rules make: how a round ended, and everything they say happened in one.</summary>
    private static readonly string[] MadeByTheRules =
        ["RoundOutcome", "RoundStarted", "CardDrawn", "CardEaten", "MeldsLaid", "CardsSent", "CardDiscarded", "RoundFinished"];

    /// <summary>Every question the round's file asks the rules, in the file's order: each about the deal it was given, the codes a player sent, or its own state.</summary>
    private static readonly string[] AskedOfTheRules =
        ["Start(deal", "CardsOf(codes", "Apply(_state", "TimeoutMove(state", "Apply(state", "ViewOf(_state", "PublicOf(_state",
            "ViewOf(state", "ViewOf(state", "ViewOf(state", "ViewOf(state", "ViewOf(state"];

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
        Assert.Contains(Game + "PhomFrameTypes.cs", files.Keys);
        Assert.Contains(Rules + "Round.cs", files.Keys);
        Assert.Contains(Frames + "PhomFrames.cs", files.Keys);
        return files;
    });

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

        var project = File.ReadAllText(Path.Combine(RepositoryLayout.BackendRoot, "src", "Games.Phom", "Games.Phom.csproj"));
        Assert.Equal(["Games.Phom.Tests"], OpenedTo().Matches(project).Select(found => found.Groups["to"].Value));
        Assert.DoesNotContain(Sources.Value, file => file.Key.StartsWith(Rules, StringComparison.Ordinal) && file.Value.Contains("InternalsVisibleTo", StringComparison.Ordinal));
    }

    [Fact]
    public void The_rounds_state_and_record_are_private_to_the_rounds_own_file()
    {
        // Outside the rules, Phỏm's round state is named in its round file alone (the shared layers are kept clean for
        // every game by TienLenPlugInTests) — and there it is private: a field, a parameter of the private constructor,
        // a local.
        var named = Sources.Value
            .Where(file => file.Key.StartsWith(Game, StringComparison.Ordinal) || file.Key.StartsWith(Frames, StringComparison.Ordinal))
            .Where(file => WholeRound().IsMatch(file.Value))
            .Select(file => file.Key);
        Assert.Equal([Round], named);

        var open = Sources.Value[Round].Split('\n')
            .Where(line => WholeRound().IsMatch(line) && Open().IsMatch(line))
            .Select(line => line.Trim())
            .ToList();
        Assert.True(open.Count == 0, "The round shows its state:\n" + string.Join('\n', open));
        Assert.Contains("private readonly RoundState _state;", Sources.Value[Round], StringComparison.Ordinal);
        Assert.Contains("private readonly RoundTranscript _transcript;", Sources.Value[Round], StringComparison.Ordinal);
    }

    [Fact]
    public void A_frame_for_one_seat_takes_its_cards_from_that_seats_view_and_a_frame_for_everybody_holds_no_view()
    {
        var code = string.Join('\n', Sources.Value.Where(file => IsPhoms(file.Key)).Select(file => file.Value));

        // Every type that derives from SeatFrame: a record whose first value is the seat's view, whose seat IS the
        // view's, and which is given nothing else that could hold a card of another seat.
        var seatFrames = FrameRecords().Matches(code).Where(found => found.Groups["base"].Value == "SeatFrame").ToList();
        Assert.Equal(
            ["DealFrame", "DrawnToDrawerFrame", "EatenToEaterFrame", "LaidToLayerFrame", "ResumeFrame", "TurnToNextFrame"],
            seatFrames.Select(found => found.Groups["name"].Value).Order(StringComparer.Ordinal));
        Assert.Equal(seatFrames.Count, DerivedFrom("SeatFrame").Count(code));
        foreach (var frame in seatFrames)
        {
            var values = Values(frame.Groups["values"].Value);
            Assert.True(values[0] == ("RoundView", "View"), $"{frame.Groups["name"].Value} is built from {values[0]}");
            Assert.All(values.Skip(1), value => Assert.True(BesideAView.Contains(value.Type), $"{frame.Groups["name"].Value} is given a {value.Type}"));
            Assert.Contains("public override int Seat => View.Seat;", Body(code, frame), StringComparison.Ordinal);
        }

        // Every type that derives from TableFrame: no view, no hand, no state, no event with one seat's cards in it.
        var tableFrames = FrameRecords().Matches(code).Where(found => found.Groups["base"].Value == "TableFrame").ToList();
        Assert.Equal(
            ["DrawnFrame", "EatenFrame", "LaidFrame", "ResultFrame", "SentFrame", "TurnFrame", "WatchFrame"],
            tableFrames.Select(found => found.Groups["name"].Value).Order(StringComparer.Ordinal));
        Assert.Equal(tableFrames.Count, DerivedFrom("TableFrame").Count(code));
        foreach (var frame in tableFrames)
        {
            Assert.All(Values(frame.Groups["values"].Value), value => Assert.True(PublicValues.Contains(value.Type), $"{frame.Groups["name"].Value} holds a {value.Type}"));
            Assert.DoesNotMatch(Hidden(), Body(code, frame));
        }
    }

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
        Assert.Contains("new DealFrame(Round.ViewOf(state, dealt.Seat), _seats,", round, StringComparison.Ordinal);

        // A drawn card is told from the drawer's view, never from the rules' event, which every seat's frames are made beside.
        Assert.DoesNotMatch(DrawnCardRead(), round);

        // An event is what the rules say of a move: the only moves they are asked about are this round's own.
        Assert.Equal(AskedOfTheRules, Asked().Matches(round).Select(found => $"{found.Groups["what"].Value}({found.Groups["of"].Value}"));
    }

    [Fact]
    public void The_games_classes_write_no_log_line_and_reach_no_socket_no_ledger_and_no_account()
    {
        var own = Sources.Value.Where(file => IsPhoms(file.Key)).ToList();
        Assert.True(own.Count >= 16, $"{own.Count} files of the game read");

        var logs = own.SelectMany(file => Logging().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(logs.Count == 0, "The game writes a log line, or could:\n" + string.Join('\n', logs));

        var reaches = own.SelectMany(file => Beyond().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")).ToList();
        Assert.True(reaches.Count == 0, "The game reaches past the table's seam:\n" + string.Join('\n', reaches));
    }

    /// <summary>
    /// Route C's bound (the portal lead, 2026-12-15; docs/cong/go88/HOP-DONG-PHOM.md §8): every round a table plays is given its seats'
    /// balances before it begins (<c>IShownBalancesRound</c>), so a round of Phỏm on the generation-B wire never comes to an eat it may
    /// not tell. A round of Phỏm is made in one place, from a deal (<c>PhomRound.Dealt</c>, which the game's <c>Round</c> alone calls —
    /// its <c>Deal</c> through it, the levers' steering through it); a game's round is asked of the dealer alone (TableDealer: the
    /// game's own deal or a steered one), which the table asks in ONE place, and the round it answers is given its balances there,
    /// before it begins; the round in play is that one, a step of it, or none. No round is resumed or replayed on a table: the admin's
    /// replay reads a record with the rules (Platform.Admin, CardReplays).
    /// </summary>
    [Fact]
    public void Every_round_the_tables_deal_is_given_its_balances()
    {
        Assert.Equal([Round], Sources.Value.Where(file => file.Value.Contains("new PhomRound(", StringComparison.Ordinal)).Select(file => file.Key));
        Assert.Equal(
            [Game + "PhomGame.cs"],
            Sources.Value.Where(file => file.Key != Round && file.Value.Contains("PhomRound.", StringComparison.Ordinal)).Select(file => file.Key));
        Assert.Contains("public ITableRound Round(DealRequest request, object drawn) => PhomRound.Dealt(", Sources.Value[Game + "PhomGame.cs"], StringComparison.Ordinal);

        // A game's round is asked of the dealer alone: its own deal, or the round of a deal the levers chose.
        Assert.Equal(
            [$"{Dealer}: game.Deal(request", $"{Dealer}: game.Deal(request", $"{Dealer}: steerable.Round(request", $"{Dealer}: game.Deal(request"],
            Sources.Value.SelectMany(file => RoundAsked().Matches(file.Value).Select(found => $"{file.Key}: {found.Value}")));

        // The table asks the dealer once, and gives the round it answers its balances before it begins.
        var asks = Sources.Value.SelectMany(file => DealerAsked().Matches(file.Value).Select(found => (file.Key, found.Index))).ToList();
        var (table, at) = Assert.Single(asks);
        Assert.Equal(TableRound, table);
        var dealt = Sources.Value[TableRound][at..];
        var given = dealt.IndexOf("if (round is IShownBalancesRound shown)", StringComparison.Ordinal);
        var begun = dealt.IndexOf("round.Begin()", StringComparison.Ordinal);
        Assert.True(given > 0 && begun > given, "The table begins a round before it gives it its balances.");
        Assert.Contains("round = shown.WithShownBalances(ShownBalances(request, dealing));", dealt[given..begun], StringComparison.Ordinal);

        // The round in play is the one a step left, or none.
        Assert.Equal(
            ["null", "null", "step.Next"],
            Sources.Value.Where(file => file.Key.StartsWith(Tables + "TableActor", StringComparison.Ordinal))
                .SelectMany(file => RoundInPlay().Matches(file.Value).Select(found => found.Groups["value"].Value.Trim()))
                .Order(StringComparer.Ordinal));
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

    /// <summary>Phỏm's own files: its rules, its plug-in, its frames.</summary>
    private static bool IsPhoms(string key) =>
        key.StartsWith(Rules, StringComparison.Ordinal) || key.StartsWith(Game, StringComparison.Ordinal) || key.StartsWith(Frames, StringComparison.Ordinal);

    private static Regex DerivedFrom(string frame) => new($@"\)\s*:\s*{frame}\b|\b(?:class|record)\s+\w+\s*:\s*{frame}\b", RegexOptions.CultureInvariant);

    [GeneratedRegex(@"\bRoundState\b|\bRoundTranscript\b", RegexOptions.CultureInvariant)]
    private static partial Regex WholeRound();

    [GeneratedRegex(@"\b(?:public|internal|protected)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Open();

    // A hand taken out of the state, or a card picked from one.
    [GeneratedRegex(@"\.\s*Hand\b|\bHandOf\b|\.\s*Lowest\b|\.\s*Highest\b|\.\s*Stock\b", RegexOptions.CultureInvariant)]
    private static partial Regex HandsRead();

    // The card of the rules' event of a draw.
    [GeneratedRegex(@"\bdrawn\s*\.\s*Card\b", RegexOptions.CultureInvariant)]
    private static partial Regex DrawnCardRead();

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

    [GeneratedRegex(@"\bRoundView\b|\bRoundState\b|\bRoundTranscript\b|\bCardDrawn\b|\bRoundStarted\b|\bSeatHand\b\s+\w+\s*[;={]|\bHandOf\b", RegexOptions.CultureInvariant)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"\bILogger\b|\bLoggerMessage\b|\.\s*Log(?:Error|Warning|Information|Critical|Debug|Trace)?\s*\(|\bConsole\s*\.|\bDebug\s*\.\s*Write|\bTrace\s*\.\s*Write", RegexOptions.CultureInvariant)]
    private static partial Regex Logging();

    [GeneratedRegex(
        @"\bSocketSession\b|\bSocketConnection\b|\bISeatWatch\b|\bRoomBinding\b|\bPostgresLedger\b|\bILedger\b|\bITableMoney\b|\bISeatRegistry\b|\bITableSlots\b"
        + @"|\bNpgsql\w*|\bDbContext\b|Platform\s*\.\s*Infrastructure\b|Platform\s*\.\s*Core\s*\.\s*Identity\b|\bSession\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Beyond();

    // A game asked for a round of a deal: ITableGame.Deal or ISteerableDeal.Round, given the deal's request.
    [GeneratedRegex(@"\b\w+\s*\.\s*(?:Deal|Round)\(\s*request\b", RegexOptions.CultureInvariant)]
    private static partial Regex RoundAsked();

    [GeneratedRegex(@"\b_dealer\s*\.\s*Deal\(", RegexOptions.CultureInvariant)]
    private static partial Regex DealerAsked();

    [GeneratedRegex(@"\b_round\s*=(?!=)(?<value>[^;]+);", RegexOptions.CultureInvariant)]
    private static partial Regex RoundInPlay();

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
