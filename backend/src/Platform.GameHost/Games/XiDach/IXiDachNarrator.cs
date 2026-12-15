namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What the family's driver needs of a version's narrator (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3.3): to be told this host has just written,
/// so its sockets are told now and not at the next tick. Each version tells its own client in its own words; the driver is the family's.
/// </summary>
internal interface IXiDachNarrator
{
    /// <summary>This host has just committed something at a table: tell it now. Never waits or throws.</summary>
    void Wake();
}
