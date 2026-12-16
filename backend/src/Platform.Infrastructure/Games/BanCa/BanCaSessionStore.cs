using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.BanCa;
using Games.BanCa.ThiemThu;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.BanCa;

/// <summary>
/// Bắn Cá's sessions and their money (docs/THIET-KE-BAN-CA.md §6–§8). A session holds the player's whole main balance in its
/// escrow (kind 72) from its open to its close; each batch of the player's fires, hits and refunds is ONE database
/// transaction that writes its bullets, its catches and its row, moves the batch's net between the escrow and the house,
/// and moves the session's batch number by one — conditional on the number it leaves (CLAUDE.md rule 18).
/// </summary>
/// <remarks>
/// <para>
/// Every transaction that moves a session's escrow writes the session's row in it — the buy-in inserts it; a batch, a top-up
/// and the close update its sums — so under the row's lock the sums ARE the escrow's balance: buy-in + top-ups − staked + won
/// + refunded (a CHECK keeps it never below nothing, the ledger keeps the account never below nothing). A batch and the close
/// lock the row first and decide on those sums; the ledger locks their accounts only when it writes their entries, at the
/// end — so the one house_capital row every batch of every player posts to is held for the entries and the COMMIT, not for
/// the batch's own writes (measurement B1, docs/THIET-KE-BAN-CA.md §6.4). A top-up takes the main balance under its lock:
/// its accounts first, then the row; the seat never runs it beside its own batch or close.
/// </para>
/// <para>
/// A batch whose money nets to nothing — the ledger moves money, not nothing, and refuses it — is written in an ordinary
/// transaction under the same lock. Which path a batch takes is known only inside it (another player's catch of the same fish
/// may come first): the ledger's path that finds nothing to move rolls back and the ordinary one runs; the ordinary path that
/// finds money rolls back and the ledger's runs — a few times at most.
/// </para>
/// <para>
/// A batch's content — its key, its intent and the intent's hash — is fixed by the seat before the first attempt (its catch
/// draws included): a retry after an unknown outcome is the same batch (CLAUDE.md rule 10). Applied before, by either path,
/// it is read back from the rows, never written twice.
/// </para>
/// </remarks>
public sealed partial class BanCaSessionStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<BanCaSessionStore> logger)
{
    private const int UnknownOutcomeAttempts = 3;

    /// <summary>A batch or a close may switch between the ledger's path and the ordinary one this many times before giving up.</summary>
    private const int PathAttempts = 4;

    /// <summary>Trấn Hải Thần's stage once caught (game.banca_miniboss): above its four pieces broken.</summary>
    private const int MiniBossCaught = 5;

    private const string SessionColumns =
        "s.id, s.player_id, s.login_id, s.desk_id, s.seat, s.status, s.batch_seq, s.buy_in, s.top_ups, s.top_up_count, s.staked, s.won, s.refunded, s.cashed_out, s.held_until, s.opened_at, s.game_id";

    private static readonly TimeSpan UnknownOutcomePause = TimeSpan.FromMilliseconds(200);

    // ---------------------------------------------------------------------------------------------------------------------
    // Desks
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a desk of version <paramref name="gameId"/>'s <paramref name="room"/> whose fish world grows from <paramref name="seed"/>;
    /// its world started <paramref name="preRoll"/> before the desk opened (one reading of the database's clock), so that the first
    /// player finds the sea already full.
    /// </summary>
    public async Task<BanCaDeskRow> OpenDeskAsync(short gameId, RoomKind room, long seed, TimeSpan preRoll, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        if (!Enum.IsDefined(room))
        {
            throw new ArgumentOutOfRangeException(nameof(room), room, "No such room.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(preRoll, TimeSpan.Zero);
        if (room is RoomKind.Dragon or RoomKind.Frog)
        {
            // The room's jackpots — its one, or the gods' two — are seeded before any desk of the room can feed them or pop them.
            await SeedRoomJackpotsAsync(gameId, room, cancellationToken).ConfigureAwait(false);
        }

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.banca_desk (id, game_id, room_kind, seed, world_started_at, opened_at)
            SELECT nextval('game.banca_desk_id_seq'), $4, $1, $2, clock.at - $3 * interval '1 millisecond', clock.at
              FROM (SELECT clock_timestamp() AS at) AS clock
            RETURNING id, game_id, room_kind, seed, world_started_at, opened_at, closed_at
            """);
        command.Parameters.Add(Smallint((short)room));
        command.Parameters.Add(Bigint(seed));
        command.Parameters.Add(Bigint((long)preRoll.TotalMilliseconds));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return ReadDesk(reader);
    }

    public async Task<BanCaDeskRow?> ReadDeskAsync(long deskId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, game_id, room_kind, seed, world_started_at, opened_at, closed_at FROM game.banca_desk WHERE id = $1");
        command.Parameters.Add(Bigint(deskId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadDesk(reader) : null;
    }

    /// <summary>
    /// A free seat at an open desk of version <paramref name="gameId"/>'s <paramref name="room"/>: the desk with the most players
    /// that still has one (players meet players), its lowest free seat. Null: every desk is full, or none is open. A read without a
    /// lock: two players may be told the same seat, and the open of the session — its unique seat — decides
    /// (<see cref="BanCaOpenRefusal.SeatTaken"/>).
    /// </summary>
    public async Task<(long DeskId, short Seat)?> FindSeatAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT d.id, free.seat
              FROM game.banca_desk AS d
             CROSS JOIN LATERAL (SELECT count(*) AS seated FROM game.banca_session AS s WHERE s.desk_id = d.id AND s.status = 1) AS taken
             CROSS JOIN LATERAL (SELECT min(g.n) AS seat
                                   FROM generate_series(0, 3) AS g(n)
                                  WHERE NOT EXISTS (SELECT 1 FROM game.banca_session AS s WHERE s.desk_id = d.id AND s.seat = g.n AND s.status = 1)) AS free
             WHERE d.game_id = $2 AND d.room_kind = $1 AND d.closed_at IS NULL AND free.seat IS NOT NULL
             ORDER BY taken.seated DESC, d.id
             LIMIT 1
            """);
        command.Parameters.Add(Smallint((short)room));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.GetInt64(0), (short)reader.GetInt32(1)) : null;
    }

    /// <summary>Version <paramref name="gameId"/>'s rooms' money rules as the database holds them now (the admin's levers change them, docs §11).</summary>
    public async Task<IReadOnlyList<RoomRules>> ReadRoomsAsync(short gameId, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand("SELECT room_kind, bets, rtp_bp FROM game.banca_room WHERE game_id = $1 ORDER BY room_kind");
        command.Parameters.Add(Smallint(gameId));
        var rooms = new List<RoomRules>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rooms.Add(new RoomRules((RoomKind)reader.GetInt16(0), reader.GetFieldValue<long[]>(1), reader.GetInt32(2)));
        }

        return rooms;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Jackpots: rooms 3 and 4 (docs/THIET-KE-BAN-CA.md §10.1)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Version <paramref name="gameId"/>'s jackpot of <paramref name="room"/>, seeded from the house the first time (once, whichever
    /// host asks first — as Trên Dưới's <c>td:seed:</c>; its key: <see cref="SeedKeyOf"/>): what it holds now. A pop refills it in the
    /// popping batch's own transaction, so it never runs empty again; its desks open only after it (<see cref="OpenDeskAsync"/>), so no
    /// bullet's share comes before its seed.
    /// </summary>
    public Task<long> SeedJackpotAsync(short gameId, RoomKind room, CancellationToken cancellationToken) =>
        SeedJackpotAsync(gameId, room, BanCaPot.Room, cancellationToken);

    /// <summary>
    /// <see cref="SeedJackpotAsync(short, RoomKind, CancellationToken)"/> of jackpot <paramref name="pot"/> of the room — one of the gods' two
    /// in Hải Thần's room 4 (V605), its key <see cref="SeedKeyOf(short, RoomKind, BanCaPot)"/>.
    /// </summary>
    public async Task<long> SeedJackpotAsync(short gameId, RoomKind room, BanCaPot pot, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        if (room is not (RoomKind.Dragon or RoomKind.Frog))
        {
            throw new ArgumentOutOfRangeException(nameof(room), room, "Only rooms 3 and 4 have a jackpot.");
        }

        var owner = BanCaGame.JackpotOwnerOf(gameId, room, pot);
        if (await ledger.FindBalanceAsync(AccountKind.JackpotReal, owner, cancellationToken).ConfigureAwait(false) is > 0 and var held)
        {
            return held;
        }

        var seed = await ReadSeedAsync(dataSource.CreateCommand, gameId, (short)room, pot, cancellationToken).ConfigureAwait(false);

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var pool = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, owner, cancellationToken).ConfigureAwait(false);
        var command = LedgerCommand.Create(
            IdempotencyKey.From(SeedKeyOf(gameId, room, pot)),
            TransactionKind.Transfer,
            [new Posting(house, -seed), new Posting(pool, seed)]);
        await WithSameKeyAsync(ct => ledger.PostAsync(command, ct), cancellationToken).ConfigureAwait(false);
        return await ledger.FindBalanceAsync(AccountKind.JackpotReal, owner, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Room {room}'s jackpot {(short)pot} has no account after its seed.");
    }

    /// <summary>
    /// Every jackpot of version <paramref name="gameId"/>'s <paramref name="room"/> seeded (<see cref="SeedJackpotAsync(short, RoomKind, BanCaPot, CancellationToken)"/>):
    /// its one, or in a room of the gods its gods' two — what each holds, by pot. A room without a jackpot row is refused.
    /// </summary>
    public async Task<IReadOnlyDictionary<BanCaPot, long>> SeedRoomJackpotsAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        var held = new Dictionary<BanCaPot, long>();
        if (!await IsGodsRoomAsync(gameId, room, cancellationToken).ConfigureAwait(false))
        {
            held[BanCaPot.Room] = await SeedJackpotAsync(gameId, room, cancellationToken).ConfigureAwait(false);
            return held;
        }

        foreach (var pot in await ReadPotsAsync(gameId, room, cancellationToken).ConfigureAwait(false))
        {
            held[pot.Pot] = await SeedJackpotAsync(gameId, room, pot.Pot, cancellationToken).ConfigureAwait(false);
        }

