using System.Reflection;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Maintenance;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The operations bot's words (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, <see cref="OpsAlertWords"/>): every kind the pages' verdicts can
/// warn of has Vietnamese words — a kind added to a verdict and not to the words is caught here, before it is told in English — written
/// with the pages' numbers (vi-VN) and thresholds; a round's message says it all in its first line, the most urgent first, the ended
/// last, in Vietnam's time, within Telegram's 4096 characters.
/// </summary>
public sealed class OpsAlertWordsTests
{
    private static readonly OpsWordsContext Context = new(DockerMeasured: true, Cores: 8);
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    public static TheoryData<string, string> EveryKind()
    {
        var data = new TheoryData<string, string>();
        foreach (var (source, kind) in Kinds())
        {
            data.Add(source, kind);
        }

        return data;
    }

    // Every alert kind the two verdicts declare (their public constants named …Kind), with the page it belongs to.
    private static List<(string Source, string Kind)> Kinds() =>
    [
        .. new[] { (OpsAlertPolicy.MaintenanceSource, typeof(MaintenanceVerdict)), (OpsAlertPolicy.ServerSource, typeof(ServerVerdict)) }
            .SelectMany(page => page.Item2.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.Name.EndsWith("Kind", StringComparison.Ordinal))
                .Select(f => (page.Item1, (string)f.GetRawConstantValue()!))),
    ];

    [Theory]
    [MemberData(nameof(EveryKind))]
    public void Every_kind_a_verdict_can_warn_of_has_Vietnamese_words(string source, string kind)
    {
        Assert.Contains(kind, OpsAlertWords.Known[source]);
        var words = OpsAlertWords.Of(source, new MaintenanceAlertLine("urgent", kind, "chat_message", 12.5, 3, "ENGLISH FALLBACK"), Context);
        Assert.NotEqual("ENGLISH FALLBACK", words);
        Assert.DoesNotContain("ENGLISH", words, StringComparison.Ordinal);
    }

    [Fact]
    public void The_words_count_every_kind_of_both_pages()
    {
        // The data above saw both pages, and a kind each is known to have (a reflection that read nothing would pass the theory).
        var kinds = Kinds().Select(k => k.Kind).ToList();
        Assert.Contains(MaintenanceVerdict.CompactionFailedKind, kinds);
        Assert.Contains(ServerVerdict.MemoryLowKind, kinds);
        Assert.Equal(OpsAlertWords.Known.Values.Sum(k => k.Count), kinds.Count);
    }

    [Fact]
    public void An_alert_reads_as_its_page_writes_it_numbers_and_thresholds_included()
    {
        Assert.Equal(
            "Ổ đĩa đã dùng 85,04 % (đã trừ build cache lấy lại được) — quá 85 %.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("urgent", MaintenanceVerdict.DiskKind, null, 85.04, null, "x"), Context));
        Assert.Equal(
            "Ổ đĩa đã dùng 80,0 % (tính cả build cache: không đo được Docker) — quá 70 %.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.DiskKind, null, 80, null, "x"), Context with { DockerMeasured = false }));
        Assert.Equal(
            "Lần nén gần nhất hỏng (PostgresException 23503): xem log worker.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("urgent", MaintenanceVerdict.CompactionFailedKind, "PostgresException 23503", null, null, "x"), Context));
        Assert.Equal(
            "Lượt nén sổ cái (P7b) bắt đầu 6,1 giờ trước, chưa xong, không phiên nào giữ khoá nén: đã chết giữa chừng. Xem log worker.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("urgent", MaintenanceVerdict.CompactionDiedKind, null, null, 366, "x"), Context));
        Assert.Equal(
            "Không có lượt dọn \"Chat Tài Xỉu\" thật nào trong 26 giờ qua (lịch 05:15).",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.RetentionStaleKind, "chat_message", null, null, "x"), Context));
        Assert.Equal(
            "Cơ sở dữ liệu tăng 1,25 GB mỗi ngày (quá 0,5 GB/ngày).",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.DbGrowthKind, null, null, 1_250_000_000, "x"), Context));
        Assert.Equal(
            "Lệnh \"Dọn dữ liệu\" ở trang Tác vụ nền đã chờ 15,1 phút (quá 15): không worker nào nhận lệnh. Xem worker.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.OrderWaitingKind, "retention", null, 15.1, "x"), Context));
        Assert.Equal(
            "Lệnh \"Nén sổ cái (P7b)\" ở trang Tác vụ nền mất worker giữa chừng (3 giờ trước): xem log worker và lần chạy của tác vụ.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.OrderLostKind, "compaction", null, 3, "x"), Context));
        Assert.Equal(
            "Lịch \"Nén sổ cái (P7b)\" đang tạm dừng (50 giờ): không chạy lượt theo lịch nào tới khi bấm Chạy tiếp ở trang Tác vụ nền.",
            OpsAlertWords.Of(OpsAlertPolicy.MaintenanceSource, new("warning", MaintenanceVerdict.TaskPausedKind, "compaction", null, 50, "x"), Context));
        Assert.Equal(
            "RAM chỉ còn trống 4,6 % (ngưỡng 10 % · 5 %).",
            OpsAlertWords.Of(OpsAlertPolicy.ServerSource, new("urgent", ServerVerdict.MemoryLowKind, null, 4.56, null, "x"), Context));
        Assert.Equal(
            "Tải 15 phút 17,5 trên 8 nhân (quá 2 lần số nhân).",
            OpsAlertWords.Of(OpsAlertPolicy.ServerSource, new("warning", ServerVerdict.LoadHighKind, null, null, 17.5, "x"), Context));
        Assert.Equal(
            "platform-api-1 (API & đăng nhập) đang khởi động lại liên tục.",
            OpsAlertWords.Of(OpsAlertPolicy.ServerSource, new("urgent", ServerVerdict.ContainerRestartingKind, "platform-api-1", null, null, "x"), Context));
        Assert.Equal("1.234,5", OpsAlertWords.Number(1234.5));
        Assert.Equal("1.234.568", OpsAlertWords.Number(1234567.5, 0));
    }

    [Fact]
    public void A_rounds_message_says_it_all_first_the_most_urgent_first_the_ended_last_in_Vietnams_time()
    {
        var at = new DateTimeOffset(2026, 12, 11, 2, 5, 0, TimeSpan.Zero); // 09:05 in Vietnam
        OpsAlertState State(string kind, AlertLevel level, string words) =>
            new(OpsAlertPolicy.KeyOf(OpsAlertPolicy.MaintenanceSource, kind, null), OpsAlertPolicy.MaintenanceSource, kind, null, level, words,
                at.AddHours(-3), at, 1, 0, level, at);
        var message = OpsAlertWords.Message(
            [
                new(OpsAlertTell.Open, State(MaintenanceVerdict.CompactionFailedKind, AlertLevel.Urgent, "Nén hỏng.")),
                new(OpsAlertTell.Remind, State(MaintenanceVerdict.DiskKind, AlertLevel.Warning, "Ổ 80 %.")),
                new(OpsAlertTell.Resolve, State(MaintenanceVerdict.ReconcileStaleKind, AlertLevel.Urgent, "Đối soát im.")),
            ],
            at,
            Calendar);

        var lines = message.Split('\n');
        Assert.Equal("🔴 Cảnh báo vận hành · 1 khẩn · 1 chú ý · 1 đã hết", lines[0]);
        Assert.Contains("🔴 KHẨN [Bảo trì] Nén hỏng.", lines);
        Assert.Contains("🟡 VẪN CÒN từ 06:05 11/12 [Bảo trì] Ổ 80 %.", lines);
        Assert.Contains("✅ ĐÃ HẾT [Bảo trì] Đối soát im.", lines);
        Assert.Equal("09:05 11/12 giờ VN", lines[^1]);

        var huge = Enumerable.Range(0, 20).Select(i => new OpsAlertItem(OpsAlertTell.Open, State($"k{i}", AlertLevel.Urgent, new string('x', 400)))).ToList();
        Assert.Equal(OpsAlertWords.MostMessageLength, OpsAlertWords.Message(huge, at, Calendar).Length);
    }
}
