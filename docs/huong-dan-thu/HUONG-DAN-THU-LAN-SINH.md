# Thử Lân Sinh Phú Quý như người chơi

Ngày: 2026-11-19 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án tự thử Lân Sinh Phú Quý (gid 330) trên production sau khi lead gộp và deploy.

Viết cho: chủ dự án. Làn `game/cc30-ways`, bản Lân Sinh Phú Quý đủ bước LB–LI của [`THIET-KE-SLOT-CC30-WAYS.md`](../THIET-KE-SLOT-CC30-WAYS.md) §7.2:
- lưới 5×4, **1024 cách**, ba Wild, Dải Vàng, Wild biến hình;
- vòng miễn phí 8 / 12 / 20 lượt (+5 khi trúng lại);
- **Lì Xì Phát Lộc**: 12 phong bao, nổ 1 trong 4 hũ của mức cược (40 hũ tiền thật, mức thứ 10 khoá `a`);
- **mức Lân** mang sang giữa các phiên theo từng mức cược (chỉ là hình);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server trên PostgreSQL thật, hoặc client thật ở `e2e/lansinh-flow.mjs`); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-ways` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 330 open`. Migration V400 đưa game vào ở trạng thái **đóng**.
3. Không cần vá client: bundle `cc30-lan-sinhphu-quy-9738` và biểu tượng `ico_lansinhphuquy` đã có trong bản client đang phát hành
   (`deploy/client/available-games.json:45`, bật).

## Luật để đối chiếu

- **Cược:** 10 mức tổng cược 1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M. Giá xu = tổng / 20. Thắng = xu × giá xu.
- **Ways:** từ cột 1, liên tiếp sang phải; số cách = tích số ô khớp mỗi cột; mỗi ký hiệu chỉ trả chuỗi dài nhất.
- **Bảng trả** (xu, chuỗi 2 / 3 / 4 / 5 cột): ngựa 5/10/15/30 · túi tím 3/8/10/20 · cam -/5/8/15 · thỏi bạc, pháo -/3/5/8 · A K Q -/2/3/5 ·
  J 10 9 -/1/2/3 · **Scatter -/2/5/10** (trả theo cách như ký hiệu thường).
- **Wild** chỉ ở cột 2–4. Wild đỏ-xanh và Wild tím thay mọi ký hiệu **kể cả Scatter**; Wild vàng thay mọi ký hiệu **trừ Scatter**.
  Wild đỏ-xanh đôi khi **biến hình**: thành Wild tím, cả cột thành Wild vàng.
- **Dải Vàng:** vài cột liền nhau phủ trọn một ký hiệu cao; trong vòng miễn phí cột 2–4 của Dải Vàng là Wild vàng.
- **Vòng miễn phí:** 3 / 4 / 5 Scatter liên tiếp từ cột 1 (Wild thay Scatter cũng tính) ⇒ 8 / 12 / 20 lượt; trong vòng trúng lại ⇒ **+5**.
- **Lì Xì Phát Lộc:** chỉ khi lưới có Wild (cơ hội tăng theo số ô Wild), ở lượt thường **và** giữa vòng miễn phí (xong thì vòng miễn phí chạy tiếp).
  12 phong bao, 3 mỗi hũ MINI / MINOR / MAJOR / GRAND. Mở tới khi 3 phong bao cùng hũ ⇒ **nổ hũ đó**: trả trọn hũ cộng **thưởng kèm** của
  hai phong bao trước của hũ đó (GRAND 500 · MAJOR 250 · MINOR 100 · MINI 50 xu mỗi phong bao — nhà cái trả, không lấy từ hũ).
- **Hũ:** mầm MINI 1.000 · MINOR 2.000 · MAJOR 10.000 · GRAND 20.000 xu (mức 1K: 50.000 / 100.000 / 500.000 / 1.000.000; mức 1M: tới GRAND
  1.000.000.000). Mỗi lượt trả tiền góp MAJOR 0,3%, GRAND 0,5%. Nổ xong về đúng mầm.
