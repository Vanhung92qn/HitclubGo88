namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// The database's clock as this host sees it, and the versions of what the host tells the clients. A round's instants are
/// the database's (they were written on its clock), and the client counts each phase as <c>nt − svt</c>
/// (BTGameState.ts:1547-1552): so <c>svt</c> is read on the same clock — the host's own, shifted by the offset last seen.
/// </summary>
internal sealed class SicboClock(TimeProvider time)
{
    private long _offsetTicks;
    private long _lastVersion;

    /// <summary>The database's clock, read at <paramref name="databaseNow"/>: the offset every later reading is shifted by.</summary>
    public void Observe(DateTimeOffset databaseNow) => Volatile.Write(ref _offsetTicks, (databaseNow - time.GetUtcNow()).Ticks);

    public DateTimeOffset Now => time.GetUtcNow() + TimeSpan.FromTicks(Volatile.Read(ref _offsetTicks));

    public long NowMilliseconds => Now.ToUnixTimeMilliseconds();

    /// <summary>
    /// A version greater than every one handed out before, by this host or — the clock moving on — by the one before it:
    /// the milliseconds of now, or one more than the last. The client drops a table frame whose version is not above the
    /// one it holds (BTGameStateTable.ts:209-224) and a player frame likewise (BTGameStateTable.ts:248-263, 356-363); after
    /// a reconnection the join or the catch-up sets what it holds.
    /// </summary>
    public long NextVersion()
    {
        while (true)
        {
            var last = Volatile.Read(ref _lastVersion);
            var next = Math.Max(last + 1, NowMilliseconds);
            if (Interlocked.CompareExchange(ref _lastVersion, next, last) == last)
            {
                return next;
            }
        }
    }
}
