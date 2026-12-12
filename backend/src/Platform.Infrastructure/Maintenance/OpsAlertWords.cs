using System.Globalization;
using System.Text;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;

namespace Platform.Infrastructure.Maintenance;

/// <summary>What the words of an alert are told from besides the alert: whether docker was measured (the disk's percentage counts the build
/// cache otherwise) and how many cores the machine has.</summary>
public sealed record OpsWordsContext(bool DockerMeasured, int? Cores);

/// <summary>
/// The operations bot's words, in Vietnamese — an alert's say exactly what the pages "Bảo trì" (Maintenance.tsx) and "Máy chủ" (Server.tsx)
/// say of it, from the same kind, subject, numbers and thresholds (the server's own: <see cref="MaintenanceVerdict.Thresholds"/>,
/// <see cref="ServerVerdict.Thresholds"/>). Plain text: no markup, nothing from outside read as such. Never a token, a URL or a key.
/// </summary>
public static class OpsAlertWords
{
    /// <summary>Telegram's limit of one message.</summary>
    public const int MostMessageLength = 4096;

    /// <summary>One alert's words at most (a failure's words can be long).</summary>
    public const int MostAlertLength = 600;

    // The retention tables the pages have a Vietnamese name for (Maintenance.tsx FAMILY_NAMES); one without is told by its own name.
    private static readonly Dictionary<string, string> FamilyNames = new(StringComparer.Ordinal)
    {
        ["chat_message"] = "Chat Tài Xỉu",
        ["live_round"] = "Gương ván Dealer",
        ["lode_sheet_fetch"] = "Nhật ký kết quả Lô Đề",
        ["host_sample"] = "Số đo máy chủ",
    };

    // The tasks of the page "Tác vụ nền" (Maintenance.tsx TASK_NAMES).
    private static readonly Dictionary<string, string> TaskNames = new(StringComparer.Ordinal)
    {
        ["compaction"] = "Nén sổ cái (P7b)",
        ["retention"] = "Dọn dữ liệu",
    };

    /// <summary>Every kind the words know, by source: a kind the verdicts gain is caught by a test before it is told in English.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> Known { get; } = new Dictionary<string, IReadOnlySet<string>>
    {
        [OpsAlertPolicy.MaintenanceSource] = new HashSet<string>(StringComparer.Ordinal)
        {
            MaintenanceVerdict.DiskKind, MaintenanceVerdict.DiskRawKind, MaintenanceVerdict.UnmeasuredKind, MaintenanceVerdict.NoReportKind,
            MaintenanceVerdict.StaleReportKind, MaintenanceVerdict.CompactionStuckKind, MaintenanceVerdict.CompactionDiedKind,
            MaintenanceVerdict.CompactionStaleKind, MaintenanceVerdict.CompactionNotCleanKind, MaintenanceVerdict.CompactionRefusedKind,
            MaintenanceVerdict.CompactionFailedKind, MaintenanceVerdict.CompactionPartlyKind, MaintenanceVerdict.ReconcileDirtyKind,
            MaintenanceVerdict.ReconcileFailedKind, MaintenanceVerdict.ReconcileStaleKind, MaintenanceVerdict.RetentionFailedKind,
            MaintenanceVerdict.RetentionStaleKind, MaintenanceVerdict.DbGrowthKind, MaintenanceVerdict.OrderWaitingKind,
            MaintenanceVerdict.OrderLostKind, MaintenanceVerdict.TaskPausedKind,
        },
        [OpsAlertPolicy.ServerSource] = new HashSet<string>(StringComparer.Ordinal)
        {
            ServerVerdict.NoSampleKind, ServerVerdict.SampleStaleKind, ServerVerdict.CpuHighKind, ServerVerdict.MemoryLowKind,
            ServerVerdict.SwapHighKind, ServerVerdict.LoadHighKind, ServerVerdict.ZombiesKind, ServerVerdict.ContainerRestartingKind,
            ServerVerdict.ContainersUnmeasuredKind, ServerVerdict.UnmeasuredKind, ServerVerdict.ClockAheadKind,
        },
    };

