using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// Cào Rùa's bots at a REAL table (docs/THIET-KE-BOT-GAME-BAI.md §4.2; contract docs/cong/go88/HOP-DONG-CAO-RUA.md §16 R7): the
/// generation-B wire alone, the only one Cào Rùa's tables are told on; every seat says "ready" when invited and the table counts down.
/// What the bots give away, or play to win, is the deal's alone — the levers draw it (<see cref="CaoRuaGame.Strength"/>).
/// </summary>
public sealed partial class CardBotTableTests
{
    [Fact]
    public async Task At_a_cao_rua_table_the_bots_say_ready_turn_their_cards_over_before_the_clock_and_leave_once_played()
    {
        await using var world = await World.StartAsync(new CaoRuaGame(), new CaoRuaBotGame(), seats: 9, wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        var tableId = person.Binding.TableId;
        world.FundBots(3);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3);

        // The person — whose page says "ready" by itself when invited — and the bots, each ready as it sits: the table counts down and
        // deals the ready seats; every seat turns its cards over; the round settles.
        var client = new CaoRuaBotPlayer(Person, new CryptoRandomSource());
        DateTimeOffset? dealtAt = null;
        DateTimeOffset? settledAt = null;
        await world.RunAsync(director, (person, client), () =>
        {
            var commands = Commands(person.Watch).ToList();
            dealtAt ??= commands.Contains(CaoRuaWire.Deal) ? world.Time.GetUtcNow() : null;
            settledAt ??= commands.Contains(CaoRuaWire.Finish) ? world.Time.GetUtcNow() : null;
            return settledAt is not null;
        }, "the round's result");

        Assert.Empty(world.Log.Errors);

        // Every seat dealt in, each bot among them, turned its three cards itself — the person's socket was told them all before the
        // result —, so the round ended a second after the last, never by its clock.
        Assert.True(settledAt - dealtAt < CaoRuaClock.Reveal, $"The round closed by its clock {settledAt - dealtAt} after the deal: a seat left cards face down.");
        var payloads = Payloads(person.Watch).ToList();
        var dealt = payloads.First(payload => payload["cmd"]?.GetValue<long>() == CaoRuaWire.Deal)["lpi"]!.AsArray().Select(uid => PlayerOf(uid!)).ToHashSet();
        Assert.Equal(4, dealt.Count);
        Assert.Superset(Bots.ToHashSet(), dealt);
        var finish = payloads.FindIndex(payload => payload["cmd"]?.GetValue<long>() == CaoRuaWire.Finish);
        var turned = payloads.Take(finish)
            .Where(payload => payload["cmd"]?.GetValue<long>() == CaoRuaWire.Revealed)
            .GroupBy(payload => PlayerOf(payload["uid"]!), payload => payload["cs"]!.AsArray().Count)
            .ToDictionary(seat => seat.Key, seat => seat.Sum());
        Assert.All(dealt, player => Assert.Equal(3, turned.GetValueOrDefault(player)));

        var settled = world.Store.Calls.First(call => call.What == "settle").RoundId;
        Assert.All(SettledSeats(world, settled), seat => Assert.Equal(0, seat.MachineTurns));
        Assert.Equal(coins, world.Store.Total);

        await world.RunAsync(director, person: null, () => !world.Seated(tableId).Any(Bots.Contains), "the bots gone");
        Assert.All(world.Store.Rounds, round => Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(round)));
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// A round the director stages for a person at a Cào Rùa pool (§4.9, part E), the bots alone: they say "ready", the table counts
    /// down for them and deals; each turns its cards over, and the last of them holds its last card back — the table holds its one
    /// clock — until nobody came: then it turns it, and the round ends on every card turned by its own seat, none left to the clock.
    /// </summary>
    [Fact]
    public async Task A_staged_cao_rua_round_is_held_on_the_last_bots_cards_and_played_out_by_its_bots_when_nobody_comes()
    {
        await using var world = await World.StartAsync(new CaoRuaGame(), new CaoRuaBotGame(), seats: 9, wire: TableWireKind.GenerationB);
        world.FundBots(40);
        var coins = world.Store.Total;
        var director = world.Director(botsPerTable: 3, listPeak: 40, reserve: 40, onlyStake: 100);
        await world.RunAsync(director, person: null, () => world.Tables().Any(table => table.Glance.Held), "a Cào Rùa round held for a person");
        var table = Assert.Single(world.Tables(), table => table.Glance.Held).TableId;
        var staged = RoundAt(world, table);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(staged));

