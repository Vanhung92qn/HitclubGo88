using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.LoadGen;

/// <summary>
/// Entry point. A named class, not top-level statements: the game host tests reference this assembly next to the game
/// host's own Program.
/// </summary>
internal static class LoadGenerator
{
    private const string Usage = """
        usage:
          seed --players N --out FILE [--concurrency C]
              Signs up N players through the identity service in process (configuration from the environment, as in
              every host: ConnectionStrings__Platform, Identity__SignupGrant) and writes their socket credentials.
          run --credentials FILE --origin https://HOST --steps P1,P2,... --ramp-per-second R --step-hold DURATION
              [--final-hold DURATION] [--ca FILE] [--codec msgpack|json] [--minigame true|false] [--ping-interval DURATION]
              [--reconnect true|false] [--taixiu-bets-per-second R] [--taixiu-bettor-every N] [--taixiu-window DURATION]
              [--taixiu-bunch-last DURATION] [--taixiu-refresh-money true|false] [--taixiu-chat-per-second R]
              [--tienlen-players N] [--tienlen-four-every N] [--tienlen-think DURATION-DURATION] [--tienlen-seats-per-second R]
              --report FILE
              Ramps to each step's player count (two sockets each), holds it once they are all in, and writes a report.
              Exit 1 when any socket failed to open, failed to log in, missed a pong or was closed by the server. With
              --reconnect true a socket that ends is reconnected as the web client does (patch 5.1): counted by the code
              it ended with, a failure only when an attempt fails or it is not back by the end.
              Every minigame socket watches Tài Xỉu, and — unless --taixiu-refresh-money false — every lobby asks for its
              balance (cmd 310) when the client would: at each 1002, each 1004, 6 s after each 1003 and after each bet
              taken; one unanswered within 5 s is a failure. With --taixiu-bets-per-second, every Nth player (10th by
              default) bets on Tài Xỉu while a round takes bets (the first 45 s after its 1002 by default) — R a second
              over that window on average, evenly, or with --taixiu-bunch-last all of a round's bets in the window's last
              stretch; no socket bets more than once a second, so a run bets less than R while too few bettors are in.
              A failure too: a refusal other than "betting closed", a bet answered after 5 s or unanswered at the
              end, picks skipped for bets still pending in more than 1 % of the picks, a frame that cannot be read.
              With --taixiu-chat-per-second the bettors' sockets write chat lines, each socket one every 3 s at most.
              With --tienlen-players N the first N players sit at Tiến Lên's tables (the game's first stake; every
              --tienlen-four-every-th of them — 5th by default, 0: none — at a table of four, the others at a table of
              two) as the client does: a stake's tile on the lobby, the table server's path, JoinRoom, ready or start,
              and whole rounds, each move legal and made after a think of --tienlen-think (300ms-1500ms); their first
              tiles at most --tienlen-seats-per-second a second (20), as players sit down, not as a ramp logs in. At the run's
              end every round being played is played out, then every seat leaves. A failure too: a move the server
              refused, a table socket that ended unasked, a tile left unanswered.
          probe-taixiu --origin https://HOST (--credentials FILE | --username NAME --password-file FILE) --report FILE
              [--points OFFSET:AMOUNT,...] [--rounds-per-point N] [--ca FILE] [--codec msgpack|json] [--dry-run true|false]
              One player bets on Tài Xỉu to measure how much of a late bet on the heavier side the other side matches — what
              only the pools' leaning against the room can match (docs/THIET-KE-BOT-CHUNG.md §3.2). Each point: AMOUNT coins,
              OFFSET before betting closes by the client's count, on the side the room shows heavier then (Tài on a tie);
              one bet a round, a pass through the points in turn, N passes (3); never more than the balance the lobby was
              told (not sent: "insufficient"). Default points: 15s, 5s and 2s, each with 1000000, 10000000 and 70000000.
              The report: every bet — the totals it saw, its answer and when, its round's refund (1004 gR) and matched
              share (amount - refund) / amount, or that the round was refunded whole — and per point the count, mean, least
              and most matched share, refused, voided, insufficient. The player: a one-line credentials file (seed), or a
              password sign-in (POST /id) with the password read from a file. --dry-run true prints the schedule only.
              Exit 1 when it could not sign in or log in, a socket ended, no round came for 3 minutes, or it was stopped.
        """;

