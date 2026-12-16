# Thiết kế và plan — họ Mini Slot: Mini Poker (199), Kim Cương (202), Dragon Ball (219)

Ngày: 2026-11-01 · Trạng thái: 🟢 HIỆN HÀNH — **chủ dự án duyệt theo đề xuất 2026-11-01 (Q1–Q9)**; cách server chạy ba bản mini slot, các quyết định đã chốt và kế hoạch từng bước.

> **Gói dọn 2C (V732, 2026-12-17):** dòng Hitclub + Go88 không còn Kim Cương (202) và Dragon Ball (219) của Sunwin: mất công tắc, dây và host.
> Mini Poker (199) và Kim Cương AnyTwo (2202, client vẫn gửi 202; lưới `KimCuongLines`) vẫn chạy trên lõi họ ở đây. Mọi đoạn về hai bản đã bỏ
> dưới đây là lịch sử.

Hợp đồng dây (có `file:dòng`): [`HOP-DONG-MINI-SLOT.md`](HOP-DONG-MINI-SLOT.md). Chính sách can thiệp: [`TINH-NANG-CHO-PHEP.md`](TINH-NANG-CHO-PHEP.md).

Mục lục: 1 Tóm tắt · 2 Câu hỏi cần chốt · 3 Luật và RTP · 4 Kiến trúc · 5 Đường tiền · 6 Hũ · 7 Socket và REST · 8 Can thiệp · 9 Đối soát, nén, lịch sử · 10 Plan · 11 Ngoài phạm vi · 12 Bot quay hũ (duyệt 2026-11-05)

## 1. Tóm tắt

- Không có ván, không có bàn: **mỗi lần quay là một giao dịch sổ cái nguyên tử**, xong trong một lần gọi. Không ký quỹ, không người lái ván, không lease.
- Bảng trả lấy đúng từ ảnh luật client, lưu thành dữ liệu. Kết quả dùng RNG mật mã.
- Hũ đề xuất là **tiền thật trong sổ, một tài khoản cho mỗi cặp (game, mức cược)**, nổ theo ký hiệu như luật in trên client. Khác Mô hình A nên phải được chủ dự án chốt (Q1).
- Mã: tầng họ `Games.Slots`; phần riêng ở thư mục con `MiniPoker`, `KimCuong`, `DragonBall`. Tầng họ không ghi cứng gid.

## 2. Câu hỏi đã chốt

Chủ dự án duyệt theo đề xuất 2026-11-01: cột "Đề xuất" dưới đây là quyết định.

| # | Câu hỏi | Đề xuất | Vì sao / đánh đổi |
|---|---|---|---|
| **Q1** | Hũ slot nổ tự nhiên hay admin đặt (Mô hình A)? | **Tự nhiên theo ký hiệu, tiền thật trong sổ.** Admin vẫn ép nổ được (§8) | `THIET-KE-HU.md:36` đã tách slot quay hũ khỏi khung hũ cũ, và việc giao yêu cầu trích hũ trong giao dịch sổ cái. Luật client in "NỔ HŨ" theo bài. Theo Mô hình A: RNG phải loại mẫu nổ, hũ chỉ là số hiển thị, `iJ` chỉ bật khi admin đặt, không cần `AccountKind` 28 |
| **Q2** | Mức hũ? | Mầm **5.000 × mức cược** (500 K / 5 tr / 50 tr), trích **1% tổng cược**, không trần | Icon sảnh tự sinh số 100 K–1 tr, 1–10 tr, 10–100 tr khi không có dữ liệu (`MiniSlotGameItemView.ts:101-110`), nên 5.000 lần rơi đúng khoảng đó |
| **Q3** | "Thùng Phá Sảnh J" của Mini Poker là gì? | **Thùng phá sảnh có chứa lá J** (16 tay, 7-J đến 10-A, 1/162.435 lượt) | Ảnh chỉ in một ví dụ 9-K♦. Cách khác: chỉ đúng 9-10-J-Q-K mỗi chất (4 tay, 1/649.740). Các thùng phá sảnh còn lại trả ×1000 |
| **Q4** | Dragon Ball: tiền cược một lượt là bao nhiêu? | **Bằng mức cược, 27 dòng không tính thêm** | Mẫu prefab: mức 500, 27 dòng, tổng cược 500. Hệ số rất nhỏ (0,1 / 0,35) chỉ hợp lý khi đó. Kim Cương thì tính theo dòng: mẫu 100 × 20 = 2.000 |
| **Q5** | Chỗ luật in không nói rõ | (a) Kim Cương: **Đỏ không trả**, đúng bảng in. (b) Hai ký hiệu tính ở **cuộn 1–2**. (c) Một dòng chỉ lấy **mức trả cao nhất**, nên Wild Wild Đỏ trả ×0,8. (d) Dragon Ball: Frieza giữa **cuộn 4** thì cả hai hệ số về ×1; Frieza giữa **cuộn 5** thì giữ hệ số cuộn 4. (e) Một lượt **nổ tối đa một lần**; dòng nổ thêm trả như dòng thường | (d) là cách đọc "Frieza đứng trước" theo ví dụ ảnh luật, và là cách đọc kém rõ nhất |
| **Q6** | RTP mục tiêu? | Kim Cương và Dragon Ball **~93,5%** cả hũ. Mini Poker giữ **nguyên 5 lá đều từ bộ 52** | Mini Poker không có trọng số để chỉnh: bảng in cho sẵn 93,94%. Với Q2 + Q3 thì cả hũ khoảng **98%**; muốn thấp hơn thì dùng cần gạt §8 hoặc giảm mầm |
| **Q7** | 1308 lấy lượt miễn phí từ đâu? | **Không làm đợt này** | Cả ba bản không gửi, không xử lý 1308 (`HOP-DONG-MINI-SLOT.md` §2); 1303, 1305 cũng vậy. Câu này thuộc đợt 4 slot lớn |
| **Q8** | Trang admin đợt này gồm gì? | Công tắc, thống kê (lượt, tiền vào/ra, RTP đo được, hũ), **% auto-thua theo game**, **ép lượt kế tiếp của một tài khoản** (nổ hũ, hoặc đặt đúng ký hiệu) | Là bước cuối, tách được nếu muốn giao sớm phần game |
| **Q9** | "Xếp Hạng" có tên ảo không? | **Không**: chỉ lượt thật, xếp theo tiền thắng, tối đa 60 dòng | Client không đòi hỏi. Sandbox một người nên bảng sẽ thưa; thêm top ảo kiểu Lô Đề là việc riêng |

