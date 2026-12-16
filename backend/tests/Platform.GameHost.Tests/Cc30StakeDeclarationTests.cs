using System.Reflection;
using System.Text.RegularExpressions;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Chan;
using Platform.GameHost.Games.CoUp;
using Platform.GameHost.Games.Poker.Aof;
using Platform.GameHost.Games.Slots.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.Protocol.Cc30;
using Platform.Protocol.Chan;
using Platform.Protocol.CoUp;
using Platform.Protocol.Poker.Aof;
using Platform.Protocol.Slots;
using Platform.Protocol.XiDach.AutoDrawTo21;
using Platform.Protocol.XiDach.HoangGia;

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
            "Cc30SlotWire.TrialRespin", "Cc30SlotWire.TrialLeave",
        ]),
        ["coup"] = (typeof(CoUpGame), "CoUp/CoUpSession.cs", CoUpGame.StakeRequests,
        [
            // The lobby and the table seen; a game's moves, draw, resign; ready and its confirm, auto-ready and auto-rematch (the
            // start refuses a banned person: CoUpLeave.Banned); leaving; chat.
            "Cc30Wire.JoinGame", "Cc30Wire.LatestState", "CoUpWire.FindByCode", "CoUpWire.JoinById", "Cc30Wire.LeaveTable", "CoUpWire.Ready",
            "CoUpWire.AutoReady", "CoUpWire.ConfirmReady", "CoUpWire.Move", "CoUpWire.OfferDraw", "CoUpWire.AnswerDraw", "CoUpWire.QuitInfo",
            "CoUpWire.Resign", "CoUpWire.AutoRematch", "CoUpWire.Active", "Cc30Wire.ReadChat", "Cc30Wire.SendChat",
        ]),
        ["chan"] = (typeof(ChanGame), "Chan/ChanSession.cs", ChanGame.StakeRequests,
        [
            // The lobby and a table seen; ready and the owner's start (the start takes a banned person's mark back); a round's draw of the
            // dealer, moves, win and call; leaving; chat.
            "ChanWire.JoinGame", "Cc30Wire.LatestState", "ChanWire.TableInfo", "ChanWire.ReadHelp", "ChanWire.JoinLobby", "ChanWire.LeaveLobby",
            "ChanWire.LeaveTable", "ChanWire.Ready", "ChanWire.HostStart", "ChanWire.DealerDraw", "ChanWire.Draw", "ChanWire.Eat",
            "ChanWire.Discard", "ChanWire.Pass", "ChanWire.Claim", "ChanWire.SkipClaim", "ChanWire.ReturnCard", "ChanWire.DeclareWin",
            "ChanWire.SkipWin", "ChanWire.ClaimWin", "ChanWire.SkipClaimWin", "ChanWire.Call", "Cc30Wire.ReadChat", "ChanWire.Active",
        ]),
        ["pokeraof"] = (typeof(PokerAofGame), "Poker/Aof/PokerAofSession.cs", PokerAofGame.StakeRequests,
        [
            // The lobby and the table seen; a hand's all-in and fold; standing up, sitting out and back (between hands a banned
            // person's sitting ends, its chips back to the wallet); cash-outs; a player's card; chat.
            "Cc30Wire.JoinGame", "Cc30Wire.LatestState", "Cc30Wire.LeaveTable", "PokerAofWire.StandUp", "PokerAofWire.ReturnSeat",
            "PokerAofWire.SitOut", "PokerAofWire.AllIn", "PokerAofWire.Fold", "PokerAofWire.CashOut", "PokerAofWire.RegisterAutoCashOut",
            "PokerAofWire.UnregisterAutoCashOut", "PokerAofWire.PlayerInfo", "Cc30Wire.ReadChat", "Cc30Wire.SendChat",
        ]),
        ["xidach"] = (typeof(XiDachHoangGiaGame), "XiDach/HoangGia/XiDachHoangGiaSession.cs", XiDachHoangGiaGame.StakeRequests,
        [
            // The lobby seen, the quick play's level read; the confirm of bets already placed; a round's draws, stand, auto-draw; leaving; chat.
            "Cc30Wire.JoinGame", "Cc30Wire.LatestState", "XiDachHoangGiaWire.WalletInfo", "Cc30Wire.LeaveTable", "XiDachHoangGiaWire.ConfirmBet",
            "XiDachHoangGiaWire.SoloDraw", "XiDachHoangGiaWire.Stand", "XiDachHoangGiaWire.SetAutoDraw", "Cc30Wire.ReadChat", "Cc30Wire.SendChat", "XiDachHoangGiaWire.Draw",
        ]),
        ["xidach2422"] = (typeof(XiDachAutoDrawTo21Game), "XiDach/AutoDrawTo21/XiDachAutoDrawTo21Session.cs", XiDachAutoDrawTo21Game.StakeRequests,
        [
            // The lobby seen (a seated player back at its table); a round's draws, stand, auto-draw; leaving; chat.
            "Cc30Wire.JoinGame", "Cc30Wire.LatestState", "Cc30Wire.LeaveTable", "XiDachAutoDrawTo21Wire.Draw", "XiDachAutoDrawTo21Wire.Stand",
            "XiDachAutoDrawTo21Wire.SetAutoDraw", "Cc30Wire.SendChat",
        ]),
    };

    private static readonly Type[] Wires =
        [typeof(Cc30Wire), typeof(Cc30SlotWire), typeof(CoUpWire), typeof(ChanWire), typeof(PokerAofWire), typeof(XiDachHoangGiaWire), typeof(XiDachAutoDrawTo21Wire)];

    // An arm of the seat's switch: one request's constant, or several joined by "or", then "=>".
    private static readonly Regex Arm = new(@"^\s+(?<names>[A-Z]\w*\.\w+(?:\s+or\s+[A-Z]\w*\.\w+)*)\s+=>", RegexOptions.Multiline | RegexOptions.CultureInvariant);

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
        Assert.True(stakes.All(served.Contains), $"{game} declares a stake its seat does not serve: {string.Join(", ", stakes.Except(served))}");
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
