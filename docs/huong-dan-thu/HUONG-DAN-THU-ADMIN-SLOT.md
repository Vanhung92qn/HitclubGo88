# Hướng dẫn thử mục admin "Slot"
Ngày: 2026-11-21 · Trạng thái: 🟢 HIỆN HÀNH — các bước chủ dự án tự thử mục admin "Slot" trên prod (docs/THIET-KE-ADMIN-SLOT.md)

> **Gói dọn 2C (V732, 2026-12-17):** trên dòng Hitclub + Go88 mục Slot còn ba game: Mini Poker (199), Kim Cương AnyTwo (2202), Thần Tài
> WildPops (2204). Phần cc30 (phiên, Rút sẵn, lệnh cc30) và mười sáu game đã bỏ không còn trên trang; ô của các gid đó còn hiện, đóng, tới bước 4
> (hàm SQL còn đọc hũ của chúng). Bước nào dưới đây nói về cc30, "17 game" hay slot lớn Sunwin là của bản trước gói này.

Mục "Slot" trên menu trái của trang admin, ngay dưới "Game bài": Tổng quan · Đang chơi · Lịch sử lượt / phiên · Thống kê · Người chơi · Hũ ·
Vận hành · Chỉnh cầu & cài đặt. Trang chỉ **đọc** — trừ "Chỉnh cầu & cài đặt" (chính là trang Mini Slot cũ, các nút không đổi). Auto thua của
mọi game vẫn ở trang **Auto thua**. Màu tiền theo nhà cái: **xanh** nhà cái giữ được, **đỏ** nhà cái mất (người chơi lời).

Chuẩn bị: một tài khoản người chơi thử (vd. `leadqa01`) đăng nhập trên client ở một cửa sổ, trang admin ở cửa sổ khác.

## 1. Tổng quan

1. Mở **Slot → Tổng quan**. Có 17 ô chia 7 khung (Mini Slot, Slot lớn, cc30 mitek, respin, ways, cascade, slotlib); mỗi ô: mở/đóng, nhà
   cái giữ hôm nay, lượt / phiên, người, cược, RTP thực, đang chơi, hũ lớn nhất, nhãn auto thua / lệnh chờ / bot / nổ hũ / phiên dở.
2. Quay vài lượt Mini Poker bằng tài khoản thử ⇒ trong ≤ 5 giây ô Mini Poker tăng lượt, ô viền xanh "đang chơi" sáng.
3. Ô "Cần xem": trống khi không có gì; có dòng khi phiên cc30 chờ quá 1 giờ, X2 đứng quá 10 phút, game đóng mà có lượt, hũ dưới mầm, hoặc lượt
   đối soát gần nhất có vi phạm slot.
4. Bộ chọn trên cùng: "Cả 17 game" / một khung / một game — số tổng trên cùng đổi theo.

## 2. Đang chơi

1. Mở **Slot → Đang chơi** khi tài khoản thử vừa quay (trong 5 phút): thấy thẻ của người đó ở game đó, tiền hôm nay, lưới lượt gần nhất
   **bằng ảnh thật của game**, dải màu các lượt hôm nay.
2. Với game cc30 (vd. Na Tra): đặt lệnh "Thiên Kiếp + hũ trúng" (tầng bất kỳ) ở **Chỉnh cầu & cài đặt**, quay một lượt trả tiền ⇒ thẻ hiện "Đang
   dở · chờ Mở ô" và **khung vàng** "Server đã rút sẵn · người chơi chưa thấy": hũ sẽ trúng và "Các lần mở kế, theo thứ tự".
3. Mở một ô bất kỳ trên client ⇒ giá trị client lật ra **đúng giá trị đầu tiên** trong danh sách khung vàng (ô nào cũng vậy); danh sách ngắn đi một.
4. Bấm vào thẻ ⇒ sang Lịch sử, mở sẵn phiên/lượt đó.

## 3. Lịch sử lượt / phiên + xem lại

