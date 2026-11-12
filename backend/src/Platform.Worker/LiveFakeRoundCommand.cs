using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll live-fake-round &lt;gid&gt; --result &lt;raw&gt; [--bet-seconds N] [--reveal-after M]</c>: one fake Dealer
/// round of a live game written into the mirror (<see cref="LiveFakeFeed"/>, docs/THIET-KE-LIVE.md §6.5) — opened now, taking bets for
/// N seconds (30 by default), its result <c>raw</c> M seconds after its close (5 by default) — for a client or a host to play on where
/// no feed runs. Refused unless <c>Live:Fake:Allowed</c> is set and <c>Live:Enabled</c> is not: no compose file sets the first, and the
/// production worker runs the feeds. Prints one JSON line on stdout and exits 0 once the round is revealed, 3 when refused, 4 for
/// arguments it refuses or a database it cannot reach.
/// </summary>
internal static class LiveFakeRoundCommand
{
    public const string Name = "live-fake-round";

    private const int Done = 0;
    private const int Refused = 3;
    private const int CouldNotRun = 4;

    public static async Task<int> RunAsync(string[] args)
    {
        if (Parse(args[1..]) is not { } asked)
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <gid> --result <raw> [--bet-seconds 1-600] [--reveal-after 0-600]");
            return CouldNotRun;
        }

        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        if (LiveFakeFeed.Refusal(configuration) is { } refusal)
        {
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(new { command = Name, game = asked.Game, refused = refusal }));
            return Refused;
        }

        try
        {
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(asked.Bet + asked.RevealAfter + TimeSpan.FromSeconds(30));
            var feed = new LiveFakeFeed(new LiveRoundStore(services.GetRequiredService<NpgsqlDataSource>()), TimeProvider.System);
            var round = await feed.PlayAsync(asked.Game, asked.Result, asked.Bet, asked.RevealAfter, timeout.Token);
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(new
            {
                command = Name,
                game = round.GameId,
                session = round.SessionId,
                result = asked.Result,
                openedAt = round.OpenedAt,
                revealedAt = round.RevealedAt,
                outcome = round.Outcome.Result.ToString(),
            }));
            return Done;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NpgsqlException or OperationCanceledException or ArgumentException)
        {
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return CouldNotRun;
        }
    }

    private sealed record Asked(int Game, string Result, TimeSpan Bet, TimeSpan RevealAfter);

    private static Asked? Parse(string[] args)
    {
        if (args.Length < 1 || !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out var game) || !LiveFakeFeed.Games.Contains(game))
        {
            return null;
        }

        string? result = null;
        var bet = 30;
        var revealAfter = 5;
        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--result" when !string.IsNullOrWhiteSpace(args[i + 1]) && args[i + 1].Length <= 512:
                    result = args[i + 1];
                    break;
                case "--bet-seconds" when int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 600:
                    bet = seconds;
                    break;
                case "--reveal-after" when int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 600:
                    revealAfter = seconds;
                    break;
                default:
                    return null;
            }
        }

        return result is null ? null : new Asked(game, result, TimeSpan.FromSeconds(bet), TimeSpan.FromSeconds(revealAfter));
    }
}
