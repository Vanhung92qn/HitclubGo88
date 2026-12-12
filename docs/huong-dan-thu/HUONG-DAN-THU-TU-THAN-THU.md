# Thử Tứ Thần Thú như người chơi

Viết cho: chủ dự án. Làn `game/cc30-cascade`, bản Tứ Thần Thú (gid 411, dịch vụ `"9966"`) đủ bước B–I của `THIET-KE-SLOT-CC30-CASCADE.md` §9.1:
- lưới 5×5 trả theo **cụm**; mỗi cụm thắng nổ, ô rơi xuống, ô mới lấp, **mỗi lần rơi là một bước** (client tự gửi);
- **thanh thu thập** mở 4 thần thú ở 10 / 30 / 50 / 70; **GRAND** ở 350;
- một GRAND mỗi mức (8 hũ tiền thật);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Dòng đánh ✅ là agent đã thấy chạy đúng bằng bài test server: 23 khung bản ghi thật khớp từng khoá, socket thật trên host thật và PostgreSQL thật.
**Chưa chạy client thật trên Chrome** (bước J để chủ dự án thử: chủ dự án muốn tự thử). Các bước không có ✅ là chỗ cần nhìn kỹ nhất trên client thật.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-cascade` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 411 open`. Migration V410 đưa game vào ở trạng thái **đóng**.
3. Không cần vá client: bundle `cc30-tuthanthu-9948` và biểu tượng `ico_tuthantu` đã có, bật sẵn ở sảnh (`available-games.json:44`).

## Luật để đối chiếu

- **Cược:** 8 mức tổng cược 1K · 5K · 10K · 20K · 50K · 100K · 200K · 500K. Giá xu = tổng / 20.
- **Cụm:** từ 4 ô cùng ký hiệu **kề ngang hoặc dọc** trở lên. Wild (âm dương) thay mọi ký hiệu và thuộc **mọi** cụm nó chạm. Bảng trả theo cỡ cụm
  (4 … 25 ô) ở ảnh luật trong game, nhân giá xu. Phượng (Z) trả cao nhất, rồi hổ (Y), rồng (X), rùa (T), rồi bốn viên ngọc.
- **Rơi tầng:** cụm thắng nổ, ô phía trên rơi xuống, ô mới vào từ trên; còn cụm thì rơi tiếp. Mỗi lần rơi trả tiền của chính nó.
- **Thanh thu thập:** cộng số ô của mọi cụm trong lượt (Wild đếm lại ở mỗi cụm), **về 0 ở mỗi lượt quay mới**. Mở:
  - 10: **Huyền Vũ** xoá mọi viên ngọc;
  - 30: **Thanh Long** đặt 4 Wild ở cột 2 và 4;
  - 50: **Bạch Hổ** đặt một ký hiệu đặc biệt lên 13 ô bàn cờ;
  - 70: **Chu Tước** đổi mọi viên ngọc thành ký hiệu đặc biệt ở **mọi lần rơi sau đó**.
  - Thần thú chỉ ra tay khi bàn hết cụm thắng; mỗi con một lần mỗi lượt quay, theo thứ tự.
- **GRAND:** thanh vượt **350** ⇒ nổ hũ của mức (mầm 1.000 × tổng cược: 1K ⇒ 1.000.000; 500K ⇒ 500.000.000), chuỗi chơi tiếp. Mỗi lượt quay trả tiền
  góp 1%. Nổ xong hũ về đúng mầm.
- **Thắng lớn:** client tự hiện khi tổng thắng của lượt ≥ 10 × tổng cược.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **93,73% ± 0,09%** gồm hũ.
  - Có rơi tầng 1 trong ~1,7 lượt.
  - Mở Huyền Vũ 1 trong ~5 lượt, Chu Tước 1 trong ~124.
  - GRAND 1 trong ~43.600 lượt.
  - Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Tứ Thần Thú ở sảnh | ✅ Vào game (màn dọc); 8 mức cược, cuối 500K; hũ của mức đúng mầm; thanh "0 / 350" (không phải "/ 500") |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; cụm thắng nháy, tiền cộng đúng; client tự rơi và tự quay các bước sau tới khi hết cụm |
| 3 | Nhìn kỹ một lần rơi | Ô còn lại rơi xuống **đúng chỗ**, ô mới chỉ ở trên; không ô nào đổi hình sau khi rơi xong |
| 4 | Lệnh admin "Mở cả 4 thần thú", quay | ✅ Chuỗi chạy tới khi thanh ≥ 70; trứng bay báo thần thú; mỗi con ra tay khi bàn hết cụm, đúng thứ tự rùa → rồng → hổ → phượng; phượng đổi ngọc mọi lần rơi sau |
| 5 | Lệnh admin "Nổ GRAND", quay | ✅ Thanh tới 350 ⇒ bảng nổ hũ, **chạm để nhận**; chuỗi chơi tiếp; hũ về mầm; số dư cộng đúng hũ |
| 6 | Tắt Wi-Fi 5–10 s giữa chuỗi rồi bật lại | Client tự nối lại, chơi tiếp; không bước nào chơi hai lần |
| 7 | Về sảnh giữa chuỗi (sau khi đã có thần thú), mở lại | ✅ (server) Bàn, thanh, thần thú đã ra tay hiện lại; client quay tiếp tới hết; thần thú đã ra tay **không** chạy lại hoạt cảnh |
| 8 | Lịch sử cược → "Chi tiết" | Trang "Quay Thường" rồi các trang "Quay Miễn Phí"; lưới, cụm, thanh, thần thú đúng lúc đó; bước nổ hũ có dòng "Thắng Jackpot" |
| 9 | Lịch sử hũ | ✅ (server) Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 10 | Chơi thử | Client tự chạy 3 phiên bài dạy; ✅ sau đó server trả lời (chuỗi chạy được), số dư thật không đổi |
| 11 | Về sảnh, hồ sơ → lịch sử chơi | ✅ (server) Dịch vụ "Tứ Thần Thú", dòng `#TU…` với cược, "Rơi tầng n bước", "nổ hũ GRAND", thắng |
| 12 | Tắt công tắc (`game-switch 411 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì" |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Tứ Thần Thú"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| A1 | Xem khối | ✅ 8 hũ GRAND (mức 1 … 8), người đang chơi, lãi lỗ theo nguồn, phiên gần nhất |
| A2 | Đặt lệnh cho một người: "Mở Huyền Vũ" … "Nổ GRAND", "Không trúng gì" | ✅ Lệnh "Đang chờ"; lượt trả tiền kế của người đó dùng lệnh (cả 8 mức), lệnh "Đã áp"; hủy được khi còn chờ |
| A3 | Trang **Auto thua** → dòng "Tứ Thần Thú" → 100% | ✅ Mọi lượt trả tiền không có cụm nào, phiên xong ngay; về 0% thì chơi lại bình thường |
