using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.Slots;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Games.Slots;

/// <summary>
/// The rows of the lobby's 10000 beside the mini slots', as the host's wire tells them: read with the slots' pools, at a subscription and
/// on the pump's every tick (<see cref="SlotBoard"/>), so a row that moves is pushed as a slot's is. Chosen once with the wire's other
/// services; the business never asks which wire it is.
/// </summary>
internal interface ILobbyJackpotRows
{
    Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>None: Sunwin's lobby is told the mini slots' alone, its other icons asking REST (docs/HOP-DONG-MINI-SLOT.md).</summary>
internal sealed class NoLobbyJackpotRows : ILobbyJackpotRows
{
    public static NoLobbyJackpotRows Instance { get; } = new();

    private NoLobbyJackpotRows()
    {
    }

    public Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LobbyJackpotShown>>([]);
}

/// <summary>
/// The generation-B lobby's (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4 step 6): its 10000 is the only way its icons and its jackpot table
/// hear of a game's jackpot.
/// <list type="bullet">
/// <item>Trên Dưới (206): the three stakes Sunwin's icon shows, 1,000, 10,000 and 100,000 — the client lists the last three by stake and
/// would show 50K, 100K and 500K of five (docs/cong/go88/HOP-DONG-TREN-DUOI.md §6.2) —, while its game is open
/// (<see cref="TrenDuoiHistoryStore.ReadIconPoolsAsync"/>).</item>
/// <item>Tài Xỉu (100), only while its jackpot runs (<paramref name="taiXiuJackpot"/>: <c>JackpotSwitch</c> as the host read it at its
/// start) and its game is open: one row, <c>b</c> 0 — no reader of it filters by stake (configJackpotsNode's <c>mucCuoc</c> is empty,
/// JackpotContent.ts:41-44; its <c>jackpotKeys</c> is empty, LobbyViewController.ts:1098-1108) and the client keeps one row a
/// (<c>b</c>, <c>aid</c>), MiniGameData.ts:102-133 —; <c>J</c> the pool as the game has told it, never the seed a pop not yet settled
/// left (the lobby list's rule, C4b); <c>lRs</c> the totals of the last <see cref="ResultsShown"/> SETTLED rounds
/// (<see cref="TaiXiuClassicJackpotHistoryStore.ReadLobbyRowAsync"/>). Its jackpot off, no row: a row without <c>J</c> would show
/// <c>undefined</c> — and the Hitclub icon's road (<c>lRs</c>) waits for it (docs/cong/go88/HOP-DONG-TAI-XIU.md §1).</item>
/// </list>
/// </summary>
internal sealed class SimmsJsonLobbyJackpotRows(TrenDuoiHistoryStore trenDuoi, TaiXiuClassicJackpotHistoryStore taiXiu, bool taiXiuJackpot) : ILobbyJackpotRows
{
    /// <summary>The totals the Hitclub icon draws: its ten marks (LobbySoiCauGameIcon's <c>icons</c> in NewLobby.prefab), the newest last.</summary>
    public const int ResultsShown = 10;

    public async Task<IReadOnlyList<LobbyJackpotShown>> ReadAsync(CancellationToken cancellationToken)
    {
        var rows = (await trenDuoi.ReadIconPoolsAsync(cancellationToken).ConfigureAwait(false))
            .Select(pool => new LobbyJackpotShown(TrenDuoiOptions.GameId, pool.Stake, pool.Amount))
            .ToList();
        if (taiXiuJackpot && await taiXiu.ReadLobbyRowAsync(ResultsShown, cancellationToken).ConfigureAwait(false) is { } row)
        {
            rows.Add(new LobbyJackpotShown(TaiXiuClassicGame.GameId, 0, row.Amount, row.Totals));
        }

        return rows;
    }
}