## 3. Luật và RTP

**RNG**: mọi ô rút độc lập qua `IRandomSource` tiêm vào, production dùng `RandomNumberGenerator`. Một lượt không có trạng thái, không nhớ lượt trước.

**Tiền thưởng** là số nguyên: hệ số lưu theo phần vạn (0,35 = 3.500). Mọi mức cược chia hết nên không có phần dư; tầng bảng trả khẳng định điều này lúc nạp, không làm tròn âm thầm.

Số dưới đây là **tính chính xác bằng duyệt tổ hợp qua `Evaluate` thật**. Mô phỏng 20 triệu lượt mỗi bản (B1, `RtpTests`, ±1 độ lệch chuẩn): Mini Poker 93,838% ± 0,104; Kim Cương 92,022% ± 0,016; Dragon Ball 91,908% ± 0,109; đều trong sai số. Tần suất nổ đo được: 1/160.000, 1/56.818 và 1/909.091 lượt (ở Kim Cương là cả 20 dòng).

| Bản | Cách rút | RTP không hũ | Tần suất nổ | Phần mầm hũ | Trích | RTP cả hũ |
|---|---|---|---|---|---|---|
| Mini Poker (Q3 = 16 tay) | 5 lá đều từ bộ 52 | **93,94%** | 1/162.435 lượt | +3,08% | +1% | **~98,0%** |
| Mini Poker (nếu Q3 = 4 tay) | như trên | 94,40% | 1/649.740 lượt | +0,77% | +1% | ~96,2% |
| Kim Cương | trọng số cuộn: Wild 1, Xanh dương 1, Đỏ 4, Cam 8, Xanh lá 40, Tím 50 | **92,04%** | 8,9 × 10⁻⁷ mỗi dòng | +0,44% | +1% | **~93,5%** |
| Dragon Ball | cuộn 1–3: Goku 2, Vegeta 2, Piccolo 4, Gohan 14, Wild 1, Frieza 8; cuộn 4–5: Frieza 60, ×3 10, ×5 4, ×10 1 | **91,96%** | 1,06 × 10⁻⁶ mỗi lượt | +0,53% | +1% | **~93,5%** |

Trọng số là **đề xuất**, là dữ liệu, chỉnh được mà không đổi logic; client không biết chúng. Tỷ lệ lượt có thắng (đủ dòng, đo được): Mini Poker 20,6%, Kim Cương 94,0% (phần lớn là khoản nhỏ dưới tổng cược), Dragon Ball 68,5%.

## 4. Kiến trúc

```
src/Games.Slots/                  luật thuần: không I/O, đồng hồ, RNG tự tạo
  IRandomSource, Paytable, SpinResult, ISlotMachine (Spin, Evaluate)
  LineGrid                        lưới nhiều cuộn + dòng + trọng số (KC, DB dùng chung)
  MiniPoker/   MiniPokerMachine, HandRank (kiểm trùng client trên 2.598.960 tay)
  KimCuong/    KimCuongTable      dữ liệu + cách đọc dòng
  DragonBall/  DragonBallTable    dữ liệu + hệ số cuộn 4, 5
src/Platform.Infrastructure/Games/Slots/
  SlotSpinStore                   một giao dịch quay
  SlotPoolReader, SlotHistoryStore, LedgerReconciler.Slots.cs
src/Platform.GameHost/Games/Slots/
  SlotCommands                    khai báo ZoneCommand; định tuyến theo gid tới bản
  MiniPoker/ KimCuong/ DragonBall/   khung dây từng bản (1302, 1300)
  SlotJackpotPump, SlotJackpotWatch   đẩy 1304, 10000
src/Platform.Protocol/Slots/      SlotWire, tên ô tường minh
```

**Chỗ cắm cho 4 slot lớn (204, 205, 217, 218):** thêm một `ISlotMachine` và một bộ khung dây. `ISlotMachine`, `LineGrid`, bảng spin, tài khoản hũ, lịch sử đều nhận gid làm tham số. **Không** dựng trước vòng thưởng, quay miễn phí hay `fss`: chưa bản nào dùng.

## 5. Đường tiền

Khuôn: `LoDeDrawStore.SellAsync` (`PostgresLedger.PostWithinLockedAsync`).

