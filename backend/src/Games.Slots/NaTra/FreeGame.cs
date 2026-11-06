using Games.Slots.Cc30;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.NaTra;

/// <summary>
/// Đại Chiến as it stands between spins (docs/HOP-DONG-SLOT-CC30.md §7; IMG 8; Q10).
/// </summary>
/// <param name="Value">The coins one Spirit pays: the Scatters' coins on the spin that opened the option (<c>ssi</c>'s first part).</param>
/// <param name="Left">Spins left (<c>fRe</c>).</param>
/// <param name="Total">Spins awarded so far, the extra ones among them (<c>fta</c>).</param>
/// <param name="Credit">The Spirits' coins so far (<c>tsc</c>, the "bí kíp").</param>
/// <param name="WonCoins">What the free game has won so far, in coins, without a pop (<c>fa</c> ÷ coin).</param>
public sealed record FreeGameState(long Value, int Left, int Total, long Credit, long WonCoins);

/// <summary>One free spin and what it did.</summary>
/// <param name="Matrix">The cells by reel, as <c>mx</c>.</param>
/// <param name="Wins">The ways won, the Spirit standing for every symbol.</param>
/// <param name="Spirits">How many Spirits landed: each pays <see cref="FreeGameState.Value"/> coins.</param>
/// <param name="WonCoins">The coins of this spin: its ways and its Spirits (<c>wa</c> ÷ coin).</param>
/// <param name="Pops">Whether a Spirit popped the level's top jackpot.</param>
/// <param name="After">The free game after this spin.</param>
public sealed record FreeSpin(IReadOnlyList<short> Matrix, IReadOnlyList<WayWin> Wins, int Spirits, long WonCoins, bool Pops, FreeGameState After)
{
    /// <summary>Whether the spin awarded three more (three Spirits or more).</summary>
    public bool Retriggers => Spirits >= FreeGame.SpiritsForMore;
}

public static class FreeGame
{
    /// <summary>The spins of Đại Chiến (IMG 6).</summary>
    public const int Spins = 8;

    /// <summary>Spirits on one spin that award more spins (IMG 8: "Đủ 3 biểu tượng … trở lên sẽ cộng thêm 3 lượt quay").</summary>
    public const int SpiritsForMore = 3;

    public const int MoreSpins = 3;

    /// <summary>The free game the option opens, its Spirit worth the Scatters' coins.</summary>
    public static FreeGameState Open(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        return new FreeGameState(value, Spins, Spins, 0, 0);
    }

    /// <summary>A free spin: fifteen cells from the level's free table, then whether a Spirit pops, one draw a Spirit until one does.</summary>
    public static FreeSpin Spin(NaTraLevel level, FreeGameState state, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(random);
        var matrix = new short[15];
        for (var at = 0; at < matrix.Length; at++)
        {
            matrix[at] = level.Free.Draw(random);
        }

        var pops = false;
        var spirits = NaTraSpin.Count(matrix, Spirit);
        for (var spirit = 0; spirit < spirits && !pops; spirit++)
        {
            pops = random.NextBelow(1_000_000) < level.SpiritPopPpm;
        }

        return Read(state, matrix, pops);
    }

    /// <summary>What a free spin of these cells does. Pure: the same arguments always read the same.</summary>
    public static FreeSpin Read(FreeGameState state, IReadOnlyList<short> matrix, bool pops)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(matrix);
        if (state.Left <= 0)
        {
            throw new InvalidOperationException("The free game has no spin left.");
        }

        var cells = matrix.ToArray();
        var wins = Pays.Read(cells, 3, Spirit);
        var spirits = NaTraSpin.Count(cells, Spirit);
        var more = spirits >= SpiritsForMore ? MoreSpins : 0;
        var credit = checked(spirits * state.Value);
        var won = checked(wins.Sum(win => win.Coins) + credit);
        var after = new FreeGameState(state.Value, state.Left - 1 + more, state.Total + more, checked(state.Credit + credit), checked(state.WonCoins + won));
        return new FreeSpin(cells, wins, spirits, won, pops && spirits > 0, after);
    }
}
