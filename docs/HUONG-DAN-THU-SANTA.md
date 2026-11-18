# Thử Santa Hậu Đậu như người chơi

Viết cho: chủ dự án. Làn `game/cc30-cascade`, bản Santa Hậu Đậu (gid 431, dịch vụ `"9780"`) đủ bước B–I của `THIET-KE-SLOT-CC30-CASCADE.md` §9.2:
- lưới 5×4, **1024 cách**; mỗi cách thắng nổ, ô rơi xuống, ô mới lấp, **mỗi lần rơi là một bước** (client tự gửi);
- **Elf** (hệ số), **Santa** mở quà từ trên xuống tới chỗ mình đứng, **vòng miễn phí "Đêm Giáng Sinh"** có xe trượt tuyết;
- **mua vòng miễn phí** giá 100 × tổng cược;
- một GRAND mỗi mức (10 hũ tiền thật);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Dòng đánh ✅ là agent đã thấy chạy đúng bằng bài test server: 13 khung bản ghi thật khớp từng khoá, socket thật trên host thật, PostgreSQL thật.
**Chưa chạy client thật trên Chrome** (ý chủ dự án: viết mã trước, chủ tự thử). Các bước không có ✅ là chỗ cần nhìn kỹ nhất.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-cascade` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 431 open`. Migration V411 đưa game vào ở trạng thái **đóng**.
3. **Vá client #58** (3 effect của 12 material: nút quay, chuyển cảnh, cây hệ số, khung hũ, bảng tổng, số thắng, nổ rơi tầng, sắp vào, đường thắng,
   Santa rơi, thắng lớn, cảnh nổ hũ) đang **CHỜ GÓI** — lead phát hành cùng lần build client kế. Chưa có vá thì game vẫn chơi đúng tiền, nhưng các
   phần đó không hiện. Thử sau khi vá lên thì đẹp hơn; thử trước thì chỉ để ý tiền và luồng.
4. Bundle `cc30-the-xmas-bag-9780` và biểu tượng `ico_santa_haudau` đã có, bật sẵn ở sảnh (`available-games.json:47`).

## Luật để đối chiếu

- **Cược:** 10 mức tổng cược 1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M. Giá xu = tổng / 20 (nhãn cược của client hiện giá xu).
- **Cách thắng:** từ cột 1 sang phải, liên tiếp ≥ 3 cột; số cách = tích số ô đúng ở mỗi cột. Wild (Santa chữ WILD, cột 2–5) thay mọi ký hiệu trừ
  Scatter, Santa, Elf. Bảng trả ở ảnh luật trong game.
- **Rơi tầng:** cách thắng nổ, ô trên rơi xuống, ô mới vào từ trên. Có **Elf** trên bàn ⇒ Elf bay đi **trước** (một bước rơi), thắng trả ở bước sau
  (không mất: mỗi cột vẫn giữ ký hiệu của nó). Elf ×1…×5, nhiều Elf
  **cộng**: lượt thường — Elf của lượt nhân tổng thắng của lượt; vòng miễn phí — Elf **cộng dồn cả vòng** nhân mỗi lượt.
- **Santa:** ở bước cuối của lượt, mỗi Santa biến mọi ô trong cột của mình **từ hàng trên cùng xuống tới chỗ mình** thành hộp quà: xu vàng
  (×0,1…×8 tổng cược), tuần lộc tiền (tới ×12), tuần lộc hệ số (×2…×5, nhân mọi quà tiền).
- **Vòng miễn phí:** 3 Scatter (chỉ ở cột 1, 3, 5) ⇒ 8 lượt; trong vòng 3 Scatter ⇒ +5 lượt. Xe trượt tuyết thỉnh thoảng thả 2–4 Santa; có lúc một
  hộp là **Tuần Lộc Mũi Đỏ** ⇒ nổ **GRAND** của mức (mầm 500 × tổng cược: 1K ⇒ 500.000; 1M ⇒ 500.000.000), mỗi lượt quay trả tiền góp 1% (lượt mua
  góp 1% giá mua). Hũ không nhân Elf. Nổ xong hũ về đúng mầm.