Một lượt, trong một giao dịch DB:

1. Khoá theo `account_id` tăng dần: ví chính người chơi, `HouseCapital`, tài khoản hũ của (gid, mức cược).
2. Kiểm trong giao dịch: phiên còn sống, công tắc game mở (`GameSwitchStore.IsOpen`), số dư đủ, đọc dưới khoá.
3. Đọc cần gạt (§8), rồi chốt kết quả. Toàn bộ chạy lại nếu giao dịch thử lại vì deadlock; không gì của lần chạy trước sống sót.
4. Với `S` = tổng cược, `C` = ⌊S × trích⌋, `W` = thưởng dòng, `J` = tiền hũ nếu nổ, `T` = phần bù về mầm:

   | Tài khoản | Bút toán |
   |---|---|
   | Ví người chơi | `−S + W + J` |
   | Hũ | `+C − J + T` |
   | `HouseCapital` | `+(S − C) − W − T` |

   Tổng bằng 0. `J` = số dư hũ đọc dưới khoá + `C`. `T` = phần còn thiếu để hũ đạt mầm, chạy cả ở lượt đầu tiên nên không cần bước bơm vốn riêng.
5. `INSERT game.slot_spin` với ký hiệu, dòng trúng, `S`, `C`, `W`, `J`, `T`, nguồn kết quả.
6. `COMMIT`, **rồi** mới trả khung 1302 (rule 19).

**Khoá chống trùng:** `sl:spin:<request_id>`, server sinh mỗi lệnh; client không có mã yêu cầu. Chuỗi `intent` của sổ cái gồm gid, người chơi, mức cược, dòng; **không** gồm kết quả, vì kết quả có thể được chốt lại khi giao dịch chạy lại.

**Cổng lab của cần gạt:** chỉ áp khi đăng ký công khai đã đóng, như mọi game (`IdentityOptions.RegistrationClosed`, kiểm cả lúc đặt lệnh lẫn lúc quay). Đang mở thì lệnh vẫn chờ và lượt là lượt thường.

**Không đẩy số dư sau một lượt:** `LedgerBalancePublisher` bỏ qua kiểu tham chiếu 15; client tự hỏi 310 khi máy dừng.

**Kết cục không rõ** (rule 10): thử lại **cùng khoá** vài lần trong lệnh; nếu đã ghi thì đọc lại đúng dòng `slot_spin` và trả khung thật. Vẫn không rõ thì trả `mgs` báo chưa rõ kết quả, không báo thua, không làm lại bằng khoá mới. Vì lượt nguyên tử nên **không cần bộ gỡ** như ván có ký quỹ: khoá hoặc đã ghi đủ, hoặc chưa ghi gì.

**Ràng buộc DB:**

- `AccountKind` 28 `SlotJackpot`, chủ là `game.slot_pool.id`, `allow_negative = false`.
- `LedgerReferenceKind` 15 `SlotSpin`.
- `slot_spin`: `request_id UNIQUE`, `CHECK` độ dài `symbols`, `won >= jackpot_won >= 0`, `stake > 0`.
- `slot_spin` chỉ `INSERT`; trigger từ chối `UPDATE`, `DELETE` trừ vai trò nén (như các bảng ván).
- Mức cược chỉ nhận `b ∈ game.slot_pool` của gid đó; `ls` phải không trùng và nằm trong dòng của bản. Dragon Ball đòi đủ 27; Mini Poker đòi `[0]`.

Migration V170 thêm kiểu tài khoản, bảng, ba dòng công tắc **đóng**, các dòng hũ.

## 6. Hũ

- Một dòng `game.slot_pool` cho mỗi (gid, mức cược): `seed`, `contribution_bp`. Số dư **chính là** số dư tài khoản sổ cái.
- Hiển thị đọc số dư đã commit, chỉ để xem; quyết định tiền luôn đọc dưới khoá. Trước lượt đầu chưa có tài khoản thì hiện `seed`.
- Nổ: người trúng nhận toàn bộ hũ, hũ về mầm trong cùng giao dịch. Hai lượt nổ cùng lúc: khoá dòng xếp hàng, lượt sau chỉ nhận mức hũ sau lượt trước.
- Đánh đổi: mỗi lượt khoá dòng hũ **và** dòng `HouseCapital` chung của mọi game, nên các lượt xếp hàng với nhau và với quyết toán game khác. Chấp nhận được ở sandbox một người; B3 đo số lượt/giây để lead biết. Nếu số đo xấu thì chia nhỏ theo khuôn `HouseRakePending`, không làm trước khi có số đo.

Nếu Q1 chọn Mô hình A: bỏ tài khoản hũ và bút toán hũ, RNG loại mẫu nổ, nối vào `JackpotStore`. Phần còn lại không đổi.

## 7. Socket và REST

Khai báo trong `SlotCommands.Declared`; `ZoneCommands.ForHost` chỉ thêm một tham số `slots` (lead hoà giải với làn Trên Dưới):

