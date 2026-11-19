# Thử Momotaro như người chơi

Viết cho: chủ dự án. Làn `game/cc30-respin`, bản Momotaro (gid 432) đủ bước B–I của `THIET-KE-SLOT-CC30-RESPIN.md` §10.3:
- lưới **6 cột × 4 hàng, 25 dòng**; Momotaro và ba con vật (Chó, Khỉ, Trĩ) ra tay mỗi lượt;
- **diệt đủ 10 Quỷ Binh ở một mức cược ⇒ 5 lượt miễn phí** đánh **Quỷ Vương**; thanh quỷ nhớ riêng từng mức, qua các phiên;
- **Chó ⇒ một lượt respin** (giữ Momotaro, Quỷ Binh, Quỷ Vương; quay lại mọi ô khác);
- **hạ Quỷ Vương ⇒ GRAND** của mức (10 hũ tiền thật, mức thứ 10 khoá `a`);
- chơi thử, lịch sử, trang admin (lệnh lượt kế + auto thua).

Bước J chạy client thật trên Chrome cục bộ (`e2e/momotaro-local.mjs` + `e2e/momotaro-flow.mjs`): vào game, lượt rút, Chó và respin, mạng chết đúng lúc
client gửi respin, thanh quỷ 9 rồi lệnh vào miễn phí + GRAND, Quỷ Vương gục — **đều đã thấy chạy đúng trên client thật** (bản có vá #57: 76/76, 6 material
vẽ được, 0 lỗi trang).
Dòng đánh ✅ là agent đã thấy chạy đúng (bài test server hoặc client thật); chủ dự án thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/cc30-respin` và deploy. Làn này không tự gộp, không tự deploy.
2. Mở công tắc: `game-switch 432 open`. Migration V394 đưa game vào ở trạng thái **đóng**.
3. **Vá client #57** (nhánh client `cc30-respin/client` `90755711`, lead gom vào build `live-batch-5`): dựng lại 6 effect thiếu (nền, chuyển cảnh hũ,
   cảnh hũ, tổng thắng, thắng lớn, ánh sáng sau chữ thắng lớn) và thêm lệnh vòng miễn phí còn thiếu (hệ số Trĩ chạy hoạt cảnh lúc respin trong vòng miễn
   phí). **Chưa có vá này** thì game vẫn chơi được, tiền đúng, nhưng 6 phần đó không vẽ.

## Luật để đối chiếu

- **Cược:** 10 mức tổng cược 1K · 2K · 5K · 10K · 20K · 50K · 100K · 200K · 500K · 1M. Cược một dòng = tổng / 25.
- **Bảng trả** (lần cược dòng, 3 / 4 / 5 / 6 ô liền từ cột 1): đào 25/50/80/100 · giáp 20/40/60/80 · guốc, cờ 10/20/40/60 · A, K 5/15/30/40 ·
  Q, J 5/10/20/30 · **6 Wild 200**. Wild = Momotaro, ba con vật hoá Wild, Quỷ Binh đã diệt, Quỷ Vương. Con vật chưa hoá Wild và Quỷ Binh còn sống
  **cắt dòng**. Mỗi dòng trả một tổ hợp, tổ hợp có tiền cao nhất.
- **Nhân vật** (theo thứ tự client diễn):
  - có **Momotaro** trên lưới ⇒ ba con vật thành Wild (ném bánh);
  - **Momotaro** chém Quỷ Binh ở 4 ô chữ thập quanh mình;
  - **Khỉ** diệt Quỷ Binh trong tầm (2 cột × 3 hàng; Khỉ Wild: 3 × 3); không có quỷ thì biến ô thường trong tầm thành đào hoặc giáp;
  - **Trĩ** nhân ×2 một hàng về một phía (Trĩ Wild: ×5, hai hàng), diệt Quỷ Binh trên đường;
  - **Chó** ⇒ một lượt respin ngay sau, không tốn tiền, không tốn lượt miễn phí (respin không ra Chó nữa).
- **Hệ số một dòng** = tổng hệ số Trĩ trên các ô thắng + hệ số Quỷ Vương **một lần** nếu dòng đi qua nó (tối thiểu 1). Cộng, không nhân.
- **Thanh quỷ:** mỗi Quỷ Binh bị diệt ở lượt thường là một nấc của **mức cược đang chơi**; đủ 10 ⇒ 5 lượt miễn phí, thanh mức đó về 0. Đổi mức cược thì
  thanh hiện đúng của mức đó.
- **Vòng miễn phí — đánh Quỷ Vương:** Quỷ Vương 2×2 (Wild), 10 máu, nhảy chỗ mỗi lượt (trừ lượt đầu). Ai với tới nó thì đánh: Momotaro 1, Khỉ 1, Trĩ 1 mỗi
  hàng cắt qua nó. Hệ số Quỷ Vương ×2 (máu 10–6) · ×5 (5–3) · ×10 (2–0). Máu xuống ≤ 5 và ≤ 2: **+3 lượt** mỗi mốc (một lần). Dưới 6 máu nó **gọi Quỷ
  Binh dính** (đứng yên qua các lượt tới khi bị diệt). **Máu 0 ⇒ GRAND, vòng kết thúc ngay.**
- **Hũ GRAND:** mầm 800 lần tổng cược (mức 1K: 800.000; mức 1M: 800.000.000); mỗi lượt trả tiền góp 1%. Nổ xong về đúng mầm.
- **Tỷ lệ** (20 triệu lượt mô phỏng): RTP **93,61% ± 0,17%** gồm hũ — lượt thường 53,34%, respin của nó 7,58% (Chó 1 trong ~10 lượt), vòng miễn phí
  30,28% (1 trong ~149 lượt, trung bình 5,1 lượt), GRAND 2,40% (khoảng 1 trong 380 vòng miễn phí hạ được Quỷ Vương). Muốn thấy nhanh thì dùng lệnh admin.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Momotaro ở sảnh | ✅ Vào game; 10 mức cược, mức cuối 1M; hũ của mức đúng mầm (lần đầu); thanh quỷ mọi mức 0 |
| 2 | Bấm quay | ✅ Số dư trừ đúng tổng cược; nhân vật ra tay, dòng thắng nháy với hệ số, tiền cộng đúng |
| 3 | Lệnh admin "Chó (respin)", quay | ✅ Lưới có Chó ⇒ client tự respin: Momotaro và Quỷ Binh đứng yên, các ô khác rơi lại; thắng lớn (nếu có) hiện sau respin, tính cả hai |
| 4 | Tắt Wi-Fi 5–10 s ngay lúc client đang respin rồi bật lại | ✅ Client tự nối lại, respin chơi đúng một lần |
| 5 | Chơi tới khi diệt vài Quỷ Binh, đổi mức cược qua lại | Mỗi mức giữ thanh quỷ của riêng nó; về sảnh rồi vào lại vẫn đúng |
| 6 | Lệnh admin "Vòng miễn phí + GRAND" ở mức có thanh 9 (hoặc từ 0: lệnh tự đặt tiếp mỗi lượt, tối đa 4 nấc một lượt) | ✅ Lượt diệt Quỷ Binh cuối ⇒ 5 lượt miễn phí, thanh mức đó về 0; client tự quay; Quỷ Vương nhảy chỗ, mất máu theo đòn, **+3 lượt** ở mốc 5 và 2; gục ⇒ cảnh JACKPOT, hũ về mầm, vòng kết thúc |
| 7 | Chó trong vòng miễn phí | Respin không trừ lượt miễn phí; Quỷ Vương đứng yên trong respin; hệ số Trĩ trên lưới nhấp nháy lúc respin (vá #57) |
| 8 | Về sảnh giữa vòng miễn phí (hoặc lúc đang chờ respin), mở lại | Vòng dở chạy tiếp ở đúng chỗ Quỷ Vương và máu; respin dở thì client gửi lại respin; tiền đúng |
| 9 | Thắng lớn | Chữ THẮNG LỚN từ 20 lần tổng cược, CỰC LỚN từ 50, SIÊU LỚN từ 80 (tính trên lượt gồm respin của nó); sau vá #57 có quầng sáng xanh lá / xanh lơ / hồng tím sau chữ |
| 10 | Lịch sử cược → "Chi tiết" | Tổng kết (thắng thường gồm respin, thắng miễn phí, hũ); tab Normal, "Respin n", "Free n"; lưới, dòng, hệ số Trĩ; bước thường hiện thanh quỷ, bước miễn phí hiện máu Quỷ Vương |
| 11 | Lịch sử hũ | Lần nổ GRAND, tên mình, tiền cược, tiền hũ |
| 12 | Chơi thử | Bài dạy client tự chạy (9 khung); ✅ sau đó server trả lời (`ngt`, `fgt`, `rgt`), số dư thật không đổi |
| 13 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Momotaro", dòng `#MM…` với cược, thắng, "n lượt respin", "Vòng miễn phí", "nổ hũ GRAND" |
| 14 | Tắt công tắc (`game-switch 432 close`) | ✅ Lượt quay trả tiền bị từ chối "bảo trì"; phiên đang dở vẫn chơi nốt khi vào lại |