    private static readonly JsonSerializerOptions ReportFormat = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        // docker stop (SIGTERM) and Ctrl+C end the run as its schedule would: sockets closed, report written.
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });

        try
        {
            return args.Length == 0
                ? Fail(Usage)
                : args[0] switch
                {
                    "seed" => await SeedAsync(Arguments.Parse(args[1..]), stop.Token),
                    "run" => await RunAsync(Arguments.Parse(args[1..]), stop.Token),
                    "probe-taixiu" => await ProbeTaiXiuAsync(Arguments.Parse(args[1..]), stop.Token),
                    _ => Fail(Usage),
                };
        }
        catch (ArgumentException ex)
        {
            return Fail(ex.Message + Environment.NewLine + Usage);
        }
    }

    private static async Task<int> SeedAsync(Arguments arguments, CancellationToken cancellationToken)
    {
        var players = arguments.Int("players");
        var output = arguments.Text("out");
        var concurrency = arguments.Int("concurrency", Environment.ProcessorCount);

        var builder = Host.CreateApplicationBuilder();
        builder.AddPlatformDefaults();
        // A line per sign-up drowns the run's own output: warnings and errors only.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddPlatformIdentity(builder.Configuration);
        using var host = builder.Build();

        // The host is never started, so its guard would not run: the database must be this portal's before a player is written.
        try
        {
            await host.Services.GetRequiredService<PortalGuard>().CheckAsync(cancellationToken);
        }
        catch (PortalRefusedException refused)
        {
            await Console.Error.WriteLineAsync($"Refusing the database, so no player was seeded: {refused.Reason}");
            return PortalStamp.RefusedExitCode;
        }

        var seeded = await new Seeder(host.Services.GetRequiredService<IIdentityService>()).SeedAsync(players, concurrency, cancellationToken);
        await PlayerCredentials.WriteAsync(output, seeded, cancellationToken);
        Console.WriteLine($"seeded {seeded.Count} players into {output}");
        return 0;
    }

    private static async Task<int> RunAsync(Arguments arguments, CancellationToken cancellationToken)
    {
        var stepHold = arguments.Duration("step-hold");
        var options = new LoadRunOptions
        {
            Steps = arguments.IntList("steps"),
            RampPerSecond = arguments.Double("ramp-per-second"),
            StepHold = stepHold,
            FinalHold = arguments.Duration("final-hold", stepHold),
            Json = arguments.Text("codec", "msgpack") switch
            {
                "msgpack" => false,
                "json" => true,
                var other => throw new ArgumentException($"--codec: '{other}' is not msgpack or json."),
            },
            MiniGame = arguments.Bool("minigame", true),
            PingInterval = arguments.Duration("ping-interval", TimeSpan.FromSeconds(5)),
            Reconnect = arguments.Bool("reconnect", false),
            TaiXiu = new TaiXiuLoadOptions
            {
                BetsPerSecond = arguments.Has("taixiu-bets-per-second") ? arguments.Double("taixiu-bets-per-second") : 0,
                BettorEvery = arguments.Int("taixiu-bettor-every", 10),
                BettingWindow = arguments.Duration("taixiu-window", TimeSpan.FromSeconds(45)),
                BunchLast = arguments.Duration("taixiu-bunch-last", TimeSpan.Zero),
                RefreshMoney = arguments.Bool("taixiu-refresh-money", true),
                ChatPerSecond = arguments.Has("taixiu-chat-per-second") ? arguments.Double("taixiu-chat-per-second") : 0,
            },
            TienLen = TienLen(arguments),
        };
        var origin = new Uri(arguments.Text("origin"), UriKind.Absolute);
        var reportPath = arguments.Text("report");
        using var root = arguments.Has("ca") ? NetworkConnector.LoadTrustedRoot(arguments.Text("ca")) : null;
        var players = await PlayerCredentials.ReadAsync(arguments.Text("credentials"), cancellationToken);

        var run = new LoadRun(options, NetworkConnector.For(origin, root), TimeProvider.System);
        var report = await run.RunAsync(players, cancellationToken);
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, ReportFormat), CancellationToken.None);

        foreach (var phase in report.Phases)
        {
            var reconnects = options.Reconnect
                ? string.Create(CultureInfo.InvariantCulture,
                    $"reconnected {phase.Reconnect.Count} p95 {phase.Reconnect.P95,7:F2} ms  not back {phase.ReconnectingAtEnd}  balances kept {phase.BalancesKept}  " +
                    $"{string.Join(' ', phase.Recovered.Select(r => $"after:{r.Key}={r.Value}"))}  ")
                : "";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{phase.Name,-14} {(phase.EndedAt - phase.StartedAt)?.TotalSeconds,6:F0}s  sockets {phase.SocketsAtEnd,6}  players {phase.PlayersAtEnd,6}  " +
                $"pong p50 {phase.Pong.P50,7:F2}  p99 {phase.Pong.P99,7:F2}  max {phase.Pong.Max,7:F2} ms ({phase.Pong.Count} pongs)  " +
                $"login p99 {phase.LogIn.P99,7:F2} ms  connect p99 {phase.Connect.P99,7:F2} ms  " +
                $"own gc {phase.GeneratorGc.PauseMs:F0} ms ({phase.GeneratorGc.Gen0}/{phase.GeneratorGc.Gen1}/{phase.GeneratorGc.Gen2})  {reconnects}" +
                $"{string.Join(' ', phase.Events.Select(e => $"{e.Key}={e.Value}"))}"));
            if (options.TienLen.Enabled)
            {
                var t = phase.Tables;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{"",-14} tables joined {t.Joined} rounds {t.Rounds} moves {t.Moves} stood up {t.StoodUp} left {t.Left} alone {t.Alone} starts refused {t.StartsRefused}  " +
                    $"move p50 {t.Move.P50,7:F2} p99 {t.Move.P99,7:F2} max {t.Move.Max,7:F2} ms  finish p99 {t.Finish.P99,7:F2} ms  deal p99 {t.Deal.P99,7:F2} ms  " +
                    $"lobby login p99 {phase.LobbyLogIn.P99,7:F2} ms ({phase.LobbyLogIn.Count}, with a room {phase.LobbyWithRoom})  " +
                    $"{string.Join(' ', t.Missed.Select(m => $"missed:{m.Key}={m.Value}"))}"));
            }

            if (options.TaiXiu.Enabled || phase.TaiXiu.Rounds > 0)
            {
                var t = phase.TaiXiu;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{"",-14} taixiu rounds {t.Rounds}  bets sent {t.Sent} taken {t.Taken} ({t.Staked}) skipped {t.Skipped} (pending {t.SkippedPending}) lost {t.Lost} overdue {t.OverdueAtEnd}  " +
                    $"confirm p50 {t.Confirm.P50,7:F2} p99 {t.Confirm.P99,7:F2} max {t.Confirm.Max,7:F2} ms  " +
                    $"1002 spread p99 {t.NewRoundSpread.P99,7:F2} ms  1003 spread p99 {t.ResultSpread.P99,7:F2} ms  " +
                    $"{string.Join(' ', t.Refused.Select(r => $"refused:{r.Key}={r.Value}"))}"));
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{"",-14} taixiu 310 sent {t.Refresh.Sent} answered {t.Refresh.Answered} unanswered {t.Refresh.Unanswered} p99 {t.Refresh.Latency.P99,7:F2} ms  " +
                    $"snapshots {t.Snapshots} (again {t.Resnapshots})  chat sent {t.Chat.Sent} received {t.Chat.Received} skipped {t.Chat.Skipped} refused {t.Chat.Refused}"));
            }
        }

        var problems = report.Problems();
        var recovered = string.Join(", ", report.Recoveries().Select(r => $"{r.Key}={r.Value}"));
        Console.WriteLine(problems.Count > 0
            ? $"FAIL: {string.Join(", ", problems.Select(p => $"{p.Key}={p.Value}"))}; report {reportPath}"
            : options.Reconnect
                ? $"PASS: no failure or timeout, every socket that ended came back (after: {(recovered.Length > 0 ? recovered : "none")}); report {reportPath}"
                : $"PASS: no failure, timeout or server close; report {reportPath}");
        return problems.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// probe-taixiu (<see cref="TaiXiuProbe"/>): every argument checked before anything opens — a report that cannot be
    /// written is found now, not after half an hour of rounds. Exit 0 when the schedule ran to its end, 1 when the player
    /// could not sign in or log in, a socket ended, no round came, or the run was stopped; 2 for arguments it refuses.
    /// </summary>
    private static async Task<int> ProbeTaiXiuAsync(Arguments arguments, CancellationToken cancellationToken)
    {
        var options = TaiXiuProbeOptions.From(arguments);
        if (arguments.Bool("dry-run", false))
        {
            Console.Write(ScheduleOf(options));
            return 0;
        }

        var origin = Uri.TryCreate(arguments.Text("origin"), UriKind.Absolute, out var parsed) && (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp)
            ? parsed
            : throw new ArgumentException($"--origin: '{arguments.Text("origin")}' is not an http(s) address.");
        var reportPath = arguments.Text("report");
        if (!Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(reportPath))))
        {
            throw new ArgumentException($"--report: the folder of '{reportPath}' does not exist.");
        }

        if (arguments.Has("credentials") == arguments.Has("username"))
        {
            throw new ArgumentException("The player: --credentials FILE, or --username NAME with --password-file FILE.");
        }

        using var root = arguments.Has("ca") ? NetworkConnector.LoadTrustedRoot(ExistingFile(arguments, "ca")) : null;
        ProbePlayer player;
        if (arguments.Has("credentials"))
        {
            player = await ProbePlayerOfAsync(ExistingFile(arguments, "credentials"), cancellationToken);
        }
        else
        {
            var username = arguments.Text("username");
            var password = await PasswordOfAsync(ExistingFile(arguments, "password-file"), cancellationToken);
            using var http = PasswordSignIn.ClientFor(root);
            try
            {
                player = await PasswordSignIn.SignInAsync(http, origin, username, password, cancellationToken);
            }
            catch (SignInFailedException ex)
            {
                Console.WriteLine($"FAIL: the sign-in of {username} failed: {ex.Message}");
                return 1;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Console.WriteLine($"FAIL: stopped during the sign-in of {username}");
                return 1;
            }
        }

        var report = await new TaiXiuProbe(options, NetworkConnector.For(origin, root), TimeProvider.System, Console.Out)
            .RunAsync(player, origin.GetLeftPart(UriPartial.Authority), cancellationToken);
        Console.Write(ProbeTable(report));
        var json = JsonSerializer.Serialize(report, ReportFormat);
        try
        {
            await File.WriteAllTextAsync(reportPath, json, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Half an hour of rounds is not thrown away: the report goes to the output instead.
            Console.WriteLine($"FAIL: the report could not be written to {reportPath} ({ex.Message}); it follows.");
            Console.WriteLine(json);
            return 1;
        }

        Console.WriteLine(report.Completed
            ? $"DONE: every planned bet placed or skipped and its round over; report {reportPath}"
            : $"FAIL: {report.Failure ?? (report.CutShort ? "stopped before the end of the schedule" : "the schedule did not end")}; report {reportPath}");
        return report.Completed ? 0 : 1;
    }

    /// <summary>A credentials file of one player, as seed writes them.</summary>
    private static async Task<ProbePlayer> ProbePlayerOfAsync(string path, CancellationToken cancellationToken)
    {
        IReadOnlyList<PlayerCredentials> players;
        try
        {
            players = await PlayerCredentials.ReadAsync(path, cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            // Its message is not printed: the file holds live credentials.
            throw new ArgumentException($"--credentials: '{path}' is not a file of players, one JSON object a line.");
        }

        return players is [var one]
            ? new ProbePlayer(one.Username, one.WsToken, one.Signature)
            : throw new ArgumentException($"--credentials: '{path}' holds {players.Count} players; the probe bets as one.");
    }

    /// <summary>The first line of the file: a password never on a command line, in a shell's history or in a process list.</summary>
    private static async Task<string> PasswordOfAsync(string path, CancellationToken cancellationToken)
    {
        var line = (await File.ReadAllTextAsync(path, cancellationToken)).Split('\n')[0].TrimEnd('\r');
        return line.Length > 0 ? line : throw new ArgumentException($"--password-file: '{path}' has no password on its first line.");
    }

    private static string ExistingFile(Arguments arguments, string name)
    {
        var path = arguments.Text(name);
        return File.Exists(path) ? path : throw new ArgumentException($"--{name}: '{path}' does not exist.");
    }

    private static string ScheduleOf(TaiXiuProbeOptions options)
    {
        var plan = options.Schedule();
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture,
            $"probe-taixiu: {plan.Count} bets, one round each - {options.RoundsPerPoint} pass(es) over {options.Points.Count} point(s); {plan.Sum(b => b.Amount)} coins staked if every bet is placed");
        text.AppendLine("bet  pass  point  before close  amount");
        for (var index = 0; index < plan.Count; index++)
        {
            var bet = plan[index];
            text.AppendLine(CultureInfo.InvariantCulture, $"{index + 1,-4} {bet.Pass,-5} {bet.Point,-6} {Seconds(bet.Offset),-13} {bet.Amount}");
        }

        return text.ToString();
    }

    private static string ProbeTable(ProbeReport report)
    {
        var text = new StringBuilder();
        text.AppendLine("point  before close  amount        placed  matched  mean    least   most    refused  voided  insufficient  unknown");
        foreach (var point in report.Points)
        {
            var placed = string.Create(CultureInfo.InvariantCulture, $"{point.Placed}/{point.Planned}");
            text.AppendLine(CultureInfo.InvariantCulture,
                $"{point.Point,-6} {Seconds(TimeSpan.FromMilliseconds(point.OffsetMs)),-13} {point.Amount,-13} {placed,-7} {point.Count,-8} {Share(point.MeanMatched),-7} {Share(point.MinMatched),-7} {Share(point.MaxMatched),-7} {point.Refused,-8} {point.Voided,-7} {point.Insufficient,-13} {point.Unknown}");
        }

        return text.ToString();
    }

    private static string Seconds(TimeSpan offset) => offset.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "s";

    private static string Share(double? share) => share is { } value ? value.ToString("0.000", CultureInfo.InvariantCulture) : "-";

    /// <summary>--tienlen-*: none seated unless --tienlen-players says so.</summary>
    private static TienLenLoadOptions TienLen(Arguments arguments)
    {
        var defaults = new TienLenLoadOptions();
        var (least, most) = (defaults.ThinkLeast, defaults.ThinkMost);
        if (arguments.Has("tienlen-think"))
        {
            var range = arguments.Text("tienlen-think").Split('-');
            if (range.Length != 2)
            {
                throw new ArgumentException($"--tienlen-think: '{arguments.Text("tienlen-think")}' is not a range like 300ms-1500ms.");
            }

            var parsed = Arguments.Parse(["--least", range[0], "--most", range[1]]);
            (least, most) = (parsed.Duration("least"), parsed.Duration("most"));
        }

        return defaults with
        {
            Players = arguments.Int("tienlen-players", 0),
            FourEvery = arguments.Int("tienlen-four-every", defaults.FourEvery),
            ThinkLeast = least,
            ThinkMost = most,
            SeatsPerSecond = arguments.Has("tienlen-seats-per-second") ? arguments.Double("tienlen-seats-per-second") : defaults.SeatsPerSecond,
        };
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }
}