| Lệnh | Hàng | Ngân sách | Hành vi |
|---|---|---|---|
| 1302 | `Ordered` | theo người chơi, 5 lần liền rồi 1 lần mỗi 250 ms | **luôn trả lời**, kể cả lúc chưa đăng nhập, quá ngân sách, game đóng (`IZoneCommandRefusal`, `mgs`) |
| 1300 | `Ordered`, **không** `Foldable` | 10 lần liền rồi 1 lần mỗi giây; quá ngân sách thì bỏ, không đóng socket | game đóng vẫn trả `Js` + `ls`, để client không kẹt. Hàng `Foldable` gộp theo số lệnh, không xem thân lệnh: ba cửa sổ gửi ba `gid` gần như cùng lúc sau LogIn thì sẽ mất đăng ký, Dragon Ball mất luôn `ls` |
| 10001 | `Foldable` | như trên | bắt đầu nhận 10000, trả ngay một khung |

1301, 1303, 1305, 1308, 10002: không có người gửi ⇒ không khai báo; `SocketSession` đã bỏ qua lệnh lạ kèm một dòng debug.

**Đẩy hũ:** `SlotJackpotPump` đọc số dư hũ định kỳ (2 giây). Đổi thì gửi 1304 cho zone đang xem gid đó và 10000 cho zone đã đăng ký sảnh. Không đẩy theo từng lượt: sau `COMMIT` không làm gì có thể ném lỗi hay phải chờ, và nhiều host vẫn thấy cùng số. Một zone có **một** `SlotJackpotWatch` giữ tập gid, vì một socket mở được cả ba cửa sổ cùng lúc.

**REST:** thêm ba dòng vào `LobbyEndpoints.SaAsync` đọc `SlotHistoryStore`; `jackpot/all` thêm các dòng hũ của game đang mở (`betting` thật, khác `0` của hũ Mô hình A).

Tên ô khai báo tường minh, cấm chính sách đặt tên tự động.

Không phát sinh cổng, bundle hay vá client theo những gì đã đọc. Nếu phát sinh khi thử sẽ làm trên nhánh `minislot/client`, ghi `docs/VA-CLIENT.md`.

## 8. Can thiệp (trang P8)

Theo `TINH-NANG-CHO-PHEP.md`: hợp lệ, ghi sổ như lượt thường, chỉ đổi kết cục. Thứ tự áp trong giao dịch quay:

1. **Lệnh ép lượt kế tiếp** của (người chơi, gid): nổ hũ hoặc ký hiệu đích danh. Tiêu thụ bằng cập nhật có điều kiện `status = chờ → đã áp` (rule 18), kiểm số dòng = 1. Chỉ cho người chơi: tên bot không tìm thấy (V175), bot không bao giờ nổ (§12).
2. **Auto-thua %** theo game (`auto_lose_bp`): trúng thì rút lại tới khi lượt không thắng.
3. Không có cần gạt thì RNG thường.

Cột `slot_spin.outcome_from` ghi nguồn kết quả (1 RNG, 2 ép, 3 auto-thua), để **RTP đo được tách phần can thiệp**.

Hàm ghi và đọc cho trang admin là `SECURITY DEFINER`, thuộc vai trò `NOLOGIN` riêng theo V140: `result_setter` ghi, `admin_board_reader` đọc.

### 8.1 Trang admin Mini Slot (V174, chủ dự án duyệt 2026-11-05)

Yêu cầu: "admin đừng rối quá ... theo dõi được người chơi, ai đang chơi đang quay ăn thua sao ... tổng trò đó lãi lỗ trong ngày tuần
tháng". Góp ý sau đó:
- "hiển thị rõ ràng user nào đang chơi đang quay, lãi lỗ";
- "AUTO thua ... để mục Auto thua";
- "chữ số các kiểu to hơn xíu, font dễ nhìn hơn, icon ... không đẹp";
- "không cần chia ra Theo Dõi và chỉnh cầu".

**Một trang, không chia tab.** Trên cùng là hàng chọn game: Cả 3 game, Mini Poker, Kim Cương, Dragon Ball. Mỗi ô có một huy
hiệu màu của game với một ký hiệu rõ nét:
- Mini Poker: K♥ và A♠;
- Kim Cương: viên kim cương xanh;
- Dragon Ball: Goku;
- Cả 3 game: hình lưới.

Ảnh menu sảnh có chữ in sẵn, thu nhỏ thì nhoè, nên đã bỏ. Trang đọc `GET /api/admin/slots/watch?game=&from=&to=` mỗi 5 giây
(thiếu `game` là cả 3 game; tối đa 92 ngày). Bên dưới là các khối, theo thứ tự:

1. **Đang chơi**: người có lượt quay trong 5 phút qua (`SlotAdmin.PlayingWithin`).
   - Mỗi (người, game) là một thẻ: tên, game và mức cược, lượt / cược / trả từ 0h hôm nay, **ăn/thua hôm nay**, hình lượt
     quay cuối.
   - Chấm xanh nhấp nháy khi lượt cuối dưới 20 giây ("Đang quay"). Bấm thẻ mở 20 lượt gần nhất.
   - Nút **Đặt lệnh** trên thẻ chuyển sang game đó, điền sẵn tên vào ô đặt lệnh và cuộn tới đó.
   - Bot chỉ được đếm (`botsActive`, `botsByGame`).
2. **Lãi lỗ của nhà cái**:
   - Kỳ: Hôm nay · Hôm qua · Tuần này (từ thứ Hai) · Tháng này (từ ngày 1) · Từ … Đến. Ngày theo giờ Việt Nam: SPA gửi ngày,
     `SlotAdmin.WatchAsync` đổi thành mốc thời gian bằng `BusinessCalendar` (quy tắc 14), SQL không đổi múi giờ.
   - Năm ô số: **nhà cái lãi/lỗ** (tổng cược trừ trả thưởng, kể cả tiền nổ hũ), tổng cược, trả thưởng, số người, số lượt.
   - Biểu đồ cột lãi lỗ từng ngày khi kỳ dài hơn 1 ngày, có dạng bảng. Ở "Cả 3 game" thêm bảng theo game.