1. Mở **Slot → Lịch sử lượt / phiên**: hôm nay, mọi game. Lọc theo game, người chơi (tên hoặc số), mức cược (chọn một game trước), nguồn
   (Rút / Lệnh admin / Auto thua / Bot quay hũ), "Chỉ nổ hũ", "Trả ít nhất". Tối đa 31 ngày (lượt cũ hơn đã nén).
2. Bấm một dòng: khung bên phải hiện lưới bằng ảnh client, tiền từng phần, vòng thưởng, lượt miễn phí (bấm "← lượt #…" / "#…" để đi theo chuỗi),
   X2 từng lần lật (lần bị cần gạt ép thua có nhãn). Phiên cc30: từng bước theo thứ tự, lưới mỗi bước, tiền mỗi bước, nổ hũ + Thưởng Thêm,
   lệnh admin đã áp vào phiên.
3. So với client: lưới trên trang phải **giống hệt** lưới client hiện ở bước đó (cùng ký hiệu, cùng chỗ; hàng trên cùng là hàng trên cùng).
4. Phiên còn dở: các bước không kèm phần rút sẵn; phần đó ở khung vàng trên đầu.

## 4. Thống kê

1. Mở **Slot → Thống kê**, chọn "Hôm nay" / "7 ngày" / "30 ngày" / "Tháng này" / "90 ngày" / "365 ngày" / "Tuỳ chọn".
2. Kiểm: "Tiền cược", "Tiền trả" hôm nay bằng tổng ô Tổng quan cùng phạm vi.
3. Bảng "Theo game": RTP thực, **RTP rút** (chỉ lượt do RNG — bỏ lệnh admin, auto thua) so với **RTP thiết kế** (di chuột lên số thiết kế để
   thấy tài liệu gốc); số lệch quá 3 điểm tô vàng. Cột "Tính năng": tần suất vòng miễn phí / vòng thưởng / mở ô / respin / rơi tầng.
4. "Theo nguồn kết quả" và "Theo mức cược" tách tiếp.
5. **Quá 30 ngày**: ngày cũ đọc từ bảng tổng hợp ngày (worker dựng mỗi giờ, giữ mãi). Ngày đã nén từ **trước khi** bảng này có chỉ còn lãi lỗ
   ròng — cột đồ thị mờ, "Cược / Trả" trống.

## 5. Người chơi

1. Mở **Slot → Người chơi**: mỗi người đã chơi slot trong kỳ (tối đa 31 ngày), xếp theo tiền cược; cột "Đang giữ": lượt miễn phí, X2 đang chơi,
   phiên dở.
2. Bấm một người ⇒ từng game của người đó; bấm một game ⇒ sang Lịch sử của người đó ở game đó.

## 6. Hũ

1. Mở **Slot → Hũ**: mọi hũ của 17 game (tiền thật trong sổ cái), theo khung → game → mức → tầng: đang giữ, mầm, % góp, lần nổ gần nhất. Hũ
   dưới mầm tô đỏ (không bao giờ nên có).
2. "Lịch sử nổ hũ (thật)": bấm một dòng ⇒ xem lại lượt/phiên nổ. Lịch sử hũ **ảo** chỉ ở popup trong game (nhãn "Lịch sử hũ ảo BẬT" ở game bật).
3. Số "Nhà cái bù hũ" = tiền nhà cái đưa hũ về mầm sau mỗi lần nổ.

## 7. Vận hành

1. Mở **Slot → Vận hành**: phiên cc30 đang dở (mỗi phiên kèm khung vàng phần rút sẵn), X2 đang chơi (đỏ khi đứng quá 10 phút), lượt miễn phí
   người chơi giữ, lệnh admin đang chờ (quá 1 ngày có nhãn), 8 lượt đối soát gần nhất (chỉ phép kiểm slot), công tắc 17 game + lịch sử bật/tắt
   từ trang admin.

## 8. Chỉnh cầu & cài đặt

Chính là trang "Mini Slot" cũ (đã rời nhóm Chỉnh cầu): lệnh lượt kế của 17 game, X2 thua %, bot quay hũ, lịch sử hũ ảo — dùng như trước.
