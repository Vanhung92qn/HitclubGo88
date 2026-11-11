# Thử Bắn Cá như người chơi (phòng 1, 3, 4 + trang admin)

Viết cho: chủ dự án. Làn `game/banca`, đủ bước A–J của `THIET-KE-BAN-CA.md` §15: phòng 1 (cá thường + cá đặc biệt), phòng 3 (Rồng +
Hũ Rồng), phòng 4 (Thiềm Thừ + Hũ Thiềm Thừ + súng cóc), lịch sử chơi, đối soát, nén, trang admin "Bắn Cá" (RTP phòng, lệnh nổ hũ),
auto thua, khách ảo. **Chưa có:** Hàn Băng (Q11, để sau).

## Trước khi thử

1. Lead gộp nhánh `game/banca` và deploy (làn này không tự gộp, không tự deploy).
2. Client phải có vá **#31** (sảnh gia hạn token trước khi mở game cc30 — đã phát hành) và vá **#32** (cá, Rồng, Thiềm Thừ được vẽ; trước
   vá đó cá thường, Rồng, Thiềm Thừ không bao giờ hiện, chỉ thấy Cá Đầu Đàn và hiệu ứng — `docs/VA-CLIENT.md`). Khoá `IPMaster88` mà Bắn Cá
   đọc nằm trong `/cc30/config.json` do server trả.
3. Mở công tắc: `game-switch 400 open` (migration mang game vào ở trạng thái **đóng**).
4. Token sảnh sống 15 phút: từ vá #31 sảnh tự gia hạn trước khi mở Bắn Cá, không cần đăng nhập lại.
5. Cần gạt (RTP phòng, lệnh nổ hũ, auto thua) chỉ chạy khi **đăng ký đóng** (như mọi game). Khách ảo **bật** từ deploy mang
   `BanCa__Bots__Enabled: "true"` + `Crowd__Uses__400__Seats__*` (chủ dự án "Bật" 2026-11-08, `THIET-KE-BAN-CA.md` §12.1).

## Luật để đối chiếu

- **Vào phòng mang theo toàn bộ ví chính** (ký quỹ của phiên). Số dư trong phòng là số ký quỹ; **rời phòng thì trả hết về ví chính**.
- Mức đạn phòng 1: 100 · 200 · 500 · 1K · 2K · 5K · 10K · 20K · 50K · 100K (vào phòng cần ví ≥ 100). Phòng 3 và 4: 1K · 2K · 5K · 10K
  · 20K · 50K · 100K · 200K · 500K · 1M (vào phòng cần ví ≥ 1K).
- Mỗi phát trừ đúng mức đạn. Bắt được cá ⇒ nhận **mức đạn × hệ số cá** (bảng hệ số trong game, `Info_HSC`). RTP 96 % mọi phòng: chơi
  lâu, mỗi 100 đặt về trung bình khoảng 96; từng phát thì may rủi.
- Một con cá chỉ trả **một lần**: hai người cùng bắn trúng, người ghi trước được (khách ảo cũng vậy — cá khách bắt thì không còn).
- **Cá đặc biệt** (§9.1): Mực Laser ×50 + súng laser (ngân sách ×100 mức đạn, giữ 24 h); Cá Bom ×30 + nổ (ngân sách ×100–×500, cá thường
  trên màn chết tới hết ngân sách); Vua Cá ×50 tăng +1 mỗi phát trúng không bắt (tối đa ×268), bắt Vua thì 8 lính còn sống chết theo
  (×18 mỗi con); Cá Đầu Đàn (đàn diễu hành) bắt thì cả đàn còn sống chết theo.
- **Phòng 3 — Rồng** (§10.1): mỗi pha thường, ở giây 60 có cảnh báo rồi Rồng bơi 42 s. Phát trúng Rồng có thể rơi **ngọc** (2 % ở mức
  thấp nhất, +0,5 % mỗi mức), mỗi ngọc trả ngay. Đủ ngọc thứ 7 trong một lượt ⇒ **nổ cả Hũ Rồng** (viên thứ 7 khó hơn khi hũ lớn, dễ
  hơn khi đạn lớn). Hết 42 s ⇒ Rồng bỏ đi, bảng tổng ngọc từng ghế.
