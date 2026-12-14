using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live chat's policy against floods that stay INSIDE their budgets (a line every 3 s an account, two at once): the
/// table of the review that found the last policy captured (the narrator's second batch, N2R-1), row by row, and the rows
/// the answer to it needs — more accounts than the review tried.
/// </summary>
/// <remarks>
/// <para>
/// The model is the review's: <see cref="LiveChat"/> itself, read every 252 ms ± 4 ms; ids in the order written; every
/// writer's budget a token bucket (and a flood's line the bucket refuses fails the row: "inside its budget" is checked,
/// not assumed); the other players' lines arrive at random, each written by one of <see cref="Speakers"/> players; ten
/// minutes, <see cref="Seeds"/> seeds summed. Not modelled: the time an INSERT takes, the network, the wake pump. The
/// dice are the test's own: a row's numbers are the same on every machine.
/// </para>
/// <para>
/// Under "the oldest waiting line first, while among the newest fifteen" the review counted, of the other players' lines
/// told live: 12 accounts in unison 90.8 %, 13: 73.3 %, 14: 42.5 %, 15, 16 and 20: 0.8 %; 15 spread over 150 ms: 9.0 %; 15
/// against 2 lines a second: 1.2 %; 15 against a busy room of 5 a second: 14.1 %, where 78 % are told with no flood at
/// all; 12, 13 and 14 accounts saving their tokens for volleys of fifteen: 62.5 %, 36.1 %, 21.3 %.
/// </para>
/// <para>
/// What the rows say now. A room that speaks less than the cap is told whole whatever a flood of up to twenty accounts
/// does, and at whatever moment: 99.7 % at the worst. What a quiet room loses to MORE accounts (50: 2 %; 200: 11 % of ten
/// minutes) it loses in the flood's first lap and never after: until each account has been told once it is as unknown as
/// any speaker, and its line, written first, goes first — a place per new account, once. A room that speaks MORE than the
/// cap (5 lines a second against 4: 78.5 % told with no flood) shares the places with the flood's accounts as so many
/// writers: 69 % with 15 accounts, 58 % with 50, 38 % with 200 — and no way of writing (in unison, spread, evenly apart,
/// both tokens at once) changes a row by more than four points.
/// </para>
/// </remarks>
public sealed class LiveChatPolicyTests
{
    /// <summary>How the accounts of a flood write.</summary>
    public enum Flood
    {
        /// <summary>Nobody floods.</summary>
        None,

        /// <summary>Every account one line, all in the same millisecond, every 3 s.</summary>
        Unison,

        /// <summary>Every account one line every 3 s, each somewhere in the first 150 ms of them.</summary>
        Spread,

        /// <summary>Volleys of fifteen lines, as often as the accounts' budgets refill fifteen tokens between them.</summary>
        Saving,

        /// <summary>Every account one line every 3 s, the accounts evenly apart: a line every 3 s / accounts.</summary>
        Staggered,

        /// <summary>Every account both its tokens at once, every 6 s.</summary>
        BothTokens,
    }

    /// <summary>The seeds a row sums.</summary>
    private const int Seeds = 5;

    /// <summary>The players who speak, apart from the flood: a line is written by any of them.</summary>
    private const int Speakers = 300;

    /// <summary>A flood's accounts have ids above every speaker's.</summary>
    private const int FirstAccount = 1_000;

    private const int VolleySpreadMs = 150;
    private const int VolleyOfSaved = 15;
    private const int ReadJitterMs = 4;

    private static readonly int RunMs = (int)TimeSpan.FromMinutes(10).TotalMilliseconds;
    private static readonly int ReadMs = (int)ChatRoom.ReadEvery.TotalMilliseconds;
    private static readonly int BudgetMs = (int)TaiXiuClassicCommands.Chat.Interval.TotalMilliseconds;

