using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;

namespace Games.Chan;

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator, without modulo bias.</summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

public static class Shuffle
{
    /// <summary>The 100 cards in a uniformly random order (Fisher–Yates, one draw of the source per card).</summary>
    public static ImmutableArray<Card> Deck(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cards = Card.Deck.ToArray();
        for (var i = cards.Length - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }

        return [.. cards];
    }
}

/// <summary>
/// A move as text, for the round's record (<c>game.chan_move.move</c>): "draw", "pass", "eat:42", "discard:7", "return:7", "stock:1",
/// "flip:2", "claim", "skip-claim", "win", "skip-win", "claim-win", "skip-claim-win", "call:12,2,3" (pattern ids, one per time;
/// "call:" for a silent call).
/// </summary>
public static class MoveText
{
    public static string Format(Move move)
    {
        ArgumentNullException.ThrowIfNull(move);
        return move switch
        {
            Move.ChooseStock(var group) => $"stock:{group.ToString(CultureInfo.InvariantCulture)}",
            Move.ChooseFlip(var group) => $"flip:{group.ToString(CultureInfo.InvariantCulture)}",
            Move.Draw => "draw",
            Move.Eat(var card) => $"eat:{card.Id.ToString(CultureInfo.InvariantCulture)}",
            Move.Pass => "pass",
            Move.Discard(var card) => $"discard:{card.Id.ToString(CultureInfo.InvariantCulture)}",
            Move.Claim => "claim",
            Move.SkipClaim => "skip-claim",
            Move.ReturnCard(var card) => $"return:{card.Id.ToString(CultureInfo.InvariantCulture)}",
            Move.DeclareWin => "win",
            Move.SkipWin => "skip-win",
            Move.ClaimWin => "claim-win",
            Move.SkipClaimWin => "skip-claim-win",
            Move.CallOut(var called) => "call:" + string.Join(',', called.Ids.Select(id => id.ToString(CultureInfo.InvariantCulture))),
            _ => throw new ArgumentOutOfRangeException(nameof(move), move, "Unknown move."),
        };
    }

    public static Move Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var name = colon < 0 ? text : text[..colon];
        var argument = colon < 0 ? null : text[(colon + 1)..];
        int Number() => int.Parse(argument!, NumberStyles.None, CultureInfo.InvariantCulture);
        return name switch
        {
            "stock" => new Move.ChooseStock(Number()),
            "flip" => new Move.ChooseFlip(Number()),
            "draw" => new Move.Draw(),
            "eat" => new Move.Eat(new Card(Number())),
            "pass" => new Move.Pass(),
            "discard" => new Move.Discard(new Card(Number())),
            "claim" => new Move.Claim(),
            "skip-claim" => new Move.SkipClaim(),
            "return" => new Move.ReturnCard(new Card(Number())),
            "win" => new Move.DeclareWin(),
            "skip-win" => new Move.SkipWin(),
            "claim-win" => new Move.ClaimWin(),
            "skip-claim-win" => new Move.SkipClaimWin(),
            "call" => new Move.CallOut(PatternTally.FromIds(argument!.Length == 0
                ? []
                : argument.Split(',').Select(id => int.Parse(id, NumberStyles.None, CultureInfo.InvariantCulture)))
                ?? throw new FormatException($"Unknown pattern in '{text}'.")),
            _ => throw new FormatException($"Unknown move '{text}'."),
        };
    }
}
