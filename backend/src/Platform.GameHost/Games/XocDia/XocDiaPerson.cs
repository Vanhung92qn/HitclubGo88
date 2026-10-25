namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// A person in a room or at a table of the family — a player, or a guest of a virtual table —, with the money its place in the
/// lists goes by. Each version seats and lists its people by <see cref="Richest"/>.
/// </summary>
internal readonly record struct XocDiaPerson(long PlayerId, string DisplayName, long Money)
{
    /// <summary>The richest first; of two as rich, the lower id: the order the places are given in.</summary>
    public static IComparer<XocDiaPerson> Richest { get; } = Comparer<XocDiaPerson>.Create(
        (one, other) => one.Money != other.Money ? other.Money.CompareTo(one.Money) : one.PlayerId.CompareTo(other.PlayerId));
}
