using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Platform.Infrastructure.Games.Live.Relay;

/// <summary>
/// The relay's v1 contract (docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.3): what the source hands a receiving server of the four tables it
/// relays — the rows changed since the receiver's cursor (or, at a full read, the newest), the next cursor, the source database's clock
/// and identity. The field names are the columns', declared explicitly (CLAUDE.md §2: never a naming policy). A field is only ever
/// ADDED to v1, never given another meaning. Each row carries <c>written_xid</c>, the source transaction that wrote it last: the receiver
/// keeps it a row and applies a row only when it is newer (§2.2) — a row handed again never takes a row back. <c>waited_ms</c> (added in step 4):
/// how long the source's endpoint waited, from the call's arrival to the read it answers with — what the receiver takes off the round trip
/// to tell the two clocks apart (§11).
/// </summary>
public sealed record LiveRelayChanges(
    [property: JsonPropertyName("after")] string? After,
    [property: JsonPropertyName("next")] string Next,
    [property: JsonPropertyName("source_time")] DateTimeOffset SourceTime,
    [property: JsonPropertyName("system_identifier")] string SystemIdentifier,
    [property: JsonPropertyName("full")] bool Full,
    [property: JsonPropertyName("live_round")] IReadOnlyList<LiveRelayRound> Rounds,
    [property: JsonPropertyName("live_video_token")] IReadOnlyList<LiveRelayVideoToken> VideoTokens,
    [property: JsonPropertyName("volta_match")] IReadOnlyList<LiveRelayVoltaMatch> VoltaMatches,
    [property: JsonPropertyName("volta_feed")] IReadOnlyList<LiveRelayVoltaFeed> VoltaFeeds,
    [property: JsonPropertyName("waited_ms")] long WaitedMs = 0)
{
    /// <summary>The rows in the four lists.</summary>
    [JsonIgnore]
    public int Count => Rounds.Count + VideoTokens.Count + VoltaMatches.Count + VoltaFeeds.Count;
}

/// <summary>A <c>game.live_round</c> row as the relay hands it: every column but <c>updated_at</c> (§8.3).</summary>
public sealed record LiveRelayRound(
    [property: JsonPropertyName("written_xid")] ulong? WrittenXid,
    [property: JsonPropertyName("game_id")] int GameId,
    [property: JsonPropertyName("session_id")] long SessionId,
    [property: JsonPropertyName("phase")] short Phase,
    [property: JsonPropertyName("bet_open_at")] DateTimeOffset? BetOpenAt,
    [property: JsonPropertyName("bet_close_at")] DateTimeOffset? BetCloseAt,
    [property: JsonPropertyName("time_bet")] int? TimeBet,
    [property: JsonPropertyName("first_seen_at")] DateTimeOffset FirstSeenAt,
    [property: JsonPropertyName("dealer_name")] string? DealerName,
    [property: JsonPropertyName("round_key")] string? RoundKey,
    [property: JsonPropertyName("is_jackpot")] bool IsJackpot,
    [property: JsonPropertyName("jackpot_amount")] long? JackpotAmount,
    [property: JsonPropertyName("jackpot_amount_at_result")] long? JackpotAmountAtResult,
    [property: JsonPropertyName("jackpot_accumulation")] long? JackpotAccumulation,
    [property: JsonPropertyName("jackpot_amount_minor")] long? JackpotAmountMinor,
    [property: JsonPropertyName("jackpot_raw")] string? JackpotRaw,
    [property: JsonPropertyName("locked_at")] DateTimeOffset? LockedAt,
    [property: JsonPropertyName("lightning")] string? Lightning,
    [property: JsonPropertyName("result_raw")] string? ResultRaw,
    [property: JsonPropertyName("result")] string? Result,
    [property: JsonPropertyName("bet_type_result")] string? BetTypeResult,
    [property: JsonPropertyName("result_at")] DateTimeOffset? ResultAt,
    [property: JsonPropertyName("result_recorded_at")] DateTimeOffset? ResultRecordedAt);

/// <summary>A <c>game.live_video_token</c> row as the relay hands it: every column but <c>updated_at</c>.</summary>
public sealed record LiveRelayVideoToken(
    [property: JsonPropertyName("written_xid")] ulong? WrittenXid,
    [property: JsonPropertyName("game_id")] int GameId,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("stream_name")] string StreamName,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("obtained_at")] DateTimeOffset ObtainedAt,
    [property: JsonPropertyName("renew_at")] DateTimeOffset RenewAt,
    [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt,
    [property: JsonPropertyName("player_page")] string PlayerPage,
    [property: JsonPropertyName("player_page_nosound")] string? PlayerPageNoSound);

