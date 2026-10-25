using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The crowd's names split between the games (docs/THIET-KE-BOT-CHUNG.md §2.2; owner, 2026-10-16, §6 question 3): a pure
/// function placing each name in one game's seats or among its guests at most, in virtual tops for the day, or free for Tài
/// Xỉu's crowd — the same on every host, and off unless configured.
/// </summary>
public sealed class CrowdNamesTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 14:00 in Vietnam: the rooms about 70% full, filling slowly.
    private static readonly DateTimeOffset Afternoon = new(2026, 10, 16, 7, 0, 0, TimeSpan.Zero);

    // 22:00 in Vietnam: the rooms full, emptying to 82% by 23:00.
    private static readonly DateTimeOffset LateEvening = new(2026, 10, 16, 15, 0, 0, TimeSpan.Zero);

    private static readonly long[] Seated = [14, 16, 407];

    private static readonly CrowdUseKind[] Places = [CrowdUseKind.Seats, CrowdUseKind.Guests];

    private static readonly List<CrowdIdentity> Crowd = [.. Enumerable.Range(1, 15_000).Select(id => new CrowdIdentity(id, Afternoon.AddDays(-30)))];

    /// <summary>
    /// Uses shaped as docs/THIET-KE-BOT-CHUNG.md §2.2 and §4 plan them, over a crowd of 15,000: Xóc Đĩa's Long room 8 seats for 6
    /// minutes and 105 guests for 2.5 (five rounds); Bầu Cua 14 seats for 14 minutes, 90 guests for 6.4 (twelve rounds), 20
    /// racers; Sicbo 15 seats for 8 minutes, 85 guests for 5 (five rounds), 20 racers.
    /// </summary>
    internal static readonly CrowdUses Planned = CrowdUsesTests.Uses(PlannedSettings());

    [Fact]
    public void With_no_use_every_name_but_the_big_ones_is_free_and_no_game_shows_one()
    {
        foreach (var none in new[] { CrowdUses.None, CrowdUsesTests.Uses() })
        {
            Assert.Equal(Crowd.Where(name => !CrowdSplit.IsBigName(name.Id)), CrowdNames.Free(Crowd, Afternoon, none, Vietnam));
            foreach (var kind in Enum.GetValues<CrowdUseKind>())
            {
                Assert.Empty(CrowdNames.InUse(Crowd, 16, kind, Afternoon, none, Vietnam));
            }

            Assert.All(Crowd.Take(500), name => Assert.Null(CrowdNames.HeldBy(name.Id, Afternoon, none, Vietnam)));
            Assert.Null(CrowdNames.Stay(7, Afternoon, none, Vietnam));
        }
    }

    [Fact]
    public void At_any_instant_a_name_is_in_one_place_at_most()
    {
        for (var i = 0; i < 8; i++)
        {
            var at = Afternoon.AddMinutes(187 * i);
            var shown = new Dictionary<(long Game, CrowdUseKind Kind), List<long>>();
            foreach (var game in Seated)
            {
                foreach (var kind in Places)
                {
                    shown[(game, kind)] = Ids(CrowdNames.InUse(Crowd, game, kind, at, Planned, Vietnam));
                }
            }

            var racing = new long[] { 16, 407 }.SelectMany(game => Ids(CrowdNames.InUse(Crowd, game, CrowdUseKind.Racers, at, Planned, Vietnam))).ToHashSet();
            var free = Ids(CrowdNames.Free(Crowd, at, Planned, Vietnam)).ToHashSet();

            // No name in two places — a game's seats and its own guests neither — and none of them racing today, or free.
            var placed = shown.Values.SelectMany(names => names).ToList();
            Assert.Equal(placed.Count, placed.Distinct().Count());
            Assert.All(Seated, game => Assert.Empty(shown[(game, CrowdUseKind.Seats)].Intersect(shown[(game, CrowdUseKind.Guests)])));
            Assert.DoesNotContain(placed, racing.Contains);
            Assert.DoesNotContain(placed, free.Contains);
            Assert.DoesNotContain(racing, free.Contains);
            foreach (var ((game, kind), names) in shown)
            {
                Assert.All(names, id => Assert.Equal(((long, CrowdUseKind)?)(game, kind), CrowdNames.HeldBy(id, at, Planned, Vietnam)));
            }

            // Every name is free, racing, held by one game's place — shown there now, or before or after its stay — or a big name.
            var held = Crowd.Count(name => CrowdNames.HeldBy(name.Id, at, Planned, Vietnam) is not null);
            Assert.Equal(Crowd.Count, free.Count + racing.Count + held + Crowd.Count(name => CrowdSplit.IsBigName(name.Id)));
            Assert.True(placed.Count > 60, $"only {placed.Count} name(s) in a place at {at:o}");
        }
    }

    [Fact]
    public void A_game_shows_about_its_guests_size_times_its_rooms_fullness()
    {
        // 150 instants 23 minutes apart (over two days): each stint draws anew, so they are as good as independent.
        var instants = Enumerable.Range(0, 150).Select(i => Afternoon.AddMinutes(23 * i)).ToList();
        foreach (var game in Seated)
        {
            var size = Planned.Of(game)!.Guests.Size;
            var shown = instants.Sum(at => CrowdNames.InUse(Crowd, game, CrowdUseKind.Guests, at, Planned, Vietnam).Count);
            var expected = instants.Sum(at => size * BotAudience.Fullness(game, at, Vietnam.TimeZone));
            Assert.InRange(shown / expected, 0.93, 1.07);
        }
    }

    [Fact]
    public void Seats_hold_their_size_at_any_hour_where_guests_follow_the_room()
    {
        // Thirty days at 04:00–04:45 in Vietnam (the small hours, rooms ~29% full) and at 21:00–21:45 (the evening's top).
        var nights = Enumerable.Range(0, 30).Select(day => new DateTimeOffset(2026, 10, 15, 21, 0, 0, TimeSpan.Zero).AddDays(day).AddMinutes(9 * (day % 6))).ToList();
        var evenings = nights.Select(night => night.AddHours(17)).ToList();
        double Mean(IEnumerable<DateTimeOffset> instants, CrowdUseKind kind) =>
            instants.Average(at => Seated.Sum(game => CrowdNames.InUse(Crowd, game, kind, at, Planned, Vietnam).Count));

        // 8 + 14 + 15 seats, night and evening alike.
        Assert.InRange(Mean(nights, CrowdUseKind.Seats), 31.5, 42.5);
        Assert.InRange(Mean(evenings, CrowdUseKind.Seats), 31.5, 42.5);

        // 105 + 90 + 85 guests at the evening's top; under a third of that in the small hours.
        Assert.InRange(Mean(evenings, CrowdUseKind.Guests), 252, 308);
        Assert.InRange(Mean(nights, CrowdUseKind.Guests), 280 * 0.29 * 0.9, 280 * 0.29 * 1.1);
    }

    [Theory]
    [InlineData(16, nameof(CrowdUseKind.Seats))]
    [InlineData(16, nameof(CrowdUseKind.Guests))]
    [InlineData(407, nameof(CrowdUseKind.Guests))]
    public void A_name_shows_in_its_place_once_a_stint_for_its_stay(long game, string place)
    {
        var kind = Enum.Parse<CrowdUseKind>(place);
        var use = Planned.Of(game)!;
        var stay = TimeSpan.FromSeconds((kind == CrowdUseKind.Seats ? use.Seats : use.Guests).StaySeconds);

        // Names the place holds from their stint's start (the rooms are filling: they are held to its end).
        var held = Crowd.Select(name => name.Id)
            .Where(id => CrowdNames.HeldBy(id, Afternoon, Planned, Vietnam) == (game, kind)
                         && CrowdNames.HeldBy(id, CrowdNames.Stint(id, Afternoon).From, Planned, Vietnam) == (game, kind))
            .Take(40)
            .ToList();
        Assert.True(held.Count >= 10, $"only {held.Count} name(s) held by {game} {kind}");

        foreach (var id in held)
        {
            var (from, until) = CrowdNames.Stint(id, Afternoon);
            var shownAt = new List<DateTimeOffset>();
            var stays = new HashSet<(DateTimeOffset From, DateTimeOffset Until)>();
            for (var at = from; at < until; at = at.AddSeconds(5))
            {
                if (CrowdNames.Shows(id, game, kind, at, Planned, Vietnam))
                {
                    var window = CrowdNames.Stay(id, at, Planned, Vietnam)!.Value;
                    Assert.True(at >= window.From && at < window.Until);
                    stays.Add(window);
                    shownAt.Add(at);
                }
            }

            // One stay a stint, inside it and as long as the place's, shown all through: never gone and back.
            var only = Assert.Single(stays);
            Assert.True(only.From >= from && only.Until <= until, $"name {id}: stay {only} outside its stint [{from:o}; {until:o})");
            Assert.Equal(stay, only.Until - only.From);
            Assert.Equal(shownAt.Count, (int)((shownAt[^1] - shownAt[0]).TotalSeconds / 5) + 1);
            Assert.True(shownAt[^1] - shownAt[0] >= stay - TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public void As_a_room_empties_its_guests_only_leave_within_a_stint_and_seats_never_change()
    {
        var leaves = 0;
        for (var minute = 0; minute < 60; minute++)
        {
            var before = LateEvening.AddMinutes(minute);
            var after = before.AddMinutes(1);
            foreach (var name in Crowd.Take(3_000))
            {
                if (CrowdNames.Stint(name.Id, before) != CrowdNames.Stint(name.Id, after))
                {
                    continue; // a new stint, a new draw
                }

                var was = CrowdNames.HeldBy(name.Id, before, Planned, Vietnam);
                var now = CrowdNames.HeldBy(name.Id, after, Planned, Vietnam);
                if (was == now)
                {
                    continue;
                }

                // Within a stint no name comes nor changes place: one only leaves the guests of a room that empties.
                Assert.True(now is null && was is (_, CrowdUseKind.Guests), $"name {name.Id} went from {was} to {now} at {after:o}");
                leaves++;
            }
        }

        // From 22:00 to 23:00 the rooms go from full to 82% of it: guests leave, a few each minute.
        Assert.True(leaves > 20, $"only {leaves} guest(s) left");
    }

    [Fact]
    public void Racers_hold_for_the_business_day_and_are_in_no_place_and_not_free()
    {
        var many = CrowdUsesTests.Uses(
            "Crowd:Reserve=15000", "Crowd:Uses:16:Racers:Size=1500", "Crowd:Uses:407:Racers:Size=1500",
            "Crowd:Uses:16:Seats:Size=14", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=6.4");

        // 00:01, 12:00 and 23:59 of 16 October in Vietnam; then 00:01 of the 17th.
        DateTimeOffset[] day = [new(2026, 10, 15, 17, 1, 0, TimeSpan.Zero), new(2026, 10, 16, 5, 0, 0, TimeSpan.Zero), new(2026, 10, 16, 16, 59, 0, TimeSpan.Zero)];
        var nextDay = new DateTimeOffset(2026, 10, 16, 17, 1, 0, TimeSpan.Zero);
        var sicbo = Ids(CrowdNames.InUse(Crowd, 407, CrowdUseKind.Racers, day[0], many, Vietnam));
        var bauCua = Ids(CrowdNames.InUse(Crowd, 16, CrowdUseKind.Racers, day[0], many, Vietnam));
        var racing = sicbo.Union(bauCua).ToHashSet();

        foreach (var at in day)
        {
            Assert.Equal(sicbo, Ids(CrowdNames.InUse(Crowd, 407, CrowdUseKind.Racers, at, many, Vietnam)));
            Assert.Equal(bauCua, Ids(CrowdNames.InUse(Crowd, 16, CrowdUseKind.Racers, at, many, Vietnam)));
            Assert.DoesNotContain(Ids(CrowdNames.InUse(Crowd, 16, CrowdUseKind.Seats, at, many, Vietnam)), racing.Contains);
            Assert.DoesNotContain(Ids(CrowdNames.InUse(Crowd, 16, CrowdUseKind.Guests, at, many, Vietnam)), racing.Contains);
            Assert.DoesNotContain(Ids(CrowdNames.Free(Crowd, at, many, Vietnam)), racing.Contains);
            Assert.All(racing.Take(300), id => Assert.Null(CrowdNames.HeldBy(id, at, many, Vietnam)));
        }

        // About 1,500 a game, drawn per game: a name races in both tops about as often as chance has it (1,500 × 10%).
        Assert.InRange(sicbo.Count, 1_350, 1_650);
        Assert.InRange(bauCua.Count, 1_350, 1_650);
        Assert.InRange(sicbo.Intersect(bauCua).Count(), 100, 200);

        // The next business day draws its own.
        Assert.InRange(Ids(CrowdNames.InUse(Crowd, 407, CrowdUseKind.Racers, nextDay, many, Vietnam)).Intersect(sicbo).Count(), 100, 200);
    }

    /// <summary>
    /// The big names (P7d) are Tài Xỉu's big entries' alone: at any instant, whatever the uses, in no game's seats or guests,
    /// racing in no top, and never free — so a big name's session detail rows are its entries and nothing else.
    /// </summary>
    [Fact]
    public void A_big_name_is_in_no_place_races_in_no_top_and_is_never_free()
    {
        var big = Crowd.Where(name => CrowdSplit.IsBigName(name.Id)).ToList();
        Assert.InRange(big.Count, 110, 190); // about 150 of 15,000

        // Half the names race in each of two tops: without the rule some 110 big names would race today.
        var racing = CrowdUsesTests.Uses(
            "Crowd:Reserve=15000", "Crowd:Uses:16:Racers:Size=7500", "Crowd:Uses:407:Racers:Size=7500",
            "Crowd:Uses:16:Seats:Size=14", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=6.4");
        foreach (var uses in new[] { CrowdUses.None, Planned, racing })
        {
            for (var i = 0; i < 8; i++)
            {
                var at = Afternoon.AddMinutes(187 * i);
                Assert.Empty(CrowdNames.Free(big, at, uses, Vietnam));
                foreach (var game in Seated)
                {
                    foreach (var kind in Enum.GetValues<CrowdUseKind>())
                    {
                        Assert.Empty(CrowdNames.InUse(big, game, kind, at, uses, Vietnam));
                        Assert.All(big, name => Assert.False(CrowdNames.Shows(name.Id, game, kind, at, uses, Vietnam)));
                    }
                }

                Assert.All(big, name => Assert.True(
                    CrowdNames.HeldBy(name.Id, at, uses, Vietnam) is null && CrowdNames.Stay(name.Id, at, uses, Vietnam) is null
                    && !CrowdNames.IsFree(name.Id, at, uses, Vietnam)));
            }
        }

        // The same uses do place the other names: the rule, not an empty use, keeps the big ones out.
        Assert.InRange(CrowdNames.InUse(Crowd, 407, CrowdUseKind.Racers, Afternoon, racing, Vietnam).Count, 7_000, 8_000);
        Assert.NotEmpty(CrowdNames.InUse(Crowd, 16, CrowdUseKind.Guests, Afternoon, Planned, Vietnam));
    }

    [Fact]
    public void Stints_are_staggered_so_a_place_never_changes_all_at_once()
    {
        // The minute of its twenty each name's stint starts on: spread over all twenty, never bunched.
        var starts = Crowd.GroupBy(name => (CrowdNames.Stint(name.Id, Afternoon).From - Afternoon).Minutes).Select(minute => minute.Count()).ToList();
        Assert.Equal(20, starts.Count);
        Assert.All(starts, count => Assert.InRange(count, 600, 900));
        Assert.All(Crowd.Take(100), name => Assert.Equal(TimeSpan.FromMinutes(20), CrowdNames.Stint(name.Id, Afternoon).Until - CrowdNames.Stint(name.Id, Afternoon).From));
    }

    [Fact]
    public void It_is_deterministic_and_the_same_on_every_host()
    {
        var other = CrowdUsesTests.Uses(PlannedSettings());
        foreach (var game in Seated)
        {
            foreach (var kind in Enum.GetValues<CrowdUseKind>())
            {
                Assert.Equal(CrowdNames.InUse(Crowd, game, kind, Afternoon, Planned, Vietnam), CrowdNames.InUse(Crowd, game, kind, Afternoon, other, Vietnam));
            }
        }

        // The same names however the list is read.
        var free = Ids(CrowdNames.Free(Crowd, Afternoon, Planned, Vietnam));
        Assert.Equal(free, Ids(CrowdNames.Free(Crowd, Afternoon, other, Vietnam)));
        Assert.Equal(free, Ids(CrowdNames.Free([.. Enumerable.Reverse(Crowd)], Afternoon, Planned, Vietnam)).Order().ToList());
    }

    /// <summary>
    /// A place's names depend on no place after it (lead, 2026-10-16): every name draws for each place on its own and is the
    /// first one's it falls under, so Sicbo (407, last in order) seating 40 names for 3 minutes instead of 15 for 8 moves no
    /// name of Xóc Đĩa's or Bầu Cua's — not one.
    /// </summary>
    [Fact]
    public void A_change_to_a_later_place_moves_no_name_of_an_earlier_one()
    {
        var more = Changed(("Crowd:Uses:407:Seats:Size=15", "Crowd:Uses:407:Seats:Size=40"), ("Crowd:Uses:407:Seats:StayMinutes=8", "Crowd:Uses:407:Seats:StayMinutes=3"));
        for (var i = 0; i < 8; i++)
        {
            var at = Afternoon.AddMinutes(187 * i);
            foreach (var game in new long[] { 14, 16 })
            {
                foreach (var kind in Places)
                {
                    Assert.Equal(Ids(CrowdNames.InUse(Crowd, game, kind, at, Planned, Vietnam)), Ids(CrowdNames.InUse(Crowd, game, kind, at, more, Vietnam)));
                }
            }

            // Shown now or not: every name an earlier game holds, it holds under both.
            foreach (var name in Crowd)
            {
                if (CrowdNames.HeldBy(name.Id, at, Planned, Vietnam) is { } held && held.GameId != 407)
                {
                    Assert.Equal(held, CrowdNames.HeldBy(name.Id, at, more, Vietnam));
                }
            }

            Assert.True(
                CrowdNames.InUse(Crowd, 407, CrowdUseKind.Seats, at, more, Vietnam).Count > CrowdNames.InUse(Crowd, 407, CrowdUseKind.Seats, at, Planned, Vietnam).Count,
                $"Sicbo's seats did not grow at {at:o}");
        }
    }

    /// <summary>
    /// A change to an earlier place moves about as much of a later place's names as it changed (server-a2, 2026-10-16). Xóc
    /// Đĩa's seat candidates going from 14 to 74, each for 5 minutes (28e0d66), replaced every seat of Bầu Cua and Sicbo while
    /// the places lay side by side; they take some 1.6% more of the names reaching the later places now, which keep the rest.
    /// </summary>
    [Fact]
    public void A_change_to_an_earlier_place_moves_about_its_change_of_a_later_one()
    {
        var was = Changed(("Crowd:Uses:14:Seats:Size=8", "Crowd:Uses:14:Seats:Size=14"), ("Crowd:Uses:14:Seats:StayMinutes=6", "Crowd:Uses:14:Seats:StayMinutes=5"));
        var more = Changed(("Crowd:Uses:14:Seats:Size=8", "Crowd:Uses:14:Seats:Size=74"), ("Crowd:Uses:14:Seats:StayMinutes=6", "Crowd:Uses:14:Seats:StayMinutes=5"));
        var instants = Enumerable.Range(0, 30).Select(i => Afternoon.AddMinutes(23 * i)).ToList();
        foreach (var game in new long[] { 16, 407 })
        {
            foreach (var kind in Places)
            {
                var (shown, kept) = (0, 0);
                foreach (var at in instants)
                {
                    var before = Ids(CrowdNames.InUse(Crowd, game, kind, at, was, Vietnam));
                    shown += before.Count;
                    kept += before.Intersect(Ids(CrowdNames.InUse(Crowd, game, kind, at, more, Vietnam))).Count();
                }

                Assert.True(shown > 300, $"{game} {kind}: only {shown} shown");
                Assert.True(kept >= shown * 0.95, $"{game} {kind}: kept {kept} of {shown}");
            }
        }

        // Xóc Đĩa's seats themselves grew to their new size.
        Assert.InRange(instants.Average(at => CrowdNames.InUse(Crowd, 14, CrowdUseKind.Seats, at, more, Vietnam).Count), 74 * 0.85, 74 * 1.15);
    }

    /// <summary>
    /// The day's racers are in no place, and the places make up for them (lead, 2026-10-16): a place shows its Size however
    /// many names race — half the crowd racing in each of two tops leaves a quarter of it to the places, and they still fill.
    /// </summary>
    [Fact]
    public void Racers_take_names_from_the_places_and_the_places_still_show_their_size()
    {
        var racing = CrowdUsesTests.Uses(
            "Crowd:Reserve=15000", "Crowd:Uses:16:Racers:Size=7500", "Crowd:Uses:407:Racers:Size=7500",
            "Crowd:Uses:16:Seats:Size=14", "Crowd:Uses:16:Seats:StayMinutes=14", "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=6.4");
        var instants = Enumerable.Range(0, 60).Select(i => Afternoon.AddMinutes(23 * i)).ToList();

        // 14 seats; a quarter of that (3.5) if the racers thinned the places.
        Assert.InRange(instants.Average(at => CrowdNames.InUse(Crowd, 16, CrowdUseKind.Seats, at, racing, Vietnam).Count), 12.5, 15.5);
        var guests = instants.Sum(at => CrowdNames.InUse(Crowd, 16, CrowdUseKind.Guests, at, racing, Vietnam).Count);
        var expected = instants.Sum(at => 90 * BotAudience.Fullness(16, at, Vietnam.TimeZone));
        Assert.InRange(guests / expected, 0.93, 1.07);
    }

    /// <summary>
    /// The draws are a fixed mix, the same in every process (lead, 2026-10-16: never HashCode.Combine nor a string's hash,
    /// seeded per process — two hosts, or blue and green during a switch, would seat different names). Pinned here, so a
    /// change of mix fails loudly.
    /// </summary>
    [Fact]
    public void The_draws_are_a_fixed_mix_the_same_in_every_process()
    {
        Assert.Equal(0.5873285156558783, CrowdNames.Draw(1, 1_467_123, 14, CrowdUseKind.Seats));
        Assert.Equal(0.7855611938524072, CrowdNames.Draw(12_345, 1_467_123, 16, CrowdUseKind.Guests));
        Assert.Equal(0.3157408055729035, CrowdNames.Draw(15_000, 1_467_124, 407, CrowdUseKind.Guests));
        Assert.Equal(0.005912614077176137, CrowdNames.Draw(9_276, 1_467_124, 407, CrowdUseKind.Seats));

        // Each place draws on its own: a name's draws for the places of one stint are not one another.
        Assert.NotEqual(CrowdNames.Draw(12_345, 1_467_123, 16, CrowdUseKind.Seats), CrowdNames.Draw(12_345, 1_467_123, 16, CrowdUseKind.Guests));
        Assert.NotEqual(CrowdNames.Draw(12_345, 1_467_123, 16, CrowdUseKind.Seats), CrowdNames.Draw(12_345, 1_467_123, 407, CrowdUseKind.Seats));
    }

    private static CrowdUses Changed(params (string From, string To)[] changes) =>
        CrowdUsesTests.Uses([.. PlannedSettings().Select(setting => changes.FirstOrDefault(change => change.From == setting).To ?? setting)]);

    internal static string[] PlannedSettings() =>
    [
        "Crowd:Reserve=15000",
        "Crowd:Uses:14:Seats:Size=8", "Crowd:Uses:14:Seats:StayMinutes=6",
        "Crowd:Uses:14:Guests:Size=105", "Crowd:Uses:14:Guests:StayMinutes=2.5",
        "Crowd:Uses:16:Seats:Size=14", "Crowd:Uses:16:Seats:StayMinutes=14",
        "Crowd:Uses:16:Guests:Size=90", "Crowd:Uses:16:Guests:StayMinutes=6.4",
        "Crowd:Uses:16:Racers:Size=20",
        "Crowd:Uses:407:Seats:Size=15", "Crowd:Uses:407:Seats:StayMinutes=8",
        "Crowd:Uses:407:Guests:Size=85", "Crowd:Uses:407:Guests:StayMinutes=5",
        "Crowd:Uses:407:Racers:Size=20",
    ];

    private static List<long> Ids(IEnumerable<CrowdIdentity> names) => [.. names.Select(name => name.Id)];
}
