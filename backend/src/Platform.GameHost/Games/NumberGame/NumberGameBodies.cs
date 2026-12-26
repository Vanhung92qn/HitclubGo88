using System.Globalization;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Platform.Core.Time;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// The bodies of Number Game 609's REST and socket (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §2–§5): every name the client reads, written
/// out as it reads it. Money on this wire is in COINS, not K (§2.4); a rate is the server's hundredths as a number with two decimals
/// (72.75), and a gate the client may not take is 0; a time is Vietnam's wall clock, <c>"YYYY-MM-DD HH:mm:ss"</c> (<see cref="Time"/>).
/// 🔴 A ball is written only from a window that has settled (§3.4): nothing here reads one that has not.
/// </summary>
internal static class NumberGameBodies
{
    /// <summary>The operator the client names in <c>user/authenticate</c> (NGC:159 <c>operator_id = 1e3</c>), not Keno's 2000.</summary>
    public const int OperatorId = 1000;

    /// <summary>The currency <c>user/authenticate</c> names; the client copies it and nothing reads it (NGC:475).</summary>
    public const string Currency = "XU";

    /// <summary>The game switched off (§4.1): the one answer of <c>user/authenticate</c> then.</summary>
    public const string Maintenance = "Number Game đang bảo trì, vui lòng quay lại sau.";

    /// <summary>The window takes no bets now.</summary>
    public const string BetsClosed = "Đã hết thời gian đặt cược!";

    /// <summary>The wallet holds less than the stake.</summary>
    public const string NotEnoughCoins = "Tiền trong ví của bạn không đủ!";

    /// <summary>What the client showed is not the rate the server has for that gate in that window.</summary>
    public const string RateChanged = "Tỉ lệ cược đã thay đổi, vui lòng thử lại!";

    /// <summary>A stake that is no whole number of K, or out of range (§1.6).</summary>
    public static readonly string StakeInvalid = string.Create(
        CultureInfo.InvariantCulture,
        $"Tiền cược phải là bội của {NumberGameRules.CoinsPerUnit} xu, từ {NumberGameRules.LeastStakeUnits}K tới {NumberGameRules.MostStakeUnits / 1_000}M!");

    /// <summary>A gate the table does not offer in that window — or one shut there, because its rate would not return the stake (§1.5).</summary>
    public const string GateInvalid = "Cửa cược không hợp lệ!";

    /// <summary>A body or a frame the host cannot read: not JSON, a field missing or of another kind.</summary>
    public const string Malformed = "Yêu cầu không hợp lệ!";

    /// <summary>A table this game does not have (it has six).</summary>
    public const string NoTable = "Bàn chơi không tồn tại!";

    /// <summary>The session named is not live: the login ended, or it is another's.</summary>
    public const string SessionEnded = "Phiên đăng nhập đã kết thúc, vui lòng đăng nhập lại!";

    /// <summary>The database could not answer now: nothing was decided, ask again.</summary>
    public const string Busy = "Máy chủ đang bận, vui lòng thử lại sau!";

    /// <summary>A bet whose fate the host could not learn (CLAUDE.md rule 10): it may have been taken. Its history and balance tell.</summary>
    public const string BetUnknown = "Không rõ kết quả đặt cược, vui lòng xem lại lịch sử cược!";

    /// <summary>A round the page asks about that is none of this game's.</summary>
    public const string NoRound = "Ván không tồn tại!";

    /// <summary>What the client shows while a round it asks about is still running (§5.3): no balls go with it.</summary>
    public const string Playing = "playing";

    /// <summary>What it shows once every window has run.</summary>
    public const string Finished = "finished";

    /// <summary>A REST answer the client takes: HTTP 200 and <c>status: 200</c>, with its data (§2.2) — and <c>total</c> for a page.</summary>
    public static JsonObject Ok(JsonNode? data, long? total = null)
    {
        var body = new JsonObject { ["status"] = 200, ["data"] = data };
        if (total is { } rows)
        {
            body["total"] = rows;
        }

        return body;
    }

    /// <summary>A REST refusal: the HTTP status again, and the line the client shows (§2.2).</summary>
    public static JsonObject Refusal(int status, string message) =>
        new() { ["status"] = status, ["message"] = message };

