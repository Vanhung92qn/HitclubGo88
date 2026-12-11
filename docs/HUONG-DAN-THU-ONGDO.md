# Thử Ông Đồ như người chơi

Viết cho: chủ dự án. Làn `game/cc30slot`, bản Ông Đồ (gid 418) đủ bước B–K của `THIET-KE-SLOT-CC30.md` §16:
- lượt thường, dải thưởng 7 ô mang sang giữa các phiên theo từng mức cược, vòng miễn phí;
- Hũ Lộc và Hũ Tài (16 hũ tiền thật);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Bước J đã chạy client thật trên Chrome cục bộ (`e2e/ongdo-flow.mjs`). Dòng đánh ✅ là agent đã thấy chạy đúng; chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30slot` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 418 open`. Migration V283 đưa game vào ở trạng thái **đóng**.
3. Không cần vá client: bundle `cc30-ongdo-9932` đã có trong bản client đang phát hành, biểu tượng Ông Đồ đã có ở sảnh.

## Luật để đối chiếu

- **Cược:** 5 cuộn × 3 hàng, 243 cách thắng. 8 mức tổng cược: 1K · 5K · 10K · 25K · 50K · 100K · 250K · 1M. Giá một xu = tổng cược / 50.
- **Dải thưởng 7 ô** trên cuộn; client hiện 5 ô.
  - Mỗi lượt (thường và miễn phí) dải trôi sang trái một ô và một ô mới vào bên phải.
  - **Mỗi mức cược có dải riêng**, giữ lại cả khi thoát game.
  - Ô chữ (Cung, Hỷ, Phát, Tài, Tấn, Lộc) mang 100–1000 xu. Ô vàng: Phúc, An, Khang.
- **Scatter (Ông Đồ):**
  - Lượt thường: chỉ rơi ở cột 1, 3, 5; ô trên cột 2 và 4 **khoá**.
  - Scatter dưới ô chữ trả số xu của ô × giá xu. Dưới ô vàng: **10 lượt miễn phí** (mỗi ô vàng 10 lượt).
- **Vòng miễn phí:** cả 5 cột mở; dải riêng 400–1000 xu; mỗi ô vàng **+2 lượt**. Hết vòng thì mức cược đó có **dải thường mới**.
- **Hũ** gom chữ trong **một lượt**:
  - **Hũ Tài** = Cung + Hỷ + Phát + Tài. Cần 4 cột nên chỉ có trong vòng miễn phí.
  - **Hũ Lộc** = Tấn + Tài + Lộc.
  - Mầm Hũ Lộc 200 lần tổng cược, Hũ Tài 2.000 lần (mức 1K: 200.000 và 2.000.000). Nổ xong hũ về đúng mầm.
- **Tỷ lệ:** RTP thiết kế 93,5%. Vòng miễn phí trung bình 1 trong ~367 lượt, Hũ Lộc 1 trong ~32 nghìn lượt, Hũ Tài 1 trong ~600 nghìn lượt.
  Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Ông Đồ ở sảnh | ✅ Vào game; dải hiện `X100 T100 T100 U100 U100…` ở mọi mức chưa chơi; 2 hũ của mức đúng mầm (lần đầu); ví đúng số dư |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; dải trôi một ô, **không ô nào đổi hình**; Scatter ở cột 1/3/5 ăn ô dưới nó (tiền cộng); hết lượt số dư đúng — cả lượt trúng **đúng bằng** tiền cược (trước bản sửa bước J, nhãn ví đứng ở số dư − tiền cược; Na Tra cũng vậy) |