        return held;
    }

    /// <summary>
    /// The jackpots of version <paramref name="gameId"/>'s <paramref name="room"/> as game.banca_jackpot holds them since V605, by pot: its one
    /// (pot 0), the gods' two in Hải Thần's room 4, none in a room without a jackpot. Written by migrations only.
    /// </summary>
    public async Task<IReadOnlyList<BanCaPotRow>> ReadPotsAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            "SELECT pot_kind, seed, full_at FROM game.banca_jackpot WHERE game_id = $1 AND room_kind = $2 ORDER BY pot_kind");
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Smallint((short)room));
        var pots = new List<BanCaPotRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pots.Add(new BanCaPotRow((BanCaPot)reader.GetInt16(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2)));
        }

        return pots;
    }

    /// <summary>Whether version <paramref name="gameId"/>'s <paramref name="room"/> is a room of the gods (<see cref="BanCaGame.GodsRoomSql"/>).</summary>
    public async Task<bool> IsGodsRoomAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand($"SELECT {BanCaGame.GodsRoomSql("$1", "$2")}");
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Smallint((short)room));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// What each of version <paramref name="gameId"/>'s room jackpots holds now (0 for one never seeded): the lobby's 1007, a room's 2033.
    /// A room's one jackpot (pot 0), of the rooms whose boss has one (<see cref="WorldPlan.Boss"/>: the dragon's room 3, the frog's room 4) —
    /// Thiềm Thừ's rooms 3 and 4, Hải Thần's room 3; its room 4's gods' two are <see cref="ReadGodJackpotsAsync"/>'.
    /// </summary>
    public async Task<IReadOnlyDictionary<RoomKind, long>> ReadJackpotsAsync(short gameId, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        var rules = BanCaRules.Of(gameId);
        var held = new Dictionary<RoomKind, long>();
        foreach (var room in rules.Rooms.Where(room => rules.PlanOf(room).Boss is RoomBoss.Dragon or RoomBoss.Frog))
        {
            held[room] = await ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(gameId, room), cancellationToken).ConfigureAwait(false) ?? 0;
        }

        return held;
    }

    /// <summary>
    /// What each of version <paramref name="gameId"/>'s gods' jackpots holds now, by pot (0 for one never seeded): the lobby's 1012, room 4's
    /// 2034 (docs/cong/go88/HOP-DONG-BAN-CA.md §2.2). None for a version without a room of the gods (<see cref="RoomBoss.Gods"/>).
    /// </summary>
    public async Task<IReadOnlyDictionary<BanCaPot, long>> ReadGodJackpotsAsync(short gameId, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        var held = new Dictionary<BanCaPot, long>();
        if (BanCaRules.Of(gameId).RoomOf(RoomBoss.Gods) is { } room)
        {
            foreach (var pot in new[] { BanCaPot.Golden, BanCaPot.Silver })
            {
                held[pot] = await ledger.FindBalanceAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(gameId, room, pot), cancellationToken).ConfigureAwait(false) ?? 0;
            }
        }

        return held;
    }

    /// <summary>The crowd's names (kind 3) the guests take (docs §12): never a test account's, never a crowd pool's.</summary>
    public async Task<IReadOnlyList<(long Id, string DisplayName, DateTimeOffset CreatedAt)>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """);
        var names = new List<(long, string, DateTimeOffset)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add((reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>Version <paramref name="gameId"/>'s guests' switch the admin sets (V349, one row a version since V590), or null: no row.</summary>
    public async Task<BanCaBotSettings?> ReadBotSettingsAsync(short gameId, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand("SELECT b.enabled, b.most_per_desk FROM game.banca_bot_settings AS b WHERE b.game_id = $1");
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? new BanCaBotSettings(reader.GetBoolean(0), reader.GetInt16(1)) : null;
    }

    /// <summary>
    /// What a desk of version <paramref name="gameId"/>'s <paramref name="room"/> decides its hits by now (docs §11): the room's rules,
    /// the version's auto-lose dial, the pending pop order — in a room of the gods its jackpots' (<see cref="BanCaLevers.GodOrders"/>).
    /// </summary>
    public async Task<BanCaLevers> ReadLeversAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.bets, r.rtp_bp, coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = $2), 0)::int, o.id, o.player_id,
                   {BanCaGame.GodsRoomSql("r.game_id", "r.room_kind")}
              FROM game.banca_room AS r
              LEFT JOIN game.banca_pop_order AS o ON o.game_id = r.game_id AND o.room_kind = r.room_kind AND o.status = 1
             WHERE r.game_id = $2 AND r.room_kind = $1
            """);
        command.Parameters.Add(Smallint((short)room));
        command.Parameters.Add(Smallint(gameId));
        RoomRules rules;
        int autoLose;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"No room {room}.");
            }

            rules = new RoomRules(room, reader.GetFieldValue<long[]>(0), reader.GetInt32(1));
            autoLose = reader.GetInt32(2);
            if (!reader.GetBoolean(5))
            {
                // A room's one jackpot: one pending order at most (uq_banca_pop_order_pending), one row.
                return new BanCaLevers(rules, autoLose, reader.IsDBNull(3) ? null : (reader.GetInt64(3), reader.GetInt64(4)));
            }
        }

        // A room of the gods: a pending order a jackpot at most (V605: of its game, room and pot), each by its pot.
        var godOrders = new Dictionary<BanCaPot, (long OrderId, long PlayerId)>();
        await using (var orders = dataSource.CreateCommand("SELECT o.pot_kind, o.id, o.player_id FROM game.banca_pop_order AS o WHERE o.game_id = $1 AND o.room_kind = $2 AND o.status = 1"))
        {
            orders.Parameters.Add(Smallint(gameId));
            orders.Parameters.Add(Smallint((short)room));
            await using var reader = await orders.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                godOrders[(BanCaPot)reader.GetInt16(0)] = (reader.GetInt64(1), reader.GetInt64(2));
            }
        }

        return new BanCaLevers(rules, autoLose, null) { GodOrders = godOrders };
    }

    /// <summary>What a desk's dragon visit holds now (docs §10.1): every session's balls of it and its pop — a desk reads them each second.</summary>
    public async Task<BanCaDragonRows> ReadDragonAsync(long deskId, long dragonFishId, CancellationToken cancellationToken)
    {
        var balls = new List<(long SessionId, int Ordinal, long Won)>();
        await using (var awards = dataSource.CreateCommand(
            "SELECT session_id, ordinal, won FROM game.banca_award WHERE desk_id = $1 AND boss_fish_id = $2 AND kind = 1"))
        {
            awards.Parameters.Add(Bigint(deskId));
            awards.Parameters.Add(Bigint(dragonFishId));
            await using var reader = await awards.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                balls.Add((reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
            }
        }

        (long SessionId, long Amount)? pop = null;
        await using (var popped = dataSource.CreateCommand(
            "SELECT session_id, amount FROM game.banca_pop WHERE desk_id = $1 AND boss_fish_id = $2 AND cause = 1"))
        {
            popped.Parameters.Add(Bigint(deskId));
            popped.Parameters.Add(Bigint(dragonFishId));
            await using var reader = await popped.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pop = (reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        return new BanCaDragonRows(balls, pop);
    }

    /// <summary>
    /// What a desk's god visit holds now (Hải Thần's room 4, docs/THIET-KE-BAN-CA.md §2.9): every session's items of it (the golden god's)
    /// and its pop — a desk reads them each second while the god swims, so another host's are told too.
    /// </summary>
    public async Task<BanCaGodRows> ReadGodAsync(long deskId, long godFishId, CancellationToken cancellationToken)
    {
        var items = new List<(long SessionId, long BulletId, int ItemId, long Won)>();
        await using (var awards = dataSource.CreateCommand(
            "SELECT session_id, bullet_id, ordinal, won FROM game.banca_award WHERE desk_id = $1 AND boss_fish_id = $2 AND kind = 5 ORDER BY bullet_id"))
        {
            awards.Parameters.Add(Bigint(deskId));
            awards.Parameters.Add(Bigint(godFishId));
            await using var reader = await awards.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                items.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), reader.GetInt64(3)));
            }
        }

        (long SessionId, long Amount)? pop = null;
        await using (var popped = dataSource.CreateCommand(
            "SELECT session_id, amount FROM game.banca_pop WHERE desk_id = $1 AND boss_fish_id = $2 AND cause IN (4, 5)"))
        {
            popped.Parameters.Add(Bigint(deskId));
            popped.Parameters.Add(Bigint(godFishId));
            await using var reader = await popped.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pop = (reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        return new BanCaGodRows(items, pop);
    }

    /// <summary>
    /// The pieces of Trấn Hải Thần <paramref name="bossFishId"/> broken at a desk as its row holds them, any host's (docs/THIET-KE-BAN-CA.md
    /// §2.8) — a desk reads it each second while the boss marches: 0–4, 5 once caught; null while nothing of it was written.
    /// </summary>
    public async Task<int?> ReadMiniBossAsync(long deskId, long bossFishId, CancellationToken cancellationToken)
    {
        await using var row = dataSource.CreateCommand("SELECT stage FROM game.banca_miniboss WHERE desk_id = $1 AND boss_fish_id = $2");
        row.Parameters.Add(Bigint(deskId));
        row.Parameters.Add(Bigint(bossFishId));
        return await row.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short stage ? stage : null;
    }

    /// <summary>
    /// What a desk's golden frog holds now (docs §10.1) — a desk reads it each second: its row, and of the life whose fish is
    /// <paramref name="frogFishId"/> every award (coins, stages, the roar's fish) and the pop, with the winner's gun.
    /// </summary>
    public async Task<BanCaFrogRows> ReadFrogAsync(long deskId, long frogFishId, CancellationToken cancellationToken)
    {
        BanCaFrogRow? frog = null;
        await using (var row = dataSource.CreateCommand("SELECT life, stage, rearms_at FROM game.banca_frog WHERE desk_id = $1"))
        {
            row.Parameters.Add(Bigint(deskId));
            await using var reader = await row.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                frog = new BanCaFrogRow(reader.GetInt32(0), reader.GetInt16(1), reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2));
            }
        }

        var roared = new Dictionary<(long SessionId, long BulletId), List<(long FishId, long Won)>>();
        await using (var kills = dataSource.CreateCommand(
            """
            SELECT k.session_id, k.bullet_id, k.fish_id, k.won
              FROM game.banca_award AS a
              JOIN game.banca_kill AS k ON k.session_id = a.session_id AND k.bullet_id = a.bullet_id AND k.via = 3
             WHERE a.desk_id = $1 AND a.boss_fish_id = $2 AND a.kind = 3 AND a.ordinal = 1
             ORDER BY k.fish_id
            """))
        {
            kills.Parameters.Add(Bigint(deskId));
            kills.Parameters.Add(Bigint(frogFishId));
            await using var reader = await kills.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var key = (reader.GetInt64(0), reader.GetInt64(1));
                if (!roared.TryGetValue(key, out var fish))
                {
                    roared[key] = fish = [];
                }

                fish.Add((reader.GetInt64(2), reader.GetInt64(3)));
            }
        }

        var awards = new List<BanCaFrogAward>();
        await using (var won = dataSource.CreateCommand(
            "SELECT session_id, bullet_id, kind, ordinal, bet, won FROM game.banca_award WHERE desk_id = $1 AND boss_fish_id = $2 AND kind IN (2, 3) ORDER BY won_at, bullet_id"))
        {
            won.Parameters.Add(Bigint(deskId));
            won.Parameters.Add(Bigint(frogFishId));
            await using var reader = await won.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var key = (reader.GetInt64(0), reader.GetInt64(1));
                awards.Add(new BanCaFrogAward(key.Item1, key.Item2, (BanCaAwardKind)reader.GetInt16(2), reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5), roared.GetValueOrDefault(key) ?? []));
            }
        }

        BanCaFrogPop? pop = null;
        await using (var popped = dataSource.CreateCommand(
            """
            SELECT p.session_id, p.amount, c.id, c.bet, c.bullets, c.fired, c.status = 1 AND c.expires_at > clock_timestamp(), c.expires_at
              FROM game.banca_pop AS p
              LEFT JOIN LATERAL (SELECT g.id, g.bet, g.bullets, g.fired, g.status, g.expires_at
                                   FROM game.banca_cannon AS g
                                  WHERE g.session_id = p.session_id
                                  ORDER BY g.pop_id = p.id DESC, g.id DESC
                                  LIMIT 1) AS c ON true
             WHERE p.desk_id = $1 AND p.boss_fish_id = $2 AND p.cause IN (2, 3)
            """))
        {
            popped.Parameters.Add(Bigint(deskId));
            popped.Parameters.Add(Bigint(frogFishId));
            await using var reader = await popped.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var gun = reader.IsDBNull(2)
                    ? null
                    : new BanCaCannon(reader.GetInt64(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetBoolean(6), reader.GetFieldValue<DateTimeOffset>(7));
                pop = new BanCaFrogPop(reader.GetInt64(0), reader.GetInt64(1), gun);
            }
        }

        return new BanCaFrogRows(frog, awards, pop);
    }

    /// <summary>The session's latest frog gun as it stands now (live only while it has bullets and its time), or null: what its seat holds on sitting down.</summary>
    public Task<BanCaCannon?> ReadGunAsync(long sessionId, CancellationToken cancellationToken) =>
        ReadCannonAsync(dataSource.CreateCommand, sessionId, cancellationToken);

    /// <summary>
    /// Version <paramref name="gameId"/>'s pops after <paramref name="afterId"/>, oldest first, at most <paramref name="limit"/>: the
    /// notices of any host's pops of that version.
    /// </summary>
    public async Task<IReadOnlyList<BanCaPopNotice>> ReadPopsAfterAsync(short gameId, long afterId, int limit, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.room_kind, p.amount, pl.display_name, p.cause, p.desk_id, p.popped_at
              FROM game.banca_pop AS p
              JOIN game.banca_session AS s ON s.id = p.session_id
              JOIN identity.player AS pl ON pl.id = s.player_id
             WHERE p.id > $1 AND p.game_id = $3
             ORDER BY p.id
             LIMIT $2
            """);
        command.Parameters.Add(Bigint(afterId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Smallint(gameId));
        var pops = new List<BanCaPopNotice>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pops.Add(new BanCaPopNotice(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetString(3), (BanCaPopCause)reader.GetInt16(4), reader.GetInt64(5), reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return pops;
    }

    /// <summary>
    /// A jackpot room of version <paramref name="gameId"/>: its virtual pops switch, its seed and its levels (V347, docs/THIET-KE-BAN-CA.md
    /// §12.3), or null: a room without a jackpot.
    /// </summary>
    public async Task<BanCaVirtualRoom?> ReadVirtualRoomAsync(short gameId, RoomKind room, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT v.enabled, j.seed, r.bets, {BanCaGame.GodsRoomSql("v.game_id", "v.room_kind")}
              FROM game.banca_virtual_board AS v
              JOIN game.banca_jackpot AS j ON j.game_id = v.game_id AND j.room_kind = v.room_kind
              JOIN game.banca_room AS r ON r.game_id = v.game_id AND r.room_kind = v.room_kind
             WHERE v.game_id = $2 AND v.room_kind = $1
            """);
        command.Parameters.Add(Smallint((short)room));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return reader.GetBoolean(3)
            ? throw new InvalidOperationException($"Room {room} of game {gameId} is a room of the gods: its boards are its jackpots', each read by its pot.")
            : new BanCaVirtualRoom(reader.GetBoolean(0), reader.GetInt64(1), reader.GetFieldValue<long[]>(2));
    }

    /// <summary><see cref="ReadVirtualRoomAsync(short, RoomKind, CancellationToken)"/> of jackpot <paramref name="pot"/> of the room (V605: a board a jackpot).</summary>
    public async Task<BanCaVirtualRoom?> ReadVirtualRoomAsync(short gameId, RoomKind room, BanCaPot pot, CancellationToken cancellationToken)
    {
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT v.enabled, j.seed, r.bets, j.full_at
              FROM game.banca_virtual_board AS v
              JOIN game.banca_jackpot AS j ON j.game_id = v.game_id AND j.room_kind = v.room_kind AND j.pot_kind = v.pot_kind
              JOIN game.banca_room AS r ON r.game_id = v.game_id AND r.room_kind = v.room_kind
             WHERE v.game_id = $2 AND v.room_kind = $1 AND v.pot_kind = $3
            """);
        command.Parameters.Add(Smallint((short)room));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Smallint((short)pot));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BanCaVirtualRoom(reader.GetBoolean(0), reader.GetInt64(1), reader.GetFieldValue<long[]>(2)) { FullAt = reader.IsDBNull(3) ? null : reader.GetInt64(3) }
            : null;
    }

    /// <summary>
    /// A room's pops of version <paramref name="gameId"/> for its jackpot history (docs/HOP-DONG-BAN-CA.md §13), newest first, of the
    /// bullets <paramref name="bets"/> names (none: every one), from row <paramref name="from"/>: a page and the number of them all.
    /// The sessions P7b took left their pops in game.banca_pop_kept (V509): each statement reads both as one, so a pop the compaction
    /// moves between them is counted and shown exactly once.
    /// </summary>
    public async Task<BanCaPopPage> ReadPopPageAsync(short gameId, short room, IReadOnlyCollection<long> bets, int from, int size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ThrowIfNoVersion(gameId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT pop.popped_at, pl.display_name, pop.bet, pop.amount, count(*) OVER ()
              FROM (SELECT p.id, s.player_id, p.bet, p.amount, p.popped_at
                      FROM game.banca_pop AS p
                      JOIN game.banca_session AS s ON s.id = p.session_id
                     WHERE p.game_id = $5 AND p.room_kind = $1 AND (cardinality($2::bigint[]) = 0 OR p.bet = ANY($2))
                    UNION ALL
                    SELECT k.pop_id, k.player_id, k.bet, k.amount, k.popped_at
                      FROM game.banca_pop_kept AS k
                     WHERE k.game_id = $5 AND k.room_kind = $1 AND (cardinality($2::bigint[]) = 0 OR k.bet = ANY($2))) AS pop
              JOIN identity.player AS pl ON pl.id = pop.player_id
             ORDER BY pop.id DESC
            OFFSET $3 LIMIT $4
            """);
        command.Parameters.Add(Smallint(room));
        command.Parameters.Add(Bigints([.. bets]));
        command.Parameters.Add(Integer(from));
        command.Parameters.Add(Integer(size));
        command.Parameters.Add(Smallint(gameId));
        var lines = new List<BanCaPopLine>();
        long total = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(new BanCaPopLine(reader.GetFieldValue<DateTimeOffset>(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            total = reader.GetInt64(4);
        }

        if (lines.Count == 0 && from > 0)
        {
            // Past the last page: the total still counts.
            await using var count = dataSource.CreateCommand(
                """
                SELECT (SELECT count(*) FROM game.banca_pop AS p WHERE p.game_id = $3 AND p.room_kind = $1 AND (cardinality($2::bigint[]) = 0 OR p.bet = ANY($2)))
                     + (SELECT count(*) FROM game.banca_pop_kept AS k WHERE k.game_id = $3 AND k.room_kind = $1 AND (cardinality($2::bigint[]) = 0 OR k.bet = ANY($2)))
                """);
            count.Parameters.Add(Smallint(room));
            count.Parameters.Add(Bigints([.. bets]));
            count.Parameters.Add(Smallint(gameId));
            total = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        return new BanCaPopPage(total, lines);
    }

    /// <summary>
    /// <see cref="ReadPopPageAsync(short, short, IReadOnlyCollection{long}, int, int, CancellationToken)"/> of the jackpots whose pops'
    /// causes <paramref name="causes"/> names, of any room (Hải Thần's history: the dragon's, the gods' — HĐ-B §7), each line with its cause.
    /// </summary>
    public async Task<BanCaPopPage> ReadPopPageAsync(
        short gameId, IReadOnlyCollection<BanCaPopCause> causes, IReadOnlyCollection<long> bets, int from, int size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(causes);
        ArgumentNullException.ThrowIfNull(bets);
        ThrowIfNoVersion(gameId);
        short[] asked = [.. causes.Select(cause => (short)cause).Distinct()];
        await using var command = dataSource.CreateCommand(
            """
            SELECT pop.popped_at, pl.display_name, pop.bet, pop.amount, pop.cause, count(*) OVER ()
              FROM (SELECT p.id, s.player_id, p.bet, p.amount, p.popped_at, p.cause
                      FROM game.banca_pop AS p
                      JOIN game.banca_session AS s ON s.id = p.session_id
                     WHERE p.game_id = $5 AND p.cause = ANY($1) AND (cardinality($2::bigint[]) = 0 OR p.bet = ANY($2))
                    UNION ALL
                    SELECT k.pop_id, k.player_id, k.bet, k.amount, k.popped_at, k.cause
                      FROM game.banca_pop_kept AS k
                     WHERE k.game_id = $5 AND k.cause = ANY($1) AND (cardinality($2::bigint[]) = 0 OR k.bet = ANY($2))) AS pop
              JOIN identity.player AS pl ON pl.id = pop.player_id
             ORDER BY pop.id DESC
            OFFSET $3 LIMIT $4
            """);
        command.Parameters.Add(Smallints(asked));
        command.Parameters.Add(Bigints([.. bets]));
        command.Parameters.Add(Integer(from));
        command.Parameters.Add(Integer(size));
        command.Parameters.Add(Smallint(gameId));
        var lines = new List<BanCaPopLine>();
        long total = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                lines.Add(new BanCaPopLine(reader.GetFieldValue<DateTimeOffset>(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3))
                {
                    Cause = (BanCaPopCause)reader.GetInt16(4),
                });
                total = reader.GetInt64(5);
            }
        }

        if (lines.Count == 0 && from > 0)
        {
            // Past the last page: the total still counts.
            await using var count = dataSource.CreateCommand(
                """
                SELECT (SELECT count(*) FROM game.banca_pop AS p WHERE p.game_id = $3 AND p.cause = ANY($1) AND (cardinality($2::bigint[]) = 0 OR p.bet = ANY($2)))
                     + (SELECT count(*) FROM game.banca_pop_kept AS k WHERE k.game_id = $3 AND k.cause = ANY($1) AND (cardinality($2::bigint[]) = 0 OR k.bet = ANY($2)))
                """);
            count.Parameters.Add(Smallints(asked));
            count.Parameters.Add(Bigints([.. bets]));
            count.Parameters.Add(Smallint(gameId));
            total = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        return new BanCaPopPage(total, lines);
    }

    /// <summary>The newest pop's number (0: none yet): where a host starts telling pops.</summary>
    public async Task<long> LastPopIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT coalesce(max(id), 0) FROM game.banca_pop");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening: the buy-in
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// TEST-ONLY seam, as <see cref="PostgresLedger.FaultInjector"/>: awaited in <see cref="OpenAsync"/> between its look for an open
    /// session of the player and its read of the balance, both outside the transaction — the window in which another open of the
    /// player can commit. Never set in production.
    /// </summary>
    internal Func<long, CancellationToken, Task>? AfterTheLookForAnOpenSession { get; set; }

    /// <summary>
    /// Opens a session at a seat: ONE ledger transaction moves the player's WHOLE main balance, read under its lock, into the
    /// session's escrow, with the session's row. Refused, nothing is written and no money moves — the escrow account, which
    /// must exist before the transaction to be locked in it, is left empty (docs/THIET-KE-BAN-CA.md §13 sweeps it).
    /// </summary>
    public async Task<BanCaOpen> OpenAsync(BanCaOpenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Seat is < 0 or > 3 || request.LeastBet <= 0 || request.TicketHash is not { Length: 32 } || request.HeldFor <= TimeSpan.Zero)
        {
            throw new ArgumentException("An incomplete request to open a session.", nameof(request));
        }

        // What can be seen without a lock is refused without an account: the transaction decides the rest.
        if (await FindOpenAsync(request.PlayerId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new BanCaOpen(null, BanCaOpenRefusal.AlreadyOpen);
        }

        if (AfterTheLookForAnOpenSession is { } injected)
        {
            await injected(request.PlayerId, cancellationToken).ConfigureAwait(false);
        }

        var main = await MainOfAsync(request.PlayerId, cancellationToken).ConfigureAwait(false);
        if (await ledger.GetBalanceAsync(main, cancellationToken).ConfigureAwait(false) < request.LeastBet)
        {
            // Another open of the player, committed since the look above, took the balance and wrote its session in ONE commit: a
            // balance read after that commit, a look after the read sees the session. The player has one, not too little money.
            return new BanCaOpen(
                null,
                await FindOpenAsync(request.PlayerId, cancellationToken).ConfigureAwait(false) is null ? BanCaOpenRefusal.InsufficientFunds : BanCaOpenRefusal.AlreadyOpen);
        }

        var id = await NextSessionIdAsync(cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, id, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"banca:in:{id}"));
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"{request.PlayerId}|{request.LoginId}|{request.DeskId}|{request.Seat}|{request.LeastBet}|{Convert.ToHexString(request.TicketHash)}|{(long)request.HeldFor.TotalMilliseconds}|{day:yyyy-MM-dd}");

        long taken = 0;
        PostingResult posted;
        try
        {
            posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Bet,
                        new LedgerReference(LedgerReferenceKind.BanCaSession, id),
                        intent,
                        [main, escrow],
                        async (context, balances, inner) =>
                        {
                            // Every open of this player locks its main account first: under that lock, an open that came
                            // first is committed and seen — it is why the balance is gone.
                            await EnsureNoneOpenAsync(context, request.PlayerId, inner).ConfigureAwait(false);
                            var buyIn = balances[main];
                            if (buyIn < request.LeastBet)
                            {
                                throw new OpenRefusedException(BanCaOpenRefusal.InsufficientFunds);
                            }

                            await EnsureLiveAsync(context, request.LoginId, request.PlayerId, now, inner).ConfigureAwait(false);
                            await InsertSessionAsync(context, id, request, buyIn, day, inner).ConfigureAwait(false);
                            taken = buyIn;
                            return [new Posting(main, -buyIn), new Posting(escrow, buyIn)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OpenRefusedException refused)
        {
            return new BanCaOpen(null, refused.Refusal);
        }
        catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_banca_session_open" or "uq_banca_session_ticket" })
        {
            // Another open of this player came first (with this very ticket, or another): that session is the player's.
            return new BanCaOpen(null, BanCaOpenRefusal.AlreadyOpen);
        }
        catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_banca_session_seat" })
        {
            return new BanCaOpen(null, BanCaOpenRefusal.SeatTaken);
        }

        // Applied now: what this attempt took, nothing read after the COMMIT. Applied by an earlier attempt of the same key (its
        // answer lost): the row says what it took.
        if (posted.Status != PostingStatus.AlreadyApplied)
        {
            return new BanCaOpen(new BanCaOpened(id, taken), BanCaOpenRefusal.None);
        }

        var row = await ReadAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException($"Session {id} applied without its row.");
        return new BanCaOpen(new BanCaOpened(id, row.BuyIn), BanCaOpenRefusal.None);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Batches
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes batch <see cref="BanCaBatch.Seq"/> of its session, in one database transaction: the fires the escrow can pay, in
    /// order, become bullets; each hit resolves its bullet once — a catch inserts the fish's row first, and only the first
    /// catch of a fish is paid, at the bullet's own bet; the refunds give the unflown bullets' bets back; the batch's row; and
    /// the session's sums, conditional on the batch number it leaves.
    /// </summary>
    public async Task<BanCaWrite> WriteAsync(BanCaBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Seq < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(batch), batch.Seq, "Batches are numbered from 1.");
        }

        if (batch.Hits.Any(hit => hit.Multiplier is < 0 or > CatchOdds.MostMultiplier))
        {
            throw new ArgumentException($"A catch pays 1 to {CatchOdds.MostMultiplier} bullets, a miss nothing.", nameof(batch));
        }

        // What comes along a catch, or with a laser's beam, pays 1 to MostMultiplier bullets a fish and as much at most in all: every
        // sum the batch writes stays exact in the client (a bomb's budget is at most ×500, the king's soldiers ×144).
        if (batch.Hits.Any(hit => (hit.Along.Count > 0 && hit.Multiplier == 0 && !IsRoar(hit.Award)) || (hit.GrantsLaser > 0 && hit.Multiplier == 0))
            || batch.Hits.Any(hit => (hit.Award is not null || hit.Pop is not null) && (hit.Multiplier != 0 || hit.GrantsLaser != 0 || (hit.Award is not null && hit.Pop is not null)))
            || batch.Hits.Count(hit => hit.Pop is not null) > 1
            || batch.Hits.Any(hit => !Bounded(hit.Along) || hit.GrantsLaser is < 0 or > CatchOdds.MostMultiplier)
            || batch.Lasers.Any(laser => !Bounded(laser.Beam)))
        {
            throw new ArgumentException($"What comes along a catch or with a laser pays 1 to {CatchOdds.MostMultiplier} bullets a fish, at most as much in all, and only with a catch.", nameof(batch));
        }

        // A free bullet of the frog gun catches a plain fish at one of the gun's multipliers; a bought bullet's boost is 1.
        if (batch.Hits.Any(hit => hit.Cannon
                ? hit.Along.Count > 0 || hit.GrantsLaser != 0 || hit.Award is not null || hit.Pop is not null
                  || (hit.Multiplier > 0 ? !FrogCannon.Multipliers.Any(multiplier => multiplier.Multiplier == hit.Boost) : hit.Boost != 1)
                : hit.Boost != 1))
        {
            throw new ArgumentException("A free bullet catches a plain fish at one of the frog gun's multipliers, and nothing else.", nameof(batch));
        }

        // A lucky fish (docs/THIET-KE-BAN-CA.md §2.8): a bought bullet's plain catch alone — nothing along, no laser, no boss, no free
        // bullet — or a laser's, its times 2–5 already in its multiplier. Nothing a catch takes along is lucky.
        if (batch.Hits.Any(hit => !LuckyIn(hit.Lucky, hit.Multiplier)
                || (hit.Lucky != LuckyFish.None && (hit.Cannon || hit.Along.Count > 0 || hit.GrantsLaser != 0 || hit.Award is not null || hit.Pop is not null))
                || hit.Along.Any(victim => victim.Lucky != LuckyFish.None))
            || batch.Lasers.Any(laser => laser.Beam.Any(victim => !LuckyIn(victim.Lucky, victim.Multiplier))))
        {
            throw new ArgumentException("A lucky fish is a bought bullet's plain catch or a laser's, its times 1 to 5 within its multiplier; nothing taken along is lucky.", nameof(batch));
        }

        // Trấn Hải Thần (docs §2.8): a hit on it wins a fin, its next piece of armour from the pieces broken (MiniBoss.BreakOrder) —
        // or strikes its gem: its catch, ×150, its guards still alive along. Nothing else of it, and no other fish's award of the kind.
        // Only its gem catches it: no other catch takes it along, no laser's beam.
        if (batch.Hits.Any(hit => (hit.Award is { Kind: BanCaAwardKind.BossItem } item
                    ? hit.FishKind != MiniBoss.Kind || !IsBossItem(item)
                    : hit.FishKind == MiniBoss.Kind && hit.Multiplier != 0
                      && (hit.Multiplier != MiniBoss.GemMultiplier || hit.Cannon || hit.GrantsLaser != 0 || hit.Along.Count > MiniBoss.GuardKinds.Count
                          || hit.Along.Any(victim => !MiniBoss.GuardKinds.Contains(victim.Kind))))
                || (hit.FishKind != MiniBoss.Kind && hit.Along.Any(victim => victim.Kind == MiniBoss.Kind)))
            || batch.Lasers.Any(laser => laser.Beam.Any(victim => victim.Kind == MiniBoss.Kind)))
        {
            throw new ArgumentException("A hit on Trấn Hải Thần wins a fin, its next piece or its gem, as its rules price them, and nothing else; only its gem catches it.", nameof(batch));
        }

        // The gods of Hải Thần's room 4 (docs §2.9): only in a room of the gods, where no other boss is — a hit on one is never a catch: the
        // golden god's drops one of its items, as its rules price them, or pops Hũ Vàng; the silver god's pops Hũ Bạc; or it misses. Nothing
        // along, no laser, no free bullet, never lucky; no catch takes a god along and no laser's beam touches one (the portal lead's Q8).
        if (batch.Hits.Any(hit => !GodHitStands(batch.Gods, hit))
            || (batch.Gods && (batch.Hits.Any(hit => hit.Along.Any(victim => IsGod(victim.Kind))) || batch.Lasers.Any(laser => laser.Beam.Any(victim => IsGod(victim.Kind))))))
        {
            throw new ArgumentException("A god is hit only in a room of the gods, never caught: an item of the golden god's as its rules price it, its own jackpot, or nothing; nothing else is.", nameof(batch));
        }

        // The batch's content, once for every attempt and either path (rule 10).
        var intent = batch.Intent();
        var intentHash = HashOf(intent);
        var viaLedger = batch.MayMoveMoney;
        for (var attempt = 1; attempt <= PathAttempts; attempt++)
        {
            try
            {
                return viaLedger
                    ? await WriteThroughLedgerAsync(batch, intent, intentHash, cancellationToken).ConfigureAwait(false)
                    : await WriteWithoutMoneyAsync(batch, intentHash, cancellationToken).ConfigureAwait(false);
            }
            catch (NothingMovedException)
            {
                viaLedger = false;
            }
            catch (MoneyMovedException)
            {
                viaLedger = true;
            }
            catch (AppliedBeforeException)
            {
                return new BanCaWrite(await ReadWrittenAsync(batch, cancellationToken).ConfigureAwait(false), BanCaWriteFailure.None);
            }
            catch (WriteRefusedException refused)
            {
                return new BanCaWrite(null, refused.Failure);
            }
        }

        throw new InvalidOperationException($"Session {batch.SessionId} batch {batch.Seq}: its catches kept changing hands between the two ways to write it.");
    }

    private async Task<BanCaWrite> WriteThroughLedgerAsync(BanCaBatch batch, string intent, byte[] intentHash, CancellationToken cancellationToken)
    {
        if (batch.Gods)
        {
            return await WriteGodsAsync(batch, intent, intentHash, cancellationToken).ConfigureAwait(false);
        }

        if (batch.Pops)
        {
            return await WritePoppingAsync(batch, intent, intentHash, cancellationToken).ConfigureAwait(false);
        }

        BanCaWritten? written = null;
        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinAsync(
                        IdempotencyKey.From(batch.Key),
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.BanCaSession, batch.SessionId),
                        intent,
                        async (context, inner) =>
                        {
                            // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                            written = null;
                            var applied = await ApplyAsync(context.CreateCommand, batch, intentHash, null, time.GetUtcNow(), inner).ConfigureAwait(false);
                            if (!MovesMoney(applied))
                            {
                                throw new NothingMovedException();
                            }

                            var escrow = await context.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, batch.SessionId, inner).ConfigureAwait(false);
                            var house = await context.EnsureAccountAsync(AccountKind.HouseCapital, null, inner).ConfigureAwait(false);
                            written = applied;
                            if (applied.Contribution == 0)
                            {
                                return [new Posting(escrow, applied.Net), new Posting(house, -applied.Net)];
                            }

                            var pool = await context.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(applied.GameId, (RoomKind)applied.Room), inner).ConfigureAwait(false);
                            return [new Posting(escrow, applied.Net), new Posting(pool, applied.Contribution), new Posting(house, -applied.Net - applied.Contribution)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            if (posted.Status == PostingStatus.AlreadyApplied)
            {
                // An earlier attempt of this very batch committed: what it wrote is in the rows.
                return new BanCaWrite(await ReadWrittenAsync(batch, cancellationToken).ConfigureAwait(false), BanCaWriteFailure.None);
            }

            return new BanCaWrite(written ?? throw new InvalidOperationException("A batch applied without its result."), BanCaWriteFailure.None);
        }
        catch (IdempotencyConflictException ex)
        {
            // The key is applied with other content: two writers of one session, or code changed between an attempt and its
            // retry. Never compensated: that batch stands, and the seat reads the session again.
            LogConflict(logger, batch.SessionId, batch.Seq, ex.AppliedTransactionId);
            return new BanCaWrite(null, BanCaWriteFailure.Stale);
        }
    }

    /// <summary>
    /// A batch that pops its room's jackpot: written with the escrow, the house and the jackpot locked (ascending, rule 11), so the
    /// pop pays exactly what the jackpot holds under its lock — the house's lock taken up front only for these rare batches.
    /// </summary>
    private async Task<BanCaWrite> WritePoppingAsync(BanCaBatch batch, string intent, byte[] intentHash, CancellationToken cancellationToken)
    {
        var room = batch.Hits.First(hit => hit.Pop is not null).Pop!.Room;

        // The jackpot is locked before the batch's transaction reads its session, so its version — the game id of the batch's desk — is
        // read HERE, outside that transaction. It is right because of BOTH: ApplyAsync, under the session's lock, refuses a batch whose
        // session does not sit at that desk (the whole transaction with it), and a desk never changes its game id (trg_banca_desk_guard,
        // V340). The two together make the jackpot locked here the session's own version's; neither alone does.
        var gameId = await ReadDeskGameIdAsync(batch.DeskId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, batch.SessionId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var pool = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(gameId, (RoomKind)room), cancellationToken).ConfigureAwait(false);
        BanCaWritten? written = null;
        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        IdempotencyKey.From(batch.Key),
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.BanCaSession, batch.SessionId),
                        intent,
                        [escrow, house, pool],
                        async (context, balances, inner) =>
                        {
                            written = null;
                            var held = new Dictionary<BanCaPot, long> { [BanCaPot.Room] = balances[pool] };
                            var applied = await ApplyAsync(context.CreateCommand, batch, intentHash, held, time.GetUtcNow(), inner).ConfigureAwait(false);
                            if (applied.Room != room)
                            {
                                throw new InvalidOperationException($"Session {batch.SessionId} plays room {applied.Room}, not {room}.");
                            }

                            written = applied;
                            var popped = applied.Pops.Sum(pop => pop.Amount);
                            var reseeded = applied.Pops.Sum(pop => pop.Reseed);
                            var poolNet = applied.Contribution - popped + reseeded;
                            return [new Posting(escrow, applied.Net), new Posting(pool, poolNet), new Posting(house, -applied.Net - poolNet)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            if (posted.Status == PostingStatus.AlreadyApplied)
            {
                return new BanCaWrite(await ReadWrittenAsync(batch, cancellationToken).ConfigureAwait(false), BanCaWriteFailure.None);
            }

            return new BanCaWrite(written ?? throw new InvalidOperationException("A batch applied without its result."), BanCaWriteFailure.None);
        }
        catch (IdempotencyConflictException ex)
        {
            LogConflict(logger, batch.SessionId, batch.Seq, ex.AppliedTransactionId);
            return new BanCaWrite(null, BanCaWriteFailure.Stale);
        }
    }

    /// <summary>
    /// A batch at a desk of a room of the gods (docs/THIET-KE-BAN-CA.md §2.9; the portal lead's D1 and D2 of 2026-12-15): written with the
    /// escrow, the house and BOTH gods' jackpots locked (ascending, rule 11) — every batch of the room's that moves money, as each bullet it
    /// resolves owes each jackpot its share. Each jackpot takes of that share as much as it has room for below where it is full, read
    /// under its lock (<see cref="BossJackpots.CappedContribution"/>; after its pop: above its seed); the rest stays the house's. A pop pays
    /// what its jackpot holds under the lock and its seed refills it, as in rooms 3 and 4. The house's row is held for every such batch.
    /// </summary>
    private async Task<BanCaWrite> WriteGodsAsync(BanCaBatch batch, string intent, byte[] intentHash, CancellationToken cancellationToken)
    {
        // The desk's version, room and jackpots, read HERE, outside the transaction that locks them: right because a desk never changes its
        // game id or room (trg_banca_desk_guard) and game.banca_jackpot is written by migrations only — and ApplyAsync, under the session's
        // lock, refuses a batch whose session does not sit at that desk.
        var (gameId, room, pots) = await ReadDeskPotsAsync(batch.DeskId, cancellationToken).ConfigureAwait(false);
        if (pots.Count == 0)
        {
            throw new InvalidOperationException($"Desk {batch.DeskId} is in room {room} of game {gameId}, which is no room of the gods.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, batch.SessionId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var accounts = new Dictionary<BanCaPot, AccountId>();
        foreach (var pot in pots)
        {
            accounts[pot.Pot] = await ledger.EnsureAccountAsync(AccountKind.JackpotReal, BanCaGame.JackpotOwnerOf(gameId, (RoomKind)room, pot.Pot), cancellationToken).ConfigureAwait(false);
        }

        BanCaWritten? written = null;
        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        IdempotencyKey.From(batch.Key),
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.BanCaSession, batch.SessionId),
                        intent,
                        [escrow, house, .. accounts.Values],
                        async (context, balances, inner) =>
                        {
                            written = null;
                            var held = accounts.ToDictionary(account => account.Key, account => balances[account.Value]);
                            var applied = await ApplyAsync(context.CreateCommand, batch, intentHash, held, time.GetUtcNow(), inner).ConfigureAwait(false);
                            if (applied.GameId != gameId || applied.Room != room)
                            {
                                throw new InvalidOperationException($"Session {batch.SessionId} plays room {applied.Room} of game {applied.GameId}, not room {room} of game {gameId}.");
                            }

                            var postings = new List<Posting> { new(escrow, applied.Net) };
                            long jackpots = 0;
                            foreach (var pot in pots)
                            {
                                var popped = applied.Pops.Where(pop => pop.Pot == pot.Pot).ToList();
                                var after = held[pot.Pot] - popped.Sum(pop => pop.Amount) + popped.Sum(pop => pop.Reseed);
                                var share = BossJackpots.CappedContribution(applied.Contribution, after, pot.FullAt!.Value);
                                var net = share - popped.Sum(pop => pop.Amount) + popped.Sum(pop => pop.Reseed);
                                postings.Add(new Posting(accounts[pot.Pot], net));
                                jackpots += net;
                            }

                            if (applied.Pops.Count == 0 && postings.All(posting => posting.Amount == 0))
                            {
                                // Nothing moves: no escrow's net, and both jackpots full (or nothing resolved) — the ordinary path writes it.
                                throw new NothingMovedException();
                            }

                            postings.Add(new Posting(house, -applied.Net - jackpots));
                            written = applied;
                            return postings;
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            if (posted.Status == PostingStatus.AlreadyApplied)
            {
                return new BanCaWrite(await ReadWrittenAsync(batch, cancellationToken).ConfigureAwait(false), BanCaWriteFailure.None);
            }

            return new BanCaWrite(written ?? throw new InvalidOperationException("A batch applied without its result."), BanCaWriteFailure.None);
        }
        catch (IdempotencyConflictException ex)
        {
            LogConflict(logger, batch.SessionId, batch.Seq, ex.AppliedTransactionId);
            return new BanCaWrite(null, BanCaWriteFailure.Stale);
        }
    }

    private async Task<BanCaWrite> WriteWithoutMoneyAsync(BanCaBatch batch, byte[] intentHash, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // ApplyAsync locks the session's row first: what its sums say the escrow holds stands for the whole transaction.
        var applied = await ApplyAsync(sql => new NpgsqlCommand(sql, connection, transaction), batch, intentHash, null, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        if (batch.Gods
                ? applied.Net != 0 || applied.Pops.Count > 0 || (applied.Contribution != 0 && await AnyGodJackpotBelowFullAsync(connection, transaction, applied, cancellationToken).ConfigureAwait(false))
                : MovesMoney(applied))
        {
            throw new MoneyMovedException();
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new BanCaWrite(applied, BanCaWriteFailure.None);
    }

    /// <summary>
    /// The batch's writes, by whichever transaction carries it: the session's row is locked first, and what its sums say the
    /// escrow holds is what the batch's fires may spend.
    /// </summary>
    /// <param name="jackpots">
    /// What the room's jackpots hold, read under their locks, by pot: the room's one when the batch pops it, the gods' two for every batch
    /// of a room of the gods through the ledger; null otherwise — nothing pops.
    /// </param>
    /// <param name="now">The application's clock, for whether the session's login lives (LoginStateSql: never the database's).</param>
    private static async Task<BanCaWritten> ApplyAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, byte[] intentHash, Dictionary<BanCaPot, long>? jackpots, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // 1. The session, locked: this very batch written before (by either path) is read back; otherwise the session must be
        //    open — its close may have written a last batch under this number — at the batch before this one, at its desk.
        long balance;
        long playerId;
        long loginId;
        short room;
        short gameId;
        await using (var session = commandOf(
            $"""
            SELECT s.status, s.batch_seq, s.desk_id, b.intent_hash, s.buy_in + s.top_ups - s.staked + s.won + s.refunded, s.player_id, d.room_kind,
                   s.login_id, d.game_id, {BanCaGame.GodsRoomSql("d.game_id", "d.room_kind")}
              FROM game.banca_session AS s
              JOIN game.banca_desk AS d ON d.id = s.desk_id
              LEFT JOIN game.banca_batch AS b ON b.session_id = s.id AND b.seq = $2
             WHERE s.id = $1
               FOR UPDATE OF s
            """))
        {
            session.Parameters.Add(Bigint(batch.SessionId));
            session.Parameters.Add(Integer(batch.Seq));
            await using var reader = await session.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"No session {batch.SessionId}.");
            }

            if (!reader.IsDBNull(3) && reader.GetFieldValue<byte[]>(3).AsSpan().SequenceEqual(intentHash))
            {
                throw new AppliedBeforeException();
            }

            if (reader.GetInt16(0) != 1)
            {
                throw new WriteRefusedException(BanCaWriteFailure.Closed);
            }

            if (!reader.IsDBNull(3) || reader.GetInt32(1) != batch.Seq - 1)
            {
                throw new WriteRefusedException(BanCaWriteFailure.Stale);
            }

            if (reader.GetInt64(2) != batch.DeskId)
            {
                throw new InvalidOperationException($"Session {batch.SessionId} sits at desk {reader.GetInt64(2)}, not {batch.DeskId}.");
            }

            balance = reader.GetInt64(4);
            playerId = reader.GetInt64(5);
            room = reader.GetInt16(6);
            loginId = reader.GetInt64(7);
            gameId = reader.GetInt16(8);
            if (reader.GetBoolean(9) != batch.Gods)
            {
                // The seat's word against its desk's room: the batch would feed the wrong jackpots, or none.
                throw new InvalidOperationException($"Session {batch.SessionId} sits in room {room} of game {gameId}, which is {(reader.GetBoolean(9) ? "" : "not ")}a room of the gods; its batch {batch.Seq} says otherwise.");
            }
        }

        // 1b. The session's login, live — every game's money transaction asks it; a session's batches asked it only at its opening
        //     (V541, docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5). After the session's lock and after a batch written before is read back
        //     (applied, it is its answer whatever came since). Its own statement: its snapshot is taken after the lock's wait — a
        //     join in the statement above would read the login as it was before that wait, and miss a lock committed during it.
        //     Ended: nothing of the batch written; the close pays the escrow back as any close does.
        await using (var live = commandOf(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")})
            """))
        {
            live.Parameters.Add(Bigint(loginId));
            live.Parameters.Add(Bigint(playerId));
            live.Parameters.Add(Timestamp(now));
            live.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await live.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new WriteRefusedException(BanCaWriteFailure.LoginEnded);
            }
        }

        // 2. Fires: the escrow pays them in order, before any catch of the batch pays it back. Refused: a bet no room may offer,
        //    a bullet id the session used (the client's ids are its clock's milliseconds: one a shot), what the escrow lacks.
        var used = new HashSet<long>();
        if (batch.Shots.Count > 0 || batch.CannonShots.Count > 0)
        {
            // A bullet id is the session's once, bought or free.
            await using var known = commandOf(
                "SELECT bullet_id FROM game.banca_bullet WHERE session_id = $1 AND bullet_id = ANY($2) UNION ALL SELECT bullet_id FROM game.banca_cannon_shot WHERE session_id = $1 AND bullet_id = ANY($2)");
            known.Parameters.Add(Bigint(batch.SessionId));
            known.Parameters.Add(Bigints([.. batch.Shots.Select(shot => shot.BulletId).Concat(batch.CannonShots)]));
            await using var reader = await known.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                used.Add(reader.GetInt64(0));
            }
        }

        var charged = new List<BanCaShot>();
        var refused = new List<long>();
        var running = balance;
        foreach (var shot in batch.Shots)
        {
            if (shot.Bet is > 0 and <= CatchOdds.MostBet && running >= shot.Bet && used.Add(shot.BulletId))
            {
                charged.Add(shot);
                running -= shot.Bet;
            }
            else
            {
                refused.Add(shot.BulletId);
            }
        }

        if (charged.Count > 0)
        {
            await using var insert = commandOf(
                "INSERT INTO game.banca_bullet (session_id, bullet_id, bet, fired_seq) SELECT $1, b.id, b.bet, $4 FROM unnest($2::bigint[], $3::bigint[]) AS b(id, bet)");
            insert.Parameters.Add(Bigint(batch.SessionId));
            insert.Parameters.Add(Bigints([.. charged.Select(shot => shot.BulletId)]));
            insert.Parameters.Add(Bigints([.. charged.Select(shot => shot.Bet)]));
            insert.Parameters.Add(Integer(batch.Seq));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // 2b. The frog gun's free bullets (docs §10.1): from the session's live gun while it has bullets and its time, charged nothing;
        //     a gun past its time is ended first. Refused: no live gun, none left, a bullet id the session used.
        var cannonFired = new List<long>();
        var cannonRefused = new List<long>();
        if (batch.CannonShots.Count > 0)
        {
            await EndExpiredCannonAsync(commandOf, batch.SessionId, cancellationToken).ConfigureAwait(false);
            (long Id, long Bet, int Bullets, int Fired)? gun = null;
            await using (var live = commandOf("SELECT id, bet, bullets, fired FROM game.banca_cannon WHERE session_id = $1 AND status = 1 FOR UPDATE"))
            {
                live.Parameters.Add(Bigint(batch.SessionId));
                await using var reader = await live.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    gun = (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3));
                }
            }

            var firing = gun?.Fired ?? 0;
            foreach (var bulletId in batch.CannonShots)
            {
                if (gun is { } held && firing < held.Bullets && used.Add(bulletId))
                {
                    cannonFired.Add(bulletId);
                    firing++;
                }
                else
                {
                    cannonRefused.Add(bulletId);
                }
            }

            if (gun is { } firingGun && cannonFired.Count > 0)
            {
                await using (var insert = commandOf(
                    "INSERT INTO game.banca_cannon_shot (session_id, bullet_id, cannon_id, bet, fired_seq) SELECT $1, b.id, $3, $4, $5 FROM unnest($2::bigint[]) AS b(id)"))
                {
                    insert.Parameters.Add(Bigint(batch.SessionId));
                    insert.Parameters.Add(Bigints([.. cannonFired]));
                    insert.Parameters.Add(Bigint(firingGun.Id));
                    insert.Parameters.Add(Bigint(firingGun.Bet));
                    insert.Parameters.Add(Integer(batch.Seq));
                    await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using var count = commandOf(
                    """
                    UPDATE game.banca_cannon
                       SET fired = $2, status = CASE WHEN $2 = bullets THEN 2 ELSE 1 END, ended_at = CASE WHEN $2 = bullets THEN clock_timestamp() END
                     WHERE id = $1 AND status = 1
                    """);
                count.Parameters.Add(Bigint(firingGun.Id));
                count.Parameters.Add(Integer(firing));
                if (await count.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    throw new InvalidOperationException($"Frog gun {firingGun.Id} moved under its lock.");
                }
            }
        }

        // 3. Hits: each resolves its bullet once. A catch inserts the fish's row first: a fish already caught (by anyone, on any
        //    host, committed) is a miss for this bullet, paid nothing.
        var caught = new List<BanCaCatch>();
        var missed = new List<long>();
        var voided = new List<long>();
        var along = new List<BanCaAlong>();
        var granted = new List<BanCaLaser>();
        var fired = new List<BanCaLaserFired>();
        var awards = new List<BanCaAwarded>();
        var pops = new List<BanCaPopped>();
        var resolvedBets = new List<long>();
        foreach (var hit in batch.Hits)
        {
            if (hit.Cannon)
            {
                // A free bullet's hit: its catch pays the gun's bet × multiplier × the gun's multiplier, if nobody killed the fish first.
                if (await CannonHitAsync(commandOf, batch, hit, cancellationToken).ConfigureAwait(false) is not { } shot)
                {
                    voided.Add(hit.BulletId);
                }
                else if (shot.Caught is { } gunCatch)
                {
                    caught.Add(gunCatch);
                }
                else
                {
                    missed.Add(hit.BulletId);
                }

                continue;
            }

            if (hit.Award is not null || hit.Pop is not null)
            {
                // A hit on a boss (docs §10.1): the boss is not caught; the bullet won an award (4), popped the jackpot (5), or nothing (1).
                if (await FlyingBetAsync(commandOf, batch, hit.BulletId, cancellationToken).ConfigureAwait(false) is not long flying)
                {
                    voided.Add(hit.BulletId);
                    continue;
                }

                short outcome = 1;
                if (hit.Award is { } award && await AwardAsync(commandOf, batch, hit, award, flying, cancellationToken).ConfigureAwait(false) is { } awarded)
                {
                    awards.Add(awarded);
                    outcome = 4;
                    if (IsRoar(award))
                    {
                        // The roar's fish: each paid at the bullet's bet if nobody killed it first.
                        foreach (var victim in hit.Along)
                        {
                            if (await KillAsync(commandOf, batch, victim, flying, (null, hit.BulletId), null, 3, cancellationToken).ConfigureAwait(false))
                            {
                                along.Add(new BanCaAlong(hit.FishId, victim.FishId, victim.Kind, flying, victim.Multiplier, checked(flying * victim.Multiplier)));
                            }
                        }
                    }
                }
                else if (hit.Pop is { } pop && jackpots is not null && jackpots.TryGetValue(BanCaGame.PotOf(pop.Cause), out var holds)
                         && await PopAsync(commandOf, batch, gameId, hit, pop, flying, holds - pops.Where(done => done.Pot == BanCaGame.PotOf(pop.Cause)).Sum(done => done.Amount), cancellationToken).ConfigureAwait(false) is { } popped)
                {
                    pops.Add(popped);
                    outcome = 5;
                }

                await ResolveAsync(commandOf, batch, hit.BulletId, outcome, cancellationToken).ConfigureAwait(false);
                resolvedBets.Add(flying);
                if (outcome == 1)
                {
                    missed.Add(hit.BulletId);
                }

                continue;
            }

            if (hit.Multiplier == 0)
            {
                await using var miss = commandOf(
                    "UPDATE game.banca_bullet SET outcome = 1, resolved_seq = $3 WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL RETURNING bet");
                miss.Parameters.Add(Bigint(batch.SessionId));
                miss.Parameters.Add(Bigint(hit.BulletId));
                miss.Parameters.Add(Integer(batch.Seq));
                if (await miss.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long missedBet)
                {
                    missed.Add(hit.BulletId);
                    resolvedBets.Add(missedBet);
                }
                else
                {
                    voided.Add(hit.BulletId);
                }

                continue;
            }

            long bet;
            await using (var bullet = commandOf("SELECT bet FROM game.banca_bullet WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL"))
            {
                bullet.Parameters.Add(Bigint(batch.SessionId));
                bullet.Parameters.Add(Bigint(hit.BulletId));
                if (await bullet.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long flying)
                {
                    voided.Add(hit.BulletId);
                    continue;
                }

                bet = flying;
            }

            var pays = new CatchOutcome(true, hit.Multiplier).PayFor(bet);
            bool first;
            if (hit.FishKind == MiniBoss.Kind && !await MiniBossCaughtAsync(commandOf, batch, hit.FishId, cancellationToken).ConfigureAwait(false))
            {
                // Trấn Hải Thần caught already — by anyone, on any host (its row arbitrates): a miss for this bullet.
                first = false;
            }
            else
            {
                await using var kill = commandOf(
                    """
                    INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, lucky)
                    VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
                    ON CONFLICT (desk_id, fish_id) DO NOTHING
                    """);
                kill.Parameters.Add(Bigint(batch.DeskId));
                kill.Parameters.Add(Bigint(hit.FishId));
                kill.Parameters.Add(Bigint(batch.SessionId));
                kill.Parameters.Add(Bigint(hit.BulletId));
                kill.Parameters.Add(Integer(batch.Seq));
                kill.Parameters.Add(Integer(hit.FishKind));
                kill.Parameters.Add(Bigint(bet));
                kill.Parameters.Add(Integer(hit.Multiplier));
                kill.Parameters.Add(Bigint(pays));
                kill.Parameters.Add(Smallint((short)hit.Lucky));
                first = await kill.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
                if (!first && hit.FishKind == MiniBoss.Kind)
                {
                    throw new InvalidOperationException($"Desk {batch.DeskId}: Trấn Hải Thần {hit.FishId} was caught by its row, but its fish's row was taken.");
                }
            }

            await using (var resolve = commandOf(
                "UPDATE game.banca_bullet SET outcome = $3, resolved_seq = $4 WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL"))
            {
                resolve.Parameters.Add(Bigint(batch.SessionId));
                resolve.Parameters.Add(Bigint(hit.BulletId));
                resolve.Parameters.Add(Smallint(first ? (short)2 : (short)1));
                resolve.Parameters.Add(Integer(batch.Seq));
                if (await resolve.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    throw new InvalidOperationException($"Session {batch.SessionId} bullet {hit.BulletId}: resolved by someone else under the session's lock.");
                }
            }

            resolvedBets.Add(bet);
            if (first)
            {
                caught.Add(new BanCaCatch(hit.BulletId, hit.FishId, hit.FishKind, bet, hit.Multiplier, pays));

                // What the catch takes along (docs/THIET-KE-BAN-CA.md §9.1): each fish paid at the bullet's bet if nobody killed it
                // first — on any host, in any batch: the fish's row arbitrates, as for the catch itself.
                foreach (var victim in hit.Along)
                {
                    if (await KillAsync(commandOf, batch, victim, bet, (hit.FishId, hit.BulletId), null, 1, cancellationToken).ConfigureAwait(false))
                    {
                        along.Add(new BanCaAlong(hit.FishId, victim.FishId, victim.Kind, bet, victim.Multiplier, checked(bet * victim.Multiplier)));
                    }
                }

                if (hit.GrantsLaser > 0 && await GrantLaserAsync(commandOf, batch, playerId, hit, bet, cancellationToken).ConfigureAwait(false) is { } laser)
                {
                    granted.Add(laser);
                }
            }
            else
            {
                missed.Add(hit.BulletId);
            }
        }

        // 3b. Lasers: each the player's, held and not expired, fires once — its beam's fish in the client's order, each paid at the
        //     laser's bet while the budget still holds it and nobody killed it first. One that cannot fire pays nothing.
        foreach (var shot in batch.Lasers)
        {
            fired.Add(await FireLaserAsync(commandOf, batch, playerId, shot, cancellationToken).ConfigureAwait(false));
        }

        // 4. Refunds: bullets the client dropped unflown, still in flight here.
        var refunded = new List<BanCaRefund>();
        if (batch.Refunds.Count > 0)
        {
            await using var refund = commandOf(
                "UPDATE game.banca_bullet SET outcome = 3, resolved_seq = $3 WHERE session_id = $1 AND bullet_id = ANY($2) AND outcome IS NULL RETURNING bullet_id, bet");
            refund.Parameters.Add(Bigint(batch.SessionId));
            refund.Parameters.Add(Bigints([.. batch.Refunds]));
            refund.Parameters.Add(Integer(batch.Seq));
            await using (var reader = await refund.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    refunded.Add(new BanCaRefund(reader.GetInt64(0), reader.GetInt64(1)));
                }
            }

            // A free bullet the client dropped unflown is dropped: never refunded.
            await using var dropped = commandOf(
                "UPDATE game.banca_cannon_shot SET outcome = 3, resolved_seq = $3 WHERE session_id = $1 AND bullet_id = ANY($2) AND outcome IS NULL");
            dropped.Parameters.Add(Bigint(batch.SessionId));
            dropped.Parameters.Add(Bigints([.. batch.Refunds]));
            dropped.Parameters.Add(Integer(batch.Seq));
            await dropped.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var staked = charged.Sum(shot => shot.Bet);
        var paid = caught.Sum(@catch => @catch.Won) + along.Sum(victim => victim.Won) + fired.Sum(laser => laser.Killed.Sum(victim => victim.Won))
            + awards.Sum(award => award.Won) + pops.Sum(pop => pop.Amount);
        var given = refunded.Sum(item => item.Bet);

        // Rooms 3 and 4: every bullet the batch resolved — missed, caught, awarded, popping — puts its share into the room's jackpot.
        var contribution = room is 3 or 4 ? resolvedBets.Sum(BossJackpots.ContributionOf) : 0;

        // 5. The batch's row, then the session's sums — conditional on the number the batch leaves (rule 18).
        await InsertBatchRowAsync(
                commandOf,
                batch.SessionId,
                batch.Seq,
                (charged.Count, staked),
                refused.Count,
                (caught.Count + missed.Count + awards.Count + pops.Count, caught.Count, paid),
                (refunded.Count, given),
                intentHash,
                cancellationToken)
            .ConfigureAwait(false);

        await using (var advance = commandOf(
            """
            UPDATE game.banca_session
               SET batch_seq = $2, staked = staked + $3, won = won + $4, refunded = refunded + $5, last_batch_at = clock_timestamp()
             WHERE id = $1 AND status = 1 AND batch_seq = $2 - 1
            """))
        {
            advance.Parameters.Add(Bigint(batch.SessionId));
            advance.Parameters.Add(Integer(batch.Seq));
            advance.Parameters.Add(Bigint(staked));
            advance.Parameters.Add(Bigint(paid));
            advance.Parameters.Add(Bigint(given));
            if (await advance.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new WriteRefusedException(BanCaWriteFailure.Stale);
            }
        }

        var gunAfter = batch.CannonShots.Count > 0 || batch.Hits.Any(hit => hit.Cannon) || pops.Any(pop => pop.Cannon is not null)
            ? await ReadCannonAsync(commandOf, batch.SessionId, cancellationToken).ConfigureAwait(false)
            : null;
        return new BanCaWritten(
            batch.Seq,
            [.. charged.Select(shot => shot.BulletId)],
            refused,
            caught,
            missed,
            voided,
            refunded,
            staked,
            paid,
            given,
            balance + paid + given - staked)
        {
            Along = along,
            Granted = granted,
            Lasers = fired,
            Awards = awards,
            Pops = pops,
            Contribution = contribution,
            Room = room,
            GameId = gameId,
            CannonFired = cannonFired,
            CannonRefused = cannonRefused,
            Cannon = gunAfter,
        };
    }

    /// <summary>Whether a written batch moved money: its escrow's net, its jackpot's share, a pop.</summary>
    private static bool MovesMoney(BanCaWritten written) => written.Net != 0 || written.Contribution != 0 || written.Pops.Count > 0;

    private static bool IsRoar(BanCaAward? award) => award is { Kind: BanCaAwardKind.FrogStage, Ordinal: 1 };

    private static bool IsGod(int fishKind) => fishKind is FishKinds.GoldenGod or FishKinds.SilverGod;

    /// <summary>
    /// A hit as the gods allow it (docs §2.9). In a room of the gods (<paramref name="gods"/>): no dragon's or frog's award or pop there; a
    /// hit on a god only misses, drops an item of the golden god's (<see cref="BanCaAwardKind.GodItem"/>: its ItemID 1–7 at its multiplier,
    /// nothing else of the award) or pops its own jackpot, never caught, nothing with it. Elsewhere: neither an item nor a god's pop.
    /// </summary>
    private static bool GodHitStands(bool gods, BanCaHit hit)
    {
        var godly = hit.Award is { Kind: BanCaAwardKind.GodItem } || hit.Pop is { Cause: BanCaPopCause.GoldenGod or BanCaPopCause.SilverGod };
        if (!gods)
        {
            return !godly;
        }

        if (hit.Award is { Kind: BanCaAwardKind.Ball or BanCaAwardKind.Coin or BanCaAwardKind.FrogStage } || hit.Pop is { Cause: BanCaPopCause.DragonBall or BanCaPopCause.FrogStage or BanCaPopCause.FrogCritical })
        {
            return false;
        }

        if (!IsGod(hit.FishKind))
        {
            return !godly;
        }

        if (hit.Multiplier != 0 || hit.Along.Count > 0 || hit.GrantsLaser != 0 || hit.Cannon || hit.Lucky != LuckyFish.None)
        {
            return false;
        }

        return (hit.Award, hit.Pop) switch
        {
            (null, null) => true,
            ({ Kind: BanCaAwardKind.GodItem } item, null) => hit.FishKind == FishKinds.GoldenGod && item.ChanceBasisPoints is null && item.RtpBasisPoints is null
                                                              && item.FromStage is null && item.Ordinal is >= 1 and <= 7 && item.Multiplier == GoldenGod.MultiplierOf(item.Ordinal),
            (null, { FromStage: null } pop) => pop.Cause == (hit.FishKind == FishKinds.GoldenGod ? BanCaPopCause.GoldenGod : BanCaPopCause.SilverGod),
            _ => false,
        };
    }

    /// <summary>A fish's times (1: not lucky; 2–5) and the multiplier they are in: a miss is never lucky.</summary>
    private static bool LuckyIn(int lucky, int multiplier) =>
        lucky == LuckyFish.None || (lucky is >= LuckyFish.Least and <= LuckyFish.Most && multiplier > 0 && multiplier % lucky == 0);

    /// <summary>
    /// An award of Trấn Hải Thần as its rules price it (docs §2.8): a fin ×2–×10, decided at no stage; a piece of armour, the next one
    /// from the pieces broken it was decided at, at its multiplier.
    /// </summary>
    private static bool IsBossItem(BanCaAward award) =>
        award.ChanceBasisPoints is null && award.RtpBasisPoints is null
        && (award.Ordinal == (int)MiniBossItem.Fin
            ? award.FromStage is null && award.Multiplier is >= MiniBoss.FinLeast and <= MiniBoss.FinMost
            : award.FromStage is int from && from >= 0 && from < MiniBoss.BreakOrder.Count && award.Ordinal == (int)MiniBoss.BreakOrder[from]
              && award.Multiplier == MiniBoss.MultiplierOf(MiniBoss.BreakOrder[from]));

    /// <summary>Trấn Hải Thần's row at its desk (game.banca_miniboss), made at its first piece or its catch: nothing broken yet.</summary>
    private static async Task EnsureMiniBossAsync(Func<string, NpgsqlCommand> commandOf, long deskId, long bossFishId, CancellationToken cancellationToken)
    {
        await using var made = commandOf("INSERT INTO game.banca_miniboss (desk_id, boss_fish_id) VALUES ($1, $2) ON CONFLICT (desk_id, boss_fish_id) DO NOTHING");
        made.Parameters.Add(Bigint(deskId));
        made.Parameters.Add(Bigint(bossFishId));
        await made.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Trấn Hải Thần caught — its gem struck — from whatever pieces are broken: its row's stage to <see cref="MiniBossCaught"/>, once
    /// (rule 18; another seat's catch, or a host's that learnt it late, finds it caught). False: caught before.
    /// </summary>
    private static async Task<bool> MiniBossCaughtAsync(Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long bossFishId, CancellationToken cancellationToken)
    {
        await EnsureMiniBossAsync(commandOf, batch.DeskId, bossFishId, cancellationToken).ConfigureAwait(false);
        await using var caught = commandOf(
            $"UPDATE game.banca_miniboss SET stage = {MiniBossCaught}, version = version + 1 WHERE desk_id = $1 AND boss_fish_id = $2 AND stage < {MiniBossCaught}");
        caught.Parameters.Add(Bigint(batch.DeskId));
        caught.Parameters.Add(Bigint(bossFishId));
        return await caught.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static async Task<long?> FlyingBetAsync(Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long bulletId, CancellationToken cancellationToken)
    {
        await using var bullet = commandOf("SELECT bet FROM game.banca_bullet WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL");
        bullet.Parameters.Add(Bigint(batch.SessionId));
        bullet.Parameters.Add(Bigint(bulletId));
        return await bullet.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private static async Task ResolveAsync(Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long bulletId, short outcome, CancellationToken cancellationToken)
    {
        await using var resolve = commandOf(
            "UPDATE game.banca_bullet SET outcome = $3, resolved_seq = $4 WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL");
        resolve.Parameters.Add(Bigint(batch.SessionId));
        resolve.Parameters.Add(Bigint(bulletId));
        resolve.Parameters.Add(Smallint(outcome));
        resolve.Parameters.Add(Integer(batch.Seq));
        if (await resolve.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Session {batch.SessionId} bullet {bulletId}: resolved by someone else under the session's lock.");
        }
    }

    /// <summary>
    /// An award a hit on a boss won, if it stands (docs §10.1): a ball once per its number in the visit (the seat's own count —
    /// a number taken pays nothing); a coin always; a frog's stage only from the stage it was decided at (rule 18: another seat's
    /// hit that moved the frog first wins it). Null: it does not stand, and the bullet only missed.
    /// </summary>
    private static async Task<BanCaAwarded?> AwardAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, BanCaHit hit, BanCaAward award, long bet, CancellationToken cancellationToken)
    {
        if (award.Kind == BanCaAwardKind.FrogStage)
        {
            if (BanCaGame.FrogLifeOf(hit.FishId) is not { } life)
            {
                return null;
            }

            await ReArmAsync(commandOf, batch.DeskId, cancellationToken).ConfigureAwait(false);
            await using var step = commandOf("UPDATE game.banca_frog SET stage = $3, version = version + 1 WHERE desk_id = $1 AND stage = $2 AND life = $4");
            step.Parameters.Add(Bigint(batch.DeskId));
            step.Parameters.Add(Smallint((short)award.FromStage!.Value));
            step.Parameters.Add(Smallint((short)award.Ordinal));
            step.Parameters.Add(Integer(life));
            if (await step.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return null;
            }
        }

        if (award is { Kind: BanCaAwardKind.BossItem, FromStage: int from })
        {
            // A piece of Trấn Hải Thần's armour: only from the pieces broken it was decided at — another seat's hit that broke it first, or
            // the boss's catch, wins (rule 18). A fin (no stage) always stands, as the frog's coin.
            await EnsureMiniBossAsync(commandOf, batch.DeskId, hit.FishId, cancellationToken).ConfigureAwait(false);
            await using var broke = commandOf("UPDATE game.banca_miniboss SET stage = $4, version = version + 1 WHERE desk_id = $1 AND boss_fish_id = $2 AND stage = $3");
            broke.Parameters.Add(Bigint(batch.DeskId));
            broke.Parameters.Add(Bigint(hit.FishId));
            broke.Parameters.Add(Smallint((short)from));
            broke.Parameters.Add(Smallint((short)(from + 1)));
            if (await broke.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return null;
            }
        }

        var won = award.PayFor(bet);
        await using var insert = commandOf(
            """
            INSERT INTO game.banca_award (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, chance_bp, rtp_bp, multiplier, won)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            ON CONFLICT (desk_id, boss_fish_id, session_id, ordinal) WHERE kind = 1 DO NOTHING
            """);
        insert.Parameters.Add(Bigint(batch.SessionId));
        insert.Parameters.Add(Bigint(hit.BulletId));
        insert.Parameters.Add(Bigint(batch.DeskId));
        insert.Parameters.Add(Integer(batch.Seq));
        insert.Parameters.Add(Bigint(hit.FishId));
        insert.Parameters.Add(Smallint((short)award.Kind));
        insert.Parameters.Add(Smallint((short)award.Ordinal));
        insert.Parameters.Add(Bigint(bet));
        insert.Parameters.Add(NullableInteger(award.ChanceBasisPoints));
        insert.Parameters.Add(NullableInteger(award.RtpBasisPoints));
        insert.Parameters.Add(NullableInteger(award.Multiplier));
        insert.Parameters.Add(Bigint(won));
        return await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1
            ? new BanCaAwarded(hit.BulletId, hit.FishId, award, bet, won)
            : null;
    }

    /// <summary>
    /// A jackpot a hit pops, if it stands: the dragon once a visit; the frog only from the stage the pop was decided at (rule 18),
    /// then popped until it re-arms; a god once a visit at a desk (uq_banca_pop_god, V605: another seat's pop of it came first, or
    /// none). It pays what the jackpot holds — read under its lock — and the jackpot's seed refills it. Of version
    /// <paramref name="gameId"/>: the session's desk's, read under the session's lock; of the pot its cause names (<see cref="BanCaGame.PotOf"/>).
    /// </summary>
    private static async Task<BanCaPopped?> PopAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, short gameId, BanCaHit hit, BanCaPopAsk pop, long bet, long holds, CancellationToken cancellationToken)
    {
        if (holds <= 0)
        {
            return null;
        }

        var pot = BanCaGame.PotOf(pop.Cause);
        if (pop.OrderId is { } order)
        {
            // The admin's order: still pending, of this room's jackpot, for this session's player — locked before anything moves (docs §11).
            // A god's: of its pot too (V605); the room's one jackpot's names no pot — it is the room's only one.
            await using var pending = commandOf(
                pot == BanCaPot.Room
                    ? """
                      SELECT 1 FROM game.banca_pop_order AS o
                       WHERE o.id = $1 AND o.status = 1 AND o.game_id = $4 AND o.room_kind = $2
                         AND o.player_id = (SELECT s.player_id FROM game.banca_session AS s WHERE s.id = $3)
                         FOR UPDATE OF o
                      """
                    : """
                      SELECT 1 FROM game.banca_pop_order AS o
                       WHERE o.id = $1 AND o.status = 1 AND o.game_id = $4 AND o.room_kind = $2 AND o.pot_kind = $5
                         AND o.player_id = (SELECT s.player_id FROM game.banca_session AS s WHERE s.id = $3)
                         FOR UPDATE OF o
                      """);
            pending.Parameters.Add(Bigint(order));
            pending.Parameters.Add(Smallint(pop.Room));
            pending.Parameters.Add(Bigint(batch.SessionId));
            pending.Parameters.Add(Smallint(gameId));
            if (pot != BanCaPot.Room)
            {
                pending.Parameters.Add(Smallint((short)pot));
            }
            if (await pending.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                return null;
            }
        }

        var seed = await ReadSeedAsync(commandOf, gameId, pop.Room, pot, cancellationToken).ConfigureAwait(false);

        var frog = pop.Cause is BanCaPopCause.FrogStage or BanCaPopCause.FrogCritical;
        if (frog)
        {
            if (BanCaGame.FrogLifeOf(hit.FishId) is not { } life)
            {
                return null;
            }

            await ReArmAsync(commandOf, batch.DeskId, cancellationToken).ConfigureAwait(false);
            await using var popped = commandOf(
                $"UPDATE game.banca_frog SET stage = 4, rearms_at = clock_timestamp() + {GoldenFrog.ReArmsAfterMs} * interval '1 millisecond', version = version + 1 WHERE desk_id = $1 AND stage = $2 AND life = $3");
            popped.Parameters.Add(Bigint(batch.DeskId));
            popped.Parameters.Add(Smallint((short)pop.FromStage!.Value));
            popped.Parameters.Add(Integer(life));
            if (await popped.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return null;
            }
        }

        // A god's pop is one a visit at a desk by its own index (cause 4, 5); the dragon's by its own (cause 1). The frog's arbiter is its row.
        await using var insert = commandOf(
            pot == BanCaPot.Room
                ? """
                  INSERT INTO game.banca_pop (game_id, room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed, pop_order)
                  VALUES ($12, $1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
                  ON CONFLICT (desk_id, boss_fish_id) WHERE cause = 1 DO NOTHING
                  RETURNING id
                  """
                : """
                  INSERT INTO game.banca_pop (game_id, room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed, pop_order, pot_kind)
                  VALUES ($12, $1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $13)
                  ON CONFLICT (desk_id, boss_fish_id) WHERE cause IN (4, 5) DO NOTHING
                  RETURNING id
                  """);
        insert.Parameters.Add(Smallint(pop.Room));
        insert.Parameters.Add(Bigint(batch.DeskId));
        insert.Parameters.Add(Bigint(batch.SessionId));
        insert.Parameters.Add(Bigint(hit.BulletId));
        insert.Parameters.Add(Bigint(bet));
        insert.Parameters.Add(Integer(batch.Seq));
        insert.Parameters.Add(Bigint(hit.FishId));
        insert.Parameters.Add(Smallint((short)pop.Cause));
        insert.Parameters.Add(Bigint(holds));
        insert.Parameters.Add(Bigint(seed));
        insert.Parameters.Add(NullableBigint(pop.OrderId));
        insert.Parameters.Add(Smallint(gameId));
        if (pot != BanCaPot.Room)
        {
            insert.Parameters.Add(Smallint((short)pot));
        }

        if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long popId)
        {
            return null;
        }

        if (pop.OrderId is { } taken)
        {
            await using var take = commandOf("UPDATE game.banca_pop_order SET status = 2, session_id = $2, done_at = clock_timestamp() WHERE id = $1 AND status = 1");
            take.Parameters.Add(Bigint(taken));
            take.Parameters.Add(Bigint(batch.SessionId));
            if (await take.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Pop order {taken} moved under its lock.");
            }
        }

        // The frog's pop grants its winner the frog gun (none while the session holds a live one).
        var gun = frog ? await GrantCannonAsync(commandOf, batch, popId, cancellationToken).ConfigureAwait(false) : null;
        return new BanCaPopped(hit.BulletId, hit.FishId, pop.Room, pop.Cause, bet, holds, seed) { Cannon = gun };
    }

    /// <summary>
    /// The seed of jackpot <paramref name="pot"/> of a version's room (game.banca_jackpot). The room's one jackpot is read by its room alone, as
    /// before V605 — and refused in a room of the gods, whose two rows would give the first one's silently (plan §4.5): a god's by its pot.
    /// </summary>
    private static async Task<long> ReadSeedAsync(Func<string, NpgsqlCommand> commandOf, short gameId, short room, BanCaPot pot, CancellationToken cancellationToken)
    {
        await using var settings = commandOf(
            pot == BanCaPot.Room
                ? "SELECT seed FROM game.banca_jackpot WHERE game_id = $1 AND room_kind = $2"
                : "SELECT seed FROM game.banca_jackpot WHERE game_id = $1 AND room_kind = $2 AND pot_kind = $3");
        settings.Parameters.Add(Smallint(gameId));
        settings.Parameters.Add(Smallint(room));
        if (pot != BanCaPot.Room)
        {
            settings.Parameters.Add(Smallint((short)pot));
        }

        var seeds = new List<long>();
        await using (var reader = await settings.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seeds.Add(reader.GetInt64(0));
            }
        }

        return seeds.Count switch
        {
            1 => seeds[0],
            0 => throw new InvalidOperationException($"Room {room} of game {gameId} has no jackpot row of pot {(short)pot}."),
            _ => throw new InvalidOperationException($"Room {room} of game {gameId} is a room of the gods: its jackpots are read by their pots."),
        };
    }

    /// <summary>
    /// The frog gun a frog's pop grants its session (docs §10.1): <see cref="FrogCannon.Bullets"/> free bullets at the room's lowest
    /// bullet for <see cref="FrogCannon.LastsMs"/>. Null: the session holds a live gun (one past its time is ended first).
    /// </summary>
    private static async Task<BanCaCannon?> GrantCannonAsync(Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long popId, CancellationToken cancellationToken)
    {
        await EndExpiredCannonAsync(commandOf, batch.SessionId, cancellationToken).ConfigureAwait(false);
        await using var grant = commandOf(
            $"""
            INSERT INTO game.banca_cannon (session_id, desk_id, pop_id, granted_seq, bet, bullets, expires_at)
            SELECT $1, d.id, $3, $4, r.bets[1], {FrogCannon.Bullets}, clock_timestamp() + {FrogCannon.LastsMs} * interval '1 millisecond'
              FROM game.banca_desk AS d
              JOIN game.banca_room AS r ON r.game_id = d.game_id AND r.room_kind = d.room_kind
             WHERE d.id = $2
            ON CONFLICT (session_id) WHERE status = 1 DO NOTHING
            RETURNING id, bet, bullets, expires_at
            """);
        grant.Parameters.Add(Bigint(batch.SessionId));
        grant.Parameters.Add(Bigint(batch.DeskId));
        grant.Parameters.Add(Bigint(popId));
        grant.Parameters.Add(Integer(batch.Seq));
        await using var reader = await grant.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BanCaCannon(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), 0, true, reader.GetFieldValue<DateTimeOffset>(3))
            : null;
    }

    /// <summary>The session's gun past its time, still live, is ended: what a fire or a grant finds next.</summary>
    private static async Task EndExpiredCannonAsync(Func<string, NpgsqlCommand> commandOf, long sessionId, CancellationToken cancellationToken)
    {
        await using var end = commandOf(
            "UPDATE game.banca_cannon SET status = 2, ended_at = clock_timestamp() WHERE session_id = $1 AND status = 1 AND expires_at <= clock_timestamp()");
        end.Parameters.Add(Bigint(sessionId));
        await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The session's latest frog gun as it stands now (live only while it has bullets and its time), or null.</summary>
    private static async Task<BanCaCannon?> ReadCannonAsync(Func<string, NpgsqlCommand> commandOf, long sessionId, CancellationToken cancellationToken)
    {
        await using var gun = commandOf(
            "SELECT id, bet, bullets, fired, status = 1 AND expires_at > clock_timestamp(), expires_at FROM game.banca_cannon WHERE session_id = $1 ORDER BY id DESC LIMIT 1");
        gun.Parameters.Add(Bigint(sessionId));
        await using var reader = await gun.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BanCaCannon(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetBoolean(4), reader.GetFieldValue<DateTimeOffset>(5))
            : null;
    }

    /// <summary>
    /// A free bullet's hit: null when the bullet is not flying (unknown, refused, resolved); otherwise its catch — the fish's row,
    /// if nobody killed it first — or a miss.
    /// </summary>
    private static async Task<(BanCaCatch? Caught, bool Resolved)?> CannonHitAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, BanCaHit hit, CancellationToken cancellationToken)
    {
        long bet;
        await using (var shot = commandOf("SELECT bet FROM game.banca_cannon_shot WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL"))
        {
            shot.Parameters.Add(Bigint(batch.SessionId));
            shot.Parameters.Add(Bigint(hit.BulletId));
            if (await shot.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long flying)
            {
                return null;
            }

            bet = flying;
        }

        BanCaCatch? caught = null;
        if (hit.Multiplier > 0)
        {
            var pays = checked(bet * hit.Multiplier * hit.Boost);
            await using var kill = commandOf(
                """
                INSERT INTO game.banca_kill (desk_id, fish_id, session_id, seq, fish_kind, bet, multiplier, won, via, cannon_bullet_id, boost)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, 4, $9, $10)
                ON CONFLICT (desk_id, fish_id) DO NOTHING
                """);
            kill.Parameters.Add(Bigint(batch.DeskId));
            kill.Parameters.Add(Bigint(hit.FishId));
            kill.Parameters.Add(Bigint(batch.SessionId));
            kill.Parameters.Add(Integer(batch.Seq));
            kill.Parameters.Add(Integer(hit.FishKind));
            kill.Parameters.Add(Bigint(bet));
            kill.Parameters.Add(Integer(hit.Multiplier));
            kill.Parameters.Add(Bigint(pays));
            kill.Parameters.Add(Bigint(hit.BulletId));
            kill.Parameters.Add(Smallint((short)hit.Boost));
            if (await kill.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
            {
                caught = new BanCaCatch(hit.BulletId, hit.FishId, hit.FishKind, bet, hit.Multiplier, pays) { Cannon = true, Boost = hit.Boost };
            }
        }

        await using var resolve = commandOf(
            "UPDATE game.banca_cannon_shot SET outcome = $3, resolved_seq = $4 WHERE session_id = $1 AND bullet_id = $2 AND outcome IS NULL");
        resolve.Parameters.Add(Bigint(batch.SessionId));
        resolve.Parameters.Add(Bigint(hit.BulletId));
        resolve.Parameters.Add(Smallint(caught is null ? (short)1 : (short)2));
        resolve.Parameters.Add(Integer(batch.Seq));
        if (await resolve.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Session {batch.SessionId} free bullet {hit.BulletId}: resolved by someone else under the session's lock.");
        }

        return (caught, true);
    }

    /// <summary>A frog popped long enough ago comes back, its next life (its row made first if it has none): what the next hit finds.</summary>
    private static async Task ReArmAsync(Func<string, NpgsqlCommand> commandOf, long deskId, CancellationToken cancellationToken)
    {
        await using (var made = commandOf("INSERT INTO game.banca_frog (desk_id) VALUES ($1) ON CONFLICT (desk_id) DO NOTHING"))
        {
            made.Parameters.Add(Bigint(deskId));
            await made.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var rearm = commandOf(
            "UPDATE game.banca_frog SET stage = 0, rearms_at = NULL, life = life + 1, version = version + 1 WHERE desk_id = $1 AND stage = 4 AND rearms_at <= clock_timestamp()");
        rearm.Parameters.Add(Bigint(deskId));
        await rearm.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool Bounded(IReadOnlyList<Victim> victims) =>
        victims.All(victim => victim.Multiplier is >= 1 and <= CatchOdds.MostMultiplier)
        && victims.Sum(victim => (long)victim.Multiplier) <= CatchOdds.MostMultiplier
        && victims.Select(victim => victim.FishId).Distinct().Count() == victims.Count;

    /// <summary>
    /// A fish killed by a catch it came along with (<paramref name="cause"/>: that catch's fish and bullet) or by a laser's beam:
    /// its row, if nobody killed it first. True: it is this batch's to pay.
    /// </summary>
    private static async Task<bool> KillAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, Victim victim, long bet, (long? FishId, long BulletId)? cause, long? laserId, short via, CancellationToken cancellationToken)
    {
        await using var kill = commandOf(
            """
            INSERT INTO game.banca_kill (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won, cause_fish_id, laser_id, via, lucky)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
            ON CONFLICT (desk_id, fish_id) DO NOTHING
            """);
        kill.Parameters.Add(Bigint(batch.DeskId));
        kill.Parameters.Add(Bigint(victim.FishId));
        kill.Parameters.Add(Bigint(batch.SessionId));
        kill.Parameters.Add(NullableBigint(cause?.BulletId));
        kill.Parameters.Add(Integer(batch.Seq));
        kill.Parameters.Add(Integer(victim.Kind));
        kill.Parameters.Add(Bigint(bet));
        kill.Parameters.Add(Integer(victim.Multiplier));
        kill.Parameters.Add(Bigint(checked(bet * victim.Multiplier)));
        kill.Parameters.Add(NullableBigint(cause?.FishId));
        kill.Parameters.Add(NullableBigint(laserId));
        kill.Parameters.Add(Smallint(via));
        kill.Parameters.Add(Smallint((short)victim.Lucky));
        return await kill.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// The laser a squid's catch grants its player, at the bullet's bet, held 24 hours — unless the player holds one already
    /// (the catch was decided as worth the squid alone then; a laser held but expired is ended first). Null: none granted.
    /// </summary>
    private static async Task<BanCaLaser?> GrantLaserAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long playerId, BanCaHit hit, long bet, CancellationToken cancellationToken)
    {
        await using (var expire = commandOf(
            "UPDATE game.banca_laser SET status = 3, ended_at = clock_timestamp() WHERE player_id = $1 AND status = 1 AND expires_at <= clock_timestamp()"))
        {
            expire.Parameters.Add(Bigint(playerId));
            await expire.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var grant = commandOf(
            """
            INSERT INTO game.banca_laser (player_id, granted_session_id, granted_seq, squid_fish_id, bet, budget, expires_at)
            VALUES ($1, $2, $3, $4, $5, $6, clock_timestamp() + interval '24 hours')
            ON CONFLICT (player_id) WHERE status = 1 DO NOTHING
            RETURNING id, expires_at
            """);
        grant.Parameters.Add(Bigint(playerId));
        grant.Parameters.Add(Bigint(batch.SessionId));
        grant.Parameters.Add(Integer(batch.Seq));
        grant.Parameters.Add(Bigint(hit.FishId));
        grant.Parameters.Add(Bigint(bet));
        grant.Parameters.Add(Integer(hit.GrantsLaser));
        await using var reader = await grant.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BanCaLaser(reader.GetInt64(0), hit.FishId, bet, hit.GrantsLaser, reader.GetFieldValue<DateTimeOffset>(1))
            : null;
    }

    /// <summary>A laser fired by its player in this batch: its beam paid within its budget, and the laser ended (rule 18).</summary>
    private static async Task<BanCaLaserFired> FireLaserAsync(
        Func<string, NpgsqlCommand> commandOf, BanCaBatch batch, long playerId, BanCaLaserShot shot, CancellationToken cancellationToken)
    {
        long bet;
        int budget;
        await using (var held = commandOf(
            "SELECT bet, budget FROM game.banca_laser WHERE id = $1 AND player_id = $2 AND status = 1 AND expires_at > clock_timestamp() FOR UPDATE"))
        {
            held.Parameters.Add(Bigint(shot.LaserId));
            held.Parameters.Add(Bigint(playerId));
            await using var reader = await held.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new BanCaLaserFired(shot.LaserId, false, 0, []);
            }

            bet = reader.GetInt64(0);
            budget = reader.GetInt32(1);
        }

        var killed = new List<BanCaAlong>();
        var spent = 0;
        foreach (var victim in shot.Beam)
        {
            if (victim.Multiplier <= budget - spent && await KillAsync(commandOf, batch, victim, bet, null, shot.LaserId, 2, cancellationToken).ConfigureAwait(false))
            {
                spent += victim.Multiplier;
                killed.Add(new BanCaAlong(null, victim.FishId, victim.Kind, bet, victim.Multiplier, checked(bet * victim.Multiplier)));
            }
        }

        await using (var end = commandOf(
            """
            UPDATE game.banca_laser SET status = 2, fired_session_id = $2, fired_seq = $3, spent = $4, ended_at = clock_timestamp()
             WHERE id = $1 AND status = 1
            """))
        {
            end.Parameters.Add(Bigint(shot.LaserId));
            end.Parameters.Add(Bigint(batch.SessionId));
            end.Parameters.Add(Integer(batch.Seq));
            end.Parameters.Add(Integer(spent));
            if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Laser {shot.LaserId} moved under its lock.");
            }
        }

        return new BanCaLaserFired(shot.LaserId, true, bet, killed);
    }

    /// <summary>
    /// A batch an earlier attempt applied, as its rows say. The fires it refused are the ones it did not charge; the escrow is
    /// read now — the seat writes nothing else of the session while it retries this batch.
    /// </summary>
    private async Task<BanCaWritten> ReadWrittenAsync(BanCaBatch batch, CancellationToken cancellationToken)
    {
        var charged = new List<long>();
        long staked = 0;
        var missed = new List<long>();
        var refunded = new List<BanCaRefund>();
        var caught = new List<BanCaCatch>();
        await using (var bullets = dataSource.CreateCommand(
            "SELECT bullet_id, bet, fired_seq, outcome, resolved_seq FROM game.banca_bullet WHERE session_id = $1 AND (fired_seq = $2 OR resolved_seq = $2)"))
        {
            bullets.Parameters.Add(Bigint(batch.SessionId));
            bullets.Parameters.Add(Integer(batch.Seq));
            await using var reader = await bullets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                var bet = reader.GetInt64(1);
                if (reader.GetInt32(2) == batch.Seq)
                {
                    charged.Add(id);
                    staked += bet;
                }

                if (!reader.IsDBNull(4) && reader.GetInt32(4) == batch.Seq)
                {
                    switch (reader.GetInt16(3))
                    {
                        case 1:
                            missed.Add(id);
                            break;
                        case 3:
                            refunded.Add(new BanCaRefund(id, bet));
                            break;
                    }
                }
            }
        }

        // Every fish the batch killed: a bullet's own catch, what came along with one, what a laser's beam killed, a frog's roar.
        var along = new List<BanCaAlong>();
        var roared = new List<(long BulletId, BanCaAlong Fish)>();
        var beams = new Dictionary<long, List<BanCaAlong>>();
        await using (var kills = dataSource.CreateCommand(
            "SELECT bullet_id, fish_id, fish_kind, bet, multiplier, won, cause_fish_id, laser_id, via, cannon_bullet_id, boost FROM game.banca_kill WHERE session_id = $1 AND seq = $2 ORDER BY killed_at, fish_id"))
        {
            kills.Parameters.Add(Bigint(batch.SessionId));
            kills.Parameters.Add(Integer(batch.Seq));
            await using var reader = await kills.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetInt16(8) == 4)
                {
                    caught.Add(new BanCaCatch(reader.GetInt64(9), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5))
                    {
                        Cannon = true,
                        Boost = reader.GetInt16(10),
                    });
                }
                else if (reader.GetInt16(8) == 3)
                {
                    roared.Add((reader.GetInt64(0), new BanCaAlong(null, reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5))));
                }
                else if (!reader.IsDBNull(7))
                {
                    var laserId = reader.GetInt64(7);
                    if (!beams.TryGetValue(laserId, out var beam))
                    {
                        beams[laserId] = beam = [];
                    }

                    beam.Add(new BanCaAlong(null, reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5)));
                }
                else if (!reader.IsDBNull(6))
                {
                    along.Add(new BanCaAlong(reader.GetInt64(6), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5)));
                }
                else
                {
                    caught.Add(new BanCaCatch(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt64(3), reader.GetInt32(4), reader.GetInt64(5)));
                }
            }
        }

        var granted = new List<BanCaLaser>();
        var firedHere = new Dictionary<long, long>();
        await using (var lasers = dataSource.CreateCommand(
            """
            SELECT id, squid_fish_id, bet, budget, expires_at, granted_session_id = $1 AND granted_seq = $2, fired_session_id = $1 AND fired_seq = $2
              FROM game.banca_laser
             WHERE (granted_session_id = $1 AND granted_seq = $2) OR (fired_session_id = $1 AND fired_seq = $2)
            """))
        {
            lasers.Parameters.Add(Bigint(batch.SessionId));
            lasers.Parameters.Add(Integer(batch.Seq));
            await using var reader = await lasers.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetBoolean(5))
                {
                    granted.Add(new BanCaLaser(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3), reader.GetFieldValue<DateTimeOffset>(4)));
                }

                if (!reader.IsDBNull(6) && reader.GetBoolean(6))
                {
                    firedHere[reader.GetInt64(0)] = reader.GetInt64(2);
                }
            }
        }

        // What its hits on the bosses won, and the jackpot they popped; the room, for its jackpot's share.
        var awards = new List<BanCaAwarded>();
        await using (var won = dataSource.CreateCommand(
            "SELECT bullet_id, boss_fish_id, kind, ordinal, chance_bp, rtp_bp, multiplier, bet, won FROM game.banca_award WHERE session_id = $1 AND seq = $2 ORDER BY won_at, bullet_id"))
        {
            won.Parameters.Add(Bigint(batch.SessionId));
            won.Parameters.Add(Integer(batch.Seq));
            await using var reader = await won.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var bulletId = reader.GetInt64(0);
                var kind = (BanCaAwardKind)reader.GetInt16(2);
                var award = new BanCaAward(kind, reader.GetInt16(3), reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetInt32(6))
                {
                    FromStage = batch.Hits.FirstOrDefault(hit => hit.BulletId == bulletId)?.Award?.FromStage,
                };
                awards.Add(new BanCaAwarded(bulletId, reader.GetInt64(1), award, reader.GetInt64(7), reader.GetInt64(8)));
            }
        }

        foreach (var (bulletId, fish) in roared)
        {
            along.Add(fish with { CauseFishId = awards.FirstOrDefault(award => award.BulletId == bulletId)?.BossFishId });
        }

        var pops = new List<BanCaPopped>();
        await using (var popped = dataSource.CreateCommand(
            """
            SELECT p.bullet_id, p.boss_fish_id, p.room_kind, p.cause, p.bet, p.amount, p.reseed, c.id, c.bet, c.bullets, c.expires_at
              FROM game.banca_pop AS p
              LEFT JOIN game.banca_cannon AS c ON c.pop_id = p.id
             WHERE p.session_id = $1 AND p.seq = $2
             ORDER BY p.id
            """))
        {
            popped.Parameters.Add(Bigint(batch.SessionId));
            popped.Parameters.Add(Integer(batch.Seq));
            await using var reader = await popped.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pops.Add(new BanCaPopped(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt16(2), (BanCaPopCause)reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6))
                {
                    // The gun as its pop granted it.
                    Cannon = reader.IsDBNull(7) ? null : new BanCaCannon(reader.GetInt64(7), reader.GetInt64(8), reader.GetInt32(9), 0, true, reader.GetFieldValue<DateTimeOffset>(10)),
                });
            }
        }

        // The frog gun's free bullets the batch fired, and those it resolved as misses.
        var cannonFired = new List<long>();
        await using (var shots = dataSource.CreateCommand(
            "SELECT bullet_id, fired_seq, outcome, resolved_seq FROM game.banca_cannon_shot WHERE session_id = $1 AND (fired_seq = $2 OR resolved_seq = $2)"))
        {
            shots.Parameters.Add(Bigint(batch.SessionId));
            shots.Parameters.Add(Integer(batch.Seq));
            await using var reader = await shots.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetInt32(1) == batch.Seq)
                {
                    cannonFired.Add(reader.GetInt64(0));
                }

                if (!reader.IsDBNull(3) && reader.GetInt32(3) == batch.Seq && reader.GetInt16(2) == 1)
                {
                    missed.Add(reader.GetInt64(0));
                }
            }
        }

        long contribution;
        short room;
        short gameId;
        await using (var share = dataSource.CreateCommand(
            $"""
            SELECT d.room_kind,
                   coalesce(sum(b.bet * {BossJackpots.ContributionBasisPoints} / 10000) FILTER (WHERE d.room_kind IN (3, 4) AND b.outcome IN (1, 2, 4, 5)), 0)::bigint,
                   d.game_id
              FROM game.banca_session AS s
              JOIN game.banca_desk AS d ON d.id = s.desk_id
              LEFT JOIN game.banca_bullet AS b ON b.session_id = s.id AND b.resolved_seq = $2
             WHERE s.id = $1
             GROUP BY d.room_kind, d.game_id
            """))
        {
            share.Parameters.Add(Bigint(batch.SessionId));
            share.Parameters.Add(Integer(batch.Seq));
            await using var reader = await share.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"No session {batch.SessionId}.");
            }

            room = reader.GetInt16(0);
            contribution = reader.GetInt64(1);
            gameId = reader.GetInt16(2);
        }

        // The batch's lasers in its order: fired here, with what their beams killed — or not fired (not the player's to fire).
        var fired = batch.Lasers
            .Select(shot => firedHere.TryGetValue(shot.LaserId, out var bet)
                ? new BanCaLaserFired(shot.LaserId, true, bet, beams.GetValueOrDefault(shot.LaserId) ?? [])
                : new BanCaLaserFired(shot.LaserId, false, 0, []))
            .ToList();

        var gunAfter = batch.CannonShots.Count > 0 || batch.Hits.Any(hit => hit.Cannon) || pops.Any(pop => pop.Cannon is not null)
            ? await ReadCannonAsync(dataSource.CreateCommand, batch.SessionId, cancellationToken).ConfigureAwait(false)
            : null;
        var cannonFiredSet = cannonFired.ToHashSet();
        var chargedSet = charged.ToHashSet();
        var resolved = missed.Concat(caught.Select(@catch => @catch.BulletId)).Concat(awards.Select(award => award.BulletId)).Concat(pops.Select(pop => pop.BulletId)).ToHashSet();
        var escrow = await ledger.FindBalanceAsync(AccountKind.BanCaSessionEscrow, batch.SessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Session {batch.SessionId} has no escrow.");
        return new BanCaWritten(
            batch.Seq,
            charged,
            [.. batch.Shots.Select(shot => shot.BulletId).Where(id => !chargedSet.Contains(id))],
            caught,
            missed,
            [.. batch.Hits.Select(hit => hit.BulletId).Where(id => !resolved.Contains(id))],
            refunded,
            staked,
            caught.Sum(@catch => @catch.Won) + along.Sum(victim => victim.Won) + fired.Sum(laser => laser.Killed.Sum(victim => victim.Won))
                + awards.Sum(award => award.Won) + pops.Sum(pop => pop.Amount),
            refunded.Sum(item => item.Bet),
            escrow)
        {
            Along = along,
            Granted = granted,
            Lasers = fired,
            Awards = awards,
            Pops = pops,
            Contribution = contribution,
            Room = room,
            GameId = gameId,
            CannonFired = cannonFired,
            CannonRefused = [.. batch.CannonShots.Where(id => !cannonFiredSet.Contains(id))],
            Cannon = gunAfter,
        };
    }

    /// <summary>
    /// The laser a player holds, not expired — the one its client's gun shows (docs/THIET-KE-BAN-CA.md §9.1: kept 24 hours,
    /// across leaving) — or null. One past its time is ended by the next grant; until then it is simply not held.
    /// </summary>
    public async Task<BanCaLaser?> ReadHeldLaserAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, squid_fish_id, bet, budget, expires_at FROM game.banca_laser WHERE player_id = $1 AND status = 1 AND expires_at > clock_timestamp()");
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BanCaLaser(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3), reader.GetFieldValue<DateTimeOffset>(4))
            : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Top-up
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Brings what the main account holds now into the escrow — all of it, read under its lock, one transaction — when the
    /// escrow can no longer pay the room's smallest bullet. Nothing in the main account: nothing moves (an amount of 0). Null:
    /// the session is closed, or another writer moved its top-ups.
    /// </summary>
    public async Task<BanCaTopUp?> TopUpAsync(long sessionId, CancellationToken cancellationToken)
    {
        var row = await ReadAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (row is not { Open: true })
        {
            return null;
        }

        var main = await MainOfAsync(row.PlayerId, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, sessionId, cancellationToken).ConfigureAwait(false);
        if (await ledger.GetBalanceAsync(main, cancellationToken).ConfigureAwait(false) == 0)
        {
            return new BanCaTopUp(0, await ledger.GetBalanceAsync(escrow, cancellationToken).ConfigureAwait(false));
        }

        var count = row.TopUpCount + 1;
        long amount = 0;
        long after = 0;
        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"banca:up:{sessionId}:{count}")),
                        TransactionKind.Bet,
                        new LedgerReference(LedgerReferenceKind.BanCaSession, sessionId),
                        string.Create(CultureInfo.InvariantCulture, $"{sessionId}|{row.PlayerId}|{count}"),
                        [main, escrow],
                        async (context, balances, inner) =>
                        {
                            amount = balances[main];
                            after = balances[escrow] + amount;
                            if (amount == 0)
                            {
                                throw new NothingMovedException();
                            }

                            await using var update = context.CreateCommand(
                                "UPDATE game.banca_session SET top_ups = top_ups + $3, top_up_count = $2 WHERE id = $1 AND status = 1 AND top_up_count = $2 - 1");
                            update.Parameters.Add(Bigint(sessionId));
                            update.Parameters.Add(Integer(count));
                            update.Parameters.Add(Bigint(amount));
                            if (await update.ExecuteNonQueryAsync(inner).ConfigureAwait(false) != 1)
                            {
                                throw new WriteRefusedException(BanCaWriteFailure.Stale);
                            }

                            return [new Posting(main, -amount), new Posting(escrow, amount)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);
            if (posted.Status == PostingStatus.AlreadyApplied)
            {
                // An earlier attempt of this very top-up committed: the session's sums say how much it brought.
                var again = await ReadAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException($"No session {sessionId}.");
                return new BanCaTopUp(again.TopUps - row.TopUps, await ledger.GetBalanceAsync(escrow, cancellationToken).ConfigureAwait(false));
            }

            return new BanCaTopUp(amount, after);
        }
        catch (NothingMovedException)
        {
            return new BanCaTopUp(0, await ledger.GetBalanceAsync(escrow, cancellationToken).ConfigureAwait(false));
        }
        catch (WriteRefusedException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Close
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Closes a session: every bullet still in flight is refunded (the client dropped it with the seat), and the whole escrow
    /// goes back to the main account — one transaction, paying back exactly what the session's own sums say the escrow holds.
    /// A session already closed (by an earlier attempt, or another closer) answers what it paid back then.
    /// </summary>
    public async Task<BanCaClosed> CloseAsync(long sessionId, CancellationToken cancellationToken)
    {
        var row = await ReadAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException($"No session {sessionId}.");
        if (!row.Open)
        {
            return new BanCaClosed(sessionId, row.CashedOut ?? 0, [], ClosedBefore: true);
        }

        var viaLedger = true;
        for (var attempt = 1; attempt <= PathAttempts; attempt++)
        {
            try
            {
                return viaLedger
                    ? await CloseThroughLedgerAsync(row, cancellationToken).ConfigureAwait(false)
                    : await CloseWithoutMoneyAsync(sessionId, cancellationToken).ConfigureAwait(false);
            }
            catch (NothingMovedException)
            {
                viaLedger = false;
            }
            catch (MoneyMovedException)
            {
                viaLedger = true;
            }
            catch (WriteRefusedException)
            {
                break;
            }
        }

        var closed = await ReadAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return closed is { Open: false }
            ? new BanCaClosed(sessionId, closed.CashedOut ?? 0, [], ClosedBefore: true)
            : throw new InvalidOperationException($"Session {sessionId}: its money kept moving between the two ways to close it.");
    }

    private async Task<BanCaClosed> CloseThroughLedgerAsync(BanCaSessionRow row, CancellationToken cancellationToken)
    {
        IReadOnlyList<BanCaRefund> refunded = [];
        long paidBack = 0;
        var posted = await WithSameKeyAsync(
                ct => ledger.PostWithinAsync(
                    IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"banca:out:{row.Id}")),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.BanCaSession, row.Id),
                    string.Create(CultureInfo.InvariantCulture, $"{row.Id}|{row.PlayerId}"),
                    async (context, inner) =>
                    {
                        (refunded, paidBack) = await EndAsync(context.CreateCommand, row.Id, inner).ConfigureAwait(false);
                        if (paidBack == 0)
                        {
                            throw new NothingMovedException();
                        }

                        // The escrow gives back what the sums say it holds: holding less, the ledger refuses the close (its balance
                        // never goes below nothing); holding more — a bug — what is left stays in it, for the reconciliation.
                        var main = await context.EnsureAccountAsync(AccountKind.PlayerMain, row.PlayerId, inner).ConfigureAwait(false);
                        var escrow = await context.EnsureAccountAsync(AccountKind.BanCaSessionEscrow, row.Id, inner).ConfigureAwait(false);
                        var house = await context.EnsureAccountAsync(AccountKind.HouseCapital, null, inner).ConfigureAwait(false);
                        var given = refunded.Sum(item => item.Bet);
                        return [new Posting(house, -given), new Posting(escrow, given - paidBack), new Posting(main, paidBack)];
                    },
                    ct),
                cancellationToken)
            .ConfigureAwait(false);
        if (posted.Status == PostingStatus.AlreadyApplied)
        {
            // An earlier attempt of this close committed: the row says what it paid back.
            throw new WriteRefusedException(BanCaWriteFailure.Closed);
        }

        return new BanCaClosed(row.Id, paidBack, refunded, ClosedBefore: false);
    }

    private async Task<BanCaClosed> CloseWithoutMoneyAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var (refunded, paidBack) = await EndAsync(sql => new NpgsqlCommand(sql, connection, transaction), sessionId, cancellationToken).ConfigureAwait(false);
        if (paidBack != 0)
        {
            throw new MoneyMovedException();
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new BanCaClosed(sessionId, 0, refunded, ClosedBefore: false);
    }

    /// <summary>
    /// A close's writes: the session locked and open; its bullets in flight refunded as one last batch; the session closed
    /// with what goes back — what its sums say the escrow holds, and the refunds.
    /// </summary>
    private static async Task<(IReadOnlyList<BanCaRefund> Refunded, long PaidBack)> EndAsync(
        Func<string, NpgsqlCommand> commandOf, long sessionId, CancellationToken cancellationToken)
    {
        int seq;
        long holds;
        await using (var session = commandOf(
            "SELECT status, batch_seq, buy_in + top_ups - staked + won + refunded FROM game.banca_session WHERE id = $1 FOR UPDATE"))
        {
            session.Parameters.Add(Bigint(sessionId));
            await using var reader = await session.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetInt16(0) != 1)
            {
                throw new WriteRefusedException(BanCaWriteFailure.Closed);
            }

            seq = reader.GetInt32(1);
            holds = reader.GetInt64(2);
        }

        var refunded = new List<BanCaRefund>();
        await using (var refund = commandOf(
            "UPDATE game.banca_bullet SET outcome = 3, resolved_seq = $2 WHERE session_id = $1 AND outcome IS NULL RETURNING bullet_id, bet"))
        {
            refund.Parameters.Add(Bigint(sessionId));
            refund.Parameters.Add(Integer(seq + 1));
            await using var reader = await refund.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                refunded.Add(new BanCaRefund(reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        var given = refunded.Sum(item => item.Bet);
        var last = seq;
        if (refunded.Count > 0)
        {
            last = seq + 1;
            await InsertBatchRowAsync(
                    commandOf,
                    sessionId,
                    last,
                    (0, 0),
                    0,
                    (0, 0, 0),
                    (refunded.Count, given),
                    HashOf(string.Create(CultureInfo.InvariantCulture, $"banca:out:{sessionId}")),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // The frog gun ends with its session: its free bullets still in flight are dropped, never refunded (docs §10.1).
        await using (var dropped = commandOf("UPDATE game.banca_cannon_shot SET outcome = 3, resolved_seq = $2 WHERE session_id = $1 AND outcome IS NULL"))
        {
            dropped.Parameters.Add(Bigint(sessionId));
            dropped.Parameters.Add(Integer(last));
            await dropped.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var ended = commandOf("UPDATE game.banca_cannon SET status = 2, ended_at = clock_timestamp() WHERE session_id = $1 AND status = 1"))
        {
            ended.Parameters.Add(Bigint(sessionId));
            await ended.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var paidBack = holds + given;
        await using (var close = commandOf(
            """
            UPDATE game.banca_session
               SET status = 2, batch_seq = $3, refunded = refunded + $4, cashed_out = $5, closed_at = clock_timestamp(),
                   last_batch_at = CASE WHEN $3 > $2 THEN clock_timestamp() ELSE last_batch_at END
             WHERE id = $1 AND status = 1 AND batch_seq = $2
            """))
        {
            close.Parameters.Add(Bigint(sessionId));
            close.Parameters.Add(Integer(seq));
            close.Parameters.Add(Integer(last));
            close.Parameters.Add(Bigint(given));
            close.Parameters.Add(Bigint(paidBack));
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new WriteRefusedException(BanCaWriteFailure.Stale);
            }
        }

        return (refunded, paidBack);
    }

    private static async Task InsertBatchRowAsync(
        Func<string, NpgsqlCommand> commandOf,
        long sessionId,
        int seq,
        (int Count, long Amount) shots,
        int refused,
        (int Count, int Caught, long Won) hits,
        (int Count, long Amount) refunds,
        byte[] intentHash,
        CancellationToken cancellationToken)
    {
        await using var row = commandOf(
            """
            INSERT INTO game.banca_batch (session_id, seq, shots, staked, refused, hits, caught, won, refunds, refunded, intent_hash)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            """);
        row.Parameters.Add(Bigint(sessionId));
        row.Parameters.Add(Integer(seq));
        row.Parameters.Add(Integer(shots.Count));
        row.Parameters.Add(Bigint(shots.Amount));
        row.Parameters.Add(Integer(refused));
        row.Parameters.Add(Integer(hits.Count));
        row.Parameters.Add(Integer(hits.Caught));
        row.Parameters.Add(Bigint(hits.Won));
        row.Parameters.Add(Integer(refunds.Count));
        row.Parameters.Add(Bigint(refunds.Amount));
        row.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = intentHash });
        await row.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Holding a seat, and the sweep of abandoned ones
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The seat's socket is there: the session is held <paramref name="heldFor"/> from now (the database's clock).</summary>
    public async Task<bool> HoldAsync(long sessionId, TimeSpan heldFor, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE game.banca_session SET held_until = clock_timestamp() + $2 * interval '1 millisecond' WHERE id = $1 AND status = 1");
        command.Parameters.Add(Bigint(sessionId));
        command.Parameters.Add(Bigint((long)heldFor.TotalMilliseconds));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Open sessions nobody holds any more (the socket gone past its grace, or its host dead): any host may close them.</summary>
    public async Task<IReadOnlyList<long>> ReadAbandonedAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id FROM game.banca_session WHERE status = 1 AND held_until < clock_timestamp() ORDER BY held_until LIMIT $1");
        command.Parameters.Add(Integer(limit));
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------------------------------

    public Task<BanCaSessionRow?> ReadAsync(long sessionId, CancellationToken cancellationToken) =>
        ReadOneAsync($"SELECT {SessionColumns} FROM game.banca_session AS s WHERE s.id = $1", Bigint(sessionId), cancellationToken);

    public Task<BanCaSessionRow?> FindOpenAsync(long playerId, CancellationToken cancellationToken) =>
        ReadOneAsync($"SELECT {SessionColumns} FROM game.banca_session AS s WHERE s.player_id = $1 AND s.status = 1", Bigint(playerId), cancellationToken);

    public Task<BanCaSessionRow?> FindByTicketAsync(byte[] ticketHash, CancellationToken cancellationToken) =>
        ReadOneAsync(
            $"SELECT {SessionColumns} FROM game.banca_session AS s WHERE s.ticket_hash = $1",
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = ticketHash },
            cancellationToken);

    /// <summary>The open sessions of a desk, by seat: whom its seats show (2002's <c>lu</c>, 2003) and what each holds.</summary>
    public async Task<IReadOnlyList<BanCaSeatRow>> ReadSeatsAsync(long deskId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.seat, s.player_id, p.display_name, s.buy_in + s.top_ups - s.staked + s.won + s.refunded, p.avatar_id
              FROM game.banca_session AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.desk_id = $1 AND s.status = 1
             ORDER BY s.seat
            """);
        command.Parameters.Add(Bigint(deskId));
        var seats = new List<BanCaSeatRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            seats.Add(new BanCaSeatRow(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetString(3), reader.GetInt64(4))
            {
                AvatarId = reader.IsDBNull(5) ? null : reader.GetInt16(5),
            });
        }

        return seats;
    }

    /// <summary>
    /// The fish of a desk caught from <paramref name="fromFishId"/> on — any host's catches: a desk reads those of its recent
    /// phases (fish ids rise with the phases, docs §2.4), through the catches' key.
    /// </summary>
    public async Task<IReadOnlyList<long>> ReadKillsAsync(long deskId, long fromFishId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT fish_id FROM game.banca_kill WHERE desk_id = $1 AND fish_id >= $2");
        command.Parameters.Add(Bigint(deskId));
        command.Parameters.Add(Bigint(fromFishId));
        var kills = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            kills.Add(reader.GetInt64(0));
        }

        return kills;
    }

    /// <summary>A session's bullets still in flight: what a host that takes the seat over must know of (docs/THIET-KE-BAN-CA.md §8).</summary>
    public async Task<IReadOnlyList<BanCaRefund>> ReadFlyingAsync(long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT bullet_id, bet FROM game.banca_bullet WHERE session_id = $1 AND outcome IS NULL ORDER BY bullet_id");
        command.Parameters.Add(Bigint(sessionId));
        var flying = new List<BanCaRefund>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            flying.Add(new BanCaRefund(reader.GetInt64(0), reader.GetInt64(1)));
        }

        return flying;
    }

    private async Task<BanCaSessionRow?> ReadOneAsync(string sql, NpgsqlParameter parameter, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new BanCaSessionRow(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt16(16),
            reader.GetInt16(4),
            reader.GetInt16(5) == 1,
            reader.GetInt32(6),
            reader.GetInt64(7),
            reader.GetInt64(8),
            reader.GetInt32(9),
            reader.GetInt64(10),
            reader.GetInt64(11),
            reader.GetInt64(12),
            reader.IsDBNull(13) ? null : reader.GetInt64(13),
            reader.GetFieldValue<DateTimeOffset>(14),
            reader.GetFieldValue<DateTimeOffset>(15));
    }

    /// <summary>
    /// The ledger key of a version's room jackpot seed. Thiềm Thừ's rooms keep the key they were seeded under in production,
    /// <c>banca:seed:&lt;room&gt;</c>; another version's names its game id too, <c>banca:seed:&lt;game&gt;:&lt;room&gt;</c> — room 3 of two
    /// versions under one key would be one seed for two jackpots. A god's jackpot (V605) names its pot after them,
    /// <c>banca:seed:&lt;game&gt;:&lt;room&gt;:&lt;pot&gt;</c>; a room's one jackpot names none, its key unchanged. Its twin in SQL: <see cref="SeedKeySql(string, string, string)"/>.
    /// </summary>
    internal static string SeedKeyOf(short gameId, RoomKind room) => SeedKeyOf(gameId, room, BanCaPot.Room);

    /// <summary><see cref="SeedKeyOf(short, RoomKind)"/> of jackpot <paramref name="pot"/> of the room.</summary>
    internal static string SeedKeyOf(short gameId, RoomKind room, BanCaPot pot)
    {
        ThrowIfNoVersion(gameId);
        var key = gameId == BanCaThiemThuRules.GameId
            ? string.Create(CultureInfo.InvariantCulture, $"banca:seed:{(short)room}")
            : string.Create(CultureInfo.InvariantCulture, $"banca:seed:{gameId}:{(short)room}");
        return pot == BanCaPot.Room ? key : string.Create(CultureInfo.InvariantCulture, $"{key}:{(short)pot}");
    }

    /// <summary><see cref="SeedKeyOf(short, RoomKind)"/> in SQL, of a game id and a room column of the same row (a jackpot's): what the reconciliation reads.</summary>
    internal static string SeedKeySql(string gameId, string room) =>
        $"(CASE WHEN {gameId} = {BanCaThiemThuRules.GameId} THEN format('banca:seed:%s', {room}) ELSE format('banca:seed:%s:%s', {gameId}, {room}) END)";

    /// <summary>
    /// <see cref="SeedKeyOf(short, RoomKind, BanCaPot)"/> in SQL, of a game id, a room and a pot column of the same row (a jackpot's): for pot 0
    /// the key of <see cref="SeedKeySql(string, string)"/>.
    /// </summary>
    internal static string SeedKeySql(string gameId, string room, string pot) =>
        $"(CASE WHEN {pot} = 0 THEN {SeedKeySql(gameId, room)} ELSE format('%s:%s', {SeedKeySql(gameId, room)}, {pot}) END)";

    /// <summary>A version the family knows (<see cref="BanCaVersions.All"/>), or the call stops here: no game id is assumed.</summary>
    private static void ThrowIfNoVersion(short gameId)
    {
        if (!BanCaVersions.All.Contains(gameId))
        {
            throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Bắn Cá has this game id.");
        }
    }

    /// <summary>The game id of a desk: its version, written when it opened and never changed.</summary>
    private async Task<short> ReadDeskGameIdAsync(long deskId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game_id FROM game.banca_desk WHERE id = $1");
        command.Parameters.Add(Bigint(deskId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"No desk {deskId}.");
    }

    /// <summary>
    /// A desk's version and room, and its room's jackpots that are full somewhere (the gods', <see cref="BanCaPotRow.FullAt"/>) — none in a
    /// room that is no room of the gods. Both written once and never changed (trg_banca_desk_guard; game.banca_jackpot by migrations only).
    /// </summary>
    private async Task<(short GameId, short Room, IReadOnlyList<BanCaPotRow> Pots)> ReadDeskPotsAsync(long deskId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT d.game_id, d.room_kind, j.pot_kind, j.seed, j.full_at
              FROM game.banca_desk AS d
              LEFT JOIN game.banca_jackpot AS j ON j.game_id = d.game_id AND j.room_kind = d.room_kind AND j.full_at IS NOT NULL
             WHERE d.id = $1
             ORDER BY j.pot_kind
            """);
        command.Parameters.Add(Bigint(deskId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        (short GameId, short Room)? desk = null;
        var pots = new List<BanCaPotRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            desk = (reader.GetInt16(0), reader.GetInt16(1));
            if (!reader.IsDBNull(2))
            {
                pots.Add(new BanCaPotRow((BanCaPot)reader.GetInt16(2), reader.GetInt64(3), reader.GetInt64(4)));
            }
        }

        return desk is { } found ? (found.GameId, found.Room, pots) : throw new InvalidOperationException($"No desk {deskId}.");
    }

    /// <summary>
    /// Whether a jackpot of the gods of the batch's room holds less than where it is full, read without a lock in the ordinary path's
    /// transaction: a batch that would put its bullets' share into one is the ledger's. One that fills between this read and the COMMIT
    /// leaves the house that batch's share (at most a batch's; the portal lead's D2 of 2026-12-15, docs/THIET-KE-BAN-CA.md §10).
    /// </summary>
    private static async Task<bool> AnyGodJackpotBelowFullAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, BanCaWritten applied, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.banca_jackpot AS j
                             LEFT JOIN ledger.account AS a ON a.kind = {(short)AccountKind.JackpotReal} AND a.owner_id = {BanCaGame.JackpotOwnerSql("j.game_id", "j.room_kind", "j.pot_kind")}
                            WHERE j.game_id = $1 AND j.room_kind = $2 AND j.full_at IS NOT NULL AND coalesce(a.balance, 0) < j.full_at)
            """,
            connection,
            transaction);
        command.Parameters.Add(Smallint(applied.GameId));
        command.Parameters.Add(Smallint(applied.Room));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static BanCaDeskRow ReadDesk(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt16(1),
        (RoomKind)reader.GetInt16(2),
        reader.GetInt64(3),
        reader.GetFieldValue<DateTimeOffset>(4),
        reader.GetFieldValue<DateTimeOffset>(5),
        reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6));

    private async Task<AccountId> MainOfAsync(long playerId, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        return mains.TryGetValue(playerId, out var main) ? main : throw new InvalidOperationException($"Player {playerId} has no main account.");
    }

    private async Task<long> NextSessionIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.banca_session_id_seq')");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task EnsureNoneOpenAsync(LedgerTransactionContext context, long playerId, CancellationToken cancellationToken)
    {
        await using var open = context.CreateCommand("SELECT EXISTS (SELECT 1 FROM game.banca_session WHERE player_id = $1 AND status = 1)");
        open.Parameters.Add(Bigint(playerId));
        if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
        {
            throw new OpenRefusedException(BanCaOpenRefusal.AlreadyOpen);
        }
    }

    private static async Task EnsureLiveAsync(LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var login = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")})
            """);
        login.Parameters.Add(Bigint(loginId));
        login.Parameters.Add(Bigint(playerId));
        login.Parameters.Add(Timestamp(now));
        login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            throw new OpenRefusedException(BanCaOpenRefusal.SessionEnded);
        }
    }

    private static async Task InsertSessionAsync(LedgerTransactionContext context, long id, BanCaOpenRequest request, long buyIn, DateOnly day, CancellationToken cancellationToken)
    {
        await using var insert = context.CreateCommand(
            $"""
            INSERT INTO game.banca_session (id, game_id, player_id, login_id, desk_id, seat, ticket_hash, buy_in, held_until, business_day)
            SELECT $1, d.game_id, $2, $3, $4, $5, $6, $7, clock_timestamp() + $8 * interval '1 millisecond', $9
              FROM game.banca_desk AS d
             WHERE d.id = $4 AND {GameSwitchStore.IsOpen("d.game_id")}
            """);
        insert.Parameters.Add(Bigint(id));
        insert.Parameters.Add(Bigint(request.PlayerId));
        insert.Parameters.Add(Bigint(request.LoginId));
        insert.Parameters.Add(Bigint(request.DeskId));
        insert.Parameters.Add(Smallint(request.Seat));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = request.TicketHash });
        insert.Parameters.Add(Bigint(buyIn));
        insert.Parameters.Add(Bigint((long)request.HeldFor.TotalMilliseconds));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new OpenRefusedException(BanCaOpenRefusal.Closed);
        }
    }

    /// <summary>
    /// The ledger's "retry with the SAME key" (<see cref="ILedger"/>; CLAUDE.md rule 10): a few times, the same request. Still
    /// not known: the exception goes to the caller, and the rows say whether it applied.
    /// </summary>
    private async Task<PostingResult> WithSameKeyAsync(Func<CancellationToken, Task<PostingResult>> post, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await post(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < UnknownOutcomeAttempts && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                await Task.Delay(UnknownOutcomePause, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static byte[] HashOf(string intent) => SHA256.HashData(Encoding.UTF8.GetBytes(intent));

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Bigints(long[] values) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter NullableBigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter NullableInteger(int? value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter Smallints(short[] values) => new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    [LoggerMessage(Level = LogLevel.Error, Message = "Bắn Cá session {SessionId} batch {Seq}: its key is applied with other content (transaction {TransactionId}); that one stands")]
    private static partial void LogConflict(ILogger logger, long sessionId, int seq, long transactionId);

    /// <summary>The batch, top-up or close finds nothing to move: the ledger takes no transaction of nothing; the work rolls back.</summary>
    private sealed class NothingMovedException : Exception;

    /// <summary>The ordinary path found money to move after all: it rolls back, and the ledger's path runs.</summary>
    private sealed class MoneyMovedException : Exception;

    /// <summary>This very batch is written already (same session, number and content): the work rolls back, the rows are read.</summary>
    private sealed class AppliedBeforeException : Exception;

    /// <summary>The session is not where the writer read it: the work rolls back, nothing applies.</summary>
    private sealed class WriteRefusedException(BanCaWriteFailure failure) : Exception($"The batch was refused: {failure}.")
    {
        public BanCaWriteFailure Failure { get; } = failure;
    }

    /// <summary>The session was refused before it wrote anything: the work rolls back, the ledger applies nothing.</summary>
    private sealed class OpenRefusedException(BanCaOpenRefusal refusal) : Exception($"The session was refused: {refusal}.")
    {
        public BanCaOpenRefusal Refusal { get; } = refusal;
    }
}