- **Phòng 4 — Thiềm Thừ** (§10.1): ngồi giữa màn; mỗi phát trúng có thể đẩy giai đoạn: gầm (cá thường trên màn chết trong ×60), ×140,
  ×220, rồi giai đoạn nổ hũ; xu Âm Dương ×3–×5; "Chí Mạng" nổ hũ ngay (hiếm). Nổ hũ ⇒ người nổ nhận **súng cóc**: 100 viên miễn phí ở
  mức 1K, 300 s, cá bắt bằng súng nhân thêm ×2–×88. Thiềm Thừ hồi giáp sau 30 s.
- **Hũ**: mầm 50.000.000 mỗi phòng 3, 4; mọi phát ở phòng đó góp 1 %; nổ thì trả đúng số hũ lúc đó và nạp lại mầm cùng lúc. Số hũ hiện
  ở sảnh cá và trong phòng; nổ hũ thì cả sảnh nhận thông báo.
- Ví trong phòng cạn ⇒ phát bị từ chối, server tự kéo thêm tiền mới vào ví chính (nếu có); không có gì ⇒ popup "Số dư trong ví không
  đủ, vui lòng nạp thêm."; bấm OK là rời phòng.
- Ẩn ứng dụng (đổi tab) rồi mở lại ⇒ client bỏ các đạn đang bay ⇒ **server hoàn tiền** những đạn đó.
- Mất mạng ⇒ ghế giữ 60 s. **5 phút không bắn** ⇒ mời ra, tiền về ví chính.

## Thử — phòng 1

| # | Làm gì | Phải thấy |
|---|---|---|
| 0 | Tải trang, nhìn biểu tượng "SUN CÁ" ở sảnh chính | Ô hũ hiện **hũ lớn hơn** trong Hũ Rồng / Hũ Thiềm Thừ — ≥ 50 tr (mầm), không còn 0 (số đọc lúc tải trang) |
| 1 | Bấm biểu tượng Bắn Cá ở sảnh | Sảnh cá mở; số dư ví chính hiện đúng; số Hũ Rồng, Hũ Thiềm Thừ hiện ≥ 50 tr ngay từ đầu (game host nạp mầm khi công tắc mở) |
| 2 | Bấm phòng 1 | Vào bàn: cá bơi kín màn, ghế mình có tên và số dư = **toàn bộ ví chính**; ví chính (ở sảnh chính) về 0 tới khi rời |
| 3 | Bắn vài phát mức 100 vào khoảng trống | Mỗi phát số dư giảm 100 (sau ~0,3 s server xác nhận) |
| 4 | Bắn vào cá nhỏ (×2, ×3…) tới khi bắt được | Cá chết, hiện "+tiền" = mức đạn × hệ số con đó; số dư cập nhật ngay sau đó |
| 5 | Đổi mức đạn (vd. 1K), bắn tiếp | Trừ đúng mức mới; bắt được thì trả theo mức của **chính viên đạn đó** |
| 6 | Bắn Mực Laser tới khi bắt được, rồi dùng súng laser quét một đàn cá | Nhận ×50; laser giết cá trong tia tới hết ngân sách ×100; súng còn nếu rời phòng rồi vào lại trong 24 h |
| 7 | Bắn Cá Bom tới khi bắt được | Nhận ×30, nhiều cá thường trên màn nổ chết cùng lúc, cộng tiền của chúng |
| 8 | Bắn Vua Cá (cá lớn có 8 lính đi kèm) | Hệ số trên Vua tăng mỗi phát trúng; bắt được ⇒ lính còn sống chết theo, tiền = hệ số Vua + ×18 mỗi lính |
| 9 | Chờ đàn diễu hành có cá đầu đàn, bắn đầu đàn | Bắt được ⇒ cả đàn còn sống chết theo, cộng tiền cả đàn |
| 10 | Mở cửa sổ thứ hai bằng tài khoản khác (admingame2…), vào phòng 1 | Cùng bàn nếu còn ghế: hai bên thấy nhau, thấy đạn của nhau, thấy cá người kia bắt chết biến mất |
| 11 | Bắn liên tục rồi đổi tab ngay, chờ vài giây, quay lại | Bàn vẽ lại đúng chỗ cá đang bơi; số dư = trước lúc ẩn trừ các phát đã trúng/trượt — đạn đang bay lúc ẩn được hoàn |
| 12 | Ngắt mạng (DevTools → Offline) dưới 60 s rồi bật lại | Vào lại đúng ghế, đúng số dư |
| 13 | Ngồi yên không bắn 5 phút | Popup mời ra do không thao tác, về sảnh sau vài giây; ví chính nhận lại đủ số dư trong phòng |
| 14 | Bắn tới khi số dư dưới mức thấp nhất | Popup "Số dư trong ví không đủ, vui lòng nạp thêm."; OK ⇒ rời phòng, ví chính nhận phần còn lại |
| 15 | Vào phòng, bắn ít phát, bấm nút Thoát | Về sảnh cá; ví chính = số dư trong phòng lúc thoát |
| 16 | Về sảnh chính, mở hồ sơ → lịch sử chơi | Dịch vụ "Bắn Cá", mỗi lần ngồi một dòng: `#CA… - Bắn N phát, Đặt X, Thắng Y` (hoặc `Thua Y`); N không tính đạn được hoàn |
| 17 | Đóng tab khi đang ngồi, không mở lại | Sau khoảng 1 phút server tự đóng phiên; ví chính nhận lại đủ |