| 3 | Đổi mức cược qua lại | Mỗi mức hiện dải riêng của nó; quay ở mức này không làm trôi dải mức khác |
| 4 | Lệnh admin "Vòng miễn phí + Hũ Lộc" rồi quay ở cùng một mức | ✅ Trong tối đa 2 lượt vào vòng miễn phí (lượt đầu có thể chỉ thấy một ô vàng mới đi vào); tự quay hết lượt; nổ Hũ Lộc ⇒ **chạm để nhận**; số dư đúng; hũ về mầm |
| 5 | Hết vòng miễn phí | ✅ Dải của mức đổi sang dải mới (client lật dải); quay tiếp thì dải mới trôi một ô |
| 6 | Tắt Wi-Fi 5–10 s giữa vòng miễn phí rồi bật lại | ✅ Client tự nối lại, chơi tiếp đúng lượt (không lượt nào chơi hai lần) |
| 7 | Về sảnh giữa vòng miễn phí, mở lại Ông Đồ | ✅ Vòng dở chạy tiếp tới hết; dải đúng; tiền đúng |
| 8 | Lịch sử cược | ✅ Mỗi phiên một dòng; "Chi tiết": Tổng kết, Normal, Free n — mỗi tab hiện dải của lượt đó với số tiền theo mức cược |
| 9 | Lịch sử hũ | ✅ Lần nổ Hũ Lộc / Hũ Tài, tên mình, tiền cược, tiền hũ |
| 10 | Chơi thử | Phần hướng dẫn client tự chạy (có thể bỏ qua); ✅ sau đó server trả lời, dải thử trôi đúng dải client đang hiện, số dư thật không đổi; thoát chơi thử thì dải thật hiện lại |
| 11 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Ông Đồ", dòng `#OD…` với cược, thắng, "Vòng miễn phí", "nổ Hũ Lộc / Hũ Tài" |
| 12 | Tắt công tắc (`game-switch 418 close`) | Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (8 ký tự cuối, trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Mở hai cửa sổ: game, và trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"** cuối trang, nút **"Ông Đồ"**. Cần Super Admin; lệnh chỉ chạy
khi đăng ký đóng.

Lệnh "Vòng miễn phí" không đổi ô người chơi đã thấy:
- dải có ô vàng sắp lên cột 1, 3, 5 ⇒ lượt kế vào vòng, lệnh "Đã áp";
- chưa có ⇒ lượt kế chỉ gửi một ô vàng vào ô ẩn bên phải và lệnh **vẫn "Đang chờ"**; lượt sau của cùng mức trôi ô vàng lên cột 5 và vào vòng,
  lúc đó lệnh mới "Đã áp".

| # | Làm gì | Phải thấy |
|---|---|---|
| 13 | Xem khối "Slot cc30" → Ông Đồ | ✅ "Đang mở", "Auto thua tắt", bảng 16 hũ (8 mức × Hũ Lộc, Hũ Tài) đúng số trong game |
| 14 | Nhập tên đăng nhập, chọn "Vòng miễn phí + Hũ Tài", bấm "Đặt lệnh lượt kế"; quay ở **cùng một mức** | Lượt kế (hoặc lượt sau nữa) vào vòng miễn phí và nổ Hũ Tài trong 10 lượt miễn phí đầu; bảng lệnh "Đã áp · phiên #…" |
| 15 | Đặt lệnh "Vòng miễn phí"; quay **một** lượt ở một mức chưa chơi (dải ban đầu không có ô vàng, nên lượt đó chỉ gửi ô vàng vào); bấm "Hủy" ở dòng lệnh | Trước khi hủy: lệnh "Đang chờ". Sau khi hủy: "Đã hủy"; quay tiếp thì lượt rút như thường (ô vàng chỉ là một ô như mọi ô) |
| 16 | Mục **Auto thua**, dòng #418 "Slot cc30": 100%, Lưu; quay một lượt | ✅ Lượt trắng (không thắng, Scatter không ăn ô), dải vẫn trôi; nguồn "Auto thua" trong bảng lãi lỗ; **đặt lại 0%** |
| 17 | Lãi lỗ, người chơi trong kỳ | ✅ Số phiên, cược, trả khớp lịch sử cược của mình; lệnh "Đã áp · phiên #…" chỉ đúng phiên mở vòng |

Lệnh áp cho lượt trả tiền kế tiếp của người chơi, ở mức nào cũng vậy: đổi mức sau lượt gửi ô vàng thì mức mới cũng nhận một ô vàng ẩn; quay lại
mức cũ thì lượt đó vào vòng.

Trang admin cho mỗi địa chỉ 1.200 yêu cầu một phút, đăng nhập tính riêng 20 lần một phút (tới 11/12/2026 là 60 chung cho tất cả: lưu
vài lần liền ở trang Auto thua là các trang khác báo lỗi tải). Lỡ bị từ chối thì trang hiện "Đang kết nối lại…" chứ không ra màn đăng nhập. Khối "Slot cc30" tự tải lại.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 6 phép kiểm Slot cc30 chạy chung cho Na Tra và Ông Đồ.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
- Dải của mức cược = `game.cc30_slot_carry` (người chơi, 418, mức): khớp dải đang hiện trên client.
