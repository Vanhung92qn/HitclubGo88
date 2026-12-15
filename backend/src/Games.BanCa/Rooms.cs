using System.Globalization;

namespace Games.BanCa;

/// <summary>The client's three rooms (Config1993.ts:25-29): their scenes are "ktfGame1993_" + the id.</summary>
public enum RoomKind
{
    /// <summary>"Khám phá Đại Dương" (the lobby's "Phòng Tập Sự" button): no boss.</summary>
    Normal = 1,

    /// <summary>"Phòng Kho Báu Thần Long": the dragon (32) and its jackpot.</summary>
    Dragon = 3,

    /// <summary>
    /// The client's room 4: Thiềm Thừ's "Phòng Thu Phục Thiềm Thừ" — the golden frog (64), its gun and its jackpot —, Hải Thần's "Đón Lộc
    /// Thần Tiền" — the gods (79, 39) and their two jackpots. The name is the first version's: what the room's boss does follows its plan
    /// (<see cref="WorldPlan.Boss"/>), never this name (the portal lead's Q11, 2026-12-15).
    /// </summary>
    Frog = 4,
}

/// <summary>A room's money rules: its bullet levels (the wire's <c>BetConfig</c>) and its return to player.</summary>
public sealed record RoomRules(RoomKind Kind, IReadOnlyList<long> Bets, int RtpBasisPoints)
{
    /// <summary>The smallest bullet: entering the room takes at least this much in the wallet.</summary>
    public long LeastBet => Bets[0];

    public bool Offers(long bet) => Bets.Contains(bet);
}

/// <summary>The rooms the owner approved (Q2, Q3 of docs/THIET-KE-BAN-CA.md §14), and the client's limits on them.</summary>
public static class Rooms
{
    /// <summary>
    /// The most bullet levels any version's client shows (Thiềm Thừ's ten; the database holds every room to it, V340): a version's own
    /// limit is its rules' <see cref="BanCaRules.MostBetLevels"/>.
    /// </summary>
    public const int MostBetLevels = 10;

    /// <summary>Q2: 96%.</summary>
    public const int DefaultRtpBasisPoints = 9_600;

    /// <summary>Thiềm Thừ's rooms (400) as V340 seeded them.</summary>
    public static IReadOnlyList<RoomRules> Defaults { get; } =
    [
        new(RoomKind.Normal, [100, 200, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000], DefaultRtpBasisPoints),
        new(RoomKind.Dragon, [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000], DefaultRtpBasisPoints),
        new(RoomKind.Frog, [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000], DefaultRtpBasisPoints),
    ];

    /// <summary>
    /// A version's client's limits on a set of its rooms: each room once, one the version has; 1 to its
    /// <see cref="BanCaRules.MostBetLevels"/> levels, strictly rising, positive, at most <see cref="CatchOdds.MostBet"/> (every catch
    /// exact in JavaScript); and the same count in every room, because the client never shortens its bullet list when it changes
    /// room (gfDataStore.ts:187-189: a shorter list leaves stale levels selectable).
    /// </summary>
    public static void Validate(BanCaRules rules, IReadOnlyList<RoomRules> rooms)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rooms);
        if (rooms.Count == 0 || rooms.Select(room => room.Kind).Distinct().Count() != rooms.Count)
        {
            throw new ArgumentException("Each room once.", nameof(rooms));
        }

        foreach (var room in rooms)
        {
            if (!rules.Rooms.Contains(room.Kind))
            {
                throw new ArgumentException($"No room {room.Kind} in version {rules.GameId}.", nameof(rooms));
            }

            if (room.Bets.Count == 0 || room.Bets.Count > rules.MostBetLevels)
            {
                throw new ArgumentException($"Room {room.Kind}: 1 to {rules.MostBetLevels} bullet levels.", nameof(rooms));
            }

            for (var i = 0; i < room.Bets.Count; i++)
            {
                if (room.Bets[i] <= 0 || room.Bets[i] > CatchOdds.MostBet || (i > 0 && room.Bets[i] <= room.Bets[i - 1]))
                {
                    throw new ArgumentException($"Room {room.Kind}: bullet levels positive and strictly rising.", nameof(rooms));
                }
            }

            if (room.RtpBasisPoints is < 0 or > CatchOdds.RtpScale)
            {
                throw new ArgumentException($"Room {room.Kind}: a return between 0 and 100%.", nameof(rooms));
            }
        }

        if (rooms.Select(room => room.Bets.Count).Distinct().Count() != 1)
        {
            throw new ArgumentException("Every room has the same count of bullet levels.", nameof(rooms));
        }
    }

    /// <summary>The room a lobby button asks for: <c>KindID</c> arrives as the string "1", "3" or "4" (ktfLobby1993.prefab #89/#302/#308).</summary>
    public static bool TryParse(string? kindId, out RoomKind room)
    {
        if (long.TryParse(kindId, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return TryParse(value, out room);
        }

        room = default;
        return false;
    }

    /// <summary>The room a numeric <c>KindID</c> names (a promotion's "play now" sends whatever number it was given).</summary>
    public static bool TryParse(long kindId, out RoomKind room)
    {
        room = kindId is >= 1 and <= 4 ? (RoomKind)kindId : default;
        return kindId is >= 1 and <= 4 && Enum.IsDefined(room);
    }

    public static RoomRules Of(IReadOnlyList<RoomRules> rooms, RoomKind kind)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        return rooms.FirstOrDefault(room => room.Kind == kind) ?? throw new ArgumentOutOfRangeException(nameof(kind), kind, "No such room.");
    }
}
