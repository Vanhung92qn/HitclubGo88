using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings in versions (docs/THIET-KE-QUAN-LY-BOT.md §3, §5): the crowd's split as settings change live — a name is in one
/// place at a time and keeps its place within its stint across versions; a game's day moves no name to another game; a fixed
/// version splits exactly as before; unknown settings show and free nothing; the rules a version must keep; a host's reader.
/// </summary>
public sealed class BotSettingsTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 3, 7, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<CrowdIdentity> Names =
        [.. Enumerable.Range(1, 2_000).Select(id => new CrowdIdentity(id, T0.AddDays(-30)))];

    private static readonly (long Game, CrowdUseKind Kind)[] Places =
        [(14, CrowdUseKind.Seats), (14, CrowdUseKind.Guests), (16, CrowdUseKind.Seats), (16, CrowdUseKind.Guests),
         (407, CrowdUseKind.Seats), (407, CrowdUseKind.Guests), (507, CrowdUseKind.Seats), (507, CrowdUseKind.Guests)];

    private static short[] Flat(short value) => [.. Enumerable.Repeat(value, CrowdDay.Hours)];

    private static BotGameSettings Game(short game, long seats, double seatsStay, long guests, double guestsStay, long racers,
        IReadOnlyList<short>? day = null, bool visible = true) =>
        new(game, visible, seats == 0 ? CrowdPlace.None : new CrowdPlace(seats, seatsStay), guests == 0 ? CrowdPlace.None : new CrowdPlace(guests, guestsStay),
            day ?? CrowdDay.Shared, racers);

    private static BotGameSettings[] Base() =>
    [
        Game(14, 20, 5, 30, 4, 10),
        Game(16, 4, 14, 25, 6.4, 5),
        Game(407, 4, 5.5, 25, 5, 5),
        Game(507, 3, 14, 25, 6.4, 0),
    ];

    private static BotSettings Version(long version, DateTimeOffset effective, params BotGameSettings[] games) =>
        new(version, version == 1 ? null : version - 1, effective, 2_000, games);

    private static BotGameSettings[] With(BotGameSettings[] games, BotGameSettings changed) =>
        [.. games.Select(game => game.GameId == changed.GameId ? changed : game)];

    [Fact]
    public void Across_versions_a_name_is_in_one_place_and_keeps_it_within_its_stint()
    {
        // Every name stays its whole stint, so a name that moved within one would be seen in both places.
        BotGameSettings[] v1 =
        [
            Game(14, 20, 20, 30, 20, 10),
            Game(16, 4, 20, 25, 20, 5),
            Game(407, 4, 20, 25, 20, 5),
            Game(507, 3, 20, 25, 20, 0),
        ];
        var v2 = With(v1, Game(14, 300, 20, 30, 20, 10));                    // 14's seats, first in order, grow: every later game's names move
        var v3 = With(v2, Game(14, 300, 20, 30, 20, 10, Flat(500)));         // 14's day: how many show, no name moves
        var v4 = With(v3, Game(407, 4, 20, 25, 20, 30));                     // 407's racers: from the next business day
        var history = new BotSettingsHistory([
            Version(1, T0.AddDays(-2), v1),
            Version(2, T0, v2),
            Version(3, T0.AddHours(1), v3),
            Version(4, T0.AddHours(3), v4),
        ]);

        var placeOfStint = new Dictionary<(long Id, DateTimeOffset Stint), (long, CrowdUseKind)>();
        var seen = 0;
        var moved = 0;
        for (var now = T0.AddMinutes(-30); now <= T0.AddHours(26); now = now.AddSeconds(61))
        {
            var where = new Dictionary<long, (long Game, CrowdUseKind Kind)>();
            foreach (var (game, kind) in Places)
            {
                foreach (var name in CrowdNames.InUse(Names, game, kind, now, history, Calendar))
                {
                    Assert.True(where.TryAdd(name.Id, (game, kind)), $"name {name.Id} shows in two places at {now:O}");
                    seen++;
                }
            }

            var racing = CrowdNames.InUse(Names, 407, CrowdUseKind.Racers, now, history, Calendar).Select(name => name.Id).ToHashSet();
            Assert.DoesNotContain(where.Keys, racing.Contains);

            foreach (var (id, place) in where)
            {
                var stint = CrowdNames.Stint(id, now).From;
                if (placeOfStint.TryGetValue((id, stint), out var before))
                {
                    if (before != place)
                    {
                        moved++;
                    }
                }
                else
                {
                    placeOfStint[(id, stint)] = place;
                }
            }
        }

        Assert.True(seen > 100_000, $"the check saw only {seen} shown names");
        Assert.Equal(0, moved);
    }

    [Fact]
    public void A_games_day_moves_no_name_to_another_game()
    {
        var full = Version(1, T0.AddDays(-1), With(Base(), Game(16, 4, 14, 25, 6.4, 5, Flat(1_000))));
        var thin = Version(1, T0.AddDays(-1), With(Base(), Game(16, 4, 14, 25, 6.4, 5, Flat(200))));
        var checkedNames = 0;
        for (var now = T0; now < T0.AddHours(6); now = now.AddMinutes(7))
        {
            foreach (var (game, kind) in Places)
            {
                var a = CrowdNames.InUse(Names, game, kind, now, full.Crowd, Calendar).Select(name => name.Id).ToHashSet();
                var b = CrowdNames.InUse(Names, game, kind, now, thin.Crowd, Calendar).Select(name => name.Id).ToHashSet();
                checkedNames += a.Count;
                if (game == 16 && kind == CrowdUseKind.Guests)
                {
                    Assert.Subset(a, b);
                    Assert.True(b.Count < a.Count, "a thinner day shows fewer of 16's guests");
                }
                else
                {
                    Assert.Equal(a, b);
                }
            }
        }

        Assert.True(checkedNames > 5_000, $"the check saw only {checkedNames} names");
    }

    [Fact]
    public void A_history_of_one_version_splits_as_that_version_and_as_its_configuration()
    {
        var configured = CrowdUses.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Crowd:Reserve"] = "2000",
            ["Crowd:Uses:14:Seats:Size"] = "20", ["Crowd:Uses:14:Seats:StayMinutes"] = "5",
            ["Crowd:Uses:14:Guests:Size"] = "30", ["Crowd:Uses:14:Guests:StayMinutes"] = "4", ["Crowd:Uses:14:Racers:Size"] = "10",
            ["Crowd:Uses:16:Seats:Size"] = "4", ["Crowd:Uses:16:Seats:StayMinutes"] = "14",
            ["Crowd:Uses:16:Guests:Size"] = "25", ["Crowd:Uses:16:Guests:StayMinutes"] = "6.4", ["Crowd:Uses:16:Racers:Size"] = "5",
            ["Crowd:Uses:407:Seats:Size"] = "4", ["Crowd:Uses:407:Seats:StayMinutes"] = "5.5",
            ["Crowd:Uses:407:Guests:Size"] = "25", ["Crowd:Uses:407:Guests:StayMinutes"] = "5", ["Crowd:Uses:407:Racers:Size"] = "5",
            ["Crowd:Uses:507:Seats:Size"] = "3", ["Crowd:Uses:507:Seats:StayMinutes"] = "14",
            ["Crowd:Uses:507:Guests:Size"] = "25", ["Crowd:Uses:507:Guests:StayMinutes"] = "6.4",
        }).Build());
        var history = new BotSettingsHistory([Version(1, T0.AddDays(-3), Base())]);
        for (var now = T0; now < T0.AddHours(30); now = now.AddMinutes(13))
        {
            foreach (var (game, kind) in Places.Append((14, CrowdUseKind.Racers)).Append((407, CrowdUseKind.Racers)))
            {
                Assert.Equal(
                    CrowdNames.InUse(Names, game, kind, now, configured, Calendar).Select(name => name.Id),
                    CrowdNames.InUse(Names, game, kind, now, history, Calendar).Select(name => name.Id));
            }

            Assert.Equal(
                CrowdNames.Free(Names, now, configured, Calendar).Select(name => name.Id),
                CrowdNames.Free(Names, now, history, Calendar).Select(name => name.Id));
        }
    }

    [Fact]
    public void Unknown_settings_show_no_name_and_free_none()
    {
        Assert.False(CrowdUses.Unknown.IsKnown);
        Assert.True(CrowdUses.Unknown.IsOn);
        Assert.Empty(CrowdNames.Free(Names, T0, CrowdUses.Unknown, Calendar));
        Assert.Empty(CrowdNames.InUse(Names, 16, CrowdUseKind.Guests, T0, CrowdUses.Unknown, Calendar));
        Assert.Empty(CrowdNames.InUse(Names, 14, CrowdUseKind.Racers, T0, CrowdUses.Unknown, Calendar));
    }

    [Fact]
    public void A_hidden_game_shows_no_name_and_frees_its_names()
    {
        var shown = Version(1, T0.AddDays(-1), Base());
        var hidden = Version(1, T0.AddDays(-1), With(Base(), Game(16, 4, 14, 25, 6.4, 5, visible: false)));
        Assert.NotEmpty(CrowdNames.InUse(Names, 16, CrowdUseKind.Seats, T0, shown.Crowd, Calendar));
        Assert.Empty(CrowdNames.InUse(Names, 16, CrowdUseKind.Seats, T0, hidden.Crowd, Calendar));
        Assert.Empty(CrowdNames.InUse(Names, 16, CrowdUseKind.Guests, T0, hidden.Crowd, Calendar));
        Assert.True(CrowdNames.Free(Names, T0, hidden.Crowd, Calendar).Count > CrowdNames.Free(Names, T0, shown.Crowd, Calendar).Count);
        Assert.Equal(
            CrowdNames.InUse(Names, 407, CrowdUseKind.Guests, T0, shown.Crowd, Calendar).Select(name => name.Id),
            CrowdNames.InUse(Names, 407, CrowdUseKind.Guests, T0, hidden.Crowd, Calendar).Select(name => name.Id));
    }

    [Fact]
    public void A_version_keeps_the_rules_or_says_why_not()
    {
        Assert.Empty(Version(1, T0, Base()).Problems());

        // Places over half the names: Tài Xỉu's crowd keeps the other half.
        var greedy = Version(1, T0, With(Base(), Game(16, 4, 14, 900, 20, 5)));
        Assert.Contains(greedy.Problems(), problem => problem.Contains("at most 0.5", StringComparison.Ordinal));

        // Tops racing over half the names a day.
        var racers = Version(1, T0, With(Base(), Game(407, 4, 5.5, 25, 5, 1_200)));
        Assert.Contains(racers.Problems(), problem => problem.Contains("must leave at least 0.5", StringComparison.Ordinal));

        // Guests where the code has none (Bắn Cá).
        Assert.Contains(Version(1, T0, [.. Base(), Game(400, 24, 14, 10, 5, 0)]).Problems(), problem => problem.Contains("game 400", StringComparison.Ordinal));

        // A stay over a stint, a day of the wrong length.
        Assert.NotEmpty(Version(1, T0, With(Base(), Game(16, 4, 21, 25, 6.4, 5))).Problems());
        Assert.NotEmpty(Version(1, T0, With(Base(), Game(16, 4, 14, 25, 6.4, 5, day: [.. CrowdDay.Shared.Take(23)]))).Problems());
    }

    [Fact]
    public void The_history_holds_the_newest_version_whose_time_has_come()
    {
        var history = new BotSettingsHistory([Version(1, T0.AddDays(-1), Base()), Version(2, T0, Base()), Version(3, T0.AddMinutes(2), Base())]);
        Assert.Equal(1, history.SettingsAt(T0.AddSeconds(-1)).Version);
        Assert.Equal(2, history.SettingsAt(T0).Version);
        Assert.Equal(3, history.SettingsAt(T0.AddMinutes(5)).Version);
        Assert.Equal(3, history.NewestVersion.Version);
        Assert.Equal([3L], history.PendingAt(T0.AddMinutes(1)).Select(settings => settings.Version));
        Assert.Equal(1, history.SettingsAt(T0.AddDays(-5)).Version);
    }

    // ---- the host's reader ----

    [Fact]
    public void A_host_reading_the_database_refuses_crowd_lines_in_its_configuration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [BotSettingsCache.SourceKey] = BotSettingsCache.DatabaseSource,
            ["Crowd:Uses:16:Guests:Size"] = "90",
        }).Build();
        var error = Assert.Throws<InvalidOperationException>(() =>
            new BotSettingsCache(configuration, new Store(), new FakeTimeProvider(T0), NullLogger<BotSettingsCache>.Instance, "host"));
        Assert.Contains("Crowd:Uses", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reader_applies_good_versions_refuses_bad_ones_and_keeps_what_it_knew_when_a_read_fails()
    {
        var store = new Store();
        var time = new FakeTimeProvider(T0);
        var cache = new BotSettingsCache(Database(), store, time, NullLogger<BotSettingsCache>.Instance, "host-a");
        Assert.False(cache.Timeline.IsKnown);

        store.Next = new BotSettingsRead([Version(1, T0.AddDays(-1), Base())], new HashSet<long>(), 1);
        await cache.ReadAsync(CancellationToken.None);
        Assert.True(cache.Timeline.IsKnown);
        Assert.Equal(1, cache.History!.SettingsAt(T0).Version);
        Assert.Equal(("host-a", 1L, 1L, (string?)null), store.Reports[^1]);

        // A version over the rules is never applied, and the host says so.
        store.Next = new BotSettingsRead([Version(2, T0.AddMinutes(1), With(Base(), Game(16, 4, 14, 900, 20, 5)))], new HashSet<long>(), 1);
        await cache.ReadAsync(CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, cache.History!.SettingsAt(time.GetUtcNow()).Version);
        Assert.StartsWith("2: ", store.Reports[^1].Refused, StringComparison.Ordinal);

        // A read that fails changes nothing.
        store.Fail = true;
        await cache.ReadAsync(CancellationToken.None);
        Assert.Equal(1, cache.History!.SettingsAt(time.GetUtcNow()).Version);

        // A pending version, then its cancel.
        store.Fail = false;
        store.Next = new BotSettingsRead([Version(3, time.GetUtcNow().AddMinutes(2), Base())], new HashSet<long>(), 1);
        await cache.ReadAsync(CancellationToken.None);
        Assert.Equal(3, cache.History!.NewestVersion.Version);
        store.Next = new BotSettingsRead([], new HashSet<long> { 3 }, 1);
        await cache.ReadAsync(CancellationToken.None);
        Assert.Equal(1, cache.History!.NewestVersion.Version);
        Assert.Equal(3, store.KnownAsked[^1]);
    }

    private static IConfiguration Database() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [BotSettingsCache.SourceKey] = BotSettingsCache.DatabaseSource }).Build();

    private sealed class Store : IBotSettingsStore
    {
        public BotSettingsRead Next { get; set; } = new([], new HashSet<long>(), 0);

        public bool Fail { get; set; }

        public List<long> KnownAsked { get; } = [];

        public List<(string Host, long? Applied, long? Newest, string? Refused)> Reports { get; } = [];

        public Task<BotSettingsRead> ReadAsync(long knownVersion, TimeSpan window, CancellationToken cancellationToken)
        {
            KnownAsked.Add(knownVersion);
            if (Fail)
            {
                throw new TimeoutException("the database is away");
            }

            var next = Next;
            Next = new BotSettingsRead([], next.Cancelled, next.Floor);
            return Task.FromResult(next);
        }

        public Task ReportAsync(string host, long? appliedVersion, long? newestSeen, string? refused, CancellationToken cancellationToken)
        {
            Reports.Add((host, appliedVersion, newestSeen, refused));
            return Task.CompletedTask;
        }
    }
}
