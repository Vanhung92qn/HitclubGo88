using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The mail of a player's finished deposit or withdrawal request (News &amp; Mail lane, Phase 3; V484): the words follow the Nạp/Rút
/// lane's rules (no "duyệt", "tiền"/"đ", the MoneyCode, never the id); against real PostgreSQL a withdrawal done, a withdrawal refused, a
/// deposit refused and a request not carried out each get exactly one mail — the operator's note of the last never shown — and a deposit
/// done, a stuck request, an admin's own order and a request that ended before the feature started get none.
/// </summary>
public sealed partial class LobbyMoneyMailTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string OperatorNote = "Từ chối: người chơi không có ví chính.";

    // ---------------------------------------------------------------------------------------------------
    // The words
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Each_end_gets_its_mail_and_a_deposit_done_gets_none_here()
    {
        Assert.Equal(MoneyResultKind.WithdrawalDone, MoneyResultMail.KindOf(-500_000, 2, 1));
        Assert.Null(MoneyResultMail.KindOf(500_000, 2, 1)); // the Nạp/Rút lane mails it with its coins
        Assert.Equal(MoneyResultKind.WithdrawalRefused, MoneyResultMail.KindOf(-500_000, 3, 2));
        Assert.Equal(MoneyResultKind.DepositRefused, MoneyResultMail.KindOf(500_000, 3, 2));
        Assert.Equal(MoneyResultKind.NotCarriedOut, MoneyResultMail.KindOf(500_000, 3, 1));
        Assert.Null(MoneyResultMail.KindOf(-500_000, 4, 1)); // stuck: an operator's
        Assert.Null(MoneyResultMail.KindOf(-500_000, 1, 1)); // not finished
    }

    [Fact]
    public void The_words_say_tien_and_d_the_code_and_never_an_approval()
    {
        var code = MoneyCode.Of(42);
        var all = new[]
        {
            MoneyResultMail.Of(MoneyResultKind.WithdrawalDone, code, -1_500_000, null, 2_250_000),
            MoneyResultMail.Of(MoneyResultKind.WithdrawalRefused, code, -1_500_000, "Sai số tài khoản.", null),
            MoneyResultMail.Of(MoneyResultKind.DepositRefused, code, 1_500_000, "  Chưa nhận được tiền  ", null),
            MoneyResultMail.Of(MoneyResultKind.NotCarriedOut, code, 1_500_000, OperatorNote, null),
        };

        foreach (var (title, content) in all)
        {
            var words = title + " " + content;
            Assert.DoesNotContain("duyệt", words, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(Xu(), words);
            Assert.Contains($"Mã giao dịch: {code}.", content, StringComparison.Ordinal);
            Assert.Contains("1.500.000đ", content, StringComparison.Ordinal); // the amount without its sign
            Assert.DoesNotContain("#", content, StringComparison.Ordinal); // never "#id": the count of orders is not shown
        }

        Assert.Equal("Rút tiền thành công", all[0].Title);
        Assert.Contains("Số dư sau giao dịch: 2.250.000đ.", all[0].Content, StringComparison.Ordinal);
        Assert.Contains("Lý do: Sai số tài khoản. Số tiền đã được hoàn lại vào tài khoản của bạn.", all[1].Content, StringComparison.Ordinal);
        Assert.EndsWith("Lý do: Chưa nhận được tiền.", all[2].Content, StringComparison.Ordinal);
        Assert.DoesNotContain("ví chính", all[3].Content, StringComparison.Ordinal); // the operator's note is never shown
        Assert.DoesNotContain("Lý do", MoneyResultMail.Of(MoneyResultKind.DepositRefused, code, 1_000, "   ", null).Content, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------
    // The worker, on real PostgreSQL
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_finished_request_is_mailed_once_and_the_others_never()
    {
        // The marker is the exactly-once guarantee: dropping its PK turns the re-run assertion RED.
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await PlayerAsync(db);

        var done = await RequestAsync(db, player, -500_000, status: 2, decision: 1, note: null, balanceAfter: 1_200_000);
        var refusedOut = await RequestAsync(db, player, -300_000, status: 3, decision: 2, note: "Sai số tài khoản.", balanceAfter: null);
        var refusedIn = await RequestAsync(db, player, 700_000, status: 3, decision: 2, note: "Chưa nhận được tiền", balanceAfter: null);
        var notCarried = await RequestAsync(db, player, 900_000, status: 3, decision: 1, note: OperatorNote, balanceAfter: null);
        // None of these: a deposit done, a stuck withdrawal, an admin's own refused order, a withdrawal done before the start.
        await RequestAsync(db, player, 800_000, status: 2, decision: 1, note: null, balanceAfter: 2_000_000);
        await RequestAsync(db, player, -100_000, status: 4, decision: 1, note: "Kẹt: cần người vận hành xem.", balanceAfter: null);
        await RequestAsync(db, player, -50_000, status: 3, decision: null, note: "Từ chối: ví chính không đủ tiền để trừ.", balanceAfter: null, source: 1);
        await RequestAsync(db, player, -60_000, status: 2, decision: 1, note: null, balanceAfter: 10, endedBeforeTheStart: true);

        var service = new LobbyMoneyMailService(new LobbyMoneyMailStore(db.App), new FakeTimeProvider(), NullLogger<LobbyMoneyMailService>.Instance);
        Assert.Equal(4, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct)); // each once.

        Assert.Equal(
            [
                (done, 1, "Rút tiền thành công"),
                (refusedOut, 2, "Yêu cầu rút tiền bị từ chối"),
                (refusedIn, 3, "Yêu cầu nạp tiền bị từ chối"),
                (notCarried, 4, "Yêu cầu nạp tiền chưa thực hiện được"),
            ],
            await MailedAsync(db));
        Assert.Equal(4L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player} AND content LIKE '%ví chính%'"));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM lobby.mail WHERE player_id = {player} AND content LIKE '%Mã giao dịch: {MoneyCode.Of(refusedOut)}.%Số tiền đã được hoàn lại%'"));

        // The bell: the inbox counts four unread.
        Assert.Equal(4, (await new LobbyMailbox(db.App).ReadInboxAsync(player, Ct)).Unread);
    }

    [Fact]
    public async Task Two_passes_that_read_the_same_request_mail_it_once()
    {
        // A sequential re-run never reads a mailed request (its read skips them); two passes racing both do — only the marker's PK
        // stops the second mail. Dropping it turns this RED.
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await PlayerAsync(db);
        await RequestAsync(db, player, -500_000, status: 2, decision: 1, note: null, balanceAfter: 1_200_000);
        var store = new LobbyMoneyMailStore(db.App);
        var request = Assert.Single(await store.ReadDueAsync(Ct)); // both passes read it before either sent

        Assert.True(await store.SendAsync(request, Ct));
        Assert.False(await store.SendAsync(request, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player}"));
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"\bxu\b", RegexOptions.IgnoreCase)]
    private static partial Regex Xu();

    private static async Task<long> PlayerAsync(TestDatabase db)
    {
        const long id = 7_000_000_001;
        await using var command = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ($1, 1, 'player' || $1, 'nguoichoi', repeat('h', 20), 'cdmmbbbb', text2ltree($1::text))
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    // A request as the Nạp/Rút lane leaves it at its end, within its CHECKs (V475–V478): a player's own (source 2) has a requester, a bank
    // and a decision; an admin's own (source 1) none of them.
    private static async Task<long> RequestAsync(
        TestDatabase db, long player, long amount, short status, short? decision, string? note, long? balanceAfter, short source = 2,
        bool endedBeforeTheStart = false)
    {
        var request = source == 2;
        var endedAt = endedBeforeTheStart ? "(SELECT since FROM game.lobby_money_mail_start) - interval '1 hour'" : "clock_timestamp()";
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.admin_money_adjust
                (request_id, player_id, amount, reason, source, requested_by, created_by, status, balance_after, done_at, note,
                 decision, decided_by, decided_at, bank_key)
            VALUES (gen_random_uuid(), $1, $2, 'test', $3, {(request ? "$1" : "NULL")}, 'test', $4, $5, {endedAt}, $6,
                    $7, {(decision is null ? "NULL" : "'admin:owner'")}, {(decision is null ? "NULL" : "clock_timestamp()")},
                    {(request ? "'vietcombank'" : "NULL")})
            RETURNING id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = source });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = status });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)balanceAfter ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = decision is { } d ? (object)d : DBNull.Value });
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<List<(long Request, int Kind, string Title)>> MailedAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            "SELECT m.adjust_id, m.kind, l.title FROM game.lobby_money_mail AS m JOIN lobby.mail AS l ON l.id = m.mail_id ORDER BY m.adjust_id");
        var mailed = new List<(long, int, string)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            mailed.Add((reader.GetInt64(0), reader.GetInt16(1), reader.GetString(2)));
        }

        return mailed;
    }
}
