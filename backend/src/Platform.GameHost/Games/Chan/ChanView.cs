using System.Globalization;
using System.Text.Json.Nodes;
using Games.Chan;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>Who watches: a player seated at the table (dealt in its round or not).</summary>
internal sealed record ChanViewer(long PlayerId, string Name);

/// <summary>
/// What one frame is built from: the table as one read saw it, the round shown (in play, or its results still showing) and that round at
/// one of its moments, the client phase there, the moment's time, and the wallets of the table's players.
/// </summary>
internal sealed record ChanScene(
    ChanTableRead Read,
    ChanRoundRead? Shown,
    Round? Round,
    ChanPhaseAt Phase,
    long AtMs,
    IReadOnlyDictionary<long, long> Wallets);

/// <summary>
/// 🔴 The one place a Chắn frame is built from the round (docs/THIET-KE-CHAN.md §9; docs/HOP-DONG-CHAN.md §6, §8): a seat's hand goes to
/// that seat only (<c>hc</c>); every other seat is a count of cards with its laid pairs and its spot (<c>ohc</c>); the stock is a count
/// (<c>rc</c>) until the call phase (<c>nc</c>), and the other seats' hands show only then (<c>psc</c>). A viewer not dealt has no
/// <c>hc</c>. GW = GameWriter7992.ts.
/// </summary>
internal static class ChanView
{
    public static string Eui(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The viewer's whole state at the scene (GW:1526-1675): what every frame of the table carries, one-shot fields aside.</summary>
    public static JsonObject Player(ChanScene scene, ChanViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(viewer);
        var read = scene.Read;
        var tableId = ChanWire.TableId(read.Table.Id);
        var json = new JsonObject
        {
            ["tId"] = tableId,
            ["cs"] = ChanWire.Phase(scene.Phase.Phase, scene.Phase.Starts, scene.Phase.Ends),
            ["pi"] = Line(scene, viewer.PlayerId, own: true, viewer.Name),
            ["ram"] = MaxWin(scene),
            ["ac"] = Actions(scene, viewer.PlayerId),
        };

        var shown = scene.Shown;
        if (shown is null || scene.Round is not { } round)
        {
            Waiting(json, scene, viewer.PlayerId);
            return json;
        }

        json["gn"] = ChanWire.GameNumber(shown.Gn);
        var phase = scene.Phase.Phase;
        var place = shown.PlaceOf(viewer.PlayerId);
        if (phase == ChanTimeline.DealerDraw)
        {
            json["pbc"] = Eui(shown.PlayerIds[round.Setup.Drawer]);
        }

        if (round.StockGroup is { } stockGroup && phase is ChanTimeline.DealerDraw or ChanTimeline.Deal)
        {
            json["ni"] = stockGroup;
        }

        if (round.Flipped is { } flipped && phase is ChanTimeline.DealerDraw or ChanTimeline.Deal)
        {
            json["bc"] = DealerDrawn(shown, round, flipped);
        }

        if (phase < ChanTimeline.Deal || round.Dealer < 0)
        {
            return json;
        }

        json["rc"] = round.Stock.Length;
        if (place >= 0)
        {
            json["hc"] = Hand(round, place);
        }

        json["ohc"] = phase == ChanTimeline.Deal ? DealtCounts(shown, round) : Others(shown, round);
        if (phase == ChanTimeline.Deal)
        {
            return json;
        }

        if (Active(shown, round, scene) is { } active)
        {
            json["ap"] = active;
        }

        if (Flagged(shown, round) is { Length: > 0 } flagged)
        {
            json["psp"] = flagged;
        }

        if (place >= 0 && round.Seats[place].Faults is { IsEmpty: false } faults)
        {
            json["ecc"] = string.Join(',', faults.Distinct().Select(Code));
        }

        if (Declared(shown, round) is { Length: > 0 } declared)
        {
            json["ups"] = declared;
        }

        if (phase == ChanTimeline.Call)
        {
            // The call phase opens every card: the stock and the hands of the seats that did not win (GW:1117-1162; SRS:84-98).
            json["nc"] = string.Join(';', round.Stock.Select(card => card.Id));
            json["psc"] = string.Join(',', Enumerable.Range(0, round.SeatCount).Where(seat => seat != round.Winner)
                .Select(seat => $"{Eui(shown.PlayerIds[seat])}|{string.Join(';', round.Seats[seat].Hand.Select(card => card.Id))}"));
        }

        if (phase >= ChanTimeline.Call && round.Winner is { } winner)
        {
            json["xc"] = WinnerCards(shown, round, winner);
            json["ch"] = Highlight(round);
        }

        if (phase >= ChanTimeline.Verify && round.Stage == Stage.Ended)
        {
            Results(json, shown, round, place);
        }

        return json;
    }

    /// <summary>
    /// The table as <c>jtr</c> and <c>mst</c> carry it (GW:280-381; GS:263-282): its stake, code (a private one), rule, size, <c>ti</c>, id,
    /// maximum win, đền làng, its players (<c>ps</c>) and its phase.
    /// </summary>
    public static JsonObject Table(ChanScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var read = scene.Read;
        var table = read.Table;
        var id = ChanWire.TableId(table.Id);
        var json = new JsonObject
        {
            ["bam"] = table.Stake,
            ["tp"] = (int)table.Rule,
            ["mp"] = (int)table.Capacity,
            ["ti"] = Info(scene),
            ["tableId"] = id,
            ["tId"] = id,
            ["ram"] = MaxWin(scene),
            ["dtp"] = (int)table.DenLang,
            ["ps"] = Players(scene),
            ["cs"] = ChanWire.Phase(scene.Phase.Phase, scene.Phase.Starts, scene.Phase.Ends),
        };
        if (table.Kind == ChanTableRow.Private && table.Code is { } code)
        {
            json["cd"] = code;
        }

        return json;
    }

    /// <summary>
    /// <c>ti</c>: "stake/100:rule:capacity:players:ready:hall type" (GS:263-282, 643-670) — the code box and the table's hall name read it.
    /// </summary>
    public static string Info(ChanScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var read = scene.Read;
        var table = read.Table;
        var ready = read.Seats.Count(seat => IsReady(scene, seat.PlayerId));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{table.Stake / 100}:{(int)table.Rule}:{table.Capacity}:{read.Seats.Count}:{ready}:{table.HallType}");
    }

    /// <summary><c>ps</c>: every seated player's line, by seat (GW:178-187, 218-227).</summary>
    public static string Players(ChanScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return string.Join(',', scene.Read.Seats.OrderBy(seat => seat.SeatNo).Select(seat => Line(scene, seat.PlayerId, own: false, seat.Name)));
    }

    /// <summary>
    /// What only a join or a resume carries (GW:1208-1269): the drawn cards lying in the spots (<c>ncs</c> the viewer's, <c>oncs</c> the
    /// others'), the card last laid (<c>lc</c>) and its clock (<c>ct</c>).
    /// </summary>
    public static void AddResume(JsonObject player, ChanScene scene, ChanViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(viewer);
        if (scene.Shown is not { } shown || scene.Round is not { Dealer: >= 0 } round || scene.Phase.Phase < ChanTimeline.Playing)
        {
            return;
        }

        var place = shown.PlaceOf(viewer.PlayerId);
        if (place >= 0)
        {
            player["ncs"] = string.Join(';', DrawnInSpot(round, place).Select(card => card.Id));
        }

        player["oncs"] = string.Join(',', Enumerable.Range(0, round.SeatCount).Where(seat => seat != place)
            .Select(seat => $"{Eui(shown.PlayerIds[seat])}|{string.Join(';', DrawnInSpot(round, seat).Select(card => card.Id))}"));
        if (Lying(round) is { } lying)
        {
            player["lc"] = lying.Id;
            if (round.NextDeadline is { } deadline)
            {
                player["ct"] = string.Create(CultureInfo.InvariantCulture, $"{lying.Id}:{scene.AtMs}:{deadline}");
            }
        }
    }

    /// <summary>The card the round is about: the one exposed (drawn, discarded, returned) or the one offered to the seat whose turn it is.</summary>
    public static Card? Lying(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Exposure?.Card ?? round.Offered;
    }

    /// <summary>Whether a player shows as ready: dealt, while a round shows; the owner or a seat that said so, while the table waits.</summary>
    public static bool IsReady(ChanScene scene, long playerId)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.Shown is { } shown)
        {
            return shown.PlaceOf(playerId) >= 0;
        }

