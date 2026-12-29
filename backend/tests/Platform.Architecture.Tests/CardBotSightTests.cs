using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// A card-game bot's code reaches no wider than the frames its table tells it (docs/THIET-KE-BOT-GAME-BAI.md §3, §8): the
/// seat, the director and every game's bot name no round, no view of a round, no frame a table builds before it is encoded,
/// no hand of a round's state and no table actor. A bot reads the bytes of frames (<c>WireFrame</c>/<c>SeatView</c>) the
/// table hands it, and the director the tables' glances. The bot never PULLS the wider picture; where the super-expert sees
/// every hand (§4.9, part F), it is the TABLE that PUSHES the whole truth to the machine (<c>SeeTruth</c>), as encoded views
/// the bot reads like any frame — so a person on the wire is still told only its own cards, and this guard still holds.
/// </summary>
public sealed partial class CardBotSightTests
{
    private const string Bots = "backend/src/Platform.GameHost/CardBots/";
    private const string Games = "backend/src/Platform.GameHost/Games/";

    [Fact]
    public void A_bot_reads_its_own_seats_frames_and_nothing_wider()
    {
        var root = Path.Combine(RepositoryLayout.BackendRoot, "src", "Platform.GameHost");
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(file => (Path: RepositoryLayout.Relative(file), Code: WithoutComments(File.ReadAllText(file))))
            .Where(file => file.Path.StartsWith(Bots, StringComparison.Ordinal)
                || (file.Path.StartsWith(Games, StringComparison.Ordinal)
                    && (file.Path.EndsWith("BotPlayer.cs", StringComparison.Ordinal) || file.Path.EndsWith("BotGame.cs", StringComparison.Ordinal))))
            .ToList();

        // A check that looked at nothing proves nothing.
        Assert.Contains(files, file => file.Path == Bots + "CardBotSeat.cs");
        Assert.Contains(files, file => file.Path == Bots + "CardBotDirector.cs");
        Assert.Contains(files, file => file.Path == Games + "TienLen/TienLenBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "SamLoc/SamLocBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "MauBinh/MauBinhBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "Lieng/LiengBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "Phom/PhomBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "Poker/PokerBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "XiTo/XiToBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "Catte/CatteBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "Catte/CatteBotGame.cs");
        Assert.Contains(files, file => file.Path == Games + "CaoRua/CaoRuaBotPlayer.cs");
        Assert.Contains(files, file => file.Path == Games + "CaoRua/CaoRuaBotGame.cs");

        var wider = files.SelectMany(file => Wider().Matches(file.Code).Select(found => $"{file.Path}: {found.Value}")).ToList();
        Assert.True(wider.Count == 0, "A bot names more than its seat is told:\n" + string.Join('\n', wider));

        // The seat hands its player the bytes the table encoded for it, and the player reads a frame as the client does.
        Assert.Contains("wire.Json", files.Single(file => file.Path == Bots + "CardBotSeat.cs").Code, StringComparison.Ordinal);
        Assert.Contains("public void Read(JsonArray frame)", files.Single(file => file.Path == Games + "TienLen/TienLenBotPlayer.cs").Code, StringComparison.Ordinal);
        Assert.Contains("public void Read(JsonArray frame)", files.Single(file => file.Path == Games + "SamLoc/SamLocBotPlayer.cs").Code, StringComparison.Ordinal);
        Assert.Contains("public void Read(JsonArray frame)", files.Single(file => file.Path == Games + "Catte/CatteBotPlayer.cs").Code, StringComparison.Ordinal);
        Assert.Contains("public void Read(JsonArray frame)", files.Single(file => file.Path == Games + "CaoRua/CaoRuaBotPlayer.cs").Code, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the bots say at a table (docs/THIET-KE-BOT-GAME-BAI.md §13) is put together from what everybody there was told: neither the talk nor
    /// its lines name what a bot was shown of the hands, or its brain.
    /// </summary>
    [Fact]
    public void What_a_bot_says_is_made_of_nothing_that_carries_a_card()
    {
        foreach (var name in (string[])["CardBotTalk.cs", "CardBotLines.cs"])
        {
            var code = WithoutComments(File.ReadAllText(Path.Combine(RepositoryLayout.BackendRoot, "src", "Platform.GameHost", "CardBots", name)));
            Assert.Contains("CardTopic", code, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\bCardBotSight\b|\bSeatView\b|\bICardBotPlayer\b|\bICardBotGame\b|\bSee(?:Truth)\b", code);
        }
    }

    // A round, a view of one, a frame before it is encoded, a narration, a hand read out of a round's state, a table actor.
    [GeneratedRegex(
        @"\bITableRound\b|\bRoundState\b|\bRoundView\b|\bRoundTranscript\b|\bSeatFrame\b|\bTableFrame\b|\bNarration\b|\bHandOf\b|\bViewOf\b|\bTableActor\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Wider();

    private static string WithoutComments(string source) =>
        BlockComment().Replace(LineComment().Replace(source, ""), " ");

    [GeneratedRegex(@"//[^\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineComment();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex BlockComment();
}
