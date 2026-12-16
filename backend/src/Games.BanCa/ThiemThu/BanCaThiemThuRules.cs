namespace Games.BanCa.ThiemThu;

/// <summary>
/// Thiềm Thừ's rules (400; Sunwin's bundle cc30-fish4-1993): its fish, its parades, its rooms' worlds and its ten bullet levels — the
/// numbers moved here as they were when they were the family's (step B3, docs/THIET-KE-BAN-CA.md §2.6; WorldGoldenTests holds every
/// world they draw to the bit).
/// </summary>
public static class BanCaThiemThuRules
{
    /// <summary>Sunwin's Bắn Cá, Thiềm Thừ (bundle cc30-fish4-1993, the host lobby's <c>CA</c>, Define.ts:390): room 4 is the golden frog's.</summary>
    public const short GameId = 400;

    /// <summary>
    /// Every kind the client can draw (docs/HOP-DONG-BAN-CA.md §5.7). A kind with no client config is dropped by the client
    /// (NodePoolConfig1993.ts:399-402), so nothing else may ever be spawned. The info page's ranges, in steps of ten: "x20~x60",
    /// "x30~x100", "x60~x200", "x100~x500".
    /// </summary>
    private static readonly FishKind[] Kinds =
    [
        FishKind.Fixed(0, 100.5, 2),
        FishKind.Fixed(1, 100.5, 3),
        FishKind.Fixed(2, 80.4, 4),
        FishKind.Fixed(3, 80.4, 5),
        FishKind.Fixed(4, 40.2, 6),
        FishKind.Fixed(5, 80.4, 7),
        FishKind.Fixed(6, 80.4, 8),
        FishKind.Fixed(7, 60.3, 9),
        FishKind.Fixed(8, 60.3, 10),
        FishKind.Fixed(9, 60.3, 12),
        FishKind.Fixed(10, 60.3, 15),
        FishKind.Fixed(11, 60.3, 18),
        FishKind.Fixed(12, 60.3, 20),
        FishKind.Fixed(13, 20.1, 25),
        FishKind.Fixed(14, 40.2, 30),
        FishKind.Ranged(15, 40.2, 20, 60),
        FishKind.Fixed(16, 60.3, 50),
        FishKind.Ranged(17, 40.2, 30, 100),
        FishKind.Fixed(18, 40.2, 80),
        FishKind.Fixed(19, 40.2, 100),
        FishKind.Ranged(20, 40.2, 60, 200),
        FishKind.Fixed(21, 40.2, 150),
        FishKind.Fixed(22, 20.1, 180),
        FishKind.Fixed(23, 20.1, 220),
        FishKind.Ranged(24, 20.1, 100, 500),
        FishKind.Fixed(25, 20.1, 300),
        new(FishKinds.LaserSquid, 20.1, FishRole.LaserSquid, 0, 0),
        FishKind.Ranged(30, 20.1, 100, 500),
        FishKind.Ranged(31, 20.1, 100, 500),
        new(FishKinds.BombFish, 20.1, FishRole.BombFish, 0, 0),
        new(FishKinds.KingFish, 60.3, FishRole.KingFish, 0, 0),
        // The school leaders' own multipliers: the info page's "Cá đặc biệt" row in its order, each twice its school's fish.
        new(90, 100.5, FishRole.SchoolLeader, 4, 4),
        new(91, 100.5, FishRole.SchoolLeader, 6, 6),
        new(92, 80.4, FishRole.SchoolLeader, 8, 8),
        new(96, 80.4, FishRole.SchoolLeader, 16, 16),
        new(910, 60.3, FishRole.SchoolLeader, 30, 30),
        // Bosses move by their own animation (gfDragon.ts:28-32), or not at all (the frog): no speed.
        new(FishKinds.Dragon, 0, FishRole.Boss, 0, 0),
        new(FishKinds.GoldenFrog, 0, FishRole.Boss, 0, 0),
    ];