        var read = scene.Read;
        return read.Owner?.PlayerId == playerId || read.Seats.Any(seat => seat.PlayerId == playerId && seat.Ready);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Lines and the waiting table
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A player's line: "eui:name:avatar:money/100:[env:]seat:owner:ready:waiting" (GW:178-187) — the env only in the player's own
    /// <c>pi</c>; "waiting" (ngồi xem) for a seat not dealt in the round shown.
    /// </summary>
    private static string Line(ChanScene scene, long playerId, bool own, string name)
    {
        var read = scene.Read;
        var seatNo = read.Seats.FirstOrDefault(seat => seat.PlayerId == playerId)?.SeatNo
                     ?? (scene.Shown is { } shown && shown.PlaceOf(playerId) is >= 0 and var place ? shown.SeatNos[place] : (short)0);
        var money = ChanWire.Hundredths(scene.Wallets.TryGetValue(playerId, out var wallet) ? wallet : 0);
        var owner = read.Owner?.PlayerId == playerId ? 1 : 0;
        var ready = IsReady(scene, playerId) ? 1 : 0;
        var waiting = scene.Shown is { } round && round.PlaceOf(playerId) < 0 ? 1 : 0;
        var head = $"{Eui(playerId)}:{ChanWire.Clean(name)}:{ChanWire.Clean(Cc30Rest.AvatarOf(playerId))}:{money}";
        return own
            ? string.Create(CultureInfo.InvariantCulture, $"{head}:{ChanWire.LobbyEnv}:{seatNo}:{owner}:{ready}:{waiting}")
            : string.Create(CultureInfo.InvariantCulture, $"{head}:{seatNo}:{owner}:{ready}:{waiting}");
    }

