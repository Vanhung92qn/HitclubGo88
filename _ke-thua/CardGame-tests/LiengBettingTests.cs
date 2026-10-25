using CardGame.Server.Games.Lieng.Rules;
using CardGame.Server.Games.Lieng.State;
using Xunit;
using Xunit.Abstractions;

namespace CardGame.Tests;

/// <summary>
/// MÁY CƯỢC LIÊNG — ante, lượt đi, tố/theo/xem/úp, nồi phụ.
///
/// ── BẤT BIẾN PHẢI GIỮ ───────────────────────────────────────────────────────────────────────
/// 🔴 <b>chip + đã đặt = hằng số</b> cho từng người, suốt ván. Tiền chỉ chuyển từ tay sang nồi.
/// 🔴 <b>tổng các nồi = tổng đã đặt</b>. Kể cả tiền người đã úp, kể cả phần tố thừa không ai theo.
/// 🔴 <b>ván luôn dừng</b>. Client Liêng có nhánh TỰ GỬI LỆNH thay người chơi; một vòng cược
///    không chịu đóng sẽ thành vòng hỏi–đáp vô tận mà không ai nhìn thấy.
/// </summary>
public class LiengBettingTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    private const long San = 100;

    /// <summary>
    /// Đồng hồ giả, nhích 1 giây mỗi lần gọi. Vượt xa ngưỡng chống bản sao (250 ms) nên hành
    /// động THẬT không bao giờ bị chặn nhầm — còn bài kiểm bản sao thì cố ý KHÔNG nhích.
    /// </summary>
    private DateTime _dongHo = new(2026, 9, 22, 0, 0, 0, DateTimeKind.Utc);
    private DateTime Nhip() { _dongHo = _dongHo.AddSeconds(1); return _dongHo; }

    private static LiengRoundState Dung(params long[] chip)
    {
        var r = new LiengRoundState { RoundId = 1, TienSan = San, GheMoVong = 0 };
        for (var i = 0; i < chip.Length; i++)
            r.Players[i] = new LiengPlayerRound { SeatIndex = i, AccountId = 1000 + i, Chip = chip[i] };
        return r;
    }

    private static LiengRoundState DungVaThu(params long[] chip)
    {
        var r = Dung(chip);
        LiengBetting.ThuTienSan(r);
        return r;
    }

    /// <summary>Tổng tài sản của một người: chip còn lại + phần đã đẩy vào nồi.</summary>
    private static long TaiSan(LiengPlayerRound p) => p.Chip + p.DaDat;

    // ── Tiền sàn ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void Thu_tien_san_tru_dung_moi_nguoi_va_KHONG_tao_them_tien()
    {
        var r = Dung(1000, 1000, 1000);
        LiengBetting.ThuTienSan(r);

        foreach (var p in r.Players.Values)
        {
            Assert.Equal(San, p.DaDat);
            Assert.Equal(1000 - San, p.Chip);
            Assert.Equal(1000, TaiSan(p));
        }
        Assert.Equal(San, r.MucCuoc);
        Assert.Equal(3 * San, r.TongNoi);
        Assert.Equal(0, r.LuotCua);
    }

    /// <summary>Người ít chip hơn tiền sàn thì vào ván ở thế tất tay, KHÔNG nợ phần thiếu.</summary>
    [Fact]
    public void It_chip_hon_tien_san_thi_tat_tay_chu_khong_no()
    {
        var r = Dung(1000, 30);
        LiengBetting.ThuTienSan(r);

        Assert.Equal(30, r.Players[1].DaDat);
        Assert.Equal(0, r.Players[1].Chip);
        Assert.True(r.Players[1].TatTay);
        Assert.Equal(San, r.MucCuoc);   // mức cược vẫn là tiền sàn đầy đủ
    }

    // ── 🔴 CHỐT LƯỢT = CHỐT CHỐNG LỆNH TRÙNG ─────────────────────────────────────────

    /// <summary>
    /// Đường Simms KHÔNG có kho chống trùng lệnh, và client Liêng có nhánh gửi trùng lặp.
    /// Chốt thật nằm ở đây: lệnh thứ hai tới khi lượt đã sang người khác ⇒ bị chặn.
    /// </summary>
    [Fact]
    public void Gui_lai_cung_mot_lenh_thi_lan_hai_BI_CHAN()
    {
        var r = DungVaThu(1000, 1000, 1000);

        var lan1 = LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());
        var lan2 = LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());

        Assert.True(lan1.HopLe);
        Assert.False(lan2.HopLe);
        Assert.Equal(LiengTuChoi.KhongPhaiLuot, lan2.TuChoi);
    }

    /// <summary>Gửi lệnh hộ người khác cũng bị chính chốt đó chặn.</summary>
    [Fact]
    public void Gui_lenh_HO_nguoi_khac_bi_chan()
    {
        var r = DungVaThu(1000, 1000, 1000);
        var kq = LiengBetting.XuLy(r, 2, LiengHanhDong.Theo, Nhip());   // lượt đang của ghế 0
        Assert.False(kq.HopLe);
        Assert.Equal(LiengTuChoi.KhongPhaiLuot, kq.TuChoi);
    }

    /// <summary>
    /// Kiểm rằng bài trên CÓ RĂNG: nếu tố hai lần liên tiếp được chấp nhận thì tiền bị trừ hai
    /// lần. Bài này dựng đúng tình huống đó và chốt rằng nó KHÔNG xảy ra.
    /// </summary>
    [Fact]
    public void Gui_lai_lenh_TO_thi_KHONG_tru_tien_hai_lan()
    {
        var r = DungVaThu(1000, 1000, 1000);

        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 200);
        var chipSauLan1 = r.Players[0].Chip;
        var datSauLan1 = r.Players[0].DaDat;
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 200);   // gửi lại

        // ⚠️ Chỉ so CHIP và ĐÃ ĐẶT. Bản đầu còn so TaiSan (chip + đã đặt) — con số đó là hằng
        // số theo đúng cách máy cược dịch tiền, nên nó ĐÚNG kể cả khi bị trừ hai lần. Một khẳng
        // định luôn đúng thì không kiểm gì cả, chỉ làm bài kiểm trông dày hơn.
        Assert.Equal(chipSauLan1, r.Players[0].Chip);
        Assert.Equal(datSauLan1, r.Players[0].DaDat);
    }

    // ── Luật từng hành động ───────────────────────────────────────────────────────────

    [Fact]
    public void Xem_khi_con_thieu_tien_bi_CHAN()
    {
        var r = DungVaThu(1000, 1000, 1000);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 200);     // mức cược lên 300

        var kq = LiengBetting.XuLy(r, 1, LiengHanhDong.Xem, Nhip());
        Assert.False(kq.HopLe);
        Assert.Equal(LiengTuChoi.ConThieuTienKhongDuocXem, kq.TuChoi);
    }

    /// <summary>
    /// Số client gửi lên là tiền tố thêm <b>SAU KHI đã theo</b>.
    /// Mức cược mới = MucCuoc + thêm, KHÔNG phải DaDat + thêm.
    /// </summary>
    [Fact]
    public void To_la_tien_them_SAU_KHI_da_theo()
    {
        var r = DungVaThu(1000, 1000);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 200);     // 0 lên 300
        Assert.Equal(300, r.MucCuoc);
        Assert.Equal(300, r.Players[0].DaDat);

        // Ghế 1 đang ở 100, còn thiếu 200. Tố thêm 500 ⇒ phải trả 200 + 500 = 700, lên 800.
        LiengBetting.XuLy(r, 1, LiengHanhDong.To, Nhip(), 500);
        Assert.Equal(800, r.MucCuoc);
        Assert.Equal(800, r.Players[1].DaDat);
        Assert.Equal(1000 - 800, r.Players[1].Chip);
    }

    [Theory]
    [InlineData(50, LiengTuChoi.ToDuoiMucToiThieu)]      // dưới một tiền sàn
    [InlineData(99_999, LiengTuChoi.ToQuaSoChip)]        // quá số chip
    public void To_sai_muc_bi_chan(long them, LiengTuChoi viSao)
    {
        var r = DungVaThu(1000, 1000);
        var kq = LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), them);
        Assert.False(kq.HopLe);
        Assert.Equal(viSao, kq.TuChoi);
        Assert.Equal(San, r.Players[0].DaDat);   // không đồng nào dịch chuyển
    }

    /// <summary>
    /// 🔴 Có người tố thì MỌI người khác phải được trả lời lại, kể cả người đã hành động trong
    /// vòng này. Quên là vòng đóng sớm và người bị tố mất quyền theo — mất tiền trực tiếp.
    /// </summary>
    [Fact]
    public void Co_nguoi_TO_thi_nguoi_da_hanh_dong_phai_duoc_tra_loi_lai()
    {
        var r = DungVaThu(1000, 1000, 1000);

        LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());   // ghế 0 đã hành động
        LiengBetting.XuLy(r, 1, LiengHanhDong.Xem, Nhip());
        var kq = LiengBetting.XuLy(r, 2, LiengHanhDong.To, Nhip(), 300);

        Assert.True(kq.HopLe);
        Assert.False(kq.VongKetThuc);
        Assert.Equal(0, r.LuotCua);                   // quay lại ghế 0
        Assert.False(r.Players[0].DaHanhDongVongNay);
    }

    [Fact]
    public void Theo_khong_du_chip_thi_TAT_TAY_chu_khong_am()
    {
        var r = DungVaThu(5000, 250);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 2000);   // mức cược 2100

        LiengBetting.XuLy(r, 1, LiengHanhDong.Theo, Nhip());
        Assert.Equal(250, r.Players[1].DaDat);             // đặt hết những gì có
        Assert.Equal(0, r.Players[1].Chip);
        Assert.True(r.Players[1].TatTay);
        Assert.False(r.Players[1].DaUp);                   // vẫn tranh nồi
    }

    // ── Kết thúc ván ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Moi_nguoi_up_het_tru_mot_thi_van_XONG_ngay()
    {
        var r = DungVaThu(1000, 1000, 1000);

        LiengBetting.XuLy(r, 0, LiengHanhDong.Up, Nhip());
        var kq = LiengBetting.XuLy(r, 1, LiengHanhDong.Up, Nhip());

        Assert.True(kq.VanKetThuc);
        Assert.True(r.DaXong);
        Assert.Null(r.LuotCua);
        Assert.Single(r.ConTrongVan);
        Assert.Equal(2, r.ConTrongVan.First().SeatIndex);
    }

    [Fact]
    public void Dung_BA_vong_roi_lat_bai()
    {
        // ⚠️ GHIM CỨNG SỐ 3, không dùng LiengRoundState.VongToiDa. Bản đầu viết bài kiểm bằng
        // chính hằng số nó định ghim, nên đổi hằng số thành 7 thì bài vẫn xanh — nó chỉ chứng
        // minh "máy cược nhất quán với chính nó", không chứng minh "đúng ảnh luật".
        Assert.Equal(3, LiengRoundState.VongToiDa);

        var r = DungVaThu(10_000, 10_000);

        for (var vong = 1; vong <= 3; vong++)
        {
            Assert.Equal(vong, r.Vong);
            LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());
            var kq = LiengBetting.XuLy(r, 1, LiengHanhDong.Xem, Nhip());
            Assert.True(kq.VongKetThuc);
            Assert.Equal(vong == 3, kq.VanKetThuc);
        }

        Assert.True(r.DaXong);
        _out.WriteLine("3 vòng xem là hết cược — đúng ảnh luật");
    }

    /// <summary>
    /// 🔴 Còn đúng MỘT người có chip thì không còn phép cược nào có nghĩa — không ai theo được.
    /// Không chặn thì bàn mở thêm vòng chỉ để hỏi một người, và với nhánh tự-bấm của client thì
    /// đó là vòng hỏi–đáp không ai nhìn thấy.
    /// </summary>
    [Fact]
    public void Chi_con_MOT_nguoi_co_chip_thi_het_cuoc()
    {
        var r = DungVaThu(10_000, 200);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 1000);
        var kq = LiengBetting.XuLy(r, 1, LiengHanhDong.Theo, Nhip());   // ghế 1 tất tay

        Assert.True(kq.VanKetThuc);
        Assert.True(r.DaXong);
    }

    [Fact]
    public void Het_gio_thi_UP_neu_con_thieu_va_XEM_neu_da_du()
    {
        var thieu = DungVaThu(1000, 1000);
        LiengBetting.XuLy(thieu, 0, LiengHanhDong.To, Nhip(), 300);
        LiengBetting.HetGio(thieu, 1, Nhip());
        Assert.True(thieu.Players[1].DaUp);

        var du = DungVaThu(1000, 1000);
        LiengBetting.HetGio(du, 0, Nhip());
        Assert.False(du.Players[0].DaUp);
        Assert.Equal(LiengPlayState.Xem, du.Players[0].TrangThai);
    }

    // ── Nồi phụ ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Tat_tay_thi_de_ra_NOI_PHU_dung_lop()
    {
        var r = Dung(2000, 600, 2000);
        LiengBetting.ThuTienSan(r);                          // ai cũng 100

        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 900);      // ghế 0 lên 1000
        LiengBetting.XuLy(r, 1, LiengHanhDong.Theo, Nhip());         // ghế 1 chỉ có 600 ⇒ tất tay ở 600
        LiengBetting.XuLy(r, 2, LiengHanhDong.Theo, Nhip());         // ghế 2 theo đủ 1000

        var noi = LiengPot.DungNoi(r.Players.Values);

        Assert.Equal(2, noi.Count);
        // Nồi chính: mốc 600 × 3 người = 1800, cả ba tranh.
        Assert.Equal(1800, noi[0].SoTien);
        Assert.Equal([0, 1, 2], noi[0].GheDuTranh);
        // Nồi phụ: (1000−600) × 2 người = 800, chỉ ghế 0 và 2 tranh.
        Assert.Equal(800, noi[1].SoTien);
        Assert.Equal([0, 2], noi[1].GheDuTranh);

        Assert.True(LiengPot.BaoToan(r.Players.Values, noi));
        _out.WriteLine($"nồi chính {noi[0].SoTien:N0} (3 người) + nồi phụ {noi[1].SoTien:N0} (2 người)");
    }

    /// <summary>Người đã úp vẫn GÓP tiền vào nồi nhưng KHÔNG có tên trong danh sách tranh.</summary>
    [Fact]
    public void Nguoi_da_UP_gop_tien_nhung_khong_duoc_tranh_noi()
    {
        var r = DungVaThu(2000, 2000, 2000);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 400);   // ghế 0 lên 500
        LiengBetting.XuLy(r, 1, LiengHanhDong.Up, Nhip());        // ghế 1 bỏ, để lại 100 tiền sàn
        LiengBetting.XuLy(r, 2, LiengHanhDong.Theo, Nhip());      // ghế 2 theo 500

        var noi = LiengPot.DungNoi(r.Players.Values);

        Assert.Single(noi);
        Assert.Equal(1100, noi[0].SoTien);                // 500 + 100 + 500
        Assert.Equal([0, 2], noi[0].GheDuTranh);          // ghế 1 KHÔNG có tên
        Assert.True(LiengPot.BaoToan(r.Players.Values, noi));
    }

    /// <summary>
    /// Phần tố thừa không ai theo TỰ VỀ với người tố — nó nằm trong một nồi chỉ mình họ tranh.
    /// Không cần nhánh "hoàn tiền tố thừa" riêng, và thêm nhánh riêng chỉ là thêm chỗ để sai.
    /// </summary>
    [Fact]
    public void Phan_to_thua_khong_ai_theo_thi_nam_trong_noi_chi_minh_nguoi_do_tranh()
    {
        var r = DungVaThu(5000, 400);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 2000);   // ghế 0 lên 2100
        LiengBetting.XuLy(r, 1, LiengHanhDong.Theo, Nhip());       // ghế 1 tất tay ở 400

        var noi = LiengPot.DungNoi(r.Players.Values);

        Assert.Equal(2, noi.Count);
        Assert.Equal(800, noi[0].SoTien);          // 400 × 2
        Assert.Equal([0, 1], noi[0].GheDuTranh);
        Assert.Equal(1700, noi[1].SoTien);         // 2100 − 400
        Assert.Equal([0], noi[1].GheDuTranh);      // chỉ ghế 0 ⇒ tự về
        Assert.True(LiengPot.BaoToan(r.Players.Values, noi));
    }

    // ── 🔴 FUZZ: bất biến sau MỖI hành động, trên hàng vạn ván ─────────────────────────

    /// <summary>
    /// Chạy 20.000 ván ngẫu nhiên. Sau MỖI hành động soát lại:
    ///   · tài sản từng người (chip + đã đặt) không đổi — tiền chỉ chuyển sang nồi
    ///   · không ai âm chip, không ai âm tiền đặt
    ///   · ván luôn dừng trong số bước có trần
    /// và khi ván xong thì tổng các nồi bằng đúng tổng đã đặt.
    ///
    /// Bài này là thứ bắt được lỗi mà bài theo ca không bắt: một tổ hợp tố–tất tay–úp hiếm gặp
    /// làm lệch vài đồng, hoặc một vòng cược không chịu đóng.
    /// </summary>
    [Fact]
    public void Fuzz_20000_van_bat_bien_tien_khong_bao_gio_gay()
    {
        const int SoVan = 20_000;
        const int TranBuoc = 500;   // 9 ghế × 3 vòng thì không cách nào chạm tới

        var rnd = new Random(20260922);
        var soHanhDong = 0L;
        var thongKe = new Dictionary<string, int>
        {
            ["1 người còn lại"] = 0, ["hết vòng"] = 0, ["không cược được"] = 0,
        };

        for (var van = 0; van < SoVan; van++)
        {
            var soNguoi = rnd.Next(2, 10);
            var chip = new long[soNguoi];
            for (var i = 0; i < soNguoi; i++)
                // Cố tình có người rất ít chip để đường tất tay chạy thường xuyên.
                chip[i] = rnd.Next(1, 40) * San;

            var r = new LiengRoundState
            {
                RoundId = van,
                TienSan = San,
                GheMoVong = rnd.Next(0, soNguoi),
            };
            for (var i = 0; i < soNguoi; i++)
                r.Players[i] = new LiengPlayerRound { SeatIndex = i, AccountId = 1000 + i, Chip = chip[i] };

            var taiSanDau = r.Players.Values.ToDictionary(p => p.SeatIndex, TaiSan);

            LiengBetting.ThuTienSan(r);

            var buoc = 0;
            while (!r.DaXong)
            {
                Assert.True(++buoc <= TranBuoc,
                    $"VÁN KHÔNG DỪNG sau {TranBuoc} bước (ván {van}, vòng {r.Vong})");

                var ghe = r.LuotCua;
                Assert.NotNull(ghe);

                var p = r.Players[ghe.Value];
                var conThieu = r.MucCuoc - p.DaDat;

                // Chọn ngẫu nhiên một hành động HỢP LỆ.
                var chon = rnd.Next(0, 10);
                LiengKetQua kq;
                if (chon < 2)
                {
                    kq = LiengBetting.XuLy(r, ghe.Value, LiengHanhDong.Up, Nhip());
                }
                else if (chon < 4 && conThieu + San <= p.Chip)
                {
                    var tranTo = p.Chip - conThieu;
                    var them = (long)rnd.Next(1, (int)(tranTo / San) + 1) * San;
                    kq = LiengBetting.XuLy(r, ghe.Value, LiengHanhDong.To, Nhip(), them);
                }
                else if (conThieu > 0)
                {
                    kq = LiengBetting.XuLy(r, ghe.Value, LiengHanhDong.Theo, Nhip());
                }
                else
                {
                    kq = LiengBetting.XuLy(r, ghe.Value, LiengHanhDong.Xem, Nhip());
                }

                Assert.True(kq.HopLe, $"hành động hợp lệ bị từ chối: {kq.TuChoi} (ván {van})");
                soHanhDong++;

                // 🔴 Bất biến sau MỖI hành động.
                foreach (var q in r.Players.Values)
                {
                    Assert.True(q.Chip >= 0, $"chip ÂM ở ghế {q.SeatIndex} (ván {van})");
                    Assert.True(q.DaDat >= 0, $"đã đặt ÂM ở ghế {q.SeatIndex} (ván {van})");
                    Assert.Equal(taiSanDau[q.SeatIndex], TaiSan(q));
                }
                Assert.True(r.Vong <= LiengRoundState.VongToiDa, $"quá {LiengRoundState.VongToiDa} vòng");
            }

            // Ván xong: nồi phải khớp từng đồng.
            var noi = LiengPot.DungNoi(r.Players.Values);
            Assert.True(LiengPot.BaoToan(r.Players.Values, noi),
                $"NỒI LỆCH ở ván {van}: đặt {r.TongNoi}, nồi {noi.Sum(n => n.SoTien)}");

            // Mọi nồi phải có người tranh — nồi không ai ăn là tiền bốc hơi.
            foreach (var n in noi)
                Assert.NotEmpty(n.GheDuTranh);

            var conLai = r.ConTrongVan.Count();
            if (conLai == 1) thongKe["1 người còn lại"]++;
            else if (r.Vong >= LiengRoundState.VongToiDa) thongKe["hết vòng"]++;
            else thongKe["không cược được"]++;
        }

        _out.WriteLine($"{SoVan:N0} ván · {soHanhDong:N0} hành động · bất biến không gãy lần nào");
        foreach (var (k, v) in thongKe) _out.WriteLine($"  kết thúc vì {k}: {v:N0}");
    }

    /// <summary>
    /// Fuzz riêng cho nồi: dựng thẳng các trạng thái đặt cược ngẫu nhiên (kể cả những trạng thái
    /// máy cược khó sinh ra) và chốt bảo toàn. Tách khỏi bài trên để nếu vỡ thì biết ngay vỡ ở
    /// bộ dựng nồi chứ không phải ở máy cược.
    /// </summary>
    [Fact]
    public void Fuzz_dung_noi_luon_bao_toan_tung_dong()
    {
        var rnd = new Random(777);
        for (var lan = 0; lan < 50_000; lan++)
        {
            var soNguoi = rnd.Next(2, 10);
            var ds = new List<LiengPlayerRound>(soNguoi);
            for (var i = 0; i < soNguoi; i++)
                ds.Add(new LiengPlayerRound
                {
                    SeatIndex = i,
                    AccountId = i,
                    DaDat = rnd.Next(0, 20) * San,
                    DaUp = rnd.Next(0, 3) == 0,
                });

            // Phải còn ít nhất một người trong ván, đúng như ván thật.
            if (ds.All(p => p.DaUp)) ds[0].DaUp = false;
            if (ds.Where(p => !p.DaUp).All(p => p.DaDat == 0)) ds.First(p => !p.DaUp).DaDat = San;

            var noi = LiengPot.DungNoi(ds);
            Assert.True(LiengPot.BaoToan(ds, noi),
                $"lệch ở lần {lan}: đặt {ds.Sum(p => p.DaDat)}, nồi {noi.Sum(n => n.SoTien)}");
            foreach (var n in noi) Assert.NotEmpty(n.GheDuTranh);
        }
        _out.WriteLine("50.000 trạng thái nồi ngẫu nhiên — bảo toàn từng đồng");
    }

    // ── Bốn lỗi do vòng soi phản biện tìm ra (2026-09-22) ─────────────────────────────

    /// <summary>
    /// 🔴 TRÀN SỐ KHI TỐ. Bản đầu tính <c>canTra = conThieu + them</c> rồi mới so với chip.
    /// Với <c>them</c> cực lớn thì phép cộng TRÀN thành âm, chốt "tố quá số chip" bị vượt, và
    /// <c>Chip -= canTra</c> làm chip NỞ RA. Đo thật trước khi vá: chip 700 tụt xuống
    /// −9.223.372.036.854.775.307, mức cược thành âm. Client sửa đổi gửi được con số đó là in tiền.
    /// </summary>
    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(long.MaxValue - 1)]
    [InlineData(long.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    public void To_voi_so_tien_cuc_doan_KHONG_lam_tran_so(long them)
    {
        var r = DungVaThu(1000, 1000);
        LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 200);   // ghế 0 lên 300
        LiengBetting.XuLy(r, 1, LiengHanhDong.To, Nhip(), 200);   // ghế 1 lên 500 ⇒ ghế 0 thiếu 200
        var chipTruoc = r.Players[0].Chip;
        var datTruoc = r.Players[0].DaDat;

        var kq = LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), them);

        Assert.False(kq.HopLe);
        Assert.Equal(chipTruoc, r.Players[0].Chip);
        Assert.Equal(datTruoc, r.Players[0].DaDat);
        Assert.True(r.Players[0].Chip >= 0);
        Assert.True(r.MucCuoc > 0);
    }

    /// <summary>
    /// 🔴 TẤT TAY BẰNG KHOẢN DƯỚI MỘT TIỀN SÀN. Mức cao nhất trong bảng mức tố của client LUÔN
    /// là "tất tay", và nó có thể nhỏ hơn một tiền sàn khi người chơi gần cạn chip. Bản đầu chặn
    /// cứng ở một tiền sàn ⇒ client chào đúng nút đó rồi server từ chối, người chơi kẹt không có
    /// đường nào đi tiếp.
    /// </summary>
    [Fact]
    public void Tat_tay_bang_khoan_DUOI_mot_tien_san_van_HOP_LE()
    {
        var r = DungVaThu(150, 5000);      // ghế 0 còn đúng 50 chip sau tiền sàn
        Assert.Equal(50, r.Players[0].Chip);

        var kq = LiengBetting.XuLy(r, 0, LiengHanhDong.To, Nhip(), 50);   // dưới tiền sàn 100

        Assert.True(kq.HopLe);
        Assert.Equal(0, r.Players[0].Chip);
        Assert.Equal(150, r.MucCuoc);
        Assert.True(r.Players[0].TatTay);

        // Nhưng tố DƯỚI mức tối thiểu mà KHÔNG phải tất tay thì vẫn phải bị chặn.
        var r2 = DungVaThu(5000, 5000);
        Assert.False(LiengBetting.XuLy(r2, 0, LiengHanhDong.To, Nhip(), 50).HopLe);
    }

    /// <summary>
    /// 🔴 BẢN SAO TỚI SAU KHI LƯỢT QUAY VÒNG. Chốt lượt chỉ chặn được bản sao khi lượt đang ở
    /// người khác. Đo thật trước khi vá, bàn 2 người: ghế 0 tố 500, ghế 1 theo, vòng 2 mở và
    /// lượt về đúng ghế 0, bản sao lệnh cũ tới ⇒ chip 9.900 → 9.400 → 8.900. TRỪ HAI LẦN.
    /// </summary>
    [Fact]
    public void Ban_sao_toi_sau_khi_luot_QUAY_VONG_van_bi_chan()
    {
        var r = DungVaThu(10_000, 10_000);
        var t0 = _dongHo;

        LiengBetting.XuLy(r, 0, LiengHanhDong.To, t0, 500);
        LiengBetting.XuLy(r, 1, LiengHanhDong.Theo, t0.AddMilliseconds(30));
        Assert.Equal(2, r.Vong);
        Assert.Equal(0, r.LuotCua);          // lượt đã quay về đúng ghế 0
        var chipSauLan1 = r.Players[0].Chip;

        // Bản sao tới 60 ms sau bản gốc — nhanh hơn mọi thao tác tay của con người.
        var lai = LiengBetting.XuLy(r, 0, LiengHanhDong.To, t0.AddMilliseconds(60), 500);

        Assert.False(lai.HopLe);
        Assert.Equal(LiengTuChoi.BanSaoQuaSat, lai.TuChoi);
        Assert.Equal(chipSauLan1, r.Players[0].Chip);

        // Và hành động THẬT sau đó (người ta bấm lại, muộn hơn) vẫn phải đi được.
        Assert.True(LiengBetting.XuLy(r, 0, LiengHanhDong.To, t0.AddSeconds(3), 500).HopLe);
    }

    /// <summary>
    /// 🔴 NGƯỜI 0 CHIP KHÔNG ĐƯỢC TÍNH LÀ ĐANG TRONG VÁN. Bản đầu cho họ vào với đã-đặt = 0, và
    /// bộ dựng nồi lấy mốc từ người còn trong ván ⇒ không có mốc nào ⇒ KHÔNG nồi nào, trong khi
    /// tiền của người đã úp vẫn nằm đó. Đo thật trước khi vá: bảo toàn = False, tiền biến mất.
    /// </summary>
    [Fact]
    public void Nguoi_0_chip_ngoi_ngoai_van_va_tien_KHONG_boc_hoi()
    {
        var r = Dung(0, 1000, 1000);
        LiengBetting.ThuTienSan(r);

        Assert.True(r.Players[0].DaUp);              // ngồi ngoài ván
        Assert.Equal(0, r.Players[0].DaDat);
        Assert.Equal(2, r.ConTrongVan.Count());      // chỉ hai người có chip là đang chơi

        // Một người cược rồi người kia úp — ván bình thường, có mặt người 0 chip trong danh sách.
        LiengBetting.XuLy(r, 1, LiengHanhDong.To, Nhip(), 400);
        LiengBetting.XuLy(r, 2, LiengHanhDong.Up, Nhip());

        var noi = LiengPot.DungNoi(r.Players.Values);
        Assert.True(LiengPot.BaoToan(r.Players.Values, noi));
        Assert.Single(noi);
        Assert.Equal([1], noi[0].GheDuTranh);        // ghế 0 KHÔNG được tranh nồi
        Assert.Equal(600, noi[0].SoTien);            // 500 của ghế 1 + 100 tiền sàn của ghế 2
    }

    /// <summary>
    /// Có tiền trong ván mà không ai còn trong ván thì phải NÉM, không được trả rỗng.
    /// Ném thì ván không chốt ⇒ chip ở nguyên trong SQL ⇒ tiền AN TOÀN, và lần khởi động sau bộ
    /// dọn chip kẹt trả về ví. Trả rỗng là để tiền biến mất lặng lẽ.
    /// </summary>
    [Fact]
    public void Dung_noi_khi_khong_ai_con_trong_van_thi_NEM_chu_khong_nuot_tien()
    {
        List<LiengPlayerRound> ds =
        [
            new() { SeatIndex = 0, AccountId = 1, DaDat = 500, DaUp = true },
            new() { SeatIndex = 1, AccountId = 2, DaDat = 300, DaUp = true },
        ];
        var ex = Assert.Throws<InvalidOperationException>(() => LiengPot.DungNoi(ds));
        Assert.Contains("800", ex.Message);
    }

    // ── Lỗ hổng bài kiểm mà vòng soi chỉ ra ──────────────────────────────────────────

    /// <summary>
    /// Fuzz cũ chỉ kiểm TỔNG nồi, không kiểm CÁCH CHIA — nồi dồn sai chỗ mà tổng vẫn đúng thì
    /// nó không thấy. Bài này chốt cấu trúc: ai tranh nồi cũng phải còn trong ván, và càng lên
    /// nồi phụ thì càng ít người tranh.
    /// </summary>
    [Fact]
    public void Fuzz_cau_truc_noi_dung_chu_khong_chi_dung_tong()
    {
        var rnd = new Random(31337);
        for (var lan = 0; lan < 20_000; lan++)
        {
            var soNguoi = rnd.Next(2, 10);
            var ds = new List<LiengPlayerRound>();
            for (var i = 0; i < soNguoi; i++)
                ds.Add(new LiengPlayerRound
                {
                    SeatIndex = i,
                    AccountId = i,
                    DaDat = rnd.Next(1, 20) * San,
                    DaUp = rnd.Next(0, 3) == 0,
                });
            if (ds.All(p => p.DaUp)) ds[0].DaUp = false;

            var noi = LiengPot.DungNoi(ds);
            Assert.True(LiengPot.BaoToan(ds, noi));

            for (var i = 0; i < noi.Count; i++)
            {
                Assert.NotEmpty(noi[i].GheDuTranh);
                Assert.True(noi[i].SoTien > 0);

                foreach (var g in noi[i].GheDuTranh)
                    Assert.False(ds[g].DaUp, $"ghế {g} đã úp mà vẫn được tranh nồi {i}");

                if (i > 0)
                    Assert.True(noi[i].GheDuTranh.Count <= noi[i - 1].GheDuTranh.Count,
                        $"nồi {i} có nhiều người tranh hơn nồi {i - 1}");
            }
        }
        _out.WriteLine("20.000 trạng thái — cấu trúc nồi đúng, không chỉ tổng đúng");
    }

    /// <summary>Vòng 2 và 3 phải mở từ ĐÚNG ghế mở vòng, không phải luôn từ ghế 0.</summary>
    [Fact]
    public void Vong_sau_mo_tu_dung_ghe_mo_vong()
    {
        var r = new LiengRoundState { RoundId = 1, TienSan = San, GheMoVong = 2 };
        for (var i = 0; i < 3; i++)
            r.Players[i] = new LiengPlayerRound { SeatIndex = i, AccountId = i, Chip = 10_000 };
        LiengBetting.ThuTienSan(r);

        Assert.Equal(2, r.LuotCua);                                   // vòng 1 mở từ ghế 2
        LiengBetting.XuLy(r, 2, LiengHanhDong.Xem, Nhip());
        Assert.Equal(0, r.LuotCua);                                   // rồi quay vòng
        LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());
        LiengBetting.XuLy(r, 1, LiengHanhDong.Xem, Nhip());

        Assert.Equal(2, r.Vong);
        Assert.Equal(2, r.LuotCua);                                   // vòng 2 cũng mở từ ghế 2
    }

    /// <summary>
    /// Luật "chỉ còn 1 người có chip thì hết cược" phải áp CẢ ở đường tiền sàn, không chỉ giữa
    /// ván — bài cũ chỉ kiểm nhánh giữa ván.
    /// </summary>
    [Fact]
    public void Chi_con_MOT_nguoi_co_chip_NGAY_TU_TIEN_SAN_thi_khong_cuoc()
    {
        var r = Dung(10_000, 80);      // ghế 1 cạn ngay ở tiền sàn
        LiengBetting.ThuTienSan(r);

        Assert.True(r.Players[1].TatTay);
        Assert.True(r.DaXong);
        Assert.Null(r.LuotCua);
    }

    /// <summary>Xem bị chặn ngay ở biên 1 đồng thiếu, không chỉ ở khoản thiếu lớn.</summary>
    [Fact]
    public void Xem_bi_chan_ngay_khi_chi_thieu_MOT_dong()
    {
        var r = DungVaThu(1000, 1000);
        r.MucCuoc = r.Players[0].DaDat + 1;    // thiếu đúng 1 đồng

        var kq = LiengBetting.XuLy(r, 0, LiengHanhDong.Xem, Nhip());
        Assert.False(kq.HopLe);
        Assert.Equal(LiengTuChoi.ConThieuTienKhongDuocXem, kq.TuChoi);
    }
}
