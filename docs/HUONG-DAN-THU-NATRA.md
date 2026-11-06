# Thử Na Tra như người chơi

Viết cho: chủ dự án. Làn `game/cc30slot`, bản Na Tra (gid 421) đủ bước B–J của `THIET-KE-SLOT-CC30.md` §11: lượt thường, Thiên Kiếp,
Đại Chiến, Luyện Công, 28 hũ tiền thật, chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua). Bước J đã chạy client thật trên Chrome
cục bộ (`e2e/natra-flow.mjs`): các dòng đánh ✅ dưới đây agent đã thấy chạy đúng; chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30slot` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 421 open` (migration V280 mang game vào ở trạng thái **đóng**).
3. Không cần vá client: bundle `cc30-natra-9929` đã có trong bản client đang phát hành, biểu tượng Na Tra đã có ở sảnh.

## Luật để đối chiếu

- 5 cuộn × 3 hàng, 243 cách thắng. Mức cược ×1 … ×1000 (25 … 25.000 một xu) × nâng cấp 8 / 18 / 38 / 68 / 88 xu ⇒ 200 … 2.200.000 một
  lượt. Mặc định ×1, nâng cấp 88 ⇒ **2.200** một lượt.
- **Thiên Kiếp**: bàn 15 ô; mở đủ 3 ô cùng loại ⇒ nổ hũ đó. Ô Thưởng Thêm 25 / 50 / 100 % cộng thêm phần trăm **mầm** vào mọi hũ của vòng.
- **≥ 6 Scatter** ⇒ màn chọn: **Đại Chiến** (8 lượt, mỗi Na Tra trả giá trị "bí kíp", ≥ 3 Na Tra +3 lượt) hoặc **Luyện Công** (lửa giữ chỗ,
  6 lượt, trả tổng giá trị lúc hết; đủ 15 ô ⇒ nổ hũ). **15 Scatter** ⇒ nổ hũ cao.
- Hũ: 4 tầng × 7 mức cược. Mầm ở ×1: Xích Hỏa 5.000 · Tử Hỏa 50.000 · Thanh Hỏa 500.000 · Lam Hỏa 5.000.000 (×1000: gấp 1000).
  Nâng cấp 8–18 không có Thanh Hỏa, Lam Hỏa. Nổ xong hũ về đúng mầm.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Na Tra ở sảnh | ✅ Vào game; bảng "Mua biểu tượng" hiện rồi tự tắt sau ~5 s; 4 hũ đúng mầm (lần đầu); ví đúng số dư; "2.2K" và "x1" |
| 2 | Bấm quay | ✅ Số dư trừ 2.200 ngay; cuộn dừng; thắng hiện ở ô giữa; hết lượt thì số dư cộng đúng tiền thắng; hũ nhích lên |
| 3 | Đổi mức cược (+/−) và mức nâng cấp | Tổng cược đổi đúng bảng trên; mức 8–18: Thanh Hỏa, Lam Hỏa hiện khoá |
| 4 | Thiên Kiếp (lệnh admin "Thiên Kiếp + hũ trúng", hoặc chờ ngẫu nhiên) | ✅ Bàn 15 ô; bấm một ô (không bấm 15 s thì tự mở, rồi tự mở tiếp); đủ 3 ô cùng loại ⇒ "NỔ HŨ" đếm tiền ⇒ **chạm màn hình để nhận** (không chạm thì đứng đó — như bản gốc) ⇒ về màn thường; số dư cộng đúng; hũ đó về mầm |
| 5 | Màn chọn (lệnh admin "≥ 6 Scatter"), chọn Đại Chiến | ✅ Tự quay hết lượt; bảng tổng thắng; số dư đúng |
| 6 | Như 5, chọn Luyện Công | ✅ Lửa giữ chỗ, "Còn N lượt quay"; hết lượt trả tổng giá trị; số dư đúng |
| 7 | Tắt Wi-Fi 5–10 s giữa lượt miễn phí rồi bật lại | ✅ Client tự nối lại, chơi tiếp đúng lượt (không lượt nào chơi hai lần); hũ trên màn vẫn chạy |
| 8 | Về sảnh giữa Luyện Công, mở lại Na Tra | ✅ Phiên dở chạy tiếp tới hết; tiền đúng; không mất lượt |
| 9 | Lịch sử cược (menu) | ✅ Mỗi phiên một dòng, chấm màu (xanh Top up, vàng Free, đỏ hũ); "Chi tiết": Tổng kết, Normal, Free / Top up n |
| 10 | Lịch sử hũ | ✅ Lần nổ Thanh Hỏa / Lam Hỏa, tên mình, tiền cược, tiền hũ |
| 11 | Chơi thử (nút "Chơi thử") | 5 phiên hướng dẫn client tự chạy; ✅ từ phiên thứ 6 server trả lời, số dư thật không đổi; thoát chơi thử ⇒ số dư thật hiện lại |
| 12 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Na Tra", dòng `#NT…` với cược, thắng, Thiên Kiếp / Đại Chiến / Luyện Công / nổ hũ |
| 13 | Tắt công tắc (`game-switch 421 close`) | Lượt quay trả tiền bị từ chối "bảo trì" (client thoát game); phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (8 ký tự cuối, trong lịch sử cược) và ảnh màn hình — làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Mở hai cửa sổ: game và trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"** cuối trang (cần Super Admin; chỉ chạy khi đăng ký đóng).

| # | Làm gì | Phải thấy |
|---|---|---|
| 14 | Xem khối "Slot cc30" | ✅ "Đang mở", "Auto thua tắt", bảng 28 hũ (7 mức × 4 tầng) đúng số trong game |
| 15 | Nhập tên đăng nhập, chọn "Thiên Kiếp + hũ trúng" + Lam Hỏa, bấm "Đặt lệnh lượt kế"; quay một lượt | ✅ Lượt đó vào Thiên Kiếp và nổ Lam Hỏa; bảng lệnh "Đã áp · phiên #…" |
| 16 | Lệnh Thanh/Lam Hỏa khi đang ở nâng cấp 8 hoặc 18 | Lệnh chờ; lượt ở 38+ mới áp |
| 17 | Mục **Auto thua**, dòng #421 "Slot cc30": 100 %, Lưu; quay một lượt | ✅ Lượt trắng (không thắng, không mở gì); nguồn "Auto thua" trong bảng lãi lỗ; **đặt lại 0 %** |
| 18 | Lãi lỗ, người chơi trong kỳ | ✅ Số phiên, cược, trả khớp lịch sử cược của mình |

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 6 phép kiểm Slot cc30 (mỗi bước có tiền đúng một giao dịch, phiên đủ bước, hũ chỉ đổi theo phiên, hũ không dưới mầm,
  không phiên nào treo).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
