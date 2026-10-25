namespace Platform.Infrastructure.Hosting;

/// <summary>What a host's arguments ask of it (<see cref="HostArguments.Of"/>).</summary>
public enum HostAskKind
{
    /// <summary>No command: the host itself — with its switches, when there are any.</summary>
    Serve,

    /// <summary>The container's health probe (<see cref="HealthProbe"/>).</summary>
    HealthCheck,

    /// <summary>One of the host's one-shot commands.</summary>
    Command,

    /// <summary>A first word that is no command of this host: refused.</summary>
    UnknownCommand,
}

/// <summary>What was asked, and the word that asked it — a command's name, or the one that is none.</summary>
public readonly record struct HostAsk(HostAskKind Kind, string? Word = null);

/// <summary>
/// The arguments of a host that also has one-shot commands — Platform.Worker: <c>reconcile</c>, <c>e2e-transfer</c>,
/// <c>e2e-mark-test-account</c>, <c>game-switch</c>, <c>game-status</c>, each run once in the worker's container
/// (docker exec) beside the worker that serves.
/// </summary>
/// <remarks>
/// A first argument that is a bare word is a command, and one this host does not have is REFUSED (review P5.6, C-10).
/// It used to fall through to the host itself: asked for a command of a later version, a worker started a second
/// worker in its own container — on production, a second outbox relay and a second reconciliation beside the ones that
/// serve — and the caller waited on a process that never answers. A switch (<c>--urls ...</c>) is not a command: the host
/// takes those as before.
/// <para>The health probe is asked as the FIRST argument — as every healthcheck of deploy/compose.yml asks it, alone
/// (review P5.6 round 4, M4-10). It used to be taken from anywhere among the arguments, a command's own included:
/// <c>game-switch 100 close --by hung --note --healthcheck</c> ran the probe — exit 0, nothing written. A command's
/// arguments are the command's. Among the host's own switches, not first, it is refused like a word that is no command:
/// never the host, and not a probe by accident.</para>
/// </remarks>
public static class HostArguments
{
    /// <summary>
    /// Exit code of a host asked for a command it does not have. (The e2e commands answer the same 2 for arguments they
    /// refuse; the game commands do not — theirs is 4, so that 2 from them can only mean this: Games.GameCommands.)
    /// </summary>
    public const int UnknownCommand = 2;

    public static HostAsk Of(IReadOnlyList<string> args, IReadOnlyCollection<string> commands)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(commands);
        if (args.Count > 0 && string.Equals(args[0], HealthProbe.Argument, StringComparison.Ordinal))
        {
            return new HostAsk(HostAskKind.HealthCheck);
        }

        if (args.Count == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            // The host, with its switches — unless the probe's word stands among them: refused, nothing started.
            return args.Contains(HealthProbe.Argument, StringComparer.Ordinal)
                ? new HostAsk(HostAskKind.UnknownCommand, HealthProbe.Argument)
                : new HostAsk(HostAskKind.Serve);
        }

        return new HostAsk(commands.Contains(args[0], StringComparer.Ordinal) ? HostAskKind.Command : HostAskKind.UnknownCommand, args[0]);
    }

    /// <summary>What a host says, on stderr, of a command it does not have.</summary>
    public static string Refusal(string word, IEnumerable<string> commands) =>
        string.Equals(word, HealthProbe.Argument, StringComparison.Ordinal)
            ? $"'{HealthProbe.Argument}' is the health probe only as the FIRST argument (deploy/compose.yml asks it alone). Nothing was started."
            : $"unknown command '{word}': this host has {string.Join(", ", commands.Order(StringComparer.Ordinal))}. Nothing was started.";
}