3. **Chỉnh cầu**, chỉ khi chọn một game (ở "Cả 3 game" không có):
   - hũ từng mức;
   - lệnh cho lượt kế tiếp, có nút chọn nhanh người đang chơi game đó;
   - bot quay hũ (§12);
   - lệnh đã đặt.

   Đọc bảng cũ `GET /api/admin/slots/{id}/board` của hôm nay, mỗi 5 giây.
4. **Người chơi trong kỳ**: mọi người đã quay trong kỳ (300 người quay nhiều nhất), với game đã chơi, lượt, cược, trả, ăn/thua,
   lần quay cuối. Tìm theo tên; xếp theo ăn nhiều nhất, thua nhiều nhất hoặc quay nhiều nhất; hiện 20 người, bấm để xem hết.

Chữ và số:
- Số dùng font Inter của admin, chữ số đều cột (`tabular-nums`), thay font máy chữ.
- Mọi cỡ chữ lên một bậc; các số chính (lãi/lỗ, ô số, ăn/thua) lên hai bậc.

Màu theo phía nhà cái: xanh là nhà cái lãi, đỏ là nhà cái lỗ (người chơi "Ăn" hiện đỏ). Bộ màu đã chạy qua bộ kiểm palette ở theme
sáng và hai theme tối.

**Auto thua không nằm ở trang này** (chủ dự án: "AUTO thua không cần để vào trang chỉnh cầu, để mục Auto thua").
- Ba game nằm trong mục Auto thua chung với các game khác (`AutoLose.tsx`).
- Mục đó đọc `autoLoseBp` từ watch và ghi qua `POST /api/admin/slots/{id}/auto-lose`.
- Cần gạt vẫn là `game.slot_lever.auto_lose_bp`, không phải `game.result_control` của các game khác.
- Khối Chỉnh cầu chỉ hiện nhãn "Auto thua x%".

Số liệu chỉ tính người chơi (`identity.player.kind <> 2`), tài khoản thử có nhãn TEST (`is_test_account` hoặc nhãn 6). Ba hàm
đọc của V174, cùng một câu lệnh nên cùng một ảnh chụp:

| Hàm | Trả về |
|---|---|
| `game.admin_slot_games()` | mỗi game: mở/đóng, bot bật/tắt, auto thua, các hũ |
| `game.admin_slot_live(game, đầu ngày, từ lúc)` | người đang chơi, số bot đang quay (tổng và theo game) |
| `game.admin_slot_period(game, ngày[], từ[], tới[])` | tổng, từng ngày, từng game, từng người (`players`) |

Ngày đã nén (`report.horizon()`, `THIET-KE-P7B.md` §6.3) đọc từ `report.player_day`: còn số lượt và lãi lỗ, không còn tổng
cược. Dòng thô của ngày đó (còn hay đã xoá) không bao giờ được đọc, nên không đếm hai lần. Ngày đó có `rolled = true`, `bet`
và `paid` là null.

Nhịp đọc nằm trong trần yêu cầu/phút của admin (60 lúc viết, 1.200 từ 11/12/2026): watch mỗi 5 giây, cộng bảng của game đang chọn mỗi 5 giây (tối đa 24
yêu cầu/phút). Tab trình duyệt bị ẩn thì không đọc.

## 9. Đối soát, nén, lịch sử

- Đối soát (`LedgerReconciler.Slots.cs`): mỗi lượt khớp đúng giao dịch sổ của nó; số dư mỗi hũ = Σ(`C` + `T` − `J`); ba bút toán đúng công thức §5.
- Nén P7b (V171): lượt là "ván" kết thúc ngay khi ghi, kiểu tham chiếu 15, không ký quỹ. Quá 30 ngày thì **dòng `slot_spin` đi cùng giao dịch của nó**, mỗi game giữ lượt mới nhất; lịch sử và xếp hạng vì vậy chỉ thấy 30 ngày gần nhất. Tài khoản hũ ở lại, đối soát cộng phần đã nén từ `ledger.compaction_account`.
- Thống kê (`report.round_positions`): sổ gộp bút toán theo tài khoản nên `staked` của một lượt là **số thật rời ví**, `won` là số thật vào ví. Thắng trừ thua đúng; doanh số xem ở `slot_spin.total_bet` khi dòng còn, hoặc trang admin.
- Popup "Lịch sử chơi" đọc biến động ví, nên **lượt có ví ròng bằng 0 không hiện ở đó** (thắng đúng bằng tổng cược; sổ gộp bút toán về 0). Popup lịch sử trong game đọc `slot_spin` nên vẫn có. Đã chấp nhận, không ảnh hưởng tiền.
- 🔴 **Cho lead khi gộp (đối chiếu các nhánh ngày 2026-11-02):** V171 thay 4 hàm nén bằng bản chép từ V151, và `V191_roulette_compaction.sql` (kiểu 17), `V201_aviator_compaction.sql` (kiểu 18) cũng chép từ đúng V151 nhưng có dấu EF **sau** V171. Migration áp sau đè lên trước: gộp nguyên trạng thì `ck_compaction_batch_kind` và cả 4 hàm mất nhánh kiểu 15, lượt quay không nén được nữa và thống kê thiếu slot. **Migration nén có dấu cuối cùng phải chứa đủ nhánh 15, 17, 18**, nên V191 phải thêm 15, V201 phải thêm 15 và 17. Ngoài ra `deploy/scripts/game-probe.*` và `tools/test_game_probe.py` cũng bị làn Trên Dưới sửa (loại `sessions`, bảng `game.session_game`): hai cách không loại trừ nhau, giữ cả hai. Số tài khoản và tham chiếu không trùng: 28/15 của làn này, 29/16 Trên Dưới, 17 Roulette, 18 Aviator. Gộp với `main` hiện chỉ xung đột chữ ở `CLAUDE.md` và `docs/NHAT-KY.md`.
- `game-probe` (cuối rollout): slot không có lease, nên `deploy/scripts/game-probe.sh` hỏi thêm `game.slot_pool` và xếp vào loại "không có lease lái", như game bài. Không sửa thì deploy sẽ fail. `ProbeTests` của `tools/test_game_probe.py` không chạy được trên máy Windows này (đỏ cả trên worktree chưa sửa): phải xem kết quả trên CI Linux.
- Popup "Lịch sử chơi": thêm nhánh `HistoryRounds`, mã `MP` / `KC` / `DB`, dạng `#KC123 - Cược 2,000, Kết quả : 2 dòng, Thắng 80`. Bổ sung `ServiceOf` 199, 202, 219.
- `game-status`: game không có ván thì dòng `round` rỗng; `SwitchUnknownToDriver` phải trả đúng. `GameStatusCoverageTests` sẽ được xem ở B4.

