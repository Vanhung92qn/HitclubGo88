using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// What a desk tells its sockets of its fish world (docs/THIET-KE-BAN-CA.md §5.2, docs/HOP-DONG-BAN-CA.md §5): pure functions of
/// the world (<see cref="FishSchedule"/>), its start on the server's clock and the fish caught — so every host that runs the
/// desk tells the same, a restarted one too. Times are milliseconds of the world (from its start) unless named otherwise.
/// </summary>
internal static class BanCaNarration
{
    /// <summary>A fish with less than this left of its path is not sent to a joiner: it would leave as soon as it came.</summary>
    public const long LeastLeftMs = 1_000;

    /// <summary>
    /// What a socket told the world up to <paramref name="fromMs"/> is told up to <paramref name="toMs"/>, in order: a parade's
    /// start (2022) when it falls in the window, the end of a parade (2028, at the next normal phase's start) and the arrivals of
    /// normal phases (2006, one frame a phase for the window — a tick's arrivals together). A fish caught before it arrived (on
    /// another host) is not sent. The dragon comes in as the host's bundle reads it (<paramref name="wire"/>); a god of Hải Thần's room 4
    /// as the dragon does — its warning (2044), then itself in 2006 (HĐ-B §5).
    /// </summary>
    public static IReadOnlyList<JsonObject> Between(
        FishSchedule world, long worldStart, long fromMs, long toMs, IReadOnlySet<long> killed, IBanCaWire wire, Func<long, int>? kingPayout = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(killed);
        ArgumentNullException.ThrowIfNull(wire);
        var frames = new List<JsonObject>();
        if (toMs <= fromMs)
        {
            return frames;
        }

        var phase = world.PhaseAt(Math.Max(fromMs, 0));
        while (true)
        {
            if (fromMs < phase.StartMs && phase.StartMs <= toMs)
            {
                if (phase.Parade is { } starting)
                {
                    frames.Add(BanCaFrames.ParadeStart(starting.Shape.ParadeKind, [.. starting.Slots.Select(slot => (slot.FishId, slot.Kind))], phase.SceneKind));
                }
                else if (phase.Index > 0)
                {
                    frames.Add(BanCaFrames.ChangeRound(phase.SceneKind));
                }
            }

            if (phase.Kind == PhaseKind.Normal)
            {
                var arriving = phase.Spawns
                    .Where(spawn => fromMs < spawn.AtMs && spawn.AtMs <= toMs && !killed.Contains(spawn.FishId))
                    .Select(spawn => Shown(spawn, worldStart, kingPayout))
                    .ToList();

                // Room 3: the dragon's warning (2044), then the dragon itself — a fish of 2006 the client gives to its boss.
                if (phase.Dragon is { } dragon)
                {
                    if (fromMs < dragon.WarnAtMs && dragon.WarnAtMs <= toMs)
                    {
                        frames.Add(BanCaFrames.DragonWarning());
                    }

                    if (fromMs < dragon.AtMs && dragon.AtMs <= toMs && !killed.Contains(dragon.FishId))
                    {
                        arriving.Add(Shown(dragon, worldStart, wire));
                    }
                }

                // Room 4 of Hải Thần: the god's warning — the dragon's frame, its content not read (GodManager1999.js:44, 70-72) — then the god.
                if (phase.God is { } god)
                {
                    if (fromMs < god.WarnAtMs && god.WarnAtMs <= toMs)
                    {
                        frames.Add(BanCaFrames.DragonWarning());
                    }

                    if (fromMs < god.AtMs && god.AtMs <= toMs && !killed.Contains(god.FishId))
                    {
                        arriving.Add(Shown(god, worldStart));
                    }
                }

                if (arriving.Count > 0)
                {
                    frames.Add(BanCaFrames.CreateFish(arriving));
                }
            }

            if (phase.EndMs > toMs)
            {
                return frames;
            }

            phase = world.Phase(phase.Index + 1);
        }
    }

