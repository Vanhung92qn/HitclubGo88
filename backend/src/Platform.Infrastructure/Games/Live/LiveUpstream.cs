namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// A game's video ticket from an operator's auth call: the stream name, the short-lived JWT, the provider, and the stream account id
/// (null for the Nanocosmos games). The HITCLUB auth client (<see cref="Hit.HitAuthClient"/>) answers with it.
/// </summary>
public readonly record struct SunwinStreamTicket(string StreamName, string Token, string Provider, string? StreamAccountId);

/// <summary>The upstream said no, or its answer had no usable data: the HITCLUB feed and auth client throw it.</summary>
public sealed class LiveUpstreamException(string message) : Exception(message);