- **Mua vòng:** nút mua ⇒ trả **100 × tổng cược**, lượt đó luôn có 3 Scatter ⇒ 8 lượt miễn phí.
- **Thắng lớn:** khi tiền của một lượt ≥ 20 × tổng cược (BIG 20, MEGA 50, SUPER 80), không tính hũ.
- **Tỷ lệ** (mô phỏng): RTP lượt thường **93,27% ± 0,40%** (20 triệu lượt), lượt mua **92,91% ± 0,62%** (500 nghìn lượt), đều gồm hũ.
  - Vào vòng miễn phí 1 trong ~322 lượt.
  - GRAND 1 trong ~34.500 lượt thường; 1 trong ~104 lượt mua.
  - Trần một lượt: 100.000 × tổng cược (không bao giờ chạm, chỉ để số tiền luôn an toàn).
  - Biến động lớn (Elf cộng dồn nhân mọi quà): vài trăm lượt chưa nói lên RTP. Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Santa ở sảnh | ✅ Vào game; 10 mức cược (nhãn giá xu 50 … 50K), cuối là 1M tổng; hũ của mức đúng mầm |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; cách thắng nháy, tiền cộng đúng; client tự rơi các bước sau tới khi hết thắng |
| 3 | Nhìn kỹ một lần rơi | Ô còn lại rơi xuống **đúng chỗ**, ô mới chỉ ở trên; đường thắng tô đúng ô |
| 4 | Quay tới khi có Elf trên bàn | ✅ (server) Elf hiện **đúng số** của nó khi rơi xuống; bay vào cây trước khi trả thắng; hệ số trên cây = tổng Elf (hai Elf một bước: client thoáng hiện tích rồi về tổng — tật của client) |
| 5 | Lệnh admin "Vòng miễn phí (3 Scatter)", quay | ✅ 3 Scatter ở cột 1, 3, 5 ⇒ 8 lượt; client tự quay; Santa mở quà đúng cột từ trên xuống; hệ số cây cộng dồn qua các lượt |
| 6 | Lệnh admin "Vòng miễn phí + GRAND", quay | ✅ Một lượt trong 8 lượt đầu có xe trượt tuyết và hộp Tuần Lộc Mũi Đỏ ⇒ cảnh nổ hũ; số dư cộng đúng hũ; hũ về mầm; vòng chơi tiếp |
| 7 | Mua vòng (nút mua) | ✅ Trừ 100 × tổng cược; 3 Scatter ⇒ 8 lượt; ví thiếu thì client báo không đủ tiền, không trừ gì |
| 8 | Tắt Wi-Fi 5–10 s giữa vòng rồi bật lại | Client tự nối lại, chơi tiếp; không bước nào chơi hai lần |
| 9 | Về sảnh giữa vòng (hoặc giữa lúc rơi), mở lại | ✅ (server) Vòng hiện lại đúng số lượt còn, hệ số cây; giữa rơi thì client nổ nốt rồi rơi tiếp. Nhãn cược có thể hiện mức máy nhớ (tật client) |
| 10 | Lịch sử cược → "Chi tiết" | Trang tổng kết, lượt thường, từng lượt miễn phí, mỗi lần rơi một trang ("Vòng n", đếm lại sau mỗi lượt miễn phí); lưới 5×4, quà, hệ số đúng lúc đó; lượt mua: cột cược hiện tổng cược của một lượt, ô "mua" hiện giá |
| 11 | Lịch sử hũ | ✅ (server) Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 12 | Chơi thử | Client tự chạy 1 phiên bài dạy (13 khung); ✅ sau đó server trả lời cả `rgt`, `fgt` và lượt mua thử; số dư thật không đổi |
| 13 | Về sảnh, hồ sơ → lịch sử chơi | ✅ (server) Dịch vụ "Santa Hậu Đậu", dòng `#SA…` với cược, "Vòng miễn phí" / "Mua vòng miễn phí", "nổ hũ GRAND", thắng |
| 14 | Tắt công tắc (`game-switch 431 close`) | ✅ Lượt quay trả tiền (cả lượt mua) bị từ chối "bảo trì" |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Santa Hậu Đậu"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| A1 | Xem khối | ✅ 10 hũ GRAND (mức 1 … 10), người đang chơi, lãi lỗ theo nguồn, phiên gần nhất |
| A2 | Đặt lệnh cho một người: "Vòng miễn phí (3 Scatter)", "Vòng miễn phí + GRAND", "Không trúng gì" | ✅ Lệnh "Đang chờ"; lượt trả tiền kế của người đó dùng lệnh, lệnh "Đã áp"; hủy được khi còn chờ |
| A3 | Đặt "Không trúng gì" rồi người đó **mua vòng** | ✅ Lượt mua vẫn vào vòng như đã mua; lệnh vẫn "Đang chờ", áp ở lượt thường kế |
| A4 | Trang **Auto thua** → dòng "Santa Hậu Đậu" → 100% | ✅ Mọi lượt thường không thắng, không Elf, không Santa, phiên xong ngay; lượt mua **không** bị auto thua; về 0% thì chơi lại bình thường |
