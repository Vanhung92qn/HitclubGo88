using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.LoDe;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Nuôi số (docs/cong/go88/HOP-DONG-LO-DE.md §4): one order buys the same numbers at several stations over several draw days. The page
/// reads the week's schedule once (<see cref="ScheduleAsync"/>) to count the sessions itself, then sends ONE order a region, the regions
/// one after another half a second apart (NSX:78-87) — NS = <c>assets/subgames/lode/scripts/T590/LDPopupNuoiSo.ts</c>, NSX =
/// <c>…/LDPopupXacNhanNuoiSo.ts</c>, ABU = <c>…/LodeAutoBetUtils.ts</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>One ticket a (station, day), one ledger transaction</b> (A21): the money leaves as each is sold, never as one sum. The
///   tickets of one order are sold in turn, and each is asked again under ITS own key until its outcome is known
///   (<see cref="LoDeSales.SellAsync"/>).</item>
/// <item><b>The counts answered are the page's "vé", not the books'</b> (the lead, 2026-12-27): the confirm popup has just shown
///   <c>Σ sessions × getSoVeMoiKy</c> — the numbers written, for a sub-mode that takes one to ten of them; one otherwise (NS:749-752) —
///   and the client's "Đặt được a/b vé" stands right under it (NSX:96-111), so the player reads one thing. The books keep one ticket row
///   a (station, day) whatever the counts say.</item>
/// <item><b>The stake is worked back out of <c>amount</c></b>, the money of ONE session (NS:742-748): the client sends no unit. It must
///   divide exactly — a stake is never rounded to make an order fit (§2.4, and the lead of 2026-12-27).</item>
/// <item><b>A whole order that is wrong is 4xx and buys nothing</b>; a single ticket that cannot be sold is counted in <c>failed</c> at
///   HTTP 200 (§4). An outcome NOT KNOWN is neither: the order stops and says so (CLAUDE.md rule 10).</item>
/// </list>
/// </remarks>
internal static partial class LoDeClassicRest
{
    /// <summary>The most (station, day) pairs one order may buy: 21 stations of the South over the seven days a week has.</summary>
    private const int MostSessions = 21 * 7;

    /// <summary>The client's own day names, Sunday first — <c>Date.getDay()</c> indexes this list (ABU:1).</summary>
    private static readonly string[] DayNames = ["SUNDAY", "MONDAY", "TUESDAY", "WEDNESDAY", "THURSDAY", "FRIDAY", "SATURDAY"];