    /// <summary>
    /// <c>user/authenticate</c>'s data (§4.1): the session the socket's frames name, the wallet in COINS, and the six tables by the names
    /// the client cuts <c>" Number"</c> out of.
    /// </summary>
    public static JsonObject Authenticated(string sessionId, long playerId, long balanceCoins)
    {
        var tables = new JsonArray();
        foreach (var table in NumberGameTable.All)
        {
            tables.Add(new JsonObject { ["id"] = table.TableId, ["name"] = table.Name });
        }

        return new JsonObject
        {
            ["session_id"] = sessionId,
            ["currency"] = Currency,
            ["balance"] = balanceCoins,
            ["member_id"] = playerId,
            ["table"] = tables,
        };
    }

    /// <summary>One frame of the socket: an object with exactly one member, the one the client reads by <c>Object.keys(e)[0]</c> (NGC:523).</summary>
    public static JsonObject Frame(string name, JsonNode body) => new() { [name] = body };

    /// <summary>The <c>odds</c> frame of a window taking bets (§5.1).</summary>
    /// <param name="secondsLeft">Whole seconds to the window's close, rounded UP and never below 1.</param>
    public static JsonObject Odds(NumberGameRoundState state, NumberGameSegmentRecord window, int secondsLeft, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(window);
        var table = state.Round.Table;
        var pool = state.Pool;
        var previous = pool.PreviousBall ?? 0;
        var rates = new JsonObject
        {
            ["id"] = window.Id,
            ["ball_id"] = window.Id,
            ["round_id"] = state.Round.Id,
        };
        foreach (var (key, hundredths) in NumberGameOdds.Row(pool).OrderBy(cell => cell.Key, StringComparer.Ordinal))
        {
            rates[key] = Rate(hundredths);
        }

        rates["ouvalue"] = NumberGameBoard.Of(table.Variant).OverUnderLine;
        rates["prev_number"] = previous;

        return Frame("odds", new JsonObject
        {
            ["status"] = 0,
            ["data"] = new JsonObject
            {
                ["id"] = table.TableId,
                ["time"] = state.Round.SegmentSeconds,
                ["round"] = new JsonObject
                {
                    ["id"] = state.Round.Id,
                    ["is_playing"] = 1,
                    ["name"] = state.Round.Counter.ToString(CultureInfo.InvariantCulture),
                    ["table_id"] = table.TableId,
                    ["result"] = Published(state),
                    ["ball"] = new JsonObject
                    {
                        ["id"] = window.Id,
                        ["round_id"] = state.Round.Id,
                        ["seg"] = window.Segment,
                        ["accept_bet"] = 1,
                        ["startat"] = Time(window.OpensAt, calendar),
                        ["endat"] = Time(window.ClosesAt, calendar),
                        ["time"] = secondsLeft,
                        ["odds"] = rates,
                    },
                },
            },
        });
    }

    /// <summary>The <c>odds</c> frame of a table between two rounds (§3.3): the client waits <paramref name="secondsLeft"/> and asks again.</summary>
    public static JsonObject Resting(short tableId, int secondsLeft) => Frame("odds", new JsonObject
    {
        ["status"] = 200,
        ["data"] = new JsonObject { ["id"] = tableId, ["time"] = secondsLeft },
    });

    /// <summary>The <c>odds</c> frame of a table the game does not have: the client needs <c>data.id</c> to find it (NGC:760).</summary>
    public static JsonObject NoSuchTable(long askedTableId) => Frame("odds", new JsonObject
    {
        ["status"] = 404,
        ["data"] = new JsonObject { ["id"] = askedTableId, ["time"] = 10 },
    });

    /// <summary>The three balls a round may publish, by name, each null until its window has settled (§3.4).</summary>
    public static JsonObject Published(NumberGameRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var balls = state.PublishedBalls;
        var result = new JsonObject();
        for (var segment = 1; segment <= NumberGameGame.Segments; segment++)
        {
            result[Ball(segment)] = segment <= balls.Count ? JsonValue.Create(balls[segment - 1]) : null;
        }

        return result;
    }

