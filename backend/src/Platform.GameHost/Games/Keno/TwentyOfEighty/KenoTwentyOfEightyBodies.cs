using System.Globalization;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// The bodies of Keno 2415's REST and socket (docs/cong/go88/HOP-DONG-KENO.md §2–§5): every name the client reads, written out as it reads it.
/// Money on this wire is in K (a thousand coins: <see cref="Units"/>), a number that may carry three decimals; a rate is the paytable's
/// hundredths as a number (1.92); a time is Vietnam's wall clock, <c>"YYYY-MM-DD HH:mm:ss"</c> (<see cref="Time"/>). A round's balls are
/// written only from a settled round (<see cref="Result"/>): nothing else here carries one.
/// </summary>
internal static class KenoTwentyOfEightyBodies
{
    /// <summary>The operator the client names in <c>user/auth</c> and the public reads (KC:68 <c>operator_id = 2e3</c>).</summary>
    public const int OperatorId = 2000;

    /// <summary>The currency <c>user/auth</c> names; only <c>history/bet</c>, which nothing calls, reads it.</summary>
    public const string Currency = "XU";

    /// <summary>The table's seconds (§3.3): open for bets this long before its end, stopped this long before it, and so on.</summary>
    public const int TimeBet = 38, TimeStopBet = 3, TimeCreateResult = 0, TimeDisplayBall = 2, TimeCreateGame = 30, TimeSchedule = 73;

    /// <summary>The game switched off (§4.2): the one answer of <c>user/auth</c> then, and of a table that never had a round.</summary>
    public const string Maintenance = "Keno đang bảo trì, vui lòng quay lại sau.";

    /// <summary>The round is not open for bets — the client's own words when it stops a bet itself (TKU:397).</summary>
    public const string BetsClosed = "Đã hết thời gian đặt cược!";

    /// <summary>The wallet holds less than the stake — the client's own words (PDK:265).</summary>
    public const string NotEnoughCoins = "Tiền trong ví của bạn không đủ!";

    /// <summary>The rate the client shows is not the round's.</summary>
    public const string RateChanged = "Tỉ lệ cược đã thay đổi, vui lòng thử lại!";

    /// <summary>A stake under the least, in the client's own words (PDK:259).</summary>
    public static readonly string StakeTooLow = $"Tiền cược của bạn thấp hơn mức tối thiểu {TwentyOfEightyRules.LeastStakeUnits}K!";

    /// <summary>A stake over the most, in the client's own words (PDK:262: the most in K over 1.000, then "M").</summary>
    public static readonly string StakeTooHigh = $"Tiền cược của bạn lớn hơn mức tối đa {TwentyOfEightyRules.MostStakeUnits / 1_000}M!";

    /// <summary>A stake that is no whole number of K.</summary>
    public const string StakeInvalid = "Số tiền cược không hợp lệ!";

    /// <summary>A gate that is none of the table's nineteen.</summary>
    public const string GateInvalid = "Cửa cược không hợp lệ!";

    /// <summary>A body the route cannot read: not JSON, a field missing or of another kind.</summary>
    public const string Malformed = "Yêu cầu không hợp lệ!";

    /// <summary>A table this game does not have (the client knows eight; one plays).</summary>
    public const string NoTable = "Bàn chơi không tồn tại!";

    /// <summary>The database could not answer now: nothing was decided, ask again.</summary>
    public const string Busy = "Máy chủ đang bận, vui lòng thử lại sau!";

    /// <summary>A bet whose fate the host could not learn (CLAUDE.md rule 10): it may have been taken. Its history and balance tell.</summary>
    public const string BetUnknown = "Chưa rõ kết quả đặt cược, vui lòng xem lại lịch sử cược!";

    /// <summary>The session is not one, or the body names another login (§2.3).</summary>
    public const string SessionEnded = IdentityMessages.SessionEnded;

