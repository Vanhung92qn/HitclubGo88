using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The levers as the host keeps them (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §6–7): read behind the lab gate, the players'
/// labels made ranks, a set hand offered until a deal spends it, trouble taken as "no lever", and a steered deal written
/// down as a journal line. And a bot's recovery (docs/THIET-KE-BOT-GAME-BAI.md §12): the seated bots' nets read from the
/// ledger since 00:00 in Vietnam at every read, a recovering bot's deals steered after a set hand and before the bias.
/// </summary>
public sealed class DealLeversTests
{
    private static readonly ImmutableArray<DealtSeat> Seats = [new(0, 101), new(1, 102), new(2, 103), new(3, 104)];

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 12:00 in Vietnam, 2026-10-29: the business day began at 2026-10-28 17:00 UTC.
    private static readonly DateTimeOffset Noon = new(2026, 10, 29, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_sign_up_is_open_nothing_is_read_and_nothing_steered()
    {
        var store = new FakeStore { Bias = [new(5, 100, CardLabelRanks.TestFirst)] };
        var levers = Levers(store, labClosed: false);

        await levers.ReadAsync(Ct);

        Assert.Null(levers.SteerFor(5, Seats));
        Assert.Equal(0, store.Reads);
    }

    [Fact]
    public async Task A_read_ranks_the_seated_players_by_their_labels()
    {
        // TEST 6, BOT 2, VIP 7 and ADMIN 5 (they rank like everybody else: a VIP is a user, owner 2026-10-28), and a
        // player not read yet.
        var store = new FakeStore { Bias = [new(5, 40, CardLabelRanks.TestFirst)], Labels = { [101] = 6, [102] = 2, [103] = 7, [104] = 5 } };
        var levers = Levers(store);

        await levers.ReadAsync(Ct);
        var steer = levers.SteerFor(5, [.. Seats, new DealtSeat(4, 105)]);

        Assert.NotNull(steer);
        Assert.Equal(40, steer.BiasPercent);
        Assert.Equal([3, 2, 0, 0, 0], steer.Ranks);
        Assert.Null(steer.SetHand);
        Assert.Null(steer.Recovery);
        Assert.Null(levers.SteerFor(1, Seats));
        Assert.Equal([101L, 102, 103, 104], store.LabelsAskedFor.Order());
    }

    /// <summary>
    /// Each game ranks by its own order of labels (V097, docs/THIET-KE-BOT-GAME-BAI.md §7.2): "BOT trước" at Liêng puts the
    /// bot above the test; "Tuỳ chỉnh" at Tiến Lên may rank a VIP above everybody; a game set nothing ranks TEST first.
    /// </summary>
    [Fact]
    public async Task Each_game_ranks_the_labels_in_its_own_order()
    {
        var store = new FakeStore
        {
            Bias = [new(5, 40, CardLabelRanks.BotFirst), new(1, 40, new CardLabelRanks(Test: 1, Bot: 0, Vip: 4, Other: 2)), new(2, 40, CardLabelRanks.TestFirst)],
            Labels = { [101] = 6, [102] = 2, [103] = 7, [104] = 1 },
        };
        var levers = Levers(store);

        await levers.ReadAsync(Ct);

        Assert.Equal([2, 3, 0, 0], levers.SteerFor(5, Seats)!.Ranks);
        Assert.Equal([1, 0, 4, 2], levers.SteerFor(1, Seats)!.Ranks);
        Assert.Equal([3, 2, 0, 0], levers.SteerFor(2, Seats)!.Ranks);
    }

    [Fact]
    public async Task A_bot_whose_day_crossed_its_games_cap_recovers_at_that_game_the_deepest_loss_first()
    {
        // 102 is at −550K for the day, 103 at −700K, 104 at −100K; 101 is a person.
        var store = Bots(nets: new() { [102] = [-300_000, -250_000], [103] = [-700_000], [104] = [-100_000] });
        var levers = Recovering(store, [Rule(1)]);

        await levers.ReadAsync(Ct);
        var steer = levers.SteerFor(1, Seats);

        Assert.NotNull(steer);
        Assert.NotNull(steer.Recovery);
        Assert.Equal(RecoveryMode.Light, steer.Recovery.Mode);
        Assert.Equal([2, 1], steer.Recovery.Seats);
        Assert.Equal(0, steer.BiasPercent);
        Assert.Equal([0, 2, 2, 2], steer.Ranks);
        Assert.Null(levers.SteerFor(2, Seats));

        // Only the bots' nets are asked for, from 00:00 in Vietnam.
        Assert.Equal([102L, 103, 104], store.NetsAskedFor.Order());
        Assert.Equal(new DateTimeOffset(2026, 10, 28, 17, 0, 0, TimeSpan.Zero), store.Since);
    }

    [Theory]
    [InlineData("2026-10-28T16:59:59Z", "2026-10-27T17:00:00Z")]
    [InlineData("2026-10-28T17:00:00Z", "2026-10-28T17:00:00Z")]
    [InlineData("2026-10-29T16:30:00Z", "2026-10-28T17:00:00Z")]
    public async Task The_day_a_recovery_counts_begins_at_00_00_in_Vietnam(string now, string since)
    {
        var store = Bots(nets: new() { [102] = [-600_000] });
        var levers = Recovering(store, [Rule(1)], DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        await levers.ReadAsync(Ct);

        Assert.Equal(DateTimeOffset.Parse(since, System.Globalization.CultureInfo.InvariantCulture), store.Since);
    }

    [Fact]
    public async Task A_recovery_follows_the_ledger_at_every_read_and_ends_once_the_bot_is_back_at_the_exit()
    {
        var store = Bots(nets: new() { [102] = [-600_000] });
        var levers = Recovering(store, [Rule(1)]);
        await levers.ReadAsync(Ct);
        Assert.Equal([1], levers.SteerFor(1, Seats)?.Recovery?.Seats);

        // The same −600K read again is the same −600K, not −1.2M: and once a round brings the day back to +100K, it is over.
        await levers.ReadAsync(Ct);
        Assert.Equal([1], levers.SteerFor(1, Seats)?.Recovery?.Seats);
        store.Nets[102] = [-600_000, 700_000];
        await levers.ReadAsync(Ct);
        Assert.Null(levers.SteerFor(1, Seats));
    }

    [Fact]
    public async Task A_read_of_the_nets_that_fails_recovers_nobody_and_leaves_the_other_levers_be()
    {
        var store = Bots(nets: new() { [102] = [-600_000] });
        store.Bias.Add(new(1, 40, CardLabelRanks.TestFirst));
        var levers = Recovering(store, [Rule(1)]);
        await levers.ReadAsync(Ct);
        Assert.NotNull(levers.SteerFor(1, Seats)?.Recovery);

        store.NetsFail = true;
        await levers.ReadAsync(Ct);
        var steer = levers.SteerFor(1, Seats);
        Assert.NotNull(steer);
        Assert.Null(steer.Recovery);
        Assert.Equal(40, steer.BiasPercent);

        store.NetsFail = false;
        await levers.ReadAsync(Ct);
        Assert.NotNull(levers.SteerFor(1, Seats)?.Recovery);
    }

    [Fact]
    public async Task A_recovery_is_only_where_a_person_sits_unless_its_game_says_otherwise_and_never_when_every_seat_recovers()
    {
        var store = Bots(nets: new() { [102] = [-600_000], [103] = [-900_000] });
        var settings = new List<CardBotSettingsRow> { Rule(1) };
        var levers = Recovering(store, settings);
        await levers.ReadAsync(Ct);

        // Bots alone; a bot and a player whose label is not read yet (nobody yet); a bot and a person.
        Assert.Null(levers.SteerFor(1, [new(0, 102), new(1, 104)]));
        Assert.Null(levers.SteerFor(1, [new(0, 102), new(1, 105)]));
        Assert.Equal([0], levers.SteerFor(1, [new(0, 102), new(1, 101)])?.Recovery?.Seats);

        settings[0] = Rule(1, peopleOnly: false);
        await levers.ReadAsync(Ct);
        Assert.Equal([0], levers.SteerFor(1, [new(0, 102), new(1, 104)])?.Recovery?.Seats);
        Assert.Null(levers.SteerFor(1, [new(0, 102), new(1, 103)]));
    }

    [Fact]
    public async Task A_set_hand_comes_before_a_recovery()
    {
        var store = Bots(nets: new() { [102] = [-600_000] });
        store.SetHands.Add(new(31, 1, 101, "strongest"));
        var levers = Recovering(store, [Rule(1)]);

        await levers.ReadAsync(Ct);
        var steer = levers.SteerFor(1, Seats);

        Assert.Equal(31, steer?.SetHand?.Id);
        Assert.Null(steer?.Recovery);
    }

    [Theory]
    [InlineData(false, 500_000, 1)]
    [InlineData(true, 0, 1)]
    [InlineData(true, 500_000, 0)]
    public async Task No_bot_recovers_at_a_game_whose_bots_are_off_or_whose_cap_or_mode_is_0(bool enabled, long lossCap, short mode)
    {
        var store = Bots(nets: new() { [102] = [-9_000_000] });
        var levers = Recovering(store, [Rule(1, enabled, lossCap, mode)]);

        await levers.ReadAsync(Ct);

        Assert.Null(levers.SteerFor(1, Seats));
        Assert.Equal(0, store.NetsReads);
    }

    [Fact]
    public async Task A_strong_recovery_is_told_as_strong_and_a_host_without_the_bots_settings_recovers_nobody()
    {
        var store = Bots(nets: new() { [102] = [-600_000] });
        var strong = Recovering(store, [Rule(4, mode: 2)]);
        await strong.ReadAsync(Ct);
        Assert.Equal(RecoveryMode.Strong, strong.SteerFor(4, Seats)?.Recovery?.Mode);

        var none = Levers(Bots(nets: new() { [102] = [-600_000] }));
        await none.ReadAsync(Ct);
        Assert.Null(none.SteerFor(4, Seats));
    }

    [Fact]
    public async Task A_set_hand_is_offered_for_its_players_deals_at_its_game_until_a_deal_spends_it()
    {
        var store = new FakeStore { SetHands = [new(21, 4, 103, "named:natural"), new(22, 4, 104, "weakest")] };
        var levers = Levers(store);
        await levers.ReadAsync(Ct);

        // The oldest set hand of a player of the deal; none at another game, none for a deal without its players.
        Assert.Equal(new SetHand(21, 103, SetHandKind.Named, "natural"), levers.SteerFor(4, Seats)?.SetHand);
        Assert.Null(levers.SteerFor(5, Seats));
        Assert.Null(levers.SteerFor(4, [new(0, 101), new(1, 102)]));

        levers.Steered(Steered(roundId: 900, new SetHand(21, 103, SetHandKind.Named, "natural")));
        Assert.Equal(22, levers.SteerFor(4, Seats)?.SetHand?.Id);

        // A read that still finds it pending (the journal line is not written yet) does not offer it again.
        await levers.ReadAsync(Ct);
        Assert.Equal(22, levers.SteerFor(4, Seats)?.SetHand?.Id);
    }

    /// <summary>A share of a game's deals given away (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): where people sit beside bots, with the people's day.</summary>
    [Fact]
    public async Task A_deal_of_people_beside_bots_may_be_given_away_with_the_peoples_day_and_no_other_deal()
    {
        var store = Bots(new() { [101] = [-5_000, 1_000, -2_000, -3_000], [102] = [90_000] });
        var settings = new List<CardBotSettingsRow> { Rule(1, lossCap: 0) with { GivePercent = 30, GiveAuto = true }, Rule(2, lossCap: 0), Rule(4, enabled: false, lossCap: 0) with { GivePercent = 30 } };
        var levers = Recovering(store, settings);

        await levers.ReadAsync(Ct);

        var give = levers.SteerFor(1, Seats)?.Give;
        Assert.NotNull(give);
        Assert.Equal((30, true, -9_000L, 2), (give.Percent, give.Auto, give.Net, give.LostInARow));
        Assert.False(give.WinDeals);
        Assert.Equal([0], give.People);
        Assert.Equal([101L], store.NetsAskedFor);

        // A game that gives nothing, a game whose bots are off; bots alone; people alone; a player not read yet is nobody yet.
        Assert.Null(levers.SteerFor(2, Seats));
        Assert.Null(levers.SteerFor(4, Seats));
        Assert.Null(levers.SteerFor(1, [new(1, 102), new(2, 103)]));
        Assert.Null(levers.SteerFor(1, [new(0, 101)]));
        Assert.Null(levers.SteerFor(1, [new(0, 105), new(1, 102)]));
    }

    [Fact]
    public async Task A_share_that_does_not_follow_the_day_reads_no_nets_and_nets_that_cannot_be_read_give_nothing_away()
    {
        var store = Bots(new() { [101] = [-5_000] });
        var settings = new List<CardBotSettingsRow> { Rule(1, lossCap: 0) with { GivePercent = 30, GiveAuto = false } };
        var levers = Recovering(store, settings);

        await levers.ReadAsync(Ct);
        Assert.Equal((30, false, 0L), (levers.SteerFor(1, Seats)!.Give!.Percent, levers.SteerFor(1, Seats)!.Give!.Auto, levers.SteerFor(1, Seats)!.Give!.Net));
        Assert.Equal(0, store.NetsReads);

        settings[0] = settings[0] with { GiveAuto = true };
        store.NetsFail = true;
        await levers.ReadAsync(Ct);
        Assert.Null(levers.SteerFor(1, Seats));

        store.NetsFail = false;
        await levers.ReadAsync(Ct);
        Assert.Equal(-5_000, levers.SteerFor(1, Seats)!.Give!.Net);
    }

    [Fact]
    public async Task A_set_hand_and_a_recovery_leave_the_deal_nothing_to_give_away()
    {
        var store = Bots(new() { [102] = [-600_000] });
        store.SetHands.Add(new CardSetHandRow(31, 2, 101, "strongest"));
        var settings = new List<CardBotSettingsRow> { Rule(1) with { GivePercent = 30 }, Rule(2, lossCap: 0) with { GivePercent = 30 } };
        var levers = Recovering(store, settings);

        await levers.ReadAsync(Ct);

        Assert.NotNull(levers.SteerFor(1, Seats)!.Recovery);
        Assert.Null(levers.SteerFor(1, Seats)!.Give);
        Assert.NotNull(levers.SteerFor(2, Seats)!.SetHand);
        Assert.Null(levers.SteerFor(2, Seats)!.Give);
    }

    [Fact]
    public async Task A_game_that_gives_nothing_may_still_deal_the_strongest_cards_to_a_bot_and_reads_no_nets()
    {
        var store = Bots(new() { [101] = [-5_000] });
        var levers = Recovering(store, [Rule(1, lossCap: 0) with { GivePercent = 0, GiveAuto = true, WinDeals = true }]);

        await levers.ReadAsync(Ct);

        var give = levers.SteerFor(1, Seats)!.Give!;
        Assert.Equal((0, true), (give.Percent, give.WinDeals));
        Assert.Equal(0, store.NetsReads);
    }

    [Fact]
    public void A_round_given_away_is_written_down_as_lever_4_without_a_set_hand()
    {
        var row = DealLevers.RowOf(new DealSteered(903, 1, DealLever.Give, null, "give", 3, true, [new(0, 101, 0, 90), new(1, 102, 2, 10)]));

        Assert.Equal((903L, (short)4, (long?)null, "give", 3), (row.RoundId, row.Lever, row.SetHandId, row.Goal, row.Candidates));
    }

    [Fact]
    public async Task A_read_that_fails_is_no_lever_until_one_succeeds()
    {
        var store = new FakeStore { Bias = [new(2, 100, CardLabelRanks.TestFirst)] };
        var levers = Levers(store);
        await levers.ReadAsync(Ct);
        Assert.NotNull(levers.SteerFor(2, Seats));

        store.Fails = true;
        await levers.ReadAsync(Ct);
        Assert.Null(levers.SteerFor(2, Seats));

        store.Fails = false;
        await levers.ReadAsync(Ct);
        Assert.NotNull(levers.SteerFor(2, Seats));
    }

    [Fact]
    public void A_steered_deal_is_written_down_with_its_seats_as_JSON_and_its_set_hand()
    {
        var row = DealLevers.RowOf(Steered(roundId: 901, new SetHand(23, 101, SetHandKind.Strongest, null)));

        Assert.Equal(901, row.RoundId);
        Assert.Equal(2, row.Lever);
        Assert.Equal(23, row.SetHandId);
        Assert.Equal("strongest", row.Goal);
        var seats = Assert.IsType<JsonArray>(JsonNode.Parse(row.SeatsJson));
        Assert.Equal("""{"seat":0,"player":101,"rank":3,"strength":120}""", seats[0]!.ToJsonString());
        Assert.Equal(2, seats.Count);
    }

    [Fact]
    public void A_recovered_deal_is_written_down_as_lever_3_without_a_set_hand()
    {
        var row = DealLevers.RowOf(new DealSteered(902, 1, DealLever.Recovery, null, "recover:light", 3, true, [new(0, 101, 0, 10), new(1, 102, 2, 90)]));

        Assert.Equal((902L, (short)3, (long?)null, "recover:light", 3), (row.RoundId, row.Lever, row.SetHandId, row.Goal, row.Candidates));
    }

    [Theory]
    [InlineData("strongest", 1, null)]
    [InlineData("weakest", 2, null)]
    [InlineData("named:triple", 3, "triple")]
    public void A_set_hands_kind_is_read_from_its_row(string kind, int expected, string? named)
    {
        Assert.Equal(new SetHand(1, 2, (SetHandKind)expected, named), DealLevers.Parse(new CardSetHandRow(1, 5, 2, kind)));
    }

    [Theory]
    [InlineData("named:")]
    [InlineData("best")]
    [InlineData("")]
    public void A_kind_this_host_does_not_know_is_no_set_hand(string kind)
    {
        Assert.Null(DealLevers.Parse(new CardSetHandRow(1, 5, 2, kind)));
    }

    private static DealLevers Levers(FakeStore store, bool labClosed = true) =>
        new(store, () => [101, 102, 103, 104, 101], () => labClosed, new FakeTimeProvider(), NullLogger.Instance);

    /// <summary>Levers that know the bots' settings: the director's, asked at every read.</summary>
    private static DealLevers Recovering(FakeStore store, List<CardBotSettingsRow> settings, DateTimeOffset? now = null) =>
        new(store, () => [101, 102, 103, 104, 105], () => true, new FakeTimeProvider(now ?? Noon), NullLogger.Instance, () => settings, Calendar);

    /// <summary>101 a person (USER); 102, 103, 104 bots; 105 not read yet.</summary>
    private static FakeStore Bots(Dictionary<long, List<long>> nets)
    {
        var store = new FakeStore { Labels = { [101] = 1, [102] = 2, [103] = 2, [104] = 2 } };
        foreach (var (bot, own) in nets)
        {
            store.Nets[bot] = own;
        }

        return store;
    }

    /// <summary>A game's bot settings as the owner left them (V094's defaults), its recovery as given.</summary>
    private static CardBotSettingsRow Rule(short game, bool enabled = true, long lossCap = 500_000, short mode = 1, long exit = 0, bool peopleOnly = true) =>
        new(game, enabled, 8, 2_000, 8_000, null, null, 5, 30, 600, 5_000, 15_000, 45_000, 3, 0, 20, 60, lossCap, mode, exit, peopleOnly, 40);

    private static DealSteered Steered(long roundId, SetHand setHand) =>
        new(roundId, 4, DealLever.SetHand, setHand, "strongest", 200, true, [new(0, 101, 3, 120), new(1, 102, 0, 80)]);

    private sealed class FakeStore : ICardDealLevers
    {
        public List<CardDealBiasRow> Bias { get; init; } = [];

        public List<CardSetHandRow> SetHands { get; init; } = [];

        public Dictionary<long, short> Labels { get; } = [];

        /// <summary>Each player's settled rounds of the day, in the order they ended.</summary>
        public Dictionary<long, List<long>> Nets { get; } = [];

        public bool Fails { get; set; }

        public bool NetsFail { get; set; }

        public int Reads { get; private set; }

        public int NetsReads { get; private set; }

        public List<long> LabelsAskedFor { get; } = [];

        public List<long> NetsAskedFor { get; } = [];

        public DateTimeOffset? Since { get; private set; }

        public Task<CardDealLeverRows> ReadAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Fails ? throw new TimeoutException("The database did not answer.") : Task.FromResult(new CardDealLeverRows(Bias, SetHands));
        }

        public Task<IReadOnlyDictionary<long, short>> LabelsAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
        {
            LabelsAskedFor.Clear();
            LabelsAskedFor.AddRange(players);
            return Task.FromResult<IReadOnlyDictionary<long, short>>(players.Where(Labels.ContainsKey).ToDictionary(player => player, player => Labels[player]));
        }

        public Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> NetsSinceAsync(IReadOnlyCollection<long> players, DateTimeOffset since, CancellationToken cancellationToken)
        {
            NetsReads++;
            NetsAskedFor.Clear();
            NetsAskedFor.AddRange(players);
            Since = since;
            return NetsFail
                ? throw new TimeoutException("The nets did not come.")
                : Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<long>>>(
                    players.Where(Nets.ContainsKey).ToDictionary(player => player, player => (IReadOnlyList<long>)[.. Nets[player]]));
        }

        public Task WriteSteeredAsync(CardDealSteeredRow row, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
