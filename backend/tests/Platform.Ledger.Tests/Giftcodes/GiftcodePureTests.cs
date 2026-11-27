using System.Text.RegularExpressions;
using Platform.Infrastructure.Giftcodes;

namespace Platform.Ledger.Tests.Giftcodes;

/// <summary>The giftcode's pure parts (docs/THIET-KE-GIFTCODE.md §2–§6): codes as text, the deterministic amount, the admission, the words. No database.</summary>
public sealed partial class GiftcodePureTests
{
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 13, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Secret = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];

    // ---------------------------------------------------------------------------------------------------------------- codes as text

    [Theory]
    [InlineData("tet2027", "TET2027")]
    [InlineData("  TET-2027 ", "TET2027")]
    [InlineData("ab cd", "ABCD")]
    [InlineData("A1B2-C3D4-E5F6", "A1B2C3D4E5F6")]
    public void A_typed_code_is_normalized(string typed, string code) => Assert.Equal(code, GiftcodeCodes.Normalize(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABC")]
    [InlineData("TẾT2027")]
    [InlineData("TET_2027")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXY")]
    public void What_is_not_a_code_normalizes_to_nothing(string? typed) => Assert.Null(GiftcodeCodes.Normalize(typed));

    [Fact]
    public void Generated_codes_are_distinct_of_the_alphabet_behind_their_prefix()
    {
        var codes = GiftcodeCodes.Generate(5_000, 10, "tet-");
        Assert.Equal(5_000, codes.Distinct(StringComparer.Ordinal).Count());
        Assert.All(codes, code => Assert.Matches("^TET[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{10}$", code));
        Assert.All(codes, code => Assert.Equal(code, GiftcodeCodes.Normalize(code)));
    }

    [Theory]
    [InlineData(0, 10, "")]
    [InlineData(5_001, 10, "")]
    [InlineData(1, 5, "")]
    [InlineData(1, 17, "")]
    [InlineData(1, 10, "ABCDEFGHI")]
    [InlineData(1, 16, "ABCDEFGHI")]
    public void A_generation_out_of_bounds_is_refused(int count, int length, string prefix) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GiftcodeCodes.Generate(count, length, prefix));

    // ---------------------------------------------------------------------------------------------------------------- the amount

    [Fact]
    public void A_fixed_amount_is_that_amount()
    {
        Assert.Equal(50_000, GiftcodeAmount.Of(50_000, 50_000, Secret, 1, 2));
        Assert.Equal(12_345, GiftcodeAmount.Of(12_345, 12_345, [], 1, 2));
    }

    [Fact]
    public void A_random_amount_is_the_same_for_the_same_code_and_player_and_a_step_within_the_range()
    {
        for (var player = 1L; player <= 2_000; player++)
        {
            var amount = GiftcodeAmount.Of(10_000, 100_000, Secret, 77, player);
            Assert.InRange(amount, 10_000, 100_000);
            Assert.Equal(0, amount % GiftcodeAmount.Step);
            Assert.Equal(amount, GiftcodeAmount.Of(10_000, 100_000, Secret, 77, player));
        }
    }

    /// <summary>Every step of the range is drawn, about equally (rejection sampling; mutation: drop it and nothing here moves — the bias is 2^-60 — so the shape is checked by the pin below).</summary>
    [Fact]
    public void Random_amounts_cover_every_step_about_equally()
    {
        var counts = new Dictionary<long, int>();
        for (var player = 1L; player <= 91_000; player++)
        {
            var amount = GiftcodeAmount.Of(10_000, 100_000, Secret, 5, player);
            counts[amount] = counts.GetValueOrDefault(amount) + 1;
        }

        Assert.Equal(91, counts.Count);
        Assert.All(counts.Values, count => Assert.InRange(count, 800, 1_200));
    }

    /// <summary>🔴 An amount once paid is the amount of its code and player for ever (a retry must state the same intent): pinned.</summary>
    [Fact]
    public void The_amounts_already_drawn_never_change() =>
        Assert.Equal(
            "52000,17000,24000,47000,21000,88000",
            string.Join(',', Enumerable.Range(1, 6).Select(player => GiftcodeAmount.Of(10_000, 100_000, Secret, 9, player))));

    [Fact]
    public void Another_secret_or_code_draws_another_amount()
    {
        var other = Secret.Reverse().ToArray();
        var ofSecret = Enumerable.Range(1, 50).Select(p => GiftcodeAmount.Of(1_000, 1_000_000, Secret, 3, p)).ToList();
        Assert.NotEqual(ofSecret, Enumerable.Range(1, 50).Select(p => GiftcodeAmount.Of(1_000, 1_000_000, other, 3, p)).ToList());
        Assert.NotEqual(ofSecret, Enumerable.Range(1, 50).Select(p => GiftcodeAmount.Of(1_000, 1_000_000, Secret, 4, p)).ToList());
    }

    [Fact]
    public void A_random_range_off_the_steps_or_a_bad_secret_is_refused()
    {
        Assert.Throws<ArgumentException>(() => GiftcodeAmount.Of(1_500, 10_000, Secret, 1, 1));
        Assert.Throws<ArgumentException>(() => GiftcodeAmount.Of(1_000, 10_000, new byte[16], 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GiftcodeAmount.Of(0, 10_000, Secret, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => GiftcodeAmount.Of(10_000, 1_000, Secret, 1, 1));
    }

    // ---------------------------------------------------------------------------------------------------------------- the admission

    private static GiftcodeCampaignRules Rules() => new(
        50_000, 50_000, Now.AddDays(-1), Now.AddDays(1), null, null, null, null, 1, null, null, false, null, null);

    private static GiftcodeCampaignState Campaign(GiftcodeCampaignRules? rules = null, GiftcodeCampaignStatus status = GiftcodeCampaignStatus.Active, int used = 0, long paid = 0, int today = 0) =>
        new(status, rules ?? Rules(), used, paid, today);

    private static GiftcodeCodeState Code(long? bound = null, int most = 1, int used = 0, bool revoked = false) => new(bound, most, used, revoked);

    private static GiftcodePlayerState Player(long id = 42, bool person = true, int ageDays = 30, short label = 1, bool phone = false, long deposited = 0, bool took = false, int inCampaign = 0) =>
        new(id, person, Now.AddDays(-ageDays), label, phone, deposited, took, inCampaign);

    private static GiftcodeRefusal? Admit(GiftcodeCampaignState? campaign = null, GiftcodeCodeState? code = null, GiftcodePlayerState? player = null, int minute = 20 * 60, long amount = 50_000) =>
        GiftcodeRules.Admit(campaign ?? Campaign(), code ?? Code(), player ?? Player(), Now, minute, amount);

    [Fact]
    public void A_code_within_every_rule_is_taken() => Assert.Null(Admit());

    [Fact]
    public void Each_rule_refuses_by_its_own_name()
    {
        Assert.Equal(GiftcodeRefusal.NotFound, Admit(code: Code(revoked: true)));
        Assert.Equal(GiftcodeRefusal.AlreadyTaken, Admit(player: Player(took: true)));
        Assert.Equal(GiftcodeRefusal.NotAPerson, Admit(player: Player(person: false)));
        Assert.Equal(GiftcodeRefusal.NotFound, Admit(code: Code(bound: 7)));
        Assert.Null(Admit(code: Code(bound: 42)));
        Assert.Equal(GiftcodeRefusal.Expired, Admit(Campaign(status: GiftcodeCampaignStatus.Ended)));
        Assert.Equal(GiftcodeRefusal.Expired, Admit(Campaign(Rules() with { EndsAt = Now })));
        Assert.Equal(GiftcodeRefusal.Paused, Admit(Campaign(status: GiftcodeCampaignStatus.Paused)));
        Assert.Equal(GiftcodeRefusal.NotYet, Admit(Campaign(Rules() with { StartsAt = Now.AddSeconds(1) })));
        Assert.Equal(GiftcodeRefusal.OutsideHours, Admit(Campaign(Rules() with { DailyFrom = 21 * 60, DailyTo = 22 * 60 })));
        Assert.Equal(GiftcodeRefusal.NotNew, Admit(Campaign(Rules() with { NewWithinDays = 7 }), player: Player(ageDays: 8)));
        Assert.Null(Admit(Campaign(Rules() with { NewWithinDays = 7 }), player: Player(ageDays: 6)));
        Assert.Equal(GiftcodeRefusal.NeedsPhone, Admit(Campaign(Rules() with { NeedsPhone = true })));
        Assert.Null(Admit(Campaign(Rules() with { NeedsPhone = true }), player: Player(phone: true)));
        Assert.Equal(GiftcodeRefusal.NeedsDeposit, Admit(Campaign(Rules() with { LeastDeposit = 100_000 }), player: Player(deposited: 99_999)));
        Assert.Null(Admit(Campaign(Rules() with { LeastDeposit = 100_000 }), player: Player(deposited: 100_000)));
        Assert.Equal(GiftcodeRefusal.WrongLabel, Admit(Campaign(Rules() with { Labels = [7] })));
        Assert.Null(Admit(Campaign(Rules() with { Labels = [7] }), player: Player(label: 7)));
        Assert.Equal(GiftcodeRefusal.PlayerLimit, Admit(player: Player(inCampaign: 1)));
        Assert.Null(Admit(Campaign(Rules() with { PerPlayer = 2 }), code: Code(), player: Player(inCampaign: 1)));
        Assert.Equal(GiftcodeRefusal.UsedUp, Admit(code: Code(most: 3, used: 3)));
        Assert.Equal(GiftcodeRefusal.UsedUp, Admit(Campaign(Rules() with { MostUses = 10 }, used: 10)));
        Assert.Equal(GiftcodeRefusal.UsedUp, Admit(Campaign(Rules() with { Budget = 100_000 }, paid: 60_000)));
        Assert.Null(Admit(Campaign(Rules() with { Budget = 100_000 }, paid: 50_000)));
        Assert.Equal(GiftcodeRefusal.DailyUsedUp, Admit(Campaign(Rules() with { DailyMost = 5 }, today: 5)));
    }

    [Fact]
    public void The_first_reason_is_told()
    {
        // Took it already, of a campaign since paused and spent: the player's own past first.
        Assert.Equal(GiftcodeRefusal.AlreadyTaken, Admit(Campaign(status: GiftcodeCampaignStatus.Paused, used: 9), Code(used: 1), Player(took: true)));
        // Took it already, of a code since revoked: what was done (the answer of a use sent again).
        Assert.Equal(GiftcodeRefusal.AlreadyTaken, Admit(code: Code(revoked: true), player: Player(took: true)));
        // Another's personal code of an ended campaign: as if there were none.
        Assert.Equal(GiftcodeRefusal.NotFound, Admit(Campaign(status: GiftcodeCampaignStatus.Ended), Code(bound: 7)));
        // Before its time and spent: the time.
        Assert.Equal(GiftcodeRefusal.NotYet, Admit(Campaign(Rules() with { StartsAt = Now.AddHours(1), MostUses = 1 }, used: 1)));
        // Not eligible and spent: the condition (it does not change tomorrow).
        Assert.Equal(GiftcodeRefusal.NeedsPhone, Admit(Campaign(Rules() with { NeedsPhone = true, MostUses = 1 }, used: 1)));
    }

    [Theory]
    [InlineData(20 * 60, 22 * 60, 20 * 60, true)]
    [InlineData(20 * 60, 22 * 60, (22 * 60) - 1, true)]
    [InlineData(20 * 60, 22 * 60, 22 * 60, false)]
    [InlineData(20 * 60, 22 * 60, (20 * 60) - 1, false)]
    [InlineData(22 * 60, 2 * 60, 23 * 60, true)]
    [InlineData(22 * 60, 2 * 60, 60, true)]
    [InlineData(22 * 60, 2 * 60, 2 * 60, false)]
    [InlineData(22 * 60, 2 * 60, 12 * 60, false)]
    public void Hours_of_the_day_may_run_across_midnight(int from, int to, int minute, bool within) =>
        Assert.Equal(within, GiftcodeRules.Within(minute, from, to));

    [Fact]
    public void Rules_that_cannot_be_are_named()
    {
        Assert.Null(GiftcodeRules.ProblemOf(Rules()));
        Assert.Null(GiftcodeRules.ProblemOf(Rules() with { AmountLeast = 10_000, AmountMost = 100_000, Budget = 1_000_000, DailyFrom = 1200, DailyTo = 60 }));
        Assert.Equal("amount", GiftcodeRules.ProblemOf(Rules() with { AmountLeast = 0 }));
        Assert.Equal("amount", GiftcodeRules.ProblemOf(Rules() with { AmountMost = GiftcodeRules.MostAmount + 1 }));
        Assert.Equal("amount_step", GiftcodeRules.ProblemOf(Rules() with { AmountLeast = 10_500, AmountMost = 100_000 }));
        Assert.Equal("time", GiftcodeRules.ProblemOf(Rules() with { EndsAt = Now.AddDays(-1) }));
        Assert.Equal("hours", GiftcodeRules.ProblemOf(Rules() with { DailyFrom = 60 }));
        Assert.Equal("hours", GiftcodeRules.ProblemOf(Rules() with { DailyFrom = 60, DailyTo = 60 }));
        Assert.Equal("hours", GiftcodeRules.ProblemOf(Rules() with { DailyFrom = 60, DailyTo = 1440 }));
        Assert.Equal("limits", GiftcodeRules.ProblemOf(Rules() with { PerPlayer = 0 }));
        Assert.Equal("limits", GiftcodeRules.ProblemOf(Rules() with { MostUses = 0 }));
        Assert.Equal("budget", GiftcodeRules.ProblemOf(Rules() with { Budget = 49_999 }));
        Assert.Equal("labels", GiftcodeRules.ProblemOf(Rules() with { Labels = [2] }));
        Assert.Equal("labels", GiftcodeRules.ProblemOf(Rules() with { Labels = [] }));
    }

    // ---------------------------------------------------------------------------------------------------------------- the words

    /// <summary>
    /// 🔴 Every sentence the player reads, word for word as the owner approved them (2026-11-27, through the lead): the 17 of the popup
    /// and the toasts, and the mail — numbers and times filled from the data (here: 50.000đ, 20:00 27/11/2026, Lì xì Tết, TET2027). The
    /// check saw them all: every refusal but AlreadyTaken (told with what was taken) is among them, and none says "xu", "duyệt" or "admin".
    /// </summary>
    [Fact]
    public void Every_word_is_the_one_the_owner_approved()
    {
        var rules = Rules() with
        {
            StartsAt = new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero),
            DailyFrom = 20 * 60,
            DailyTo = 22 * 60,
            NewWithinDays = 7,
            LeastDeposit = 100_000,
        };
        string Refused(GiftcodeRefusal why) => GiftcodeWords.Refused(why, rules, Vietnam);
        var approved = new (string Said, string Approved)[]
        {
            (GiftcodeWords.Taken(50_000), "Nhận giftcode thành công! Bạn được cộng 50.000đ vào tài khoản."),
            (GiftcodeWords.AlreadyTaken(50_000, new DateTimeOffset(2026, 11, 27, 13, 15, 0, TimeSpan.Zero), Vietnam), "Bạn đã nhận giftcode này rồi: +50.000đ lúc 20:15 27/11/2026."),
            (Refused(GiftcodeRefusal.NotFound), "Mã giftcode không đúng. Vui lòng kiểm tra lại."),
            (Refused(GiftcodeRefusal.NotAPerson), "Tài khoản này không dùng được giftcode."),
            (Refused(GiftcodeRefusal.Expired), "Giftcode đã hết hạn sử dụng."),
            (Refused(GiftcodeRefusal.Paused), "Chương trình giftcode đang tạm dừng, vui lòng quay lại sau."),
            (Refused(GiftcodeRefusal.NotYet), "Giftcode chưa tới thời gian sử dụng. Bắt đầu lúc 20:00 01/12/2026."),
            (Refused(GiftcodeRefusal.OutsideHours), "Giftcode chỉ dùng được từ 20:00 đến 22:00 mỗi ngày."),
            (Refused(GiftcodeRefusal.NotNew), "Giftcode chỉ dành cho tài khoản mới tạo trong 7 ngày."),
            (Refused(GiftcodeRefusal.NeedsPhone), "Giftcode chỉ dành cho tài khoản đã xác minh số điện thoại."),
            (Refused(GiftcodeRefusal.NeedsDeposit), "Giftcode chỉ dành cho tài khoản đã nạp từ 100.000đ trở lên."),
            (Refused(GiftcodeRefusal.WrongLabel), "Giftcode không dành cho tài khoản của bạn."),
            (Refused(GiftcodeRefusal.PlayerLimit), "Bạn đã nhận đủ giftcode của chương trình này."),
            (Refused(GiftcodeRefusal.UsedUp), "Giftcode đã hết lượt sử dụng."),
            (Refused(GiftcodeRefusal.DailyUsedUp), "Giftcode đã hết lượt hôm nay, vui lòng quay lại vào ngày mai."),
            (Refused(GiftcodeRefusal.TooManyMisses), "Bạn nhập sai mã quá nhiều lần, vui lòng thử lại sau 15 phút."),
            (GiftcodeWords.Unknown, "Giftcode đang được xử lý. Vui lòng nhập lại mã để xem kết quả."),
        };
        Assert.Equal(17, approved.Length);
        Assert.All(approved, pair => Assert.Equal(pair.Approved, pair.Said));
        Assert.Equal(
            ("Nhận giftcode thành công", "Bạn đã nhận giftcode TET2027 của chương trình \"Lì xì Tết\": +50.000đ. Số dư hiện tại: 1.250.000đ. Chúc bạn chơi vui vẻ!"),
            GiftcodeWords.Mail("TET2027", "Lì xì Tết", 50_000, 1_250_000));

        // Every refusal told by Refused is among the approved; AlreadyTaken is told only with what was taken.
        var told = Enum.GetValues<GiftcodeRefusal>().Where(why => why != GiftcodeRefusal.AlreadyTaken).Select(Refused).ToList();
        Assert.All(told, word => Assert.Contains(word, approved.Select(pair => pair.Approved)));
        Assert.Throws<ArgumentException>(() => GiftcodeWords.Refused(GiftcodeRefusal.AlreadyTaken, rules, Vietnam));
        Assert.Throws<ArgumentException>(() => GiftcodeWords.Refused(GiftcodeRefusal.NotYet, null, Vietnam));

        var (title, content) = GiftcodeWords.Mail("TET2027", "Lì xì Tết", 50_000, 1_250_000);
        foreach (var word in approved.Select(pair => pair.Said).Append(title).Append(content))
        {
            Assert.DoesNotMatch(Coin(), word);
            Assert.DoesNotContain("duyệt", word, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("admin", word, StringComparison.OrdinalIgnoreCase);
        }
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])xu(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Coin();
}
