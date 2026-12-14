namespace Platform.Protocol.Tables;

/// <summary>
/// Which client family's table frames a host speaks (docs/cong/go88/THIET-KE-BAN-CHOI.md §3): chosen once for the host, with its socket
/// dialect, and handed to every table it holds (<see cref="TableSnapshot.Wire"/>). A wire KIND, never a portal's name: two portals of
/// the generation-B family speak the same table frames (docs/cong/go88/HOP-DONG-BAN-CHOI.md §8).
/// </summary>
public enum TableWireKind
{
    /// <summary>Sunwin's client: every table frame as it has always been, byte for byte.</summary>
    Sunwin = 0,

    /// <summary>
    /// The generation-B clients (Hitclub, Go88; docs/cong/go88/HOP-DONG-BAN-CHOI.md): a seat's row carries <c>As</c> and <c>pi</c> and
    /// no avatar, a running round is <c>gS</c> 4, a resume says <c>re: true</c>, a seat taken away says its words under <c>t[2] = 2</c>,
    /// and a chat line names its writer (<c>dn</c>).
    /// </summary>
    GenerationB = 1,
}