    /// <summary>
    /// <paramref name="told"/> of the <paramref name="written"/> lines the other players wrote were told live; the rest
    /// were handed back to their writers — none was read by nobody; no told line was later than
    /// <paramref name="worstDelayMs"/>; and the flood's accounts were told <paramref name="floodTold"/> lines between them.
    /// </summary>
    [Theory]
    // No flood: a room under the cap is told whole; over it (5 a second against 4), four in five at the best.
    [InlineData(Flood.None, 0, 5, 1_439, 1_439, 0, 417)]
    [InlineData(Flood.None, 0, 20, 5_868, 5_867, 0, 3_528)]
    [InlineData(Flood.None, 0, 50, 14_951, 11_740, 0, 4_998)]
    // The review's capture, and around it: accounts in unison every 3 s, a quiet room.
    [InlineData(Flood.Unison, 12, 5, 1_439, 1_439, 10_385, 4_645)]
    [InlineData(Flood.Unison, 13, 5, 1_439, 1_439, 10_385, 4_645)]
    [InlineData(Flood.Unison, 14, 5, 1_439, 1_438, 10_386, 3_866)]
    [InlineData(Flood.Unison, 15, 5, 1_439, 1_438, 10_386, 4_868)]
    [InlineData(Flood.Unison, 16, 5, 1_439, 1_438, 10_386, 4_868)]
    [InlineData(Flood.Unison, 20, 5, 1_439, 1_434, 10_390, 4_770)]
    [InlineData(Flood.Spread, 15, 5, 1_439, 1_438, 10_368, 4_164)]
    // Fifteen accounts against a room that talks more.
    [InlineData(Flood.Unison, 15, 20, 5_868, 5_716, 6_112, 4_990)]
    [InlineData(Flood.Spread, 15, 20, 5_868, 5_716, 6_082, 4_982)]
    [InlineData(Flood.Unison, 15, 50, 14_951, 10_314, 1_506, 5_000)]
    [InlineData(Flood.Spread, 15, 50, 14_951, 10_309, 1_513, 4_999)]
    // Fewer accounts, saving their tokens for volleys of fifteen.
    [InlineData(Flood.Saving, 12, 5, 1_439, 1_439, 9_357, 4_397)]
    [InlineData(Flood.Saving, 13, 5, 1_439, 1_439, 9_849, 4_117)]
    [InlineData(Flood.Saving, 14, 5, 1_439, 1_438, 10_156, 4_368)]
    // A hundred lines inside one read interval, every 6 s.
    [InlineData(Flood.BothTokens, 50, 5, 1_439, 1_436, 8_949, 4_936)]
    // More accounts than the review tried: what is left to an attacker is its share as so many writers.
    [InlineData(Flood.Unison, 50, 5, 1_439, 1_407, 10_417, 4_959)]
    [InlineData(Flood.Unison, 200, 5, 1_439, 1_286, 10_539, 4_939)]
    [InlineData(Flood.Staggered, 15, 50, 14_951, 10_308, 1_530, 5_000)]
    [InlineData(Flood.Unison, 50, 50, 14_951, 8_706, 3_121, 5_000)]
    [InlineData(Flood.Staggered, 50, 50, 14_951, 8_671, 3_193, 5_000)]
    [InlineData(Flood.BothTokens, 50, 50, 14_951, 8_875, 2_937, 5_000)]
    [InlineData(Flood.Unison, 200, 50, 14_951, 5_934, 5_900, 5_000)]
    [InlineData(Flood.Staggered, 200, 50, 14_951, 5_661, 6_207, 5_000)]
    [InlineData(Flood.BothTokens, 200, 50, 14_951, 6_219, 5_598, 5_000)]
    public async Task The_other_players_lines_are_told_at_this_rate_under_a_flood_inside_its_budgets(
        Flood flood, int accounts, int linesInTenSeconds, int written, int told, int floodTold, int worstDelayMs)
    {
        var sum = default(Outcome);
        for (var seed = 1; seed <= Seeds; seed++)
        {
            sum += await RunAsync(flood, accounts, linesInTenSeconds, seed);
        }

        Assert.Equal(new Outcome(written, told, written - told, floodTold, worstDelayMs), sum);
        // The longest a told line is late: what a line may wait, to the tick.
        Assert.InRange(TimeSpan.FromMilliseconds(sum.WorstDelayMs), TimeSpan.Zero, LiveChat.Wait);
    }

    /// <summary>One run of ten minutes.</summary>
    private static async Task<Outcome> RunAsync(Flood flood, int accounts, int linesInTenSeconds, int seed)
    {
        const long Read = 0;
        var dice = new Dice((ulong)seed);
        var events = new List<(int At, long Writer)>();

        // The other players: in every millisecond a line with the chance that makes the rate, by any speaker.
        var tenSecondsMs = (int)TimeSpan.FromSeconds(10).TotalMilliseconds;
        for (var at = 0; at < RunMs; at++)
        {
            if (dice.Next(tenSecondsMs) < linesInTenSeconds)
            {
                events.Add((at, 1 + dice.Next(Speakers)));
            }
        }

        switch (flood)
        {
            case Flood.Unison or Flood.Spread or Flood.Staggered:
                for (var volley = 0; volley < RunMs; volley += BudgetMs)
                {
                    for (var account = 0; account < accounts; account++)
                    {
                        var offset = flood switch
                        {
                            Flood.Spread => dice.Next(VolleySpreadMs + 1),
                            Flood.Staggered => account * BudgetMs / accounts,
                            _ => 0,
                        };
                        events.Add((volley + offset, FirstAccount + account));
                    }
                }

                break;
            case Flood.BothTokens:
                for (var volley = 0; volley < RunMs; volley += TaiXiuClassicCommands.Chat.Burst * BudgetMs)
                {
                    for (var line = 0; line < TaiXiuClassicCommands.Chat.Burst * accounts; line++)
                    {
                        events.Add((volley, FirstAccount + (line % accounts)));
                    }
                }

                break;
            case Flood.Saving:
                events.AddRange(Saved(accounts));
                break;
        }

        for (var at = dice.Next(ReadMs); at < RunMs; at += ReadMs - ReadJitterMs + dice.Next((2 * ReadJitterMs) + 1))
        {
            events.Add((at, Read));
        }

        var room = new ChatRoom();
        var budgets = new Dictionary<long, Budget>();
        var honest = new List<long>();
        var now = 0;
        // In the order of time; what one millisecond holds, in the order written above (the sort is stable).
        foreach (var (at, writer) in events.OrderBy(what => what.At))
        {
            room.Pass(TimeSpan.FromMilliseconds(at - now));
            now = at;
            if (writer == Read)
            {
                await room.ReadAsync(TimeSpan.Zero);
                continue;
            }

            if (!budgets.TryGetValue(writer, out var budget))
            {
                budgets.Add(writer, budget = new Budget());
            }

            // A speaker over its budget is refused by the gateway: that line is not written. A flood's never is.
            var allowed = budget.TryTake(at);
            Assert.True(allowed || writer < FirstAccount, $"Account {writer} is over its budget at {at} ms: this flood is not inside it.");
            if (!allowed)
            {
                continue;
            }

            var line = room.Write(writer);
            if (writer < FirstAccount)
            {
                honest.Add(line);
            }
        }

        await room.DrainAsync();

        // Nothing was skipped unread, and the bound on what waits held.
        Assert.Equal(0, room.Skipped);
        Assert.InRange(room.MostWaiting, 0, LiveChat.WaitingInAll);
        // Every line of the other players was told to the room or handed back to its writer.
        var told = honest.Count(room.ToldLive.ContainsKey);
        var held = honest.Count(room.HandedBack.Contains);
        Assert.Equal(honest.Count, told + held);
        return new Outcome(
            honest.Count,
            told,
            held,
            room.ToldLive.Count - told,
            (int)honest.Where(room.ToldLive.ContainsKey).Select(line => room.ToldLive[line].TotalMilliseconds).DefaultIfEmpty().Max());
    }

