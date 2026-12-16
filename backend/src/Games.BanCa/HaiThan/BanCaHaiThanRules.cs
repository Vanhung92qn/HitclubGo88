namespace Games.BanCa.HaiThan;

/// <summary>
/// Hải Thần's rules (2400; the gen-B portals' bundle ktek_fish_1999; docs/cong/go88/HOP-DONG-BAN-CA.md §4, §5): its fish, its five
/// parades, the worlds of its rooms 1 and 3 and its seven bullet levels (step B3, docs/THIET-KE-BAN-CA.md §2.7); its mini boss in
/// parade 0 and its lucky fish (step B3b, §2.8). Its room 4 is closed (the contract's §8.1): no world here, so no desk of it can open.
/// </summary>
public static class BanCaHaiThanRules
{
    /// <summary>
    /// The gen-B portals' Bắn Cá, Hải Thần (Hitclub, Go88: bundle ktek_fish_1999, lobby id <c>ktf_1999</c>), named after its mini boss
    /// Trấn Hải Thần (docs/cong/go88/HOP-DONG-BAN-CA.md): the canonical id 2400 the lead registered (docs/cong/README.md §5) — no client
    /// sends it. Its rows come with V590, its switch closed; its rules with step B3 (its seven levels and its dragon jackpot's seed in
    /// V600), its wire with step B4.
    /// </summary>
    public const short GameId = 2400;

    /// <summary>
    /// Every kind the 1999 client draws that the server may send (the contract's §4.1): the multipliers of kinds 0–25 and 30 are
    /// Thiềm Thừ's (the auto-fire popup's labels, Info_HeSoCa.png); the speeds the client's × 1.005 (NodePoolConfig1999.js:12-285),
    /// four of them other than Thiềm Thừ's — kinds 4, 6, 13 and 16. The mini boss (33) moves with its parade (gfMiniBoss33.js:146-179):
    /// no speed; its guards 34–37 are plain fish (MiniBossGuardFish1999, NodePoolConfig1999.js:240-273), their multipliers the auto-fire
    /// popup's (ktf1999Loading.fire:16147-16600) and the rule page's. Not here: kind 31 (configured, never created by the client,
    /// FishManager1999.js:14-18), the king and the school leaders (kind 11 is a plain x18 fish) and the golden frog. The gods 79 and 39
    /// swim only in room 4 (<see cref="Gods"/>), whose world is not yet one of the rules' rooms: it comes with its desk (step P4c).
    /// </summary>
    private static readonly FishKind[] Kinds =
    [
        FishKind.Fixed(0, 100.5, 2),
        FishKind.Fixed(1, 100.5, 3),
        FishKind.Fixed(2, 80.4, 4),
        FishKind.Fixed(3, 80.4, 5),
        FishKind.Fixed(4, 80.4, 6),
        FishKind.Fixed(5, 80.4, 7),
        FishKind.Fixed(6, 40.2, 8),
        FishKind.Fixed(7, 60.3, 9),
        FishKind.Fixed(8, 60.3, 10),
        FishKind.Fixed(9, 60.3, 12),
        FishKind.Fixed(10, 60.3, 15),
        FishKind.Fixed(11, 60.3, 18),
        FishKind.Fixed(12, 60.3, 20),
        FishKind.Fixed(13, 40.2, 25),
        FishKind.Fixed(14, 40.2, 30),
        FishKind.Ranged(15, 40.2, 20, 60),
        FishKind.Fixed(16, 20.1, 50),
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
        new(FishKinds.BombFish, 20.1, FishRole.BombFish, 0, 0),
        // The dragon moves by its own animation, one of three paths (gfDragon.js:14-17, 87): no speed.
        new(FishKinds.Dragon, 0, FishRole.Boss, 0, 0),
        new(FishKinds.MiniBoss, 0, FishRole.MiniBoss, 0, 0),
        // The gods of room 4 (Gods): the golden one moves by its own animation (GoldenGod1999.js:121-133), the silver one at the speed
        // its duration gives (SilverGod1999.js:15-20) — no speed of their own.
        new(FishKinds.GoldenGod, 0, FishRole.Boss, 0, 0),
        new(FishKinds.SilverGod, 0, FishRole.Boss, 0, 0),
        FishKind.Fixed(34, 20.1, 80),
        FishKind.Fixed(35, 20.1, 20),
        FishKind.Fixed(36, 20.1, 5),
        FishKind.Fixed(37, 20.1, 40),
    ];