/// <summary>A <c>game.volta_match</c> row as the relay hands it: every column but <c>first_seen_at</c> and <c>updated_at</c> (the receiver's own).</summary>
public sealed record LiveRelayVoltaMatch(
    [property: JsonPropertyName("written_xid")] ulong? WrittenXid,
    [property: JsonPropertyName("game_id")] short GameId,
    [property: JsonPropertyName("event_id")] long EventId,
    [property: JsonPropertyName("home")] string Home,
    [property: JsonPropertyName("away")] string Away,
    [property: JsonPropertyName("home_logo")] string? HomeLogo,
    [property: JsonPropertyName("away_logo")] string? AwayLogo,
    [property: JsonPropertyName("starts_at")] DateTimeOffset StartsAt,
    [property: JsonPropertyName("finishes_at")] DateTimeOffset? FinishesAt,
    [property: JsonPropertyName("video_link")] string? VideoLink,
    [property: JsonPropertyName("hash")] string? Hash,
    [property: JsonPropertyName("result_code")] string? ResultCode,
    [property: JsonPropertyName("head_to_head")] string? HeadToHead);

/// <summary>A <c>game.volta_feed</c> row as the relay hands it: every column.</summary>
public sealed record LiveRelayVoltaFeed(
    [property: JsonPropertyName("written_xid")] ulong? WrittenXid,
    [property: JsonPropertyName("game_id")] short GameId,
    [property: JsonPropertyName("video_base")] string? VideoBase,
    [property: JsonPropertyName("last_frame_at")] DateTimeOffset LastFrameAt,
    [property: JsonPropertyName("jackpot_amount")] long? JackpotAmount,
    [property: JsonPropertyName("jackpot_slots")] string? JackpotSlots,
    [property: JsonPropertyName("jackpot_won")] bool JackpotWon,
    [property: JsonPropertyName("jackpot_seen_at")] DateTimeOffset? JackpotSeenAt);

/// <summary>
/// Where a receiver is in the source's history: the source cluster's <c>system_identifier</c> and the snapshot the receiver last read
/// with (<c>pg_snapshot</c> text, <c>xmin:xmax:xip,…</c>). On the wire <c>&lt;system identifier&gt;/&lt;snapshot&gt;</c>. A row is new to
/// the receiver when its writer was not visible in that snapshot: each committed write is handed exactly once, whatever order the
/// writers' numbers and their commits came in, and however long another transaction holds the cluster's xmin back.
/// </summary>
public sealed partial record LiveRelayCursor(string SystemIdentifier, string Snapshot)
{
    /// <summary>The longest cursor read: a snapshot names every transaction in progress, a few hundred at most here.</summary>
    public const int MostLength = 16384;

    /// <summary>The snapshot's xmin: every writer below it is visible in it, or never committed.</summary>
    public ulong Xmin => ulong.Parse(Snapshot.AsSpan(0, Snapshot.IndexOf(':', StringComparison.Ordinal)), NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>The snapshot's xmax: no writer at or above it was visible in it.</summary>
    public ulong Xmax
    {
        get
        {
            var first = Snapshot.IndexOf(':', StringComparison.Ordinal) + 1;
            var second = Snapshot.IndexOf(':', first);
            return ulong.Parse(Snapshot.AsSpan(first, second - first), NumberStyles.None, CultureInfo.InvariantCulture);
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{SystemIdentifier}/{Snapshot}";

    /// <summary>A cursor read from its wire form, or null for anything else (never a cursor guessed from a part).</summary>
    public static LiveRelayCursor? TryRead(string? text)
    {
        if (text is null || text.Length > MostLength || Form().Match(text) is not { Success: true } match)
        {
            return null;
        }

        return new LiveRelayCursor(match.Groups["system"].Value, match.Groups["snapshot"].Value);
    }

    [GeneratedRegex(@"^(?<system>[0-9]{1,20})/(?<snapshot>[0-9]{1,20}:[0-9]{1,20}:([0-9]{1,20}(,[0-9]{1,20})*)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Form();
}