    /// <summary>A success: <c>{status: 200, data}</c>, and the count of the rows a page is cut from when it is one.</summary>
    public static JsonObject Ok(JsonNode? data, long? total = null)
    {
        var body = new JsonObject { ["status"] = StatusCodes.Status200OK, ["data"] = data };
        if (total is { } count)
        {
            body["total"] = count;
        }

        return body;
    }

    /// <summary>A refusal: the HTTP status in <c>status</c> too, and the words the client shows (GHM:193-211 reads <c>msg</c>, then <c>message</c>).</summary>
    public static JsonObject Refusal(int status, string message) => new() { ["status"] = status, ["message"] = message };

    /// <summary>The one table (§4.2's <c>tables[]</c> element): its seconds, its newest round's end as <c>next_time</c>, its first round as <c>created</c>.</summary>
    public static JsonObject Table(KenoTwentyOfEightyTableRead read, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(read);
        return new JsonObject
        {
            ["id"] = TwentyOfEightyGame.TableId,
            ["name"] = TwentyOfEightyGame.TableName,
            ["provider_id"] = 0,
            ["type"] = "quick",
            ["time_bet"] = TimeBet,
            ["time_stop_bet"] = TimeStopBet,
            ["time_create_result"] = TimeCreateResult,
            ["time_display_ball"] = TimeDisplayBall,
            ["time_create_game"] = TimeCreateGame,
            ["time_schedule"] = TimeSchedule,
            ["status"] = 1,
            ["next_time"] = Time(read.Latest?.SettlesAt ?? read.Clock, calendar),
            ["created"] = Time(read.FirstOpenedAt ?? read.Clock, calendar),
        };
    }

