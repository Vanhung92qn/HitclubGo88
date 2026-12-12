# Thử Bí Ngô Ma Quái như người chơi

Viết cho: chủ dự án. Làn `game/cc30-respin`, bản Bí Ngô Ma Quái (gid 429) đủ bước B–I của `THIET-KE-SLOT-CC30-RESPIN.md` §10.1:
- lượt thường 15 dòng, **respin** (Wild dính, quay lại khi có Wild mới), Wild lan, hệ số Wild;
- **Tiến Trình Mặt Trăng** mang sang giữa các phiên theo từng mức cược, 8 lượt miễn phí;
- một GRAND mỗi mức (10 hũ tiền thật, mức thứ 10 khoá `a`);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Bước J chạy client thật trên Chrome cục bộ (`e2e/bingo-local.mjs` + `e2e/bingo-flow.mjs`): vào game, lượt rút, chuỗi respin, mạng chết giữa
respin đã thấy trên client thật; **trăng đầy ⇒ vòng miễn phí ⇒ GRAND mới thấy ở bài server** (cụm DB thử bị nghẽn, chưa chạy lại được) — bước 7
là bước cần chủ dự án nhìn kỹ. Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server hoặc client thật); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-respin` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 429 open`. Migration V392 đưa game vào ở trạng thái **đóng**.
3. Không cần vá client: bundle `cc30-haunted-pumpkins-9801` và biểu tượng `ico_bingomaquai` đã có trong bản client đang phát hành.

## Luật để đối chiếu

- **Cược:** 5 cuộn × 3 hàng, **15 dòng cố định** (bảng dòng trong luật của game). 10 mức tổng cược: 1.5K · 3K · 6K · 15K · 30K · 60K · 150K ·
  300K · 600K · 1.5M. Cược một dòng = tổng / 15.
- **Bảng trả** (lần cược dòng, 3 / 4 / 5 ô): Wild 30/60/150 · nhện 25/50/100 · mèo, dơi 20/40/80 · ếch 15/30/60 · chim 8/15/40 · A 5/10/25 ·
  K, Q, J 3/8/15 · 10 2/5/10. Mỗi dòng trả một tổ hợp, tổ hợp có tiền cao nhất.
- **Wild:** mỗi cột tối đa 1 Wild **rơi**. Wild lan sang ký hiệu cao (nhện, mèo, dơi, ếch, chim) kề nó: lượt thường **14,8%** mỗi ô,
  miễn phí **luôn**. Wild lan có thể mang ×2 (16%) hoặc ×3 (10%); hệ số trên dòng = **tổng** hệ số các Wild của tổ hợp.
- **Respin:** lượt trả tiền có Wild ⇒ chữ "RESPIN", mọi Wild dính, quay lại phần còn lại. Mỗi respin có Wild mới (rơi hoặc lan) ⇒ thêm
  một respin. Hết khi không có Wild mới. Mỗi lần quay trả dòng của chính nó.
- **Mặt trăng:** 0…4, **mỗi mức cược một mặt trăng**, giữ cả khi thoát game. Scatter có ánh trăng (A-1) đẩy +1; tối đa 2 Scatter một lưới.
  Đủ 4 ⇒ **8 lượt miễn phí** ở lần quay cuối của chuỗi respin; mặt trăng mức đó về 0.
- **Vòng miễn phí:** Wild dính tới hết vòng; mỗi cột đầy Wild lần đầu **+2 lượt**; **15 ô Wild ⇒ nổ GRAND**, chỉ trả hũ, vòng kết thúc ngay.
- **Hũ GRAND:** mầm 10.000 lần cược dòng (mức 1.5K: 1.000.000; mức 1.5M: 1.000.000.000); mỗi lượt trả tiền góp 1%. Nổ xong về đúng mầm.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **92,99% ± 0,47%** gồm hũ. Chuỗi respin 1 trong ~9 lượt; vòng miễn phí 1 trong ~123 lượt; GRAND
  1 trong ~44.500 lượt. Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Bí Ngô ở sảnh | ✅ Vào game; 10 mức cược, mức cuối 1.5M; hũ của mức đúng mầm (lần đầu); mặt trăng mọi mức trống |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; dòng thắng nháy, tiền cộng đúng; hết lượt số dư đúng |
| 3 | Lệnh admin "Respin (rơi Wild)", quay | ✅ Có Wild ⇒ chữ RESPIN, Wild dính, client tự quay lại tới khi không có Wild mới; mỗi lần quay trả dòng của nó |
| 4 | Tắt Wi-Fi 5–10 s ngay lúc client đang respin rồi bật lại | ✅ Client tự nối lại, chơi tiếp chuỗi; không lần quay nào chơi hai lần |
| 5 | Về sảnh giữa chuỗi respin, mở lại Bí Ngô | ✅ Lưới với các Wild dính hiện lại, client quay tiếp respin tới hết |
| 6 | Đổi mức cược qua lại | Mỗi mức hiện mặt trăng riêng; Scatter ở mức này không đẩy trăng mức khác |
| 7 | Lệnh admin "Vòng miễn phí + GRAND", quay ở cùng một mức | ✅ Trong tối đa 2 lượt (trăng 0 hoặc 1 thì lượt đầu chỉ đẩy trăng thêm 2, lệnh vẫn chờ): trăng đầy ⇒ 8 lượt miễn phí ở cuối chuỗi; client tự quay; lưới kín Wild ⇒ GRAND, **chạm để nhận**; vòng dừng; hũ về mầm; mặt trăng mức đó về 0 |
| 8 | Về sảnh giữa vòng miễn phí, mở lại | Vòng dở chạy tiếp với Wild dính; tiền đúng |
| 9 | Lịch sử cược → "Chi tiết" | Tổng kết; tab Normal; "Respin n" cho từng lần quay lại; "Free n"; lưới, dòng, mặt trăng đúng lúc đó |
| 10 | Lịch sử hũ | Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 11 | Chơi thử | Bài dạy client tự chạy; ✅ sau đó server trả lời (respin, miễn phí chạy được), số dư thật không đổi; mặt trăng thử bắt đầu từ 0 |
| 12 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Bí Ngô Ma Quái", dòng `#BN…` với cược, thắng, "n lượt respin", "Vòng miễn phí", "nổ hũ GRAND" |
| 13 | Tắt công tắc (`game-switch 429 close`) | Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Bí Ngô Ma Quái"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 14 | Xem khối → Bí Ngô Ma Quái | ✅ Bảng 10 GRAND (1.5K … 1.5M) đúng số trong game |
| 15 | "Vòng miễn phí" cho người có trăng 0 ở một mức; quay **một** lượt mức đó | ✅ Hai Scatter có ánh trăng rơi, không Wild, trăng lên 2; lệnh **vẫn "Đang chờ"**; lượt kế lên 4, vào vòng; lệnh "Đã áp". Đổi mức giữa chừng thì mức mới cũng nhận hai Scatter |
| 16 | "Không trúng gì"; quay | Lượt trắng: không dòng, không Wild, không đẩy trăng |
| 17 | Mục **Auto thua**, dòng #429 "Slot cc30": 100%, Lưu; quay | ✅ Lượt trắng như trên; nguồn "Auto thua"; **đặt lại 0%** |

Lệnh không bao giờ sửa mặt trăng người chơi đang thấy: chỉ thêm Scatter đẩy trăng vào lượt kế.

## Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch: các phép kiểm Slot cc30 chạy chung cho Na Tra, Ông Đồ, Bí Ngô (bước respin là bước sau như lượt miễn phí).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
