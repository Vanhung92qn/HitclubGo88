using System.Reflection;
using System.Text.RegularExpressions;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.Protocol.Cc30;
using Platform.Protocol.Slots;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Tests;

/// <summary>
/// Part B2 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.6, Q5): a cc30 game that refuses its stakes itself (<see cref="ICc30Game.Stakes"/>) seats
/// a person the admin banned from it, so the session or round already entered goes on — and so a request it forgets to declare would let a
/// banned person sit, bet or spin with no test turning red. Every request each such seat serves (the arms of its HandleAsync, read from its
/// source) is in exactly one of two lists: its stakes, or what goes on — named here. A request added later and classified nowhere is red.
/// </summary>
public sealed class Cc30StakeDeclarationTests
{
    /// <summary>The games, each with the file of its seat, its declared stakes, and the requests that go on with what is entered.</summary>
    private static readonly Dictionary<string, (Type Game, string File, IReadOnlySet<string> Stakes, string[] GoesOn)> Declared = new()
    {
        ["slot"] = (typeof(Cc30SlotGame), "Slots/Cc30/Cc30SlotGame.cs", Cc30SlotGame.StakeRequests,
        [
            // The join (a session resumed), the session's later steps, its glt; a trial session's later steps (no money) and its end.
            "Cc30SlotWire.Join", "Cc30SlotWire.FreeSpinOption", "Cc30SlotWire.FreeSpin", "Cc30SlotWire.MiniGame", "Cc30SlotWire.Respin",
            "Cc30SlotWire.LatestState", "Cc30SlotWire.TrialFreeSpinOption", "Cc30SlotWire.TrialFreeSpin", "Cc30SlotWire.TrialMiniGame",
            "Cc30SlotWire.TrialRespin", "Cc30SlotWire.TrialGamble", "Cc30SlotWire.TrialLeave",
        ]),
        ["xidach2422"] = (typeof(XiDachAutoDrawTo21Game), "XiDach/AutoDrawTo21/XiDachAutoDrawTo21Session.cs", XiDachAutoDrawTo21Game.StakeRequests,
        [
            // The lobby seen (a seated player back at its table); a round's draws, stand, auto-draw; leaving; chat.
            "Cc30Wire.JoinGame", "Cc30Wire.LatestState", "Cc30Wire.LeaveTable", "XiDachAutoDrawTo21Wire.Draw", "XiDachAutoDrawTo21Wire.Stand",
            "XiDachAutoDrawTo21Wire.SetAutoDraw", "Cc30Wire.SendChat",
        ]),
    };

    private static readonly Type[] Wires =
        [typeof(Cc30Wire), typeof(Cc30SlotWire), typeof(XiDachAutoDrawTo21Wire)];