    /// <summary>What an alert of the page "Bảo trì" (<paramref name="source"/> maintenance) or "Máy chủ" (server) says, as that page says it.</summary>
    public static string Of(string source, MaintenanceAlertLine alert, OpsWordsContext context)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(context);
        var words = source switch
        {
            OpsAlertPolicy.MaintenanceSource => OfMaintenance(alert, context),
            OpsAlertPolicy.ServerSource => OfServer(alert, context),
            _ => throw new ArgumentException($"No page is called {source}.", nameof(source)),
        };
        return words.Length <= MostAlertLength ? words : words[..(MostAlertLength - 1)] + "…";
    }

    private static string OfMaintenance(MaintenanceAlertLine alert, OpsWordsContext context)
    {
        var amount = alert.Amount ?? 0;
        var urgent = alert.Level == "urgent";
        return alert.Kind switch
        {
            MaintenanceVerdict.DiskKind =>
                $"Ổ đĩa đã dùng {Percent(alert.Percent)} ({(context.DockerMeasured ? "đã trừ build cache lấy lại được" : "tính cả build cache: không đo được Docker")}) — quá {Number(urgent ? MaintenanceVerdict.DiskUrgentPercent : MaintenanceVerdict.DiskWarningPercent)} %.",
            MaintenanceVerdict.DiskRawKind =>
                $"Ổ thật đã dùng {Percent(alert.Percent)} tính cả build cache — quá {Number(MaintenanceVerdict.DiskRawUrgentPercent)} %: cần một lần build/deploy hoặc dọn cache.",
            MaintenanceVerdict.UnmeasuredKind => alert.Subject switch
            {
                HostReports.ContainersGroup => "Lần bảo trì gần nhất không liệt kê được container chụp có nhãn: không xoá gì.",
                HostReports.DockerGroup => "Lần bảo trì gần nhất không đo được Docker: ổ tính cả build cache.",
                _ => "Lần bảo trì gần nhất không đo được ổ đĩa.",
            },
            MaintenanceVerdict.NoReportKind => "Chưa có báo cáo máy nào: maintenance.sh chưa chạy đêm nào (cron chưa cài?).",
            MaintenanceVerdict.StaleReportKind =>
                $"Báo cáo máy gần nhất đã {Number(amount)} giờ (quá {Number(MaintenanceVerdict.ReportStale.TotalHours)} giờ): xem cron của user deploy và worker.",
            MaintenanceVerdict.CompactionStuckKind =>
                $"Lượt nén sổ cái (P7b) đã chạy {Number(amount)} giờ mà chưa xong, vẫn có phiên giữ khoá nén: đang chạy, hoặc treo.",
            MaintenanceVerdict.CompactionDiedKind =>
                $"Lượt nén sổ cái (P7b) bắt đầu {(amount < 90 ? $"{Number(amount, 0)} phút" : $"{Number(amount / 60, 1)} giờ")} trước, chưa xong, không phiên nào giữ khoá nén: đã chết giữa chừng. Xem log worker.",
            MaintenanceVerdict.CompactionStaleKind => alert.Amount is null
                ? "Nén sổ cái (P7b) chưa chạy lần nào."
                : alert.Subject == MaintenanceVerdict.StaleByRuns
                    ? $"Không có lượt nén sổ cái (P7b) nào trong {Number(MaintenanceVerdict.CompactionStale.TotalHours)} giờ qua (đã {Number(amount)} giờ; lịch 04:30)."
                    : $"Không có lần nén sổ cái (P7b) thật nào trong {Number(MaintenanceVerdict.CompactionStale.TotalHours)} giờ qua (đã {Number(amount)} giờ; lịch 04:30).",
            MaintenanceVerdict.CompactionNotCleanKind => $"Lần nén gần nhất xong, nhưng đối soát sau nó không sạch ({alert.Subject ?? "—"}).",
            MaintenanceVerdict.CompactionRefusedKind => $"Lần nén gần nhất bị từ chối: sổ không sạch trước khi nén ({alert.Subject ?? "—"}).",
            MaintenanceVerdict.CompactionFailedKind => $"Lần nén gần nhất hỏng ({alert.Subject ?? "lỗi"}): xem log worker.",
            MaintenanceVerdict.CompactionPartlyKind => amount >= 2
                ? $"Hai lần nén thật liền nhau chỉ xong một phần ({alert.Subject ?? "—"})."
                : $"Lần nén gần nhất chỉ xong một phần ({alert.Subject ?? "—"}).",
            MaintenanceVerdict.ReconcileDirtyKind => $"Lượt đối soát gần nhất không sạch: {Number(amount, 0)} vi phạm.",
            MaintenanceVerdict.ReconcileFailedKind => $"Lượt đối soát gần nhất không chạy được ({alert.Subject ?? "lỗi"}).",
            MaintenanceVerdict.ReconcileStaleKind => $"Không có lượt đối soát nào trong {Number(MaintenanceVerdict.ReconcileStale.TotalMinutes)} phút qua.",
            MaintenanceVerdict.RetentionFailedKind => $"Lượt dọn \"{FamilyName(alert.Subject)}\" gần nhất hỏng.",
            MaintenanceVerdict.RetentionStaleKind =>
                $"Không có lượt dọn \"{FamilyName(alert.Subject)}\" thật nào trong {Number(MaintenanceVerdict.RetentionStale.TotalHours)} giờ qua (lịch 05:15).",
            MaintenanceVerdict.DbGrowthKind => $"Cơ sở dữ liệu tăng {Gb(amount)} mỗi ngày (quá {Gb(MaintenanceVerdict.DbGrowthWarningBytesPerDay)}/ngày).",
            MaintenanceVerdict.OrderWaitingKind =>
                $"Lệnh \"{TaskName(alert.Subject)}\" ở trang Tác vụ nền đã chờ {Number(amount)} phút (quá {Number(MaintenanceVerdict.OrderWaitingStale.TotalMinutes)}): không worker nào nhận lệnh. Xem worker.",
            MaintenanceVerdict.OrderLostKind =>
                $"Lệnh \"{TaskName(alert.Subject)}\" ở trang Tác vụ nền mất worker giữa chừng ({Number(amount)} giờ trước): xem log worker và lần chạy của tác vụ.",
            MaintenanceVerdict.TaskPausedKind =>
                $"Lịch \"{TaskName(alert.Subject)}\" đang tạm dừng ({Number(amount)} giờ): không chạy lượt theo lịch nào tới khi bấm Chạy tiếp ở trang Tác vụ nền.",
            _ => alert.Words,
        };
    }

    private static string OfServer(MaintenanceAlertLine alert, OpsWordsContext context)
    {
        var p = alert.Percent ?? 0;
        var amount = alert.Amount ?? 0;
        return alert.Kind switch
        {
            ServerVerdict.NoSampleKind => "Chưa có số đo nào của máy: lịch chạy host-sample.py chưa cài, hoặc worker chưa nhặt được.",
            ServerVerdict.SampleStaleKind =>
                $"Số đo mới nhất đã cũ {Number(amount, 1)} phút (quá {Number(ServerVerdict.Stale.TotalMinutes)}): lịch chạy, script hoặc worker đã dừng.",
            ServerVerdict.CpuHighKind =>
                $"CPU trung bình {ShortPercent(p)} trong {Number(ServerVerdict.CpuWindow.TotalMinutes)} phút qua (ngưỡng {Number(ServerVerdict.CpuWarningPercent)} % · {Number(ServerVerdict.CpuUrgentPercent)} %).",
            ServerVerdict.MemoryLowKind =>
                $"RAM chỉ còn trống {ShortPercent(p)} (ngưỡng {Number(ServerVerdict.MemoryWarningPercent)} % · {Number(ServerVerdict.MemoryUrgentPercent)} %).",
            ServerVerdict.SwapHighKind => $"Swap đã dùng {ShortPercent(p)} (quá {Number(ServerVerdict.SwapWarningPercent)} %): máy đang thiếu RAM.",
            ServerVerdict.LoadHighKind =>
                $"Tải 15 phút {Number(amount)} trên {(context.Cores is { } cores ? cores.ToString(CultureInfo.InvariantCulture) : "?")} nhân (quá {Number(ServerVerdict.LoadWarningPerCore)} lần số nhân).",
            ServerVerdict.ZombiesKind =>
                $"{Number(amount, 0)} tiến trình zombie (từ {ServerVerdict.ZombiesWarning} là cảnh báo): có container không dọn tiến trình con.",
            ServerVerdict.ContainerRestartingKind =>
                $"{alert.Subject ?? "Một container"} ({ServiceOf(alert.Subject) ?? "container"}) đang khởi động lại liên tục.",
            ServerVerdict.ContainersUnmeasuredKind => "Docker không trả lời lần đo: chưa thấy từng container.",
            ServerVerdict.UnmeasuredKind => alert.Subject switch
            {
                ServerVerdict.NetworkSubject => "Không đo được mạng (card của default route).",
                ServerVerdict.DiskIoSubject => "Không đo được đĩa đọc/ghi.",
                _ => "Không đọc được CPU/RAM của container đang chạy (cgroup).",
            },
            ServerVerdict.ClockAheadKind =>
                $"Có số đo ghi giờ trước đồng hồ cơ sở dữ liệu {Number(amount, 1)} phút (đồng hồ máy vừa bị chỉnh lùi?): trang bỏ qua chúng.",
            _ => alert.Words,
        };
    }

    /// <summary>
    /// A round's message: a first line that says it all in a notification's preview, one line per alert (most urgent first, the over ones
    /// last), and the time it was judged, Vietnam's. Cut at <see cref="MostMessageLength"/>.
    /// </summary>
    public static string Message(IReadOnlyList<OpsAlertItem> items, DateTimeOffset now, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(calendar);
        if (items.Count == 0)
        {
            throw new ArgumentException("A message tells at least one alert.", nameof(items));
        }

        var ringing = items.Where(i => i.Tell != OpsAlertTell.Resolve).ToList();
        var urgent = ringing.Count(i => i.Alert.Level == AlertLevel.Urgent);
        var warnings = ringing.Count - urgent;
        var over = items.Count - ringing.Count;
        var head = new List<string>();
        if (urgent > 0)
        {
            head.Add($"{urgent} khẩn");
        }

        if (warnings > 0)
        {
            head.Add($"{warnings} chú ý");
        }

        if (over > 0)
        {
            head.Add($"{over} đã hết");
        }

        var text = new StringBuilder();
        text.Append(urgent > 0 ? "🔴" : warnings > 0 ? "🟡" : "✅").Append(" Cảnh báo vận hành · ").Append(string.Join(" · ", head)).Append('\n');
        foreach (var item in items)
        {
            text.Append('\n').Append(LineOf(item, calendar)).Append('\n');
        }

        text.Append('\n').Append(When(now, calendar)).Append(" giờ VN");
        return Cut(text.ToString());
    }

    /// <summary>The test message the page asks for.</summary>
    public static string Test(DateTimeOffset now, BusinessCalendar calendar) =>
        $"✅ Tin thử của bot vận hành, {When(now, calendar)} giờ VN. Cảnh báo của trang Bảo trì và Máy chủ sẽ gửi vào đây.";

    /// <summary>The message that confirms a chat was bound.</summary>
    public static string Bound(int quietFrom, int quietUntil)
    {
        var quiet = quietFrom == quietUntil
            ? "Không có giờ yên lặng: mọi cảnh báo đều có chuông."
            : $"Cảnh báo khẩn luôn có chuông; cảnh báo chú ý từ {quietFrom:00}:00 đến {quietUntil:00}:00 gửi không chuông.";
        return $"✅ Đã gắn chat này: cảnh báo vận hành (trang Bảo trì, Máy chủ) sẽ gửi vào đây. {quiet}";
    }

    private static string LineOf(OpsAlertItem item, BusinessCalendar calendar)
    {
        var alert = item.Alert;
        var page = alert.Source == OpsAlertPolicy.ServerSource ? "[Máy chủ]" : "[Bảo trì]";
        var urgent = alert.Level == AlertLevel.Urgent;
        var tag = item.Tell switch
        {
            OpsAlertTell.Open => urgent ? "🔴 KHẨN" : "🟡 CHÚ Ý",
            OpsAlertTell.Escalate => "🔴 NÂNG LÊN KHẨN",
            OpsAlertTell.Remind => $"{(urgent ? "🔴" : "🟡")} VẪN CÒN từ {When(alert.FirstSeenAt, calendar)}",
            OpsAlertTell.Resolve => "✅ ĐÃ HẾT",
            _ => throw new ArgumentOutOfRangeException(nameof(item), item.Tell, "A tell no words are written for."),
        };
        return $"{tag} {page} {alert.Words}";
    }

    private static string When(DateTimeOffset instant, BusinessCalendar calendar) =>
        calendar.LocalTimeOf(instant).ToString("HH:mm dd/MM", CultureInfo.InvariantCulture);

    private static string Cut(string text) => text.Length <= MostMessageLength ? text : text[..(MostMessageLength - 1)] + "…";

    private static string FamilyName(string? family) =>
        family is null ? "—" : FamilyNames.TryGetValue(family, out var name) ? name : family;

    private static string TaskName(string? task) =>
        task is null ? "—" : TaskNames.TryGetValue(task, out var name) ? name : task;

    // What each running piece is, in a few words (Server.tsx SERVICES): the containers' names say it only to an engineer.
    private static readonly (string[] Prefixes, string Name)[] Services =
    [
        (["platform-gamehost"], "Máy chủ game"),
        (["platform-api"], "API & đăng nhập"),
        (["platform-admin"], "Trang admin"),
        (["platform-worker"], "Việc nền (worker)"),
        (["platform-postgres"], "Cơ sở dữ liệu"),
        (["platform-caddy"], "Cổng web"),
        (["platform-migrator"], "Cập nhật cơ sở dữ liệu"),
        (["live-monitor"], "Theo dõi Live"),
        (["live-gost"], "Proxy Live"),
        (["sxx-collector", "ae-sexy", "b52-vnc", "hit-vnc", "hit-keeper"], "Thu dữ liệu Live"),
    ];

    private static string? ServiceOf(string? container) =>
        container is null
            ? null
            : Services.FirstOrDefault(s => s.Prefixes.Any(p => container.StartsWith(p, StringComparison.Ordinal))).Name;

    // ----- numbers as the pages write them (vi-VN: "." groups thousands, "," before the decimals), at most `most` decimals -----

    internal static string Number(double value, int most = 2, int least = 0)
    {
        var format = "#,0" + (most > 0 ? "." + new string('0', least) + new string('#', most - least) : string.Empty);
        var text = Math.Round(value, most, MidpointRounding.AwayFromZero).ToString(format, CultureInfo.InvariantCulture);
        return text.Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');
    }

    // Maintenance.tsx percent(): one to two decimals ("85,04 %" is past 85 and must not read "85,0 %").
    private static string Percent(double? value) => value is { } p ? Number(p, 2, 1) + " %" : "—";

    // Server.tsx percentOf(): one decimal under 10, none from there.
    private static string ShortPercent(double value) => Number(value, value < 10 ? 1 : 0) + " %";

    // Maintenance.tsx gb(): two decimals under 10 GB, one from there.
    private static string Gb(double bytes) => Number(bytes / 1e9, Math.Abs(bytes) < 1e10 ? 2 : 1) + " GB";
}