    /// <summary>
    /// The room at <paramref name="nowMs"/> as 2002 shows it: the scene; in a normal phase every fish already on its path with at
    /// least <see cref="LeastLeftMs"/> of it left, not caught, with its own BuildTick and path (the client starts it mid-path,
    /// gfFishManager.ts:106-109); in a parade its kind, its slots — a caught one at −1 — and its anchor (<c>pttl</c>), a living Trấn Hải
    /// Thần with the items still on it by the pieces <paramref name="bossBroken"/> says were broken (none: all of them).
    /// </summary>
    public static BanCaRoomShown Room(
        FishSchedule world, long worldStart, long nowMs, IReadOnlySet<long> killed, IBanCaWire wire, Func<long, int>? kingPayout = null, Func<long, int>? bossBroken = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(killed);
        ArgumentNullException.ThrowIfNull(wire);
        var phase = world.PhaseAt(Math.Max(nowMs, 0));
        if (phase.Parade is { } parade)
        {
            return new BanCaRoomShown(
                phase.SceneKind,
                [],
                new BanCaParadeShown(
                    parade.Shape.ParadeKind,
                    [.. parade.Slots.Select(slot => (slot.FishId, killed.Contains(slot.FishId) ? -1 : slot.Kind))],
                    worldStart + parade.AnchorMs)
                {
                    Items = parade.Slots
                        .Where(slot => slot.Kind == MiniBoss.Kind && !killed.Contains(slot.FishId))
                        .ToDictionary(slot => slot.FishId, slot => MiniBoss.ItemsLeft(Math.Min(bossBroken?.Invoke(slot.FishId) ?? 0, MiniBoss.BreakOrder.Count))),
                });
        }

        var fish = phase.Spawns
            .Where(spawn => spawn.AtMs <= nowMs && nowMs + LeastLeftMs <= spawn.EndMs && !killed.Contains(spawn.FishId))
            .Select(spawn => Shown(spawn, worldStart, kingPayout))
            .ToList();
        if (phase.Dragon is { } dragon && dragon.AtMs <= nowMs && nowMs + LeastLeftMs <= dragon.EndMs && !killed.Contains(dragon.FishId))
        {
            fish.Add(Shown(dragon, worldStart, wire));
        }

        if (phase.God is { } god && god.AtMs <= nowMs && nowMs + LeastLeftMs <= god.EndMs && !killed.Contains(god.FishId))
        {
            fish.Add(Shown(god, worldStart));
        }

        return new BanCaRoomShown(phase.SceneKind, fish, null);
    }

    /// <summary>
    /// The dragon as the wire shows it (docs §10.1): no path — it swims by its own animation, from its side (<c>isL</c>) or along its
    /// path (<c>ip</c>) as the bundle reads it.
    /// </summary>
    private static BanCaFishShown Shown(DragonVisit dragon, long worldStart, IBanCaWire wire) =>
        wire.Dragon(new BanCaFishShown(dragon.FishId, FishKinds.Dragon, worldStart + dragon.AtMs, []), dragon);

    /// <summary>
    /// A god as the wire shows it (HĐ-B §5): its BuildTick, its <c>dur</c>; the golden one on its path (<c>ip</c> 1..12, no points: it
    /// swims by its own animation, GoldenGod1999.js:82-98), the silver one along its two points (<c>pos</c>, SilverGod1999.js:15-40).
    /// </summary>
    private static BanCaFishShown Shown(GodVisit god, long worldStart) =>
        new(god.FishId, god.Kind, worldStart + god.AtMs, [.. god.Points.Select(point => (point.X, point.Y))])
        {
            Duration = god.DurationMs,
            PathId = god.Golden ? god.Path : null,
        };

    /// <summary>The first fish id of the phase before the one under way at <paramref name="nowMs"/>: where a desk reads its catches from.</summary>
    public static long RecentFishFrom(FishSchedule world, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(world);
        var index = world.PhaseAt(Math.Max(nowMs, 0)).Index;
        return ((long)Math.Max(index - 1, 0) * FishSchedule.FishIdsPerPhase) + 1;
    }

    /// <summary>
    /// A fish as the wire shows it: a lucky one with its times (<c>mul</c>); the king with its payout and level as the desk has them
    /// (<paramref name="kingPayout"/>, else its first).
    /// </summary>
    private static BanCaFishShown Shown(Spawn spawn, long worldStart, Func<long, int>? kingPayout)
    {
        var shown = new BanCaFishShown(spawn.FishId, spawn.Kind, worldStart + spawn.AtMs, [.. spawn.Path.Points.Select(point => (point.X, point.Y))])
        {
            Lucky = spawn.Lucky > LuckyFish.None ? spawn.Lucky : null,
        };
        if (spawn.Kind != FishKinds.KingFish)
        {
            return shown;
        }

        var payout = kingPayout?.Invoke(spawn.FishId) ?? SpecialFish.KingFirstPayout;
        return shown with { King = (payout, SpecialFish.KingLevel(payout)) };
    }
}