- **Mức Lân:** mỗi mức cược gom số ô Wild từ lần Lì Xì trước; Lân lên mức ở 30 / 100 / 250 Wild, Lì Xì đưa về 0. **Chỉ là hình**, không đổi cơ hội.
- **Thắng lớn** (BIG / MEGA / SUPER) ở 10 / 20 / 30 lần tổng cược.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **93,51% ± 0,13%** gồm hũ. Vòng miễn phí 1 trong ~82 lượt; Lì Xì 1 trong ~1.084 lượt trả tiền; tầng
  thắng MINI 70% · MINOR 22% · MAJOR 6% · GRAND 2%. Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Lân Sinh ở sảnh | ✅ Vào game; 10 mức cược, mức cuối 1M; 4 hũ của mức đúng mầm (lần đầu); Lân ở mức thấp nhất |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; dòng thắng nháy, tiền cộng đúng; Wild bắn xu vào Lân; hết lượt số dư đúng |
| 3 | Lệnh admin "Lì Xì Phát Lộc + hũ trúng" (chọn MAJOR), quay | ✅ Lượt có Wild, Lân chạy hoạt cảnh rồi vào màn 12 phong bao; mở tới khi 3 phong bao MAJOR ⇒ bảng nổ hũ, **chạm để nhận**; tiền = hũ + 2 × 250 xu; hũ MAJOR về mầm |
| 4 | Lại Lì Xì (MINI), tắt Wi-Fi 5–10 s ngay sau khi bấm phong bao đầu rồi bật lại | ✅ Client tự nối lại, mở tiếp; không phong bao nào mở hai lần, tiền đúng một lần |
| 5 | Lì Xì đang mở, về sảnh, mở lại Lân Sinh | ✅ (server, socket mới) Màn phong bao hiện lại với các phong bao đã mở; mở tiếp tới khi nổ |
| 6 | Lệnh admin "12 lượt miễn phí (4 Scatter)", quay | ✅ Dòng Scatter 4 cột; vào vòng 12 lượt, client tự quay; Dải Vàng trong vòng là Wild vàng ở cột 2–4; hết vòng bảng tổng, số dư đúng |
| 7 | Về sảnh giữa vòng miễn phí, mở lại | Vòng dở chạy tiếp; số lượt còn lại đúng |
| 8 | Quay nhiều lượt ở một mức, rồi đổi mức qua lại | ✅ (một mức) Mỗi mức một mức Lân riêng; thoát game vào lại vẫn giữ |
| 9 | Lịch sử cược → "Chi tiết" | ✅ (REST) Tổng kết; tab Normal; "Free n"; "Bonus" (một tab cho cả lượt Lì Xì, ghi thưởng kèm + hũ); Dải Vàng tô khung vàng |
| 10 | Lịch sử hũ | ✅ (REST) Lần nổ MAJOR/GRAND, tên mình, tiền cược, tiền hũ |
| 11 | Chơi thử | ✅ (server) Client tự phát lại phiên hướng dẫn; sau đó server trả lời (miễn phí, Lì Xì chạy được), số dư thật không đổi; tối đa 20 lượt thử |
| 12 | Về sảnh, hồ sơ → lịch sử chơi | ✅ Dịch vụ "Lân Sinh Phú Quý", dòng `#LS…` với cược, thắng, "Vòng miễn phí", "Lì Xì Phát Lộc nổ hũ <tầng>" |
| 13 | Tắt công tắc (`game-switch 330 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Lân Sinh Phú Quý"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 14 | Xem khối → Lân Sinh Phú Quý | ✅ Bảng 40 hũ (1K … 1M × MINI…GRAND) đúng số trong game |
| 15 | "Lì Xì Phát Lộc + hũ trúng" (chọn GRAND); quay **một** lượt | ✅ Lì Xì mở ở lượt đó, nổ GRAND; lệnh "Đã áp" |
| 16 | "8 / 12 / 20 lượt miễn phí"; quay | ✅ Dòng Scatter đúng 3 / 4 / 5 cột, đúng số lượt; không Lì Xì |
| 17 | "Không trúng gì"; quay | ✅ Lượt trắng: không dòng, không miễn phí, không Lì Xì |
| 18 | Mục **Auto thua**, dòng #330 "Slot cc30": 100%, Lưu; quay | ✅ Lượt trắng như trên; nguồn "Auto thua"; **đặt lại 0%** |

Lệnh "Lì Xì + GRAND" không bao giờ chọn bừa: bàn rút sẵn kết thúc đúng ở phong bao GRAND thứ ba, ô nào người chơi bấm cũng nhận tầng kế của bàn.

## Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch: các phép kiểm Slot cc30 chạy chung cho Na Tra, Ông Đồ, Bí Ngô, Lân Sinh.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
- Một lần nổ: giao dịch của lần mở phong bao cuối có hũ trả trọn, nhà cái trả thưởng kèm và bù hũ về mầm.