    /// <summary>The <c>responeBet</c> frame of a bet that was taken (§5.2).</summary>
    public static JsonObject BetTaken(NumberGameBetRecord bet)
    {
        ArgumentNullException.ThrowIfNull(bet);
        return Frame("responeBet", new JsonObject
        {
            ["status"] = 0,
            ["data"] = new JsonObject
            {
                ["id"] = bet.Id,
                ["round_id"] = bet.RoundId,
                ["ball_id"] = bet.SegmentId,
                ["bet_type"] = NumberGameBetTypes.WireName(bet.Bet),
                ["amount"] = bet.Amount,
                ["rate"] = Rate(bet.RateHundredths),
            },
        });
    }

    /// <summary>
    /// The <c>responeBet</c> frame of a bet that was refused. 🔴 The client shows one line of its own for every refusal and reads no
    /// <c>message</c> (defect N6): this one is for our log, and for the day the patch lands.
    /// </summary>
    public static JsonObject BetRefused(string message) =>
        Frame("responeBet", new JsonObject { ["status"] = 1, ["message"] = message });

    /// <summary>The <c>ballsResult</c> frame (§5.3): the balls only once every window has run, and never before.</summary>
    public static JsonObject Balls(long roundId, NumberGameBallsRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var data = new JsonObject
        {
            ["table_id"] = read.TableId,
            ["round_id"] = roundId,
            ["status"] = read.Finished ? Finished : Playing,
        };
        if (read.Finished)
        {
            var balls = new JsonObject();
            for (var segment = 1; segment <= NumberGameGame.Segments; segment++)
            {
                balls[Ball(segment)] = segment <= read.Balls.Count ? JsonValue.Create(read.Balls[segment - 1]) : null;
            }

            data["balls"] = balls;
        }

        return Frame("ballsResult", new JsonObject { ["status"] = 0, ["data"] = data });
    }

    /// <summary>A <c>ballsResult</c> for a round of no table of ours.</summary>
    public static JsonObject NoSuchRound() => Frame("ballsResult", new JsonObject { ["status"] = 1, ["message"] = NoRound });

    /// <summary>One row of <c>result</c>, the list of finished rounds (§4.2).</summary>
    public static JsonObject FinishedRound(NumberGameFinishedRound round, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(round);
        var balls = new JsonArray();
        foreach (var ball in round.Balls)
        {
            balls.Add(new JsonObject { ["number"] = ball });
        }

        return new JsonObject
        {
            ["id"] = round.Id,
            ["round"] = new JsonObject { ["id"] = round.Id, ["created"] = Time(round.FinishedAt, calendar) },
            ["table"] = new JsonObject { ["name"] = NumberGameTable.ById(round.TableId).Name },
            ["ball"] = balls,
        };
    }

    /// <summary>One row of <c>bet</c>, the player's bet history (§4.3): waiting "1", won "2", lost "3" — strings, as the client reads them.</summary>
    public static JsonObject PlayerBet(NumberGamePlayerBet bet, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(bet);
        return new JsonObject
        {
            ["id"] = bet.Id,
            ["ball_id"] = bet.SegmentId,
            ["created"] = Time(bet.PlacedAt, calendar),
            ["rate"] = Rate(bet.RateHundredths),
            ["amount"] = bet.Amount,
            ["amount_win"] = bet.Returned,
            ["status"] = bet.Waiting ? "1" : bet.Won ? "2" : "3",
            ["odddesc"] = bet.Note,
            ["table_id"] = bet.TableId,
        };
    }

    /// <summary>A rate as the client reads it: the server's hundredths as a number of two decimals; a shut gate is 0 (§1.5).</summary>
    public static JsonNode Rate(int hundredths) => JsonValue.Create(hundredths / 100m);

    /// <summary>Vietnam's wall clock, <c>"YYYY-MM-DD HH:mm:ss"</c> (§2.4): the one zone the days are cut in (CLAUDE.md rule 14).</summary>
    public static string Time(DateTimeOffset at, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return TimeZoneInfo.ConvertTime(at, calendar.TimeZone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static string Ball(int segment) => segment switch
    {
        1 => "ball1",
        2 => "ball2",
        3 => "ball3",
        _ => throw new ArgumentOutOfRangeException(nameof(segment), segment, "A round has three balls."),
    };
}