## 10. Plan

**Tiến độ:** B1–B9 xong trên nhánh `game/minislot`, xem `NHAT-KY.md`; còn lead gộp và thử bằng client thật.

Làn: `C:/game-minislot`, nhánh `game/minislot`, V170–V179, dấu EF từ `20261101020000`. Test có DB chạy tuần tự trên cụm `C:\pg-test`, chỉ vùng của làn. Đột biến tối đa ~12, chỉ ở mã tiền mới. Mỗi bước xong: ghi `docs/NHAT-KY.md`, thêm thuật ngữ vào `CLAUDE.md`, commit.

| Bước | Việc | Verify (hiện vật) | Đột biến |
|---|---|---|---|
| **B1** | `Games.Slots` + bảng trả + hai dự án vào solution, Dockerfile, test kiến trúc | (1) Duyệt tổ hợp khớp §3. (2) **Mô phỏng ≥ 10 triệu lượt mỗi bản, báo RTP kèm khoảng sai số.** (3) `tools/minipoker-diff` đối chiếu bộ phân loại với `MauBinh_CardLib` thật trên **đủ 2.598.960 tay**. (4) Kiểm ví dụ in sẵn: Dragon Ball ra 14.000, Kim Cương ra 80. (5) `GameRulesPurityTests` xanh | đổi một hệ số; đổi thứ tự hàng ⇒ ví dụ và duyệt tổ hợp đỏ |
| **B2** | V170 + dấu EF: kiểu tài khoản, tham chiếu, bảng, công tắc đóng, dòng hũ | Áp trên DB thật; `LiveMigrationTests`; enum khớp DB; `SELECT` thấy 3 công tắc đóng và 9 dòng hũ | bỏ `UNIQUE request_id`; bỏ `allow_negative = false` ⇒ test đỏ |
| **B3** | `SlotSpinStore`, trên PostgreSQL thật | Tổng bút toán = 0; số dư đúng từng đồng; thiếu tiền thì không ghi gì; game đóng thì từ chối; **gửi lại cùng khoá không tiền hai lần và trả đúng lượt cũ**; giết phiên giữa `COMMIT` rồi thử lại cùng khoá; nhiều lượt song song cùng hũ; hai lượt nổ song song không hũ nào âm; lượt đầu bơm mầm; đo số lượt/giây trên một hũ | đọc hũ ngoài khoá; bỏ `T`; bỏ `C`; tính `J` thiếu `C`; khoá mới khi thử lại; bỏ `IsOpen` ⇒ đỏ |
| **B4** | Đối soát, nén (V171), `HistoryRounds`, `game-status` | Đối soát sạch sau chạy thật; sửa tay một dòng trên DB nháp thì báo đúng lỗi; nén xong số dư và đối soát không đổi; dòng lịch sử đúng chữ | làm lệch một bút toán trên DB nháp ⇒ đối soát phải kêu |
| **B5** | `SlotCommands`, watch, pump, `ForHost` | Socket thật qua `Platform.GameHost.Tests`, **cả MessagePack và JSON**: 1300, 1302 thành công và lỗi của cả 3 bản, 1304, 10001, 10000; khung có `gid`; thành công không có `mgs`; tên ô chép đúng từng ký tự; 1302 được trả lời ở mọi đường từ chối; thành công chỉ gửi sau `COMMIT` | đổi `sbs` → `Sbs`; bỏ `gid`; trả lời trước commit; bỏ `Js` một mức ⇒ đỏ |
| **B6** | REST lịch sử, top, `jackpot/all` | `Platform.Api.Tests` trên DB thật: phân trang `skip`/`count`, `description` luôn là chuỗi, `items` luôn là mảng, chỉ thấy lượt của mình | — |
| **B7** | Admin (theo Q8), V172, trang SPA | `AdminDefinerTests`: hàm không thuộc superuser; lệnh ép chỉ áp đúng một lượt; auto-thua đo được bằng mô phỏng; gọi endpoint thật | lệnh ép không kiểm số dòng, nên áp hai lần; auto-thua vẫn trả thắng ⇒ đỏ |
| **B8** | Soát đối kháng 1 vòng trên đường tiền (vòng 2 chỉ khi có lỗi cao về tiền); `python -B tools/test_service_tags.py`; build cả solution; test vùng của làn | Biên bản soát trong `NHAT-KY`; test xanh | — |
| **B9** | Commit + `git push origin game/minislot`; memory `lane-minislot.md`; báo chủ dự án để lead gộp | Không gộp `main`, không deploy, không mở công tắc | — |