## Thử — phòng 3 (Rồng) và phòng 4 (Thiềm Thừ)

| # | Làm gì | Phải thấy |
|---|---|---|
| 18 | Vào phòng 3, chờ tới giây ~60 của pha | Cảnh báo Rồng, Rồng bơi qua ~42 s |
| 19 | Bắn Rồng ở mức cao | Thỉnh thoảng rơi ngọc (đếm trên ghế mình), mỗi ngọc cộng tiền ngay; hết lượt ⇒ bảng tổng ngọc từng ghế, Rồng đi |
| 20 | Mở trang "Hũ Rồng" trong phòng | 6 số = giá trị k ngọc ở mức đạn cao nhất |
| 21 | Vào phòng 4 | Thiềm Thừ ngồi giữa màn, cá thường bơi quanh |
| 22 | Bắn Thiềm Thừ liên tục | Lúc gầm: cá thường trên màn chết, cộng tiền; giáp rơi / nổ giáp theo giai đoạn, cộng tiền; thỉnh thoảng rơi xu |
| 23 | (Dùng lệnh nổ của admin, mục dưới) bắn Thiềm Thừ tới khi nổ | Thông báo nổ hũ cả sảnh; tiền hũ vào số dư; hũ về 50 tr; nhận súng cóc 100 viên — bắn không trừ tiền, cá bắt nhân thêm; hết 300 s súng mất |
| 24 | Mở bảng lịch sử hũ (nút lịch sử hũ của game) | Lần nổ vừa rồi đứng đầu: giờ, tên, phòng, số tiền |

## Thử — trang admin "Bắn Cá" (đăng ký phải đóng)

| # | Làm gì | Phải thấy |
|---|---|---|
| 25 | Mở trang admin → "Bắn Cá" | Ba phòng (RTP, số hũ, lệnh chờ), các bàn đang chạy (ghế, người, ký quỹ, đạn đang bay), tiền người thật hôm nay, lần nổ gần nhất |
| 26 | Đổi RTP phòng 1 thành 50 %, chơi một lúc | Bắt cá khó hẳn (bàn đọc lại cần gạt mỗi 10 s); đặt lại 96 % sau khi thử |
| 27 | Đặt lệnh nổ Hũ Thiềm Thừ cho chính tài khoản đang ngồi phòng 4, rồi bắn Thiềm Thừ | Phát trúng kế tiếp nổ hũ; lệnh chuyển "đã nổ"; lần nổ ghi rõ theo lệnh |
| 28 | Đặt lệnh nổ Hũ Rồng cho mình, bắn Rồng | Ngọc rơi mỗi phát trúng, mỗi ngọc trả **0,96 × mức đạn** (rơi chắc); ngọc thứ 7 nổ hũ (vẫn phải đủ 6 ngọc trước, trong lượt Rồng đó) |
| 29 | Đặt lệnh nổ rồi bấm Huỷ | Lệnh "đã huỷ"; bắn boss không nổ theo lệnh nữa |
| 30 | Trang "Auto thua" → Bắn Cá 100 %, bắn vài phát vào cá nhỏ | Không bắt được con nào; đặt lại 0 % sau khi thử |

## Khách ảo (khi lead đã bật)