    /// <summary>A waiting table's own fields: who is ready (<c>rp</c>) and the viewer's countdown (<c>wt</c>) when one runs for it.</summary>
    private static void Waiting(JsonObject json, ChanScene scene, long playerId)
    {
        var read = scene.Read;
        var ready = read.Seats.Where(seat => IsReady(scene, seat.PlayerId)).Select(seat => Eui(seat.PlayerId)).ToList();
        if (ready.Count > 0)
        {
            json["rp"] = string.Join(',', ready);
        }

        if (read.Seats.FirstOrDefault(seat => seat.PlayerId == playerId) is { } seat && ChanTimeline.KickOf(read, seat, scene.AtMs) is { } kick)
        {
            json["wt"] = string.Create(CultureInfo.InvariantCulture, $"{kick.StartsMs}:{kick.EndsMs}");
        }
    }

    /// <summary><c>ac</c> (CFG:257-273): what the viewer may send now, "n,n".</summary>
    private static string Actions(ChanScene scene, long playerId)
    {
        var codes = new List<int>();
        var shown = scene.Shown;
        var round = scene.Round;
        var place = shown?.PlaceOf(playerId) ?? -1;
        if (round is not null && place >= 0)
        {
            var options = round.OptionsOf(place);
            Add(SeatOptions.Discard, ChanWire.ActDiscard);
            Add(SeatOptions.Eat, ChanWire.ActEat);
            Add(SeatOptions.Pass, ChanWire.ActPass);
            Add(SeatOptions.DeclareWin, ChanWire.ActDeclareWin);
            Add(SeatOptions.Claim, ChanWire.ActClaim);
            Add(SeatOptions.Draw, ChanWire.ActDraw);
            Add(SeatOptions.ReturnCard, ChanWire.ActReturn);
            Add(SeatOptions.ChooseDealer, ChanWire.ActDealerDraw);
            Add(SeatOptions.SkipClaim, ChanWire.ActSkipClaim);
            Add(SeatOptions.ClaimWin, ChanWire.ActClaimWin);
            Add(SeatOptions.SkipClaimWin, ChanWire.ActSkipClaimWin);
            Add(SeatOptions.SkipWin, ChanWire.ActSkipWin);

            void Add(SeatOptions option, int code)
            {
                if (options.HasFlag(option))
                {
                    codes.Add(code);
                }
            }
        }

        // Leaving: whenever the viewer is not dealt in a round whose play goes on (the store's own rule).
        if (shown is null || place < 0 || round?.Stage == Stage.Ended)
        {
            codes.Add(ChanWire.ActLeave);
        }

        if (shown is null && scene.Read.Seats.FirstOrDefault(seat => seat.PlayerId == playerId) is { } seat)
        {
            var owner = scene.Read.Owner?.PlayerId == playerId;
            if (!owner && !seat.Ready)
            {
                codes.Add(ChanWire.ActReady);
            }

            if (owner && ChanRoundStore.CanStart(scene.Read.Seats, scene.Read.Round, playerId, scene.AtMs))
            {
                codes.Add(ChanWire.ActHostStart);
            }
        }

        return string.Join(',', codes.Select(code => code.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>ram</c>, "Bàn chơi thắng tối đa": what one seat can win from each other at most — the round's cap C while a round shows, the cap the
    /// seated wallets would make while the table waits.
    /// </summary>
    private static long MaxWin(ChanScene scene)
    {
        if (scene.Shown is { } shown)
        {
            return shown.Cap;
        }

        var table = scene.Read.Table;
        var wallets = scene.Read.Seats.Select(seat => scene.Wallets.TryGetValue(seat.PlayerId, out var wallet) ? wallet : 0).ToList();
        return wallets.Count == 0 ? table.EntryMost * table.Stake : Settlement.Cap(wallets, table.Stake, table.EntryLeast, table.EntryMost);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Cards
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>bc</c>: "drawer:flip group:flipped card:eui|group,…" (GW:1359-1406) — who drew, which group turned, which seat got which group.</summary>
    private static string DealerDrawn(ChanRoundRead shown, Round round, Card flipped)
    {
        var flipGroup = round.GroupOfSeat[round.Dealer];
        var groups = string.Join(',', Enumerable.Range(0, round.SeatCount).Select(seat => $"{Eui(shown.PlayerIds[seat])}|{round.GroupOfSeat[seat]}"));
        return string.Create(CultureInfo.InvariantCulture, $"{Eui(shown.PlayerIds[round.Setup.Drawer])}:{flipGroup}:{flipped.Id}:{groups}");
    }

    /// <summary>🔴 <c>hc</c>: the viewer's own hand "card;card", its laid groups "a:b;a:b:c:d", its spot "t;t" (GW:1327-1341).</summary>
    private static string Hand(Round round, int seat)
    {
        var state = round.Seats[seat];
        return $"{string.Join(';', state.Hand.Select(card => card.Id))}|{Laid(state)}|{string.Join(';', Spot(round, seat).Select(card => card.Id))}";
    }

    /// <summary><c>ohc</c> at the deal: "eui:count,…" (GW:849-871).</summary>
    private static string DealtCounts(ChanRoundRead shown, Round round) =>
        string.Join(',', Enumerable.Range(0, round.SeatCount).Select(seat =>
            string.Create(CultureInfo.InvariantCulture, $"{Eui(shown.PlayerIds[seat])}:{round.Seats[seat].Hand.Length}")));

    /// <summary>🔴 <c>ohc</c> after the deal: "eui|count|laid|spot,…" (GW:1227-1238) — a hand is only its count.</summary>
    private static string Others(ChanRoundRead shown, Round round) =>
        string.Join(',', Enumerable.Range(0, round.SeatCount).Select(seat =>
        {
            var state = round.Seats[seat];
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{Eui(shown.PlayerIds[seat])}|{state.Hand.Length}|{Laid(state)}|{string.Join(';', Spot(round, seat).Select(card => card.Id))}");
        }));

    /// <summary>Laid groups: an eaten pair "own:taken", a claimed four "a:b:c:taken".</summary>
    private static string Laid(SeatState state) =>
        string.Join(';', state.Laid.Select(set => string.Join(':', set.HandCards.Select(card => card.Id).Append(set.Taken.Id))));

    /// <summary>
    /// A seat's spot as the client lays it: the cards it discarded, passed, or had returned — and the card it just drew while that card is
    /// still in question (the client lays a drawn card in the drawer's spot at once, CardManager7992.ts _drawCard).
    /// </summary>
    public static IEnumerable<Card> Spot(Round round, int seat)
    {
        ArgumentNullException.ThrowIfNull(round);
        var spot = round.Seats[seat].Spot.AsEnumerable();
        return DrawnLying(round) is { } drawn && drawn.Seat == seat ? spot.Append(drawn.Card) : spot;
    }

    /// <summary>The drawn cards in a seat's spot (the client greys them, PlayingState7992.ts _renderAllCards): passed ones and one in question.</summary>
    private static IEnumerable<Card> DrawnInSpot(Round round, int seat)
    {
        var passed = round.Seats[seat].Passed.Where(card => round.Seats[seat].Spot.Contains(card));
        return DrawnLying(round) is { } drawn && drawn.Seat == seat ? passed.Append(drawn.Card) : passed;
    }

    /// <summary>The card drawn from the stock and still in question — not eaten, not claimed, not yet passed into the spot.</summary>
    private static (Card Card, int Seat)? DrawnLying(Round round) =>
        round.Exposure is { Kind: ExposureKind.Drawn } exposure
        && !round.Seats.Any(state => state.Laid.Any(set => set.Taken == exposure.Card) || state.Spot.Contains(exposure.Card))
            ? (exposure.Card, exposure.SpotSeat)
            : null;

    /// <summary><c>ap</c>: "eui:start:end" of the seat whose turn it is (GW:667-685) — or of the winner while he calls.</summary>
    private static string? Active(ChanRoundRead shown, Round round, ChanScene scene)
    {
        var seat = round.Stage switch
        {
            Stage.Opening or Stage.Discard or Stage.Turn or Stage.Drawn or Stage.Return or Stage.Calling => round.Actor,
            _ => -1,
        };
        if (seat < 0 || round.Awaited.FirstOrDefault(entry => entry.Seat == seat) is not { } awaited)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Eui(shown.PlayerIds[seat])}:{scene.AtMs}:{awaited.Deadline}");
    }

    /// <summary><c>psp</c>: the flagged seats (bị báo, GW:789-799).</summary>
    private static string Flagged(ChanRoundRead shown, Round round) =>
        string.Join(',', Enumerable.Range(0, round.SeatCount).Where(seat => round.Seats[seat].Flagged).Select(seat => Eui(shown.PlayerIds[seat])));

    /// <summary>
    /// <c>ups</c>: "eui:card:by claim,…" — the seats that declared a win on the card, the winner last (GW:1017-1041; SRS:43-83). A win as
    /// dealt (Thiên Ù) names the dealer's last card.
    /// </summary>
    private static string Declared(ChanRoundRead shown, Round round)
    {
        var card = round.Exposure?.Card.Id ?? (round.Winner is { } dealer ? round.Seats[dealer].Hand[^1].Id : -1);
        var declared = round.Declarations.Where(declared => declared.Seat != round.Winner).ToList();
        var lines = declared.Select(declared => $"{Eui(shown.PlayerIds[declared.Seat])}:{card}:{(declared.ByClaim ? 1 : 0)}").ToList();
        if (round.Winner is { } winner)
        {
            var byClaim = round.Win?.Way == WinWay.ClaimWin;
            lines.Add($"{Eui(shown.PlayerIds[winner])}:{card}:{(byClaim ? 1 : 0)}");
        }

        return string.Join(',', lines);
    }

    /// <summary>
    /// <c>xc</c>: "winner|same;same|rank;rank|loose;loose" (GW:1095-1116) — the winner's cards in pairs: its laid groups as laid, its hand
    /// and the winning card as the reading pairs them.
    /// </summary>
    internal static string WinnerCards(ChanRoundRead shown, Round round, int winner)
    {
        var state = round.Seats[winner];
        var same = new List<string>();
        var rank = new List<string>();
        foreach (var set in state.Laid)
        {
            if (set.Kind == LaidKind.Claimed)
            {
                var four = set.Cards.ToList();
                same.Add($"{four[0].Id}:{four[1].Id}");
                same.Add($"{four[2].Id}:{four[3].Id}");
            }
            else
            {
                (set.HandCards[0].Face == set.Taken.Face ? same : rank).Add($"{set.HandCards[0].Id}:{set.Taken.Id}");
            }
        }

        var loose = state.Hand.ToList();
        if (round.Exposure?.Card is { } winning && round.Win?.WinningCard is not null && !loose.Contains(winning))
        {
            loose.Add(winning);
        }

        var left = new List<Card>(loose);
        if (HandShape.Arrangements(loose.Select(card => card.Face)) is { Count: > 0 } arrangements)
        {
            foreach (var pair in arrangements.OrderByDescending(arrangement => arrangement.SamePairs).First().Pairs)
            {
                var first = left.First(card => card.Face == pair.First);
                left.Remove(first);
                var second = left.First(card => card.Face == pair.Second);
                left.Remove(second);
                (pair.IsSamePair ? same : rank).Add($"{first.Id}:{second.Id}");
            }
        }

        return $"{Eui(shown.PlayerIds[winner])}|{string.Join(';', same)}|{string.Join(';', rank)}|{string.Join(';', left.Select(card => card.Id))}";
    }

    /// <summary><c>ch</c>: "same|loose" — the winning card, lit where it paired (GW:1095-1116).</summary>
    internal static string Highlight(Round round)
    {
        if (round.Exposure?.Card is not { } winning || round.Winner is not { } winner)
        {
            return "|";
        }

        var same = round.Seats[winner].Hand.Any(card => card.Face == winning.Face) || round.Seats[winner].Laid.Any(set => set.Taken == winning && set.HandCards[0].Face == winning.Face);
        return same ? $"{winning.Id}|" : $"|{winning.Id}";
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Results
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The result phases' fields (GW:1095-1206, 1408-1524): the calls judged (<c>xt</c>, <c>xr</c>), the viewer's money (<c>wam</c>) and
    /// the others' (<c>pwa</c>), the stake (<c>bam</c>), the result (<c>sr</c>), who covered the table (<c>pspb</c>). Always an <c>xc</c>
    /// — empty for a draw: the board reads it whatever happened (GW:1427-1488).
    /// </summary>
    /// <summary>The results of an ended round; its money (<c>wam</c>, <c>pwa</c>, <c>pspb</c>) only once its settlement committed (rule 19).</summary>
    private static void Results(JsonObject json, ChanRoundRead shown, Round round, int place)
    {
        var settled = shown.Status == ChanRoundRead.Settled;
        var result = Settlement.Settle(round, shown.Terms, shown.Cap, shown.Holds);
        var verdict = round.Verdict;
        var winner = round.Winner;
        if (winner is null)
        {
            json["xc"] = string.Empty;
        }

        var valid = verdict is null ? string.Empty : string.Join(':', verdict.Valid.Select(pattern => (int)pattern));
        var invalid = verdict is null ? string.Empty : string.Join(':', verdict.Invalid.Select(pattern => (int)pattern));
        var called = verdict?.Called.Points ?? 0;
        var most = shown.Terms.MostPoints;
        var least = shown.Terms.Rule is WinRule.FourSeven or WinRule.FourEleven ? Settlement.LeastWinPoints : 0;
        var paid = Math.Min(result.WinPoints, most);
        var over = Math.Max(0, result.WinPoints - most);
        json["xt"] = string.Create(
            CultureInfo.InvariantCulture,
            $"{valid}|{invalid}|{called}|{result.WinPoints}|{paid}|{over}|{(result.Covering.IsEmpty ? 0 : paid)}|{least}|{result.PenaltyPoints}");
        if (verdict is not null)
        {
            json["xr"] = string.Join(':', verdict.Called.Ids);
        }

        if (place >= 0 && settled)
        {
            json["wam"] = result.Net[place];
        }

        if (settled)
        {
            json["pwa"] = string.Join(',', Enumerable.Range(0, round.SeatCount).Where(seat => seat != place)
                .Select(seat => string.Create(CultureInfo.InvariantCulture, $"{Eui(shown.PlayerIds[seat])}:{result.Net[seat]}")));
        }

        json["bam"] = shown.Terms.Stake;
        var hanging = winner is { } at && round.Seats[at].Hanging ? 1 : 0;
        var faulty = winner is { } who && round.Seats[who].Faults.Any() ? Eui(shown.PlayerIds[who]) : string.Empty;
        json["sr"] = string.Create(CultureInfo.InvariantCulture, $"{(winner is null ? 0 : 1)}|{faulty}||{hanging}");
        if (!result.Covering.IsEmpty && settled)
        {
            json["pspb"] = string.Join(',', result.Covering.Select(seat => Eui(shown.PlayerIds[seat])));
        }
    }

    /// <summary>A fault's code as the client lists it (CFG:372-391): its four digits.</summary>
    public static string Code(Fault fault) => ((int)fault).ToString("D4", CultureInfo.InvariantCulture);
}