**Còn lại sau khi lead gộp và deploy, ngoài làn này:** chơi thử bằng client thật (màn nổ hũ, vẽ dòng Dragon Ball, popup lịch sử và xếp hạng), mở công tắc.

**Rủi ro đã thấy:**

- Làn Trên Dưới cũng sửa `ForHost`: chỉ thêm tham số của mình.
- `worktree add -b` đặt nhánh theo dõi `origin/main`, nên `git push` trần có thể đẩy nhầm hướng. **Luôn ghi rõ `origin game/minislot`**.

## 11. Ngoài phạm vi

4 slot lớn (204, 205, 217, 218), `fetchSlotJackpotHistory`, 1303/1305/1308, top ảo, bot chat, vá client, deploy, mở công tắc.

## 12. Bot quay hũ (chủ dự án duyệt 2026-11-05)

**Mục đích.** Cho hũ "sống": nhích lên như có vài người chơi lác đác. Chủ dự án chốt: nhịp quay nhẹ, và mỗi hũ tăng **3% mầm mỗi ngày** ("duyệt theo đề xuất Hũ tăng mỗi ngày 3%").

**Bot không bao giờ nổ hũ** (chủ dự án, 2026-11-05: "Không cho bot nổ luôn, admin set là user đang quay là được rồi, bot chỉ lâu lâu quay để hũ tăng"):
- Không còn lượt bot tự gieo nổ hũ.
- Lượt bot rút trúng hũ thì rút lại (`SpinLevers.NeverPops`).
- Lệnh của admin không bao giờ là của bot: bot không tiêu lệnh nào, và `game.admin_order_slot_spin` không tìm thấy tên bot (V175).
- Store còn khẳng định lần nữa: lượt bot nào nổ thì không ghi gì.
- Bản đầu (sáng 05/11) cho bot tự nổ trung bình 3 / 7 / 14 ngày một lần. Trên prod bot đã nổ 3 lần trong ngày 05/11, trước khi bỏ.

**Ai quay, ở đâu.**

- Bot là bot của kho bot game bài: `kind = 2`, có ví chính và phiên sống, đọc qua `ICardBotReserve`. Không tạo tài khoản mới. Mỗi lượt lấy ngẫu nhiên một bot đủ tiền.
- Người lái `SlotBotDriver` chạy trên game host, mỗi giây một nhịp. Chỉ host giữ khoá tư vấn `SLOTBOTS` của DB mới quay, nên blue và green không quay gấp đôi.
  - Khoá nằm trên một kết nối **không dùng pool** (nguồn riêng `slot-bots-lock`, thời hạn lệnh 5 s): đóng kết nối là phiên kết thúc và khoá được nhả, nên khoá không bao giờ kẹt lại trong pool.
  - Mỗi 15 s, host giữ khoá kiểm trong `pg_locks` rằng chính phiên của nó còn giữ khoá; không trả lời được thì đóng kết nối.
  - Host chết hoặc mất kết nối thì khoá tự nhả; host còn lại hỏi lại sau ≤ 15 s rồi nhận. Trong quãng đó hai host có thể cùng quay vài giây: mỗi lượt vẫn nguyên tử và có khoá chống trùng riêng, chỉ nhịp tăng gấp đôi.
- Kế hoạch được lập lại từ mầm trong DB mỗi 5 phút. Hũ nào không lập được (mầm quá lớn so với tiền cược) thì bot bỏ qua hũ đó, báo lỗi một lần; các hũ khác vẫn quay.
- Bot chơi như mặc định của người chơi: Mini Poker 1 dòng, Kim Cương 20 dòng, Dragon Ball 27 dòng.

**Nhịp quay** (`SlotBotPlan`):

| Mức cược (thứ tự trong 3 mức) | Giờ đông: một lượt mỗi | Lượt/ngày mỗi hũ |
|---|---|---|
| Rẻ nhất (100) | 40 s | ~1.382 |
| Giữa (1K) | 90 s | ~614 |
| Cao nhất (10K) | 4 phút | ~230 |

- Xác suất có lượt trong một nhịp = độ đầy của đường cong ngày (`BotAudience.OfDay`, 0,28 lúc rạng sáng → 1 lúc 21–22h) × 1 s ÷ chu kỳ giờ đông. Cả ngày tương đương ~15,36 giờ đông.
- Tổng cả 9 hũ: ~6.700 lượt/ngày, đỉnh ~0,12 lượt/giây.

**Đường tiền.**