    /// <summary>
    /// §4 (NS:283-286, ABU:1-35): every station by the day of the week it draws on, and <c>bac_bl</c> the days the North does NOT draw.
    /// The North draws every day here, so that list is empty — it is sent all the same, the client reading it unchecked (ABU:18, 29).
    /// </summary>
    private static Task ScheduleAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is null)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        var week = new Dictionary<string, IReadOnlyList<ProvinceRow>>(StringComparer.Ordinal);
        for (var day = 0; day < DayNames.Length; day++)
        {
            // The client's index is the JavaScript week day; a station keeps the ISO one (1 Monday … 7 Sunday).
            var iso = day == 0 ? 7 : day;
            week[DayNames[day]] =
            [
                .. stations
                    .Where(station => station.Weekdays.Contains(iso))
                    .OrderBy(station => (int)station.Region).ThenBy(station => station.Ord)
                    .Select(station => new ProvinceRow(station.Id, station.Name, RegionNames[(int)station.Region])),
            ];
        }

        return LoDeAnswer.Ok(new DrawSchedule(week, []));
    });

    /// <summary>
    /// §4 (NS:884-894): the order of ONE region. The order as a whole is weighed first — its days, its stations, its sub-mode and its
    /// stake — and refused with its own words before a coin moves; then its tickets are sold one by one, and what could not be sold is
    /// counted. The sale of a ticket whose outcome is not known stops the order: what already sold stands, and the words say how much,
    /// so the player looks at the history instead of ordering again (the lead, 2026-12-27).
    /// </summary>
    private static Task AutoOrderAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        // A person the admin banned from this game buys no ticket (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7).
        if (GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeClassicOptions.GameId) is { } banned)
        {
            return LoDeAnswer.Refused(StatusCodes.Status403Forbidden, banned);
        }

        // The game's brake: a game the admin has paused sells nothing, not even on a draw left open from before the pause
        // (CLAUDE.md rule 16). The single order of §3.8 reads the switch only to NAME a refusal that happened anyway
        // (ClosedWordsAsync): on an open draw it still sells while the game is paused.
        var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeClassicOptions.GameId, ct), cancellationToken);
        if (state is not { Open: true })
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, PausedWords);
        }

        if (await ReadBodyAsync(http.Request, cancellationToken) is not { } body || AskedAutoOrder.Read(body) is not { } asked)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, BadRequestWords);
        }

        if (asked.Amount is null)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, WholeCoinsWords);
        }

        var today = rest.Calendar.BusinessDayOf(rest.Time.GetUtcNow());
        if (asked.From > asked.To || asked.From < today)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, DayWords);
        }

        if (asked.To.DayNumber - today.DayNumber > SellDaysAhead)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, TooFarWords);
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        var asking = new List<LoDeStation>(asked.StationIds.Count);
        foreach (var id in asked.StationIds)
        {
            if (stations.FirstOrDefault(station => station.Id == id) is not { } station || station.Region != asked.Region)
            {
                return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, StationWords);
            }

            asking.Add(station);
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeClassicOptions.GameId, asked.Region, ct), cancellationToken);
        if (catalog.FirstOrDefault(category => category.Enabled && category.Id == asked.CategoryId) is not { } sub)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NotSoldWords);
        }

        // What one session buys, counted the way the page counted it (NS:742-752): the numbers written, for a sub-mode that takes one
        // to ten of them (max_number 0); one otherwise. The stake must come back out of the money whole.
        var perSession = PerSession(sub.Kind, asked.Numbers.Count);
        if (asked.Amount.Value % (sub.Price.PayCount * (long)perSession) != 0)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, UnevenAmountWords);
        }

        var unitStake = asked.Amount.Value / (sub.Price.PayCount * (long)perSession);
        var verdict = TicketAdmission.Decide(sub.Kind, SheetLayout.Of(asked.Region), asked.Numbers, unitStake, sub.Price, asked.Amount.Value);
        if (verdict.Refusal is { } refusal)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, LoDeSales.TicketWords(refusal, verdict.Count));
        }

        // The sessions the order really buys, in the page's own order: a station that does not draw that day, and today's station whose
        // cutoff has gone by, are no session at all — neither the page nor this counts them (ABU:12-24).
        var sessions = new List<(LoDeStation Station, DateOnly Day)>();
        for (var day = asked.From; day <= asked.To; day = day.AddDays(1))
        {
            foreach (var station in asking)
            {
                if (OnSaleOf(rest, station, day) is null)
                {
                    sessions.Add((station, day));
                }
            }
        }

        if (sessions.Count > MostSessions)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, BadRequestWords);
        }

        // One order id a POST: pressing twice is two orders (§4, SO-LUAT §24), while every ticket of THIS order keeps a key of its own
        // so that asking again finds the work its own attempt left (CLAUDE.md rule 3).
        var orderId = Guid.NewGuid();
        var sold = 0;
        var failed = 0;
        var outOfFunds = false;
        foreach (var (station, day) in sessions)
        {
            if (outOfFunds)
            {
                // Every ticket of one order costs the same, so once the balance will not carry one it will not carry those after it
                // either: they are counted as the client counts them, without asking the ledger again.
                failed += perSession;
                continue;
            }

            var draw = await rest.Database.BoundedAsync(
                ct => rest.Draws.ReadDrawAsync(LoDeClassicOptions.GameId, station.Code, LoDeClassicOptions.KeyOf(day), ct),
                cancellationToken);
            if (draw is null || draw.Status != LoDeDrawStatus.Open)
            {
                failed += perSession;
                continue;
            }

            var order = new LoDeTicketOrder(
                TicketIdOf(orderId, station.Id, day), LoDeClassicOptions.GameId, draw.Id, session.PlayerId, session.LoginId,
                sub.Id, asked.Numbers, unitStake, verdict.Cost);
            switch (await SellAsync(rest, order))
            {
                case null:
                    // Not known, and never called "failed" (CLAUDE.md rule 10): the order stops here. SellAsync has already asked again
                    // under this same key for as long as its budget allowed.
                    return LoDeAnswer.Refused(
                        StatusCodes.Status503ServiceUnavailable, sold > 0 ? PartlySoldUnknownWords(sold) : UnknownWords);
                case { IsSold: true }:
                    sold += perSession;
                    break;
                case { Refusal: LoDeSaleRefusal.SessionEnded }:
                    return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
                case { Refusal: LoDeSaleRefusal.InsufficientFunds }:
                    outOfFunds = true;
                    failed += perSession;
                    break;
                default:
                    // The draw closed under the order, or the catalog changed: one ticket's own failure (§4).
                    failed += perSession;
                    break;
            }
        }

        return LoDeAnswer.Ok(new AutoOrderDone(sold + failed, sold, failed));
    });

    /// <summary>
    /// What one session of <paramref name="kind"/> buys as the PAGE counts it (NS:749-752, <c>getSoVeMoiKy</c>): a sub-mode whose count
    /// of numbers is fixed (Xiên, Đá, trượt — the <c>max_number</c> the catalog sends) is one, and one that takes one to ten numbers is
    /// as many as were written. It is the page's count of "vé", not a row of the books: of those there is one a (station, day).
    /// </summary>
    private static int PerSession(BetKind kind, int numbers)
    {
        var (least, most) = BetKinds.NumbersOf(kind);
        return least == most ? 1 : numbers;
    }

    /// <summary>
    /// The key of one ticket of an order: its own, and the same again if this order's ticket for that station and day is asked for
    /// twice — so an attempt that may have committed is found, never bought a second time (CLAUDE.md rule 3). A new POST brings a new
    /// order id, and so new keys: pressing twice buys twice, as the client's own two presses mean (§4).
    /// </summary>
    private static Guid TicketIdOf(Guid orderId, short stationId, DateOnly day)
    {
        var said = string.Create(
            CultureInfo.InvariantCulture,
            $"{orderId:N}:{stationId.ToString(CultureInfo.InvariantCulture)}:{day.DayNumber.ToString(CultureInfo.InvariantCulture)}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(said)).AsSpan(0, 16));
    }

    /// <summary>One sale, made the one way every Lô Đề order makes it: under its order's key until its outcome is known.</summary>
    private static Task<LoDeSale?> SellAsync(Rest rest, LoDeTicketOrder order) => LoDeSales.SellAsync(
        (placed, ct) => rest.Database.BoundedAsync(t => rest.Draws.SellAsync(placed, t), ct), order, LoDeSales.Budget, rest.Time, rest.Logger);

    /// <summary>§4 (NS:283-286): the week's stations, and the days the North does not draw.</summary>
    private sealed record DrawSchedule(
        [property: JsonPropertyName("schedule")] IReadOnlyDictionary<string, IReadOnlyList<ProvinceRow>> Schedule,
        [property: JsonPropertyName("bac_bl")] IReadOnlyList<string> NorthBlacklist);

    /// <summary>§4 (NSX:88-110): the counts the client adds up across the regions. "vé" here is the page's, not the books' — see above.</summary>
    private sealed record AutoOrderDone(
        [property: JsonPropertyName("total_tickets")] int Total,
        [property: JsonPropertyName("succeeded_tickets")] int Succeeded,
        [property: JsonPropertyName("failed")] int Failed);
}

