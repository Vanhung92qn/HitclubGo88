using System.Text.Json.Nodes;
using Platform.GameHost.CardBots;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>How long a bot takes over a move (docs/THIET-KE-BOT-GAME-BAI.md §4.10; the owner 2026-11-01: "chưa gì bot đã đánh liền").</summary>
public sealed class CardBotThinkingTests
{
    private const int Draws = 2_000;
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(12);
    private static readonly CardBotTiming Timing = new(TimeSpan.FromMilliseconds(600), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(45));

    private static CardBotThinking Bot(long id = 2001, int seed = 1)
    {
        var random = new Random(seed);
        return new CardBotThinking(id, Timing, Most, random.NextDouble);
    }

    private static CardBotIntent Intent(CardBotEffort effort, int cards = 1, CardBotPace pace = CardBotPace.Move) => new("move", 1, new JsonObject(), pace, effort, cards);

    private static double Mean(CardBotThinking bot, CardBotIntent intent) => Enumerable.Range(0, Draws).Average(_ => bot.Over(intent).TotalMilliseconds);

    [Fact]
    public void What_a_move_asks_of_a_person_is_what_it_takes()
    {
        var bot = Bot();
        var nothing = Mean(bot, Intent(CardBotEffort.Nothing));
        var easy = Mean(bot, Intent(CardBotEffort.Easy));
        var usual = Mean(bot, Intent(CardBotEffort.Usual));
        var hard = Mean(bot, Intent(CardBotEffort.Hard));
        Assert.True(nothing < easy && easy < usual && usual < hard, $"{nothing:N0} < {easy:N0} < {usual:N0} < {hard:N0}");
        Assert.True(hard > nothing * 2, $"A real decision ({hard:N0} ms) takes no longer than nothing to weigh ({nothing:N0} ms).");
    }

    [Fact]
    public void A_long_play_takes_the_fingers_longer()
    {
        var bot = Bot();
        Assert.True(Mean(bot, Intent(CardBotEffort.Usual, cards: 7)) > Mean(bot, Intent(CardBotEffort.Usual, cards: 1)) + 500);
    }

    [Fact]
    public void Nothing_is_ever_instant_or_past_the_games_clock_and_a_person_now_and_then_takes_their_time()
    {
        var bot = Bot();
        var times = Enumerable.Range(0, Draws).Select(_ => bot.Over(Intent(CardBotEffort.Usual))).ToList();
        Assert.All(times, time => Assert.InRange(time, Timing.ThinkLeast, Most));
        Assert.Contains(times, time => time > Timing.ThinkMost);

        // Nothing to weigh is never a person's long pause.
        Assert.All(Enumerable.Range(0, Draws).Select(_ => bot.Over(Intent(CardBotEffort.Nothing))), time => Assert.True(time < TimeSpan.FromSeconds(3), $"{time} over nothing."));
    }

    [Fact]
    public void Laying_out_thirteen_cards_takes_the_admins_time()
    {
        var mauBinhClock = TimeSpan.FromSeconds(50);
        var random = new Random(1);
        var bot = new CardBotThinking(2001, Timing, mauBinhClock, random.NextDouble);
        var times = Enumerable.Range(0, Draws).Select(_ => bot.Over(Intent(CardBotEffort.Usual, pace: CardBotPace.Arrange))).ToList();
        Assert.All(times, time => Assert.InRange(time, Timing.ArrangeLeast, mauBinhClock));
        Assert.True(times.Average(time => time.TotalSeconds) > 20, "Thirteen cards laid out in a hurry.");
    }

    [Fact]
    public void A_bot_keeps_its_tempo_and_two_bots_differ()
    {
        Assert.Equal(Bot(2001, seed: 1).Tempo, Bot(2001, seed: 2).Tempo);
        var tempos = Enumerable.Range(2001, 50).Select(id => Bot(id).Tempo).ToList();
        Assert.All(tempos, tempo => Assert.InRange(tempo, 0.75, 1.35));
        Assert.True(tempos.Max() - tempos.Min() > 0.4, "Bots that all think at one speed.");

        // A slower bot takes longer over the same move.
        var slow = Bot(Enumerable.Range(2001, 50).MaxBy(id => Bot(id).Tempo));
        var quick = Bot(Enumerable.Range(2001, 50).MinBy(id => Bot(id).Tempo));
        Assert.True(Mean(slow, Intent(CardBotEffort.Usual)) > Mean(quick, Intent(CardBotEffort.Usual)));
    }

    [Fact]
    public void A_look_at_a_hand_just_dealt_takes_a_person_a_moment()
    {
        var bot = Bot();
        Assert.All(Enumerable.Range(0, Draws).Select(_ => bot.LookAtTheDeal()), look => Assert.InRange(look, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(4)));
    }
}