- Lượt bot là lượt thường qua `SlotSpinStore`: một giao dịch, khoá chống trùng riêng, từ chối khi game đóng hay bot thiếu tiền. Lệnh mang thêm `SlotBotTerms(Contribution)`.
- `Contribution` thay cho 1%: mầm × 3% ÷ số lượt/ngày, tính bằng số nguyên, làm tròn nửa lên. Ra **11 / 244 / 6.510** ở mức 100 / 1K / 10K, như nhau cho cả ba game.
- Phần góp lấy từ phần nhà cái giữ; ví bot cược và thắng đúng như người chơi.
- Ràng buộc DB `ck_slot_spin_amounts` buộc `1 ≤ contribution ≤ total_bet`. Kế hoạch nào vượt thì người lái không chạy (rule 16).
- Lượt bot không nổ: `SpinLevers(null, auto thua, NeverPops: true)`. Không lệnh nào; auto thua của game vẫn áp cho bot; lượt rút trúng hũ thì rút lại.
- Store chỉ nhận điều khoản bot khi **đăng ký công khai đóng** (cổng lab) và người quay **là bot** (`identity.player.kind = 2`, đọc trong giao dịch). Mọi trường hợp khác bị từ chối `NotAllowed`, không ghi gì.
- Điều khoản đi vào nội dung băm của khoá: cùng yêu cầu mà khác điều khoản thì là xung đột. Lệnh của người chơi giữ nguyên chuỗi băm cũ.
- Kết quả chưa rõ: hỏi lại **cùng lệnh** tối đa 3 lần, rồi để nguyên. Lúc đó là một lượt hoặc không lượt nào; bảng admin cho biết là trường hợp nào.
- Lỗi không thuộc loại thử lại (xung đột khoá, bất biến sổ cái, lỗi của bộ chọn): ghi mức Error kèm mã lượt và mã yêu cầu, không hỏi lại bằng khoá khác.
- Ở mọi đường lỗi, số dư người lái nhớ của bot đó bị bỏ, và được đọc lại từ kho bot (rule 12).

**Chi phí ước tính (xu ảo):**

- Bot thua khoảng 4–5 tr/ngày cho nhà cái.
- Nhà cái bù phần góp khoảng 5 tr/ngày (3% × 55,5 tr mầm × 3 game).
- Bot không nổ, nên không có tiền bơm lại mầm vào ví bot. Hũ chỉ về mầm khi người chơi nổ (tự nhiên, hoặc theo lệnh admin).
- Riêng Dragon Ball: lệnh nổ của admin đặt cả hai hệ số giữa là ×10, nên các dòng khác của lượt đó trả ×100 đúng luật game. Trung bình thêm khoảng 440 × mức cược mỗi lần nổ (≈ 44.000 ở mức 100, ≈ 4,4 tr ở mức 10K).

**Điều khiển.**

- Bảng `game.slot_bots` (V173), mặc định **tắt**. Người lái đọc lại 30 s một lần.
- Trang admin Mini Slot bật/tắt từng game: `POST /api/admin/slots/{id}/bots {enabled}`, cần superadmin và CSRF, ghi audit `slot.bots.set`. **Bật** bị từ chối khi đăng ký công khai mở; **tắt** luôn được, vì đó là phanh (rule 16).
- Bảng admin (V173, `game.admin_slot_board` thay thế) có thêm:
  - `botsOn`;
  - mỗi hũ `contributed` và `pops` trong khoảng ngày;
  - `bySource` tách `bot`;
  - lượt gần đây tách hai danh sách: `recent` (30 lượt của người chơi) và `recentBots` (20 lượt của bot), mỗi lượt có `bot`, `displayName`, `contributed`. Nếu không tách, ~6.700 lượt bot mỗi ngày sẽ che mất lượt của người chơi.

**Hiệu năng (đo trên prod 2026-11-05).**

- Máy 8 nhân. Lúc 3h sáng có ~3.400 giao dịch tiền/giờ; postgres ~24% một nhân, gamehost ~18% một nhân.
- Một lượt quay ≤ ~9,4 ms thời gian DB (đo 106 lượt/giây trên một hũ, B3) và ~1,2 KB dữ liệu.
- Bot ở đỉnh 0,12 lượt/giây ⇒ ~1 ms DB mỗi giây, khoảng 0,1% một nhân. Không dùng GPU: server không vẽ gì.

**Kiểm:**

- Test: `SlotBotSpinTests` 7, `SlotBotPlanTests` 5, `SlotBotDriverTests` 5, cùng danh sách `LiveMigrationTests`.
- Soát đối kháng 1 vòng (agent độc lập, chỉ đọc mã): không lỗi mức cao. Đã sửa: một hũ không lập được kế hoạch làm dừng bot của cả ba game và ghi cảnh báo mỗi giây (vừa) · khoá trên kết nối dùng pool có thể kẹt · không tắt được bot khi đăng ký mở · lỗi bất ngờ bị ghi như trục trặc thoáng qua · lượt nổ của bot không kiểm lại cổng lab trong giao dịch · cờ bot của bảng admin khi game đóng · lượt bot che lượt người · số dư nhớ không được bỏ ở đường lỗi. Ghi vào chi phí thay vì sửa: lượt nổ Dragon Ball trả thêm các dòng ×100.
- Đột biến (đều đỏ): bỏ kiểm loại người chơi · bỏ cổng lab của điều khoản · điều khoản không vào nội dung băm · bỏ phần góp của bot · bỏ khoá tư vấn · bỏ công tắc bot.