| # | Làm gì | Phải thấy |
|---|---|---|
| 31 | Vào một bàn trống | Trong vài giây có khách đầu tiên (tên đám đông), rồi từng người một tới — số khách theo giờ: 1 lúc ~1–8 h, 2 ban ngày, 3 lúc ~17–23 h (`THIET-KE-BAN-CA.md` §12.2) |
| 32 | Xem khách bắn một lúc | Súng xoay theo cá, đạn đón đầu con cá đang bơi; bắn từng loạt rồi nghỉ, có lúc nghỉ lâu; có khách khoá cá to (đạn bám theo cá); mức cược khách thỉnh thoảng đổi |
| 33 | Xem cá chết | Chỉ cá thường **mà khách vừa bắn vào** mới chết dưới đạn khách; boss, Rồng, Thiềm Thừ, Mực, Cá Bom, Vua Cá khách có bắn nhưng không bao giờ bắt |
| 34 | Vào lần lượt ba phòng (Khám Phá Đại Dương, Kho Báu Thần Long, Thu Phục Thiềm Thừ) | Mỗi phòng một nhóm khách khác nhau; ra vào lại một phòng thì thường gặp người khác |
| 35 | Cho tài khoản thứ hai vào cùng bàn khi đủ ghế | Một khách nhường ghế (rời trước), người thật ngồi vào |
| 36 | Mọi người thật rời bàn | Khách rời hết; khách không có dòng nào trong DB, không bút toán |

## Lịch sử hũ ảo (V347)

| # | Làm gì | Phải thấy |
|---|---|---|
| 37 | Phòng 3 hoặc 4 → nút "Lịch sử hũ" | Có nhiều trang lần nổ từ 08/11, mỗi ngày ~1–2 lần mỗi hũ, tiền ~55–100 tr, tên là khách của phòng đó; lần nổ thật (nếu có) nằm xen đúng giờ |
| 38 | Trang admin "Bắn Cá" → cột "Lịch sử hũ ảo" → Tắt phòng 3 | Trong ≤ 30 s popup phòng 3 chỉ còn lần nổ thật; phòng 4 không đổi. Bật lại thì hiện lại đúng các lần cũ |
| 39 | Xem số hũ trong phòng, icon sảnh, thông báo | Không đổi vì lần nổ ảo: không thông báo, số hũ vẫn là số thật |

Thấy sai ở bước nào: gửi **giờ**, **tài khoản** và ảnh màn hình (cả số `#CA…` nếu đã có trong lịch sử) — làn tra phiên đó trong DB.

## Mục admin "Bắn Cá" (V348–V349)

| # | Làm gì | Phải thấy |
|---|---|---|
| 40 | Thanh bên → nhóm **Bắn Cá** → Tổng quan, khi đang chơi ở một tài khoản | Tiền bắn / trả / nhà cái giữ của hôm nay đổi theo vài giây; phòng đang chơi có người; đường cong theo 10 phút; cá vừa bắt nằm trong bảng "Cá bị bắt" có hình cá |
| 41 | Bàn đang chơi | Bàn của mình, đúng ghế, "Giữ" = số dư trong game; bấm ghế mở chi tiết phiên |
| 42 | Lịch sử phiên → tìm theo tên tài khoản → bấm một phiên | Ngăn chi tiết: mua vào, đã bắn, đã trúng, lãi/lỗ, cá theo loại, phát trúng lớn nhất, mức đạn đã dùng; Esc đóng |
| 43 | Thống kê → 7 ngày | Mỗi ngày ba dòng phòng (ngày có chơi); tổng khớp trang Tổng quan cho hôm nay |
| 44 | Người chơi → bấm một người | Các phiên của người đó trong khoảng |
| 45 | Hũ & cài đặt → Khách ảo: tắt | Trong ≤ 30 s khách trong game rời hết; bật lại thì khách tới lại từng người |
| 46 | Hũ & cài đặt → Tối đa mỗi bàn: 1 | Bàn đang có 2–3 khách: khách dư rời dần, còn 1 |

## Kiểm tiền sau khi thử (lead hoặc làn chạy)

- Lệnh worker `reconcile` phải sạch: mười bốn kiểm Bắn Cá — `BanCaEscrowHoldsWhatTheSessionSays`, `BanCaBatchMovedAsItSays`,
  `BanCaMainMovedAsTheSessionSays`, `BanCaSessionHasOnlyItsTransactions`, `BanCaBulletGoesOneWay`, `BanCaBatchesLeadToTheSession`,
  `BanCaLaserPaidWithinItsBudget`, `BanCaAlongComesWithItsFeature`, `BanCaPopPaidWhatItsJackpotHeld`, `BanCaJackpotMovesOnlyWithItsRoom`,
  `BanCaJackpotHoldsItsSeed`, `BanCaRoarKilledWithinItsWorth`, `BanCaCannonFiresWhatItWasGranted`, `BanCaCannonShotGoesOneWay` —
  không báo gì.
- Thông báo "phiên mở 30 phút không lô nào" không phải vi phạm, nhưng nghĩa là không host nào đang phục vụ phiên đó — báo lại.
