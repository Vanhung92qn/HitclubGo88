using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings as a game reads them (<see cref="IBotKnobs"/>), fixed for a test: <see cref="Now"/> gives <c>now</c>'s, and
/// <see cref="OnDay"/> the day's — the settings as they stood when a business day began, what a virtual top goes by.
/// </summary>
internal sealed class FixedKnobs(BotGameSettings now, BotGameSettings? onDay = null) : IBotKnobs
{
    /// <summary>The days a top asked the settings of, in order.</summary>
    public List<DateOnly> DaysAsked { get; } = [];

    public BotGameSettings? Now(short gameId) => gameId == now.GameId ? now : null;

    public BotGameSettings? OnDay(short gameId, DateOnly day, BusinessCalendar calendar)
    {
        DaysAsked.Add(day);
        var settings = onDay ?? now;
        return gameId == settings.GameId ? settings : null;
    }
}

/// <summary>A room's tails in memory (<see cref="IChatTailStore"/>), merged as the database merges them.</summary>
internal sealed class KeptTails : IChatTailStore
{
    private readonly Dictionary<(short GameId, string Room), IReadOnlyList<ChatTailLine>> _rooms = [];

    public IReadOnlyList<ChatTailLine> Of(short gameId, string room) => _rooms.GetValueOrDefault((gameId, room)) ?? [];

    public void Put(short gameId, string room, params ChatTailLine[] lines) => _rooms[(gameId, room)] = lines;

    public Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken) =>
        Task.FromResult(Of(gameId, room));

    public Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken)
    {
        _rooms[(gameId, room)] = ChatTailStore.Merge(Of(gameId, room), lines, keep);
        return Task.CompletedTask;
    }

    /// <summary>The host's tails on this store, on <paramref name="time"/>: kept, as in production.</summary>
    public BotChatTails Tails(TimeProvider time, string host = "host") => new(this, time, NullLogger<BotChatTails>.Instance, host);
}

/// <summary>Bot settings for the tests: a game's row as the seed (V441) gives the cc30 tables, changed where a test says.</summary>
internal static class BotKnobs
{
    /// <summary>The cc30 tables' row of the seed: 92 % bet (Xèng 90 %), a peak of 1,000, 1,200 lines an hour, 20 ‰ icons, 40 lines, the top 300 M–1 B.</summary>
    public static BotGameSettings Cc30(short gameId) => new(
        gameId,
        Visible: true,
        Seats: new CrowdPlace(13, 5.5),
        Guests: new CrowdPlace(90, 5),
        Day: CrowdDay.Shared,
        Racers: 20,
        BetPercent: (short)(gameId == 404 ? 90 : 92),
        AudiencePeak: 1_000,
        ChatOn: true,
        ChatPerHour: 1_200,
        IconPermille: 20,
        TalkUnwatched: true,
        HistoryLines: 40,
        TopOn: true,
        LeaderLeast: 300_000_000,
        LeaderMost: 1_000_000_000);

    /// <summary>A day as full at every hour: what a game's own day can be, away from the shared one.</summary>
    public static IReadOnlyList<short> FullAllDay { get; } = [.. Enumerable.Repeat((short)CrowdDay.Full, CrowdDay.Hours)];
}