Thấy sai ở bước nào: gửi **số phiên** (trong lịch sử cược) và ảnh màn hình. Làn tra phiên đó trong DB.

Danh sách lịch sử cược của client này có thể không có chấm "Free" và ô giá xu có thể hiện `NaN` (server dùng chung một dạng dòng cho cả họ, không gửi
`freeGameTotal`, `betDenom`); chi tiết từng phiên thì đủ. Lead đã giao sửa ở phần chung của họ, nhánh riêng.

## Trang admin: lệnh lượt kế, auto thua

Trang admin → **Chỉnh cầu → Mini Slot**, khối **"Slot cc30"**, nút **"Momotaro"**. Cần Super Admin; lệnh chỉ chạy khi đăng ký đóng.

| # | Làm gì | Phải thấy |
|---|---|---|
| 15 | Xem khối → Momotaro | ✅ Bảng 10 GRAND (1K … 1M) đúng số trong game |
| 16 | "Chó (respin)" cho một người; người đó quay | ✅ Lượt có Chó, client respin; lệnh "Đã áp" |
| 17 | "Vòng miễn phí (đầy thanh quỷ)" từ thanh 0; người đó quay 3 lượt cùng mức | ✅ Hai lượt đầu mỗi lượt thanh +4 (Quỷ Binh trong chữ thập của Momotaro; lượt chờ không có Chó), lệnh "Đang chờ"; lượt thứ ba +2 đủ 10 ⇒ vòng miễn phí, lệnh "Đã áp" |
| 18 | "Vòng miễn phí + GRAND"; quay | ✅ Như bước 6: mọi lượt miễn phí có Momotaro và Khỉ cạnh Quỷ Vương tới khi nó gục |
| 19 | "Không trúng gì"; quay | ✅ Lượt trắng: không dòng, không diệt quỷ, không Chó |
| 20 | Mục **Auto thua**, dòng #432: 100%, Lưu; quay | ✅ Lượt trắng như trên; nguồn "Auto thua"; **đặt lại 0%** |

## Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch: các phép kiểm Slot cc30 chạy chung cho Na Tra, Ông Đồ, Bí Ngô, Frankenstein, Momotaro (respin và lượt miễn phí là bước sau; thanh quỷ
  là dữ liệu mang sang, không phải tiền).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi phiên.