    /// <summary>
    /// The five parades. Slot counts and durations are the client's, measured from its constants by the reading pass
    /// (docs/HOP-DONG-BAN-CA.md §5.4) — the client's slot count of each kind (gfFishGroupData.ts:41-46 reads the slots in order):
    /// 143, 75, 182, 127, 59; the kinds in the slots of 0–3 are the server's to choose (Q5), and parade 2 takes the ones its own
    /// class suggests (FishGroup031993.ts:17-22). Parade 4, the yin-yang, is the client's own to the kind: the five school leaders
    /// each before its school, then the yin and the yang (docs/THIET-KE-BAN-CA.md §9.1).
    /// </summary>
    private static readonly ParadeShape[] Shapes =
    [
        // FishGroup171993: two rings of 80 and 30, two small rings of 16, one fish in the centre.
        new(0, ParadeShape.Repeat((80, 1), (30, 3), (16, 6), (16, 6), (1, 21)), 65_000),
        // FishGroup181993: 23 from the top, 23 from the bottom, 23 in formation, 6 springs.
        new(1, ParadeShape.Repeat((23, 2), (23, 2), (23, 9), (6, 14)), 54_000),
        // FishGroup031993: its own hint — kinds [1,2,3,4,1,2,3,5], counts [40,30,20,1,40,30,20,1].
        new(2, ParadeShape.Repeat((40, 1), (30, 2), (20, 3), (1, 4), (40, 1), (30, 2), (20, 3), (1, 5)), 51_000),
        // FishGroup191993: a V up and a V down of 23, four lines of 16, 17 in the middle.
        new(3, ParadeShape.Repeat((23, 0), (23, 0), (16, 7), (16, 7), (16, 8), (16, 8), (17, 12)), 66_200),
        // FishGroupYinYang1993: E = [1,20,1,14,1,10,1,5,1,3,1,1] (FishGroupYinYang1993.ts:28) over YIN_YANG_FISH_KIND in its order
        // (Config1993.ts:105-118) — Kim 90 + 20 × 0, Mộc 91 + 14 × 1, Hoả 92 + 10 × 2, Thổ 96 + 5 × 6, Thuỷ 910 + 3 × 10, Âm 22, Dương 31.
        new(4, ParadeShape.Repeat((1, 90), (20, 0), (1, 91), (14, 1), (1, 92), (10, 2), (1, 96), (5, 6), (1, 910), (3, 10), (1, 22), (1, 31)), 45_000),
    ];

    /// <summary>
    /// The core's plan (room 1, and the fish of rooms 3 and 4 until their bosses come): every fixed and ranged kind, small ones
    /// often, big ones rarely, about 25–40 fish on screen; the squid, the bomb and the king about one each in two normal phases
    /// (docs/THIET-KE-BAN-CA.md §9.1). Kind 11 swims only as the king's soldiers: the client marks every one of it on the screen
    /// as a soldier when a king comes (LeaderFish1993.ts:87). The school leaders swim in parade 4.
    /// </summary>
    private static readonly WorldPlan Core = new(
        [
            new(0, 120), new(1, 120), new(2, 100), new(3, 100), new(4, 60), new(5, 90), new(6, 90), new(7, 80), new(8, 80),
            new(9, 50), new(10, 50), new(12, 40), new(13, 25), new(14, 30), new(16, 20),
            new(15, 15), new(17, 12), new(20, 8),
            new(18, 10), new(19, 8), new(21, 5), new(22, 4), new(23, 4), new(25, 3),
            new(24, 2), new(30, 2), new(31, 2),
            new(FishKinds.LaserSquid, 4), new(FishKinds.BombFish, 4), new(FishKinds.KingFish, 3),
        ],
        NormalMs: 180_000,
        LeastGapMs: 700,
        MostGapMs: 1_700,
        SchoolPercent: 30,
        SchoolLeast: 3,
        SchoolMost: 6,
        SchoolMostMultiplier: 10,
        ParadeKinds: [0, 1, 2, 3, 4]);

    /// <summary>
    /// The rules: room 3's world is the core's with the dragon once a normal phase (docs/THIET-KE-BAN-CA.md §10.1); rooms 1 and 4 the
    /// core's — the golden frog of room 4 is no fish of the schedule: its life follows its pops (the database's), not the world's
    /// clock. The client draws bullets for levels 0..9 only (NodePoolConfig1993.ts:327-357): an 11th level crashes it.
    /// </summary>
    public static BanCaRules Rules { get; } = new(
        GameId,
        Kinds,
        Shapes,
        new Dictionary<RoomKind, WorldPlan>
        {
            [RoomKind.Normal] = Core,
            [RoomKind.Dragon] = Core with { Boss = RoomBoss.Dragon },
            [RoomKind.Frog] = Core with { Boss = RoomBoss.Frog },
        },
        mostBetLevels: 10);
}
