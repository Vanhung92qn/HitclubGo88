using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// A seat that only WATCHES a round reads the round as everybody sees it (IWatchedRound; the owner, 2026-11-02): in every
/// card game the round gives one, its frame is a frame for everybody built from the rules' public view, and that view has
/// no room for a hand — one constructor, internal; nothing to set from outside; no member that holds a seat's cards. Read
/// from the sources, as the games' own plug-in tests read theirs.
/// </summary>
public sealed partial class WatchedRoundTests
{
    /// <summary>The card games at the tables: the folder of their plug-in, and the rules project that makes their public view (none for Mậu Binh: it shows no card).</summary>
    public static TheoryData<string, string?> Games => new()
    {
        { "TienLen", "Games.TienLen" },
        { "SamLoc", "Games.SamLoc" },
        { "Phom", "Games.Phom" },
        { "Lieng", "Games.Lieng" },
        { "Poker", "Games.Poker" },
        { "XiTo", "Games.XiTo" },
        { "MauBinh", null },
    };

    [Theory]
    [MemberData(nameof(Games))]
    public void A_card_games_round_shows_a_watcher_a_frame_for_everybody_and_its_rules_a_view_with_no_room_for_a_hand(string game, string? rules)
    {
        var plugIn = Path.Combine(RepositoryLayout.BackendRoot, "src", "Platform.GameHost", "Games", game);
        var round = Read(Path.Combine(plugIn, $"{game}Round.cs"));
        Assert.Matches($@"\binternal\s+sealed\s+class\s+{game}Round\s*:\s*ITableRound\s*,\s*IWatchedRound\b", round);
        Assert.Matches(@"\bpublic\s+TableFrame\?\s+WatchOf\s*\(\s*long\s+watcherId\s*,\s*TableSnapshot\s+table\s*,\s*TimeSpan\s+clockLeft\s*\)", round);

        // The frame a watcher reads: one record, for everybody, built from no seat's view.
        var frames = Read(Path.Combine(plugIn, $"{game}FrameTypes.cs"));
        var watch = WatchFrame().Match(frames);
        Assert.True(watch.Success, $"{game} has no WatchFrame record");
        Assert.Equal("TableFrame", watch.Groups["base"].Value);
        Assert.DoesNotMatch(@"\bRoundView\b|\bSeatArranging\b|\bHole\b|\bHand\b", watch.Groups["values"].Value);
        Assert.Single(WatchFrame().Matches(frames));

        if (rules is null)
        {
            return;
        }

        // The rules' view of the round as everybody sees it: made by them alone, and nothing in it holds a seat's cards.
        var view = Read(Path.Combine(RepositoryLayout.BackendRoot, "src", rules, "RoundView.cs"));
        var declared = Regex.Match(view, @"\bpublic\s+sealed\s+class\s+PublicView\b(?<head>[^{;]*)\{", RegexOptions.CultureInvariant);
        Assert.True(declared.Success && !declared.Groups["head"].Value.Contains('('), $"{rules}: PublicView takes its values in its head");
        var body = Body(view, declared.Index + declared.Length - 1);
        Assert.Equal(["internal PublicView("], Regex.Matches(body, @"(?:\w+\s+)?\bPublicView\s*\(", RegexOptions.CultureInvariant).Select(found => found.Value));
        Assert.DoesNotMatch(@"\bset\s*;|\binit\s*;", body);
        Assert.DoesNotMatch(@"\bpublic\s+(?:CardSet|Hand|Hole|SeatHand|SeatState|SeatHole)\b", body);
        Assert.DoesNotMatch(@"\bpublic\s+\w[\w<>?,\s]*\s+(?:Hand|Hole|Holes|Hands|Dealt)\s*\{", body);

        // And only the round's own file asks for it, of its own state.
        Assert.Contains("Round.PublicOf(_state)", round, StringComparison.Ordinal);
    }

    private static string Read(string path)
    {
        Assert.True(File.Exists(path), $"{RepositoryLayout.Relative(path)} is missing");
        return File.ReadAllText(path);
    }

    // The body of a type from the brace that opens it: up to the brace that closes it.
    private static string Body(string code, int open)
    {
        var depth = 0;
        for (var at = open; at < code.Length; at++)
        {
            depth += code[at] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return code[open..(at + 1)];
            }
        }

        throw new InvalidOperationException("A body that never closes.");
    }

    [GeneratedRegex(@"\binternal\s+sealed\s+record\s+WatchFrame\s*\((?<values>[^)]*)\)\s*:\s*(?<base>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex WatchFrame();
}