    // An arm of the seat's switch: one request's constant, or several joined by "or", then "=>".
    private static readonly Regex Arm = new(@"^\s+(?<names>[A-Z]\w*\.\w+(?:\s+or\s+[A-Z]\w*\.\w+)*)\s+=>", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    // An arm of Cc30SlotWire.ShortRequest: the long name a client without USE_SHORT_PARAM sends, and the constant it becomes.
    private static readonly Regex Renaming = new(@"""(?<long>[a-z0-9-]+)"" => (?<short>\w+),", RegexOptions.CultureInvariant);

    public static TheoryData<string> Games => [.. Declared.Keys];

    [Theory]
    [MemberData(nameof(Games))]
    public void Every_request_a_seat_serves_is_a_stake_or_goes_on_and_never_both(string game)
    {
        var (_, file, stakes, goesOn) = Declared[game];
        var served = ServedBy(file);
        // It saw the seat's switch, not some other text: a known request of each kind is there.
        Assert.True(served.Count >= 10, $"{file}: {served.Count} requests read");
        var on = goesOn.Select(ValueOf).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(stakes.Intersect(on));
        Assert.True(stakes.Count > 0, $"{game} declares no stake");
        var unclassified = served.Except(stakes).Except(on).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unclassified.Length == 0, $"{game} serves {string.Join(", ", unclassified)}: a stake, or goes on? Classify it.");
        // A seat may rename a request before it serves it (Cc30SlotWire.ShortRequest, the cc30 slot family's): a stake is served when the
        // name its seat works in is served. The two spellings are held to each other by Both_spellings_of_every_cc30_slot_request_are_stakes_or_neither_is;
        // every other seat's names are in no map and pass through as they are.
        var unserved = stakes.Where(stake => !served.Contains(Cc30SlotWire.ShortRequest(stake))).ToArray();
        Assert.True(unserved.Length == 0, $"{game} declares a stake its seat does not serve: {string.Join(", ", unserved)}");
        Assert.True(on.All(served.Contains), $"{game}'s list of what goes on names a request its seat does not serve: {string.Join(", ", on.Except(served))}");
    }

    [Fact]
    public void Every_cc30_game_that_declares_stakes_is_classified_here()
    {
        var declaring = typeof(ICc30Game).Assembly.GetTypes()
            .Where(type => typeof(ICc30Game).IsAssignableFrom(type) && type.IsClass)
            .Where(type => type.GetField("StakeRequests", BindingFlags.Public | BindingFlags.Static) is not null)
            .Order(Comparer<Type>.Create((a, b) => string.CompareOrdinal(a.FullName, b.FullName)));
        Assert.Equal(
            Declared.Values.Select(declared => declared.Game).Order(Comparer<Type>.Create((a, b) => string.CompareOrdinal(a.FullName, b.FullName))),
            declaring);
    }

    /// <summary>
    /// The cc30 slot family's seat renames a request before it serves it (<see cref="Cc30SlotWire.ShortRequest"/>): a client without
    /// USE_SHORT_PARAM sends the long name — The Witcher's does (variant A, docs/cong/go88/KHAO-SAT-KTEK.md §3.2) — and the long name is
    /// what the door compares to the game's stakes (Cc30Session.HandleAcceptedAsync reads <c>request.Event</c> as it came). So both
    /// spellings of a stake must be declared: with only the short one, a banned person's paid spin on such a client would be served.
    /// </summary>
    [Fact]
    public void Both_spellings_of_every_cc30_slot_request_are_stakes_or_neither_is()
    {
        var wire = File.ReadAllText(Path.Combine(RepositoryRoot(), "backend", "src", "Platform.Protocol", "Slots", "Cc30SlotWire.cs"));
        var start = wire.IndexOf("public static string ShortRequest(string request)", StringComparison.Ordinal);
        Assert.True(start >= 0, "Cc30SlotWire has no ShortRequest");
        var end = wire.IndexOf("_ => request,", start, StringComparison.Ordinal);
        Assert.True(end > start, "ShortRequest has no default arm");
        var renamed = Renaming.Matches(wire[start..end])
            .Select(match => (Long: match.Groups["long"].Value, Short: ValueOf("Cc30SlotWire." + match.Groups["short"].Value)))
            .ToArray();

        // It saw the map: every request of the family is in it but glt, which is sent as itself (GSS:725).
        Assert.Equal(14, renamed.Length);
        Assert.Contains(("client-normal-spin-request", Cc30SlotWire.NormalSpin), renamed);
        Assert.All(renamed, pair => Assert.Equal(
            Cc30SlotGame.StakeRequests.Contains(pair.Short),
            Cc30SlotGame.StakeRequests.Contains(pair.Long)));
    }

    /// <summary>The requests the seat in <paramref name="file"/> serves: the values of the constants its HandleAsync switch names.</summary>
    private static HashSet<string> ServedBy(string file)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), "backend", "src", "Platform.GameHost", "Games", file));
        var start = text.IndexOf("public Task HandleAsync(string eventName", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{file}: no HandleAsync switch");
        var end = text.IndexOf("_ =>", start, StringComparison.Ordinal);
        Assert.True(end > start, $"{file}: the switch has no default arm");
        return Arm.Matches(text[start..end])
            .SelectMany(match => match.Groups["names"].Value.Split(" or ", StringSplitOptions.TrimEntries))
            .Select(ValueOf)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The value of a wire's constant named <c>Type.Member</c>.</summary>
    private static string ValueOf(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        var type = Wires.SingleOrDefault(wire => wire.Name == name[..dot]) ?? throw new InvalidOperationException($"{name}: a wire this test does not know");
        var field = type.GetField(name[(dot + 1)..], BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"{name}: no such constant");
        return (string)(field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null))!;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }
}