    /// <summary>
    /// The five parades of the 1999 client (FishGroupMgr1999.js:13-33; the contract's §4.5). Slot counts are the client's, each slot
    /// taken in the order its class asks for one (gfFishGroupData.getNextFishData); durations from the anchor (2022's receipt) to the
    /// end of the longest choreography — every fish starts 4 s after the anchor (gfFishGroupHelper.js:65-113). The kinds are the
    /// server's to choose (the classes place fish, they name none): long lines and rings of small fish, the odd slot at a centre a
    /// big one; parade 2, the shape of Thiềm Thừ's, takes its kinds (docs/THIET-KE-BAN-CA.md §2.7).
    /// </summary>
    private static readonly ParadeShape[] Shapes =
    [
        // FishGroup011999.js:46-115: a procession of 18 (the body, a diamond of four ahead, one behind, two rows of six) at 41 px/s
        // over 2 760 px (≈ 67.3 s); then lines of 17, 17, 36 and 36 that come in (2 s), stay (63 s) and leave (≤ 3 s): 72 s.
        // Trấn Hải Thần's march (Info_TranHaiThan_1.png): the body is the mini boss, the diamond its four guards, one of each.
        new(0, ParadeShape.Repeat((1, FishKinds.MiniBoss), (1, 34), (1, 35), (1, 36), (1, 37), (1, 18), (12, 8), (17, 5), (17, 5), (36, 1), (36, 1)), 72_000),
        // FishGroup021999.js:44-118: lines of 60 and 60 (2 s in, 40 s still, 4 s out: 46 s); then two files of seven big fish, one
        // each 5 s, each crossing in 17 s — the last ends 30 + 17 = 47 s in.
        new(1, ParadeShape.Repeat((60, 0), (60, 0), (1, 13), (1, 14), (1, 16), (1, 18), (1, 19), (1, 21), (1, 22), (1, 13), (1, 14), (1, 16), (1, 18), (1, 19), (1, 21), (1, 22)), 51_000),
        // FishGroup031999.js:43-133: Thiềm Thừ's parade 2 to the slot (rings of 40, 30, 20 and a centre, twice; moveTime 47 s).
        new(2, ParadeShape.Repeat((40, 1), (30, 2), (20, 3), (1, 4), (40, 1), (30, 2), (20, 3), (1, 5)), 51_000),
        // FishGroup041999.js:42-70: eight diagonal lines of eight, a fish each 2.5 s, each crossing in 20 s: 17.5 + 20 = 37.5 s.
        // Lines 0 and 5, 1 and 4, 2 and 7, 3 and 6 run one path both ways: each pair one kind.
        new(3, ParadeShape.Repeat((8, 5), (8, 6), (8, 7), (8, 8), (8, 6), (8, 5), (8, 8), (8, 7)), 41_500),
        // FishGroup051999.js:47-60: rings of 30, 30, 30, 30, 18, 18, 8 and 8 round two centres, and one fish at each centre, circling
        // up to 25.33 s, then leaving over the width (1 280 px at 180 px/s, 7.11 s): 32.44 s.
        new(4, ParadeShape.Repeat((30, 1), (30, 1), (30, 2), (30, 2), (18, 5), (18, 5), (8, 9), (8, 9), (1, 22), (1, 22)), 36_442),
    ];

    /// <summary>
    /// The plan of rooms 1 and 3 (the contract's §12.1: Thiềm Thừ's schedule over the 1999 catalogue; the portal lead's B-1, 14/12):
    /// Thiềm Thừ's core without the king (911) and kind 31, and kind 11 — a plain fish here — at 45, between kinds 10 and 12. The
    /// rhythm is Thiềm Thừ's. Three plain fish in a hundred are lucky (<see cref="LuckyFish"/>; the portal lead's Q4, 15/12).
    /// </summary>
    private static readonly WorldPlan Core = new(
        [
            new(0, 120), new(1, 120), new(2, 100), new(3, 100), new(4, 60), new(5, 90), new(6, 90), new(7, 80), new(8, 80),
            new(9, 50), new(10, 50), new(11, 45), new(12, 40), new(13, 25), new(14, 30), new(16, 20),
            new(15, 15), new(17, 12), new(20, 8),
            new(18, 10), new(19, 8), new(21, 5), new(22, 4), new(23, 4), new(25, 3),
            new(24, 2), new(30, 2),
            new(FishKinds.LaserSquid, 4), new(FishKinds.BombFish, 4),
        ],
        NormalMs: 180_000,
        LeastGapMs: 700,
        MostGapMs: 1_700,
        SchoolPercent: 30,
        SchoolLeast: 3,
        SchoolMost: 6,
        SchoolMostMultiplier: 10,
        ParadeKinds: [0, 1, 2, 3, 4])
    {
        LuckyPercent = 3,
    };

    /// <summary>
    /// The rules: room 3's world is the core's with the dragon once a normal phase; room 4's — "Đón Lộc Thần Tiền" — the core's with a
    /// god once a normal phase (<see cref="RoomBoss.Gods"/>, docs/THIET-KE-BAN-CA.md §2.9); room 1 the core's. The client has seven gun
    /// images (gun1..gun7; the contract's §3.1): an eighth level draws none.
    /// </summary>
    public static BanCaRules Rules { get; } = new(
        GameId,
        Kinds,
        Shapes,
        new Dictionary<RoomKind, WorldPlan>
        {
            [RoomKind.Normal] = Core,
            [RoomKind.Dragon] = Core with { Boss = RoomBoss.Dragon },

            // RoomKind.Frog is the client's room 4 (Config1999.js:70-75: RoomKind GOLDEN_GOD = 4): its boss is the gods, not the frog.
            [RoomKind.Frog] = Core with { Boss = RoomBoss.Gods },
        },
        mostBetLevels: 7);
}