        await world.RunFor(director, CardBotSeat.HoldMost + TimeSpan.FromMinutes(1));
        Assert.Equal(CardRoundStatus.Settled, world.Store.StatusOf(staged));
        var settled = (SettleRequest)world.Store.Calls.Single(call => call.What == "settle" && call.RoundId == staged).Request!;
        var record = global::Games.CaoRua.RoundTranscript.Decode(settled.RecordFormat, settled.Record.Span);
        Assert.True(record.Deal.Hands.Length >= 2 && record.Reveals.Length == record.Deal.Hands.Length * 3, $"{record.Reveals.Length} cards turned by {record.Deal.Hands.Length} seats.");
        Assert.Equal(coins, world.Store.Total);
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>
    /// The rounds the levers give away at a Cào Rùa table — nine seats, the one size it has — with one bot (§4.9, part B2): the deal puts the strongest end of the table — the
    /// tie's draws counted — at the person's seat, and the person wins every one of them; the bot only turns its cards.
    /// </summary>
    [Fact]
    public async Task Cao_rua_rounds_the_levers_give_away_are_won_by_the_person()
    {
        var levers = new FixedLevers(Person, percent: 100, winDeals: false);
        await using var world = await World.StartAsync(new CaoRuaGame(), new CaoRuaBotGame(), seats: 9, dealer: new TableDealer(levers, NullLogger.Instance), wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new CaoRuaBotPlayer(Person, new CryptoRandomSource());
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 6, "six rounds");

        var nets = PersonsNets(world);
        Assert.True(nets.Length >= 6, $"{nets.Length} rounds settled.");
        Assert.True(nets.All(net => net > 0), $"The person's nets: {string.Join(", ", nets)}.");
        Assert.True(levers.Given >= 6 && levers.Won == 0, $"{levers.Given} deals drawn as given, {levers.Won} to win.");
        Assert.Empty(world.Log.Errors);
    }

    /// <summary>The rounds not given at a Cào Rùa table with one bot (§4.9, part B2): every deal has the strongest end of the table at the bot's seat, and the person loses it.</summary>
    [Fact]
    public async Task Cao_rua_rounds_not_given_deal_the_strongest_end_of_the_table_to_the_bot()
    {
        var levers = new FixedLevers(Person, percent: 0, winDeals: true);
        await using var world = await World.StartAsync(new CaoRuaGame(), new CaoRuaBotGame(), seats: 9, dealer: new TableDealer(levers, NullLogger.Instance), wire: TableWireKind.GenerationB);
        var person = await world.JoinAsync(Person);
        world.FundBots(3);
        var client = new CaoRuaBotPlayer(Person, new CryptoRandomSource());
        await world.RunAsync(world.Director(botsPerTable: 1, 3, rounds: 30), (person, client), () => client.RoundsPlayed >= 4, "four rounds");

        // A person dealt J♥ Q♥ K♥ is paid by the house even when beaten (contract §4, §18): their net may then be above nothing.
        var nets = PersonsNets(world);
        Assert.True(levers.WonReached >= 4 && levers.WonReached == levers.Won, $"{levers.WonReached} of {levers.Won} deals had the bot's end the strongest.");
        Assert.True(nets.Length >= 4 && nets.Count(net => net < 0) >= nets.Length - 1, $"The person's nets: {string.Join(", ", nets)}.");
        Assert.Equal(0, levers.Given);
        Assert.Empty(world.Log.Errors);
    }
}
