using System.Globalization;
using Games.BanCa.HaiThan;
using Games.BanCa.ThiemThu;

namespace Games.BanCa;

/// <summary>
/// A version's own rules (CLAUDE.md §2; docs/THIET-KE-BAN-CA.md §2.6): the fish its client draws — each kind's speed, role and
/// multiplier —, its parades, its rooms and the world each draws, and the most bullet levels its client shows. The family's rules —
/// a catch's odds (<see cref="CatchOdds"/>), the special fish (<see cref="SpecialFish"/>), the dragon's balls, the jackpots — act on
/// whichever version's fish. A host takes a desk's from its row's game id (<see cref="Of"/>); a room's money rules — its bullet
/// levels and its return — are the database's (<see cref="RoomRules"/>), within this version's <see cref="MostBetLevels"/>.
/// </summary>
public sealed class BanCaRules
{
    private readonly Dictionary<int, FishKind> _kinds;
    private readonly Dictionary<RoomKind, WorldPlan> _plans;

    /// <param name="parades">The version's parades, kinds 0, 1, 2… in order; every slot of a kind the catalogue holds.</param>
    /// <param name="plans">The world of each room the version has: every kind it weighs swims, every parade it names is one of these.</param>
    /// <param name="mostBetLevels">The most bullet levels the version's client shows: 1 to <see cref="Games.BanCa.Rooms.MostBetLevels"/>.</param>
    public BanCaRules(short gameId, IReadOnlyList<FishKind> kinds, IReadOnlyList<ParadeShape> parades, IReadOnlyDictionary<RoomKind, WorldPlan> plans, int mostBetLevels)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(parades);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentOutOfRangeException.ThrowIfLessThan(mostBetLevels, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(mostBetLevels, Games.BanCa.Rooms.MostBetLevels);
        GameId = gameId;
        MostBetLevels = mostBetLevels;
        Kinds = [.. kinds];
        _kinds = new Dictionary<int, FishKind>(Kinds.Count);
        foreach (var kind in Kinds)
        {
            if (!_kinds.TryAdd(kind.Kind, kind))
            {
                throw new ArgumentException($"Fish kind {kind.Kind} twice.", nameof(kinds));
            }
        }

        if (parades.Count == 0)
        {
            throw new ArgumentException("A version has parades.", nameof(parades));
        }

        var shapes = new ParadeShape[parades.Count];
        for (var index = 0; index < parades.Count; index++)
        {
            var shape = parades[index];
            if (shape.ParadeKind != index || shape.SlotKinds.Count == 0 || shape.DurationMs <= ParadeShape.StartDelayMs)
            {
                throw new ArgumentException($"Parade {index}: kind {index}, its slots, a length past its start.", nameof(parades));
            }

            foreach (var kind in shape.SlotKinds)
            {
                if (!_kinds.ContainsKey(kind))
                {
                    throw new ArgumentException($"Parade {index} holds fish kind {kind}, which the version's client does not draw.", nameof(parades));
                }
            }

            shapes[index] = shape with { Schools = SchoolsOf(shape.SlotKinds) };
        }

        Parades = shapes;
        _plans = new Dictionary<RoomKind, WorldPlan>(plans);
        if (_plans.Count == 0)
        {
            throw new ArgumentException("A version has rooms.", nameof(plans));
        }

        foreach (var (room, plan) in _plans)
        {
            if (!Enum.IsDefined(room) || (plan.Boss == RoomBoss.Dragon) != (room == RoomKind.Dragon)
                || (plan.Boss is RoomBoss.Frog or RoomBoss.Gods) != (room == RoomKind.Frog))
            {
                throw new ArgumentException($"Room {room}: a room of the client's, the dragon in room 3 only, the frog or the gods in room 4 only.", nameof(plans));
            }

            FishSchedule.Check(this, plan);
        }

        Rooms = [.. _plans.Keys.Order()];
    }

    /// <summary>Every version's rules, each once, in the order of <see cref="BanCaVersions.All"/>.</summary>
    public static IReadOnlyList<BanCaRules> All { get; } = [BanCaThiemThuRules.Rules, BanCaHaiThanRules.Rules];

    public short GameId { get; }

    /// <summary>Every kind the version's client draws: a kind no catalogue holds is dropped by the client, so none other is spawned.</summary>
    public IReadOnlyList<FishKind> Kinds { get; }

    public IReadOnlyList<ParadeShape> Parades { get; }

    /// <summary>The rooms the version has, in order.</summary>
    public IReadOnlyList<RoomKind> Rooms { get; }

    /// <summary>The most bullet levels the version's client shows; every room of the version shows as many.</summary>
    public int MostBetLevels { get; }

    /// <summary>The rules of the version whose game id this is.</summary>
    public static BanCaRules Of(short gameId) =>
        All.FirstOrDefault(rules => rules.GameId == gameId)
        ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No rules of a Bắn Cá version with this game id.");

    public FishKind KindOf(int kind) =>
        _kinds.TryGetValue(kind, out var found) ? found : throw new ArgumentOutOfRangeException(nameof(kind), kind, "The client draws no such fish.");

    public bool HasKind(int kind) => _kinds.ContainsKey(kind);

    public ParadeShape ParadeOf(int paradeKind) =>
        paradeKind >= 0 && paradeKind < Parades.Count ? Parades[paradeKind] : throw new ArgumentOutOfRangeException(nameof(paradeKind), paradeKind, "No such parade.");

    /// <summary>The plan of a room's world.</summary>
    public WorldPlan PlanOf(RoomKind room) =>
        _plans.TryGetValue(room, out var plan) ? plan : throw new ArgumentOutOfRangeException(nameof(room), room, "The version has no such room.");

    /// <summary>The version's room whose boss is <paramref name="boss"/> (<see cref="WorldPlan.Boss"/>), or null: none.</summary>
    public RoomKind? RoomOf(RoomBoss boss) => Rooms.Where(room => PlanOf(room).Boss == boss).Select(room => (RoomKind?)room).FirstOrDefault();

    /// <summary>A desk's world: its seed, its room's plan.</summary>
    public FishSchedule WorldOf(long seed, RoomKind room) => new(seed, this, PlanOf(room));

    /// <summary>The schools of a parade: each leader of the catalogue, and the slots right after it of its kind less its leading 9.</summary>
    private List<ParadeSchool> SchoolsOf(IReadOnlyList<int> slotKinds)
    {
        var schools = new List<ParadeSchool>();
        for (var slot = 0; slot < slotKinds.Count; slot++)
        {
            if (KindOf(slotKinds[slot]).Role != FishRole.SchoolLeader)
            {
                continue;
            }

            // The client's own rule: a leader's school is the kind written after its leading 9 (Utilities1993.ts:14-20).
            var followerKind = int.Parse(slotKinds[slot].ToString(CultureInfo.InvariantCulture)[1..], CultureInfo.InvariantCulture);
            var count = 0;
            while (slot + 1 + count < slotKinds.Count && slotKinds[slot + 1 + count] == followerKind)
            {
                count++;
            }

            schools.Add(new ParadeSchool(slot, slot + 1, count));
        }

        return schools;
    }
}