    /// <summary>
    /// The lines of accounts that write nothing until they hold <see cref="VolleyOfSaved"/> tokens between them, and then
    /// that many lines at once — those with the most to spend first: every 3.75 s for twelve accounts, sooner for more.
    /// </summary>
    private static IEnumerable<(int At, long Writer)> Saved(int accounts)
    {
        var full = TaiXiuClassicCommands.Chat.Burst * BudgetMs;
        var credit = Enumerable.Repeat(full, accounts).ToArray();
        for (var at = 0; at < RunMs; at++)
        {
            if (credit.Sum(held => held / BudgetMs) >= VolleyOfSaved)
            {
                var left = VolleyOfSaved;
                foreach (var account in Enumerable.Range(0, accounts).OrderByDescending(account => credit[account]).ToArray())
                {
                    for (; left > 0 && credit[account] >= BudgetMs; left--)
                    {
                        credit[account] -= BudgetMs;
                        yield return (at, FirstAccount + account);
                    }
                }
            }

            for (var account = 0; account < accounts; account++)
            {
                credit[account] = Math.Min(full, credit[account] + 1);
            }
        }
    }

    /// <summary>What a row pins.</summary>
    /// <param name="Written">Lines the other players wrote.</param>
    /// <param name="Told">Of them, told live.</param>
    /// <param name="Held">Of them, handed back to their writers alone.</param>
    /// <param name="FloodTold">The flood's lines told live.</param>
    /// <param name="WorstDelayMs">The latest any of the other players' lines was told, after it was written.</param>
    private readonly record struct Outcome(int Written, int Told, int Held, int FloodTold, int WorstDelayMs)
    {
        public static Outcome operator +(Outcome one, Outcome other) => new(
            one.Written + other.Written,
            one.Told + other.Told,
            one.Held + other.Held,
            one.FloodTold + other.FloodTold,
            Math.Max(one.WorstDelayMs, other.WorstDelayMs));
    }

    /// <summary>A writer's chat budget (TaiXiuClassicCommands.Chat) in whole milliseconds: a line costs one refill.</summary>
    private sealed class Budget
    {
        private static readonly long Full = (long)TaiXiuClassicCommands.Chat.Burst * BudgetMs;

        private long _credit = Full;
        private long _at;

        public bool TryTake(long now)
        {
            _credit = Math.Min(Full, _credit + (now - _at));
            _at = now;
            if (_credit < BudgetMs)
            {
                return false;
            }

            _credit -= BudgetMs;
            return true;
        }
    }

    /// <summary>The test's own dice (SplitMix64): the same numbers on every runtime.</summary>
    private sealed class Dice(ulong seed)
    {
        private const ulong Step = 0x9E3779B97F4A7C15;
        private const ulong FirstMix = 0xBF58476D1CE4E5B9;
        private const ulong SecondMix = 0x94D049BB133111EB;

        private ulong _state = seed;

        /// <summary>A number from 0 up to, not including, <paramref name="below"/>.</summary>
        public int Next(int below)
        {
            var mixed = _state += Step;
            mixed = (mixed ^ (mixed >> 30)) * FirstMix;
            mixed = (mixed ^ (mixed >> 27)) * SecondMix;
            return (int)((mixed ^ (mixed >> 31)) % (ulong)below);
        }
    }
}