    /// <summary><c>user/auth</c>'s data: the login's id as the session the later calls name, the whole K the wallet holds, the player, the table.</summary>
    public static JsonObject Auth(Session session, long coins, JsonObject table)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new JsonObject
        {
            ["session_id"] = session.LoginId.ToString(CultureInfo.InvariantCulture),
            ["currency"] = Currency,
            ["balance"] = Math.Max(0, coins) / TwentyOfEightyRules.CoinsPerUnit,
            ["member_id"] = session.PlayerId,
            ["tables"] = new JsonArray(table),
        };
    }

    /// <summary>
    /// <c>odds</c>' data, and <c>created_game</c>'s: the host's now (rounded UP to the second: the client may think it has less time, never
    /// more), the table, the round as the client numbers it, the paytable's nineteen rates. No ball.
    /// </summary>
    public static JsonObject Odds(KenoTwentyOfEightyRoundRecord round, KenoTwentyOfEightyTableRead read, DateTimeOffset now, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(round);
        var odds = new JsonObject { ["id"] = round.Id, ["round_id"] = round.Id };
        foreach (var type in OddsOrder)
        {
            odds[TwentyOfEightyBetTypes.WireName(type)] = Rate(TwentyOfEightyPaytable.RateHundredths(type));
        }

        odds["created"] = Time(round.OpensAt, calendar);
        odds["changed"] = Time(round.OpensAt, calendar);
        return new JsonObject
        {
            ["time_current"] = Time(RoundedUp(now), calendar),
            ["table"] = Table(read, calendar),
            ["round"] = new JsonObject
            {
                ["id"] = round.Id,
                ["table_id"] = round.TableId,
                ["external_id"] = 0,
                ["counter"] = round.Counter,
                ["name"] = round.Counter.ToString(CultureInfo.InvariantCulture),
                ["startat"] = Time(round.OpensAt, calendar),
                ["endat"] = Time(round.SettlesAt, calendar),
            },
            ["odds"] = odds,
        };
    }

    /// <summary>
    /// A result row (§4.5): of a SETTLED round only — its balls in the order they fell, each a NUMBER (TCK:60-66 compares it with 10), and each
    /// group's winner by its gate's name.
    /// </summary>
    /// <exception cref="InvalidOperationException">The round is not settled: its balls are not published (§3.4).</exception>
    public static JsonObject Result(KenoTwentyOfEightyRoundRecord round, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (round is not { Status: KenoTwentyOfEightyRoundStatus.Settled, Balls: { } balls, SettledAt: { } settledAt })
        {
            throw new InvalidOperationException($"Keno 2415 round {round.Id} is not settled: its balls are not published.");
        }

        var outcome = TwentyOfEightyOutcome.Of(balls);
        var row = new JsonObject
        {
            ["id"] = round.Id,
            ["round_id"] = round.Id,
            ["table_id"] = round.TableId,
            ["counter"] = round.Counter,
            ["created_date"] = Time(settledAt, calendar),
            ["total"] = balls.Total,
        };
        for (var i = 0; i < balls.Order.Count; i++)
        {
            row[$"no{i + 1}"] = balls.Order[i];
        }

        row["big_small"] = TwentyOfEightyBetTypes.WireName(outcome.BigSmall);
        row["even_odd"] = TwentyOfEightyBetTypes.WireName(outcome.EvenOdd);
        row["up_down"] = TwentyOfEightyBetTypes.WireName(outcome.UpDown);
        row["dragon_tiger"] = TwentyOfEightyBetTypes.WireName(outcome.DragonTiger);
        row["five_elements"] = TwentyOfEightyBetTypes.WireName(outcome.FiveElements);
        row["double_odds"] = TwentyOfEightyBetTypes.WireName(outcome.Combination);
        return row;
    }

    /// <summary><c>bet</c>'s data: the bet taken, its stake in K and the rate it is paid at.</summary>
    public static JsonObject Bet(KenoTwentyOfEightyBetRecord bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        return new JsonObject
        {
            ["id"] = bet.Id,
            ["round_id"] = bet.RoundId,
            ["bet_type"] = TwentyOfEightyBetTypes.WireName(bet.Type),
            ["amount"] = Units(bet.Amount),
            ["rate"] = Rate(bet.RateHundredths),
        };
    }

    /// <summary>
    /// A day of <c>bet/ofday</c> (§4.6): its id the day's <c>YYYYMMDD</c> (the <c>{id}</c> of <c>bet/detail</c>), its first and last bet, what
    /// was staked and the net of its settled bets, in K.
    /// </summary>
    public static JsonObject BetDay(KenoTwentyOfEightyBetDay day, long playerId, long net, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(day);
        return new JsonObject
        {
            ["id"] = DayId(day.Day),
            ["created_date"] = Time(day.First, calendar),
            ["updated_date"] = Time(day.Last, calendar),
            ["member_id"] = playerId,
            ["agent_id"] = 0,
            ["amount"] = Units(day.Staked),
            ["amount_total"] = Units(net),
        };
    }

    /// <summary>
    /// A bet of <c>bet/detail</c> (§4.6): <c>status</c> a STRING the client compares with <c>===</c> (TCC:35-45) — "1" while its round is not
    /// settled, "2" won, "3" lost, "4" given back (its round was voided; the client shows the stake, from its package Y on);
    /// <c>amount_win</c> the net in K: 0 for a bet given back.
    /// </summary>
    public static JsonObject BetLine(KenoTwentyOfEightyPlayerBet line, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new JsonObject
        {
            ["id"] = line.Bet.Id,
            ["created_date"] = Time(line.Bet.PlacedAt, calendar),
            ["rate"] = Rate(line.Bet.RateHundredths),
            ["amount"] = Units(line.Bet.Amount),
            ["amount_win"] = Units(line.Net),
            ["status"] = StatusOf(line),
            ["round_id2"] = line.Counter,
            ["bet_type"] = TwentyOfEightyBetTypes.WireName(line.Bet.Type),
            ["table_name"] = TwentyOfEightyGame.TableName,
        };
    }

    /// <summary>A bet's status on the wire: "1" pending, "2" won, "3" lost, "4" given back.</summary>
    public static string StatusOf(KenoTwentyOfEightyPlayerBet line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.RoundStatus switch
        {
            KenoTwentyOfEightyRoundStatus.Settled => line.Won ? "2" : "3",
            KenoTwentyOfEightyRoundStatus.Voided => "4",
            _ => "1",
        };
    }

    /// <summary>A day as <c>bet/ofday</c> numbers it: <c>YYYYMMDD</c>.</summary>
    public static int DayId(DateOnly day) => (day.Year * 100 + day.Month) * 100 + day.Day;

    /// <summary>The day a <c>bet/detail/{id}</c> names, or null for an id that is no <c>YYYYMMDD</c>.</summary>
    public static DateOnly? DayOf(string? id) =>
        id is { Length: 8 } && DateOnly.TryParseExact(id, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>The day the results popup asks: <c>YYYY-M-D</c>, its month and day of one or two digits (PKQ:39; the date picker pads them).</summary>
    public static DateOnly? DateOf(string? text)
    {
        var parts = text?.Split('-');
        return parts is [{ Length: 4 } year, { Length: 1 or 2 } month, { Length: 1 or 2 } day]
            && int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var y)
            && int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out var d)
            && y >= 1 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m)
                ? new DateOnly(y, m, d)
                : null;
    }

    /// <summary>A time on the wire: Vietnam's wall clock (the business calendar's zone), to the second.</summary>
    public static string Time(DateTimeOffset instant, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return calendar.LocalTimeOf(instant).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>An instant rounded UP to the whole second.</summary>
    public static DateTimeOffset RoundedUp(DateTimeOffset instant)
    {
        var past = instant.Ticks % TimeSpan.TicksPerSecond;
        return past == 0 ? instant : instant.AddTicks(TimeSpan.TicksPerSecond - past);
    }

    /// <summary>Coins as K, exactly: 128,640 coins is 128.64; 1,000 is 1. A JSON number with no trailing zero.</summary>
    public static JsonNode Units(long coins) => Number(coins, 3);

    /// <summary>A rate in hundredths as the client shows it: 192 is 1.92, 380 is 3.8.</summary>
    public static JsonNode Rate(int hundredths) => Number(hundredths, 2);

    /// <summary>The paytable's gates in the order §4.3 writes <c>odds</c>.</summary>
    private static readonly TwentyOfEightyBetType[] OddsOrder =
    [
        TwentyOfEightyBetType.Big, TwentyOfEightyBetType.Small, TwentyOfEightyBetType.Even, TwentyOfEightyBetType.Odd,
        TwentyOfEightyBetType.Dragon, TwentyOfEightyBetType.DragonTigerTie, TwentyOfEightyBetType.Tiger,
        TwentyOfEightyBetType.Up, TwentyOfEightyBetType.UpDownTie, TwentyOfEightyBetType.Down,
        TwentyOfEightyBetType.BigOdd, TwentyOfEightyBetType.BigEven, TwentyOfEightyBetType.SmallOdd, TwentyOfEightyBetType.SmallEven,
        TwentyOfEightyBetType.Gold, TwentyOfEightyBetType.Wood, TwentyOfEightyBetType.Water, TwentyOfEightyBetType.Fire, TwentyOfEightyBetType.Earth,
    ];

    /// <summary><paramref name="value"/> over 10^<paramref name="places"/>, exactly, as a decimal JSON number written without trailing zeros.</summary>
    private static JsonValue Number(long value, int places)
    {
        var scale = (long)Math.Pow(10, places);
        var whole = Math.DivRem(Math.Abs(value), scale, out var part);
        var text = (value < 0 ? "-" : "") + whole.ToString(CultureInfo.InvariantCulture);
        if (part != 0)
        {
            text += "." + part.ToString(CultureInfo.InvariantCulture).PadLeft(places, '0').TrimEnd('0');
        }

        return JsonValue.Create(decimal.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture));
    }
}