/// <summary>
/// One Nuôi số order of one region as NS:884-894 writes it, read strictly: <c>from_date</c> and <c>to_date</c> DD-MM-YYYY,
/// <c>city_ids</c> whole numbers, <c>category_id</c> a whole number, <c>numbers</c> strings, <c>amount</c> a string of THOUSANDS of
/// coins — the money of ONE session, not of the order — and <c>region</c> bac/trung/nam. Null for anything else; nothing is guessed.
/// </summary>
internal sealed record AskedAutoOrder(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<short> StationIds,
    short CategoryId,
    IReadOnlyList<string> Numbers,
    long? Amount,
    Region Region)
{
    public static AskedAutoOrder? Read(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body["from_date"] is not JsonValue from || !from.TryGetValue<string>(out var fromText) || LoDeClassicRest.DayOf(fromText) is not { } fromDay
            || body["to_date"] is not JsonValue to || !to.TryGetValue<string>(out var toText) || LoDeClassicRest.DayOf(toText) is not { } toDay
            || !AskedOrder.Thousands(body["amount"], out var amount)
            || !AskedOrder.Whole(body["category_id"], out var categoryId)
            || body["region"] is not JsonValue region || !region.TryGetValue<string>(out var regionText) || LoDeClassicRest.RegionOf(regionText) is not { } of
            || body["numbers"] is not JsonArray numbers || numbers.Count < 1 || numbers.Count > LoDeClassicRest.MostNumbers
            || body["city_ids"] is not JsonArray cities || cities.Count < 1 || cities.Count > LoDeClassicRest.MostStations)
        {
            return null;
        }

        var picked = new List<string>(numbers.Count);
        foreach (var number in numbers)
        {
            if (number is not JsonValue value || !value.TryGetValue<string>(out var text))
            {
                return null;
            }

            picked.Add(text);
        }

        var at = new List<short>(cities.Count);
        foreach (var city in cities)
        {
            if (!AskedOrder.Whole(city, out var id) || at.Contains(id))
            {
                return null;
            }

            at.Add(id);
        }

        return new AskedAutoOrder(fromDay, toDay, at, categoryId, picked, amount, of);
    }
}
