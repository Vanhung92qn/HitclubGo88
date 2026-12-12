# Thử Sun Lân (Kỳ Lân) như người chơi

Viết cho: chủ dự án. Làn `game/qilin`, lõi xong (bước 1–6 của `THIET-KE-QILIN.md` §14): cược, gieo xúc xắc, kỳ lân đi, trả tiền,
lịch sử; chỉnh cầu theo ô + auto thua trên trang admin (bước 7); hũ nổ theo lệnh admin (bước 8); bàn ảo + chat khách + top ảo (bước 9).

## Trước khi thử

1. Lead gộp nhánh `game/qilin` và deploy (làn này không tự gộp, không tự deploy).
2. Lead phát hành bản client có vá Kỳ Lân (`VA-CLIENT.md`, nhánh client `qilin/client`). Không có vá thì game **không vào được**:
   bản gốc mở socket của nhà vận hành cũ và gọi một lệnh đăng nhập server không có.
3. Mở công tắc: `game-switch 508 open` (migration mang game vào ở trạng thái **đóng**).

## Luật để đối chiếu

- Mỗi ván: 28 s đặt cược → gieo 3 xúc xắc, kỳ lân đi đúng **tổng xúc xắc** ô (3–18) trên vòng 32 ô → 6 s xem kết quả.
- Kỳ lân đi tiếp từ ô ván trước dừng (ván đầu tiên của game: ô 1). Ván bị huỷ thì kỳ lân đứng yên.
- Ô dừng cho hai cửa thắng: **màu của ô** và **chẵn/lẻ theo số ô**.
- Tỷ lệ (tiền nhận về **gồm vốn**): Chẵn 1:2 · Lẻ 1:2 · Vàng 1:10 · Hồng 1:10 · Đỏ 1:5 · Tím 1:3 · Lam 1:3.
  Ví dụ: Lam 10K thắng ⇒ nhận về 30K.
- Ba xúc xắc giống nhau (bộ ba) ⇒ cửa thắng được nhân thêm ×1,5 (làm tròn xuống). Ví dụ: Đỏ 2K thắng bằng bộ ba ⇒ 2K × 5 × 1,5 = 15K.
- Mức cược: tối thiểu 1.000, tối đa 100.000.000 cho một cửa trong một ván.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Kỳ Lân ở sảnh | Vào bàn; số phiên `#…`; đồng hồ đếm 28 s; kỳ lân đứng ở ô ván trước dừng; tên và số dư của mình ở góc màn |
| 2 | Chọn chip, bấm một cửa (vd. Lam 10K) | Số trên cửa = tổng mình đã đặt cửa đó; số dư giảm đúng 10K |
| 3 | Đặt thêm vài cửa, vài lần | Mỗi cửa cộng dồn đúng; số dư khớp; tổng cửa và số người hiện đúng |
| 4 | Chờ hết giờ | Xúc xắc lăn, kỳ lân đi đúng tổng xúc xắc ô rồi dừng; 3 viên slot dừng (ván thường không bao giờ ra 3 viên giống nhau) |
| 5 | Xem kết quả | Cửa màu của ô dừng và cửa chẵn/lẻ của số ô sáng; "+tiền" = cược × tỷ lệ (gồm vốn); số dư cập nhật ngay; cửa thua mất cược |
| 6 | Ván sau bấm "Cược lại phiên trước", rồi "Cược x2" | Đặt lại đúng các cửa ván trước (×1 / ×2), một lần cho cả lô; số dư khớp |
| 7 | Bấm cược khi đồng hồ đã về 0 | "Hết thời gian cược!"; số dư không đổi |
| 8 | Đặt chip lớn hơn số dư | "Không đủ tiền để cược"; số dư không đổi |
| 9 | Đặt một cửa quá 100.000.000 trong một ván | "Vượt mức cược tối đa của cửa"; số dư không đổi |
| 10 | Ẩn tab trình duyệt trong lúc kỳ lân đi, mở lại | Bàn vẽ lại đúng ván đó: kỳ lân ở ô dừng, kết quả và tiền đúng |
| 11 | Chờ tới một ván ra bộ ba (hiếm: 6/216 cách gieo) | Cửa thắng nhận × tỷ lệ × 1,5 |
| 12 | Mở Lịch sử cược, Xếp hạng, Người chơi, Chat, Lịch sử hũ | Lịch sử: mỗi ván một dòng, tiền ròng (thua có dấu trừ), ván hoàn không có kết quả; Xếp hạng: "Tiền thắng" trong ngày (người thật); Người chơi: mình trước; Chat: dòng mình gõ hiện lại (tối đa 50 ký tự); Lịch sử hũ: trống |
| 13 | Về sảnh, mở hồ sơ → lịch sử chơi | Dịch vụ "Sun Lân", dòng `#KL… - Đặt Chẵn(1,000), Lam(10,000), Kết quả : Lam, Chẵn, Thắng …` (cửa theo thứ tự Chẵn, Lẻ, Vàng, Hồng, Đỏ, Tím, Lam; có `bộ ba` khi xúc xắc ra bộ ba) |
| 13b | Xem tổng cược mỗi cửa và số người khi chưa đặt gì | Tổng mỗi cửa và số người đã có (khách ảo); nhãn số người trong phòng lớn hơn 0; danh sách người chơi: mình trước, rồi khách với số tiền; khách gọi cửa mình cược trong chat; chỉ sau kết quả mới có câu "ăn rồi / toang"; tiền mình không đổi |
| 13c | Mở Xếp hạng | "Tiền thắng" trong ngày có cả tên ảo (top ảo) |
| 14 | Tắt công tắc (`game-switch 508 close`) giữa ván | Ván đang chạy chạy hết; sau đó hiện "Game đang bảo trì. Vui lòng quay lại sau." và game tự đóng sau 3 s; không mở ván mới |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số phiên.

## Thử trang admin: chỉnh cầu, auto thua

Mở hai cửa sổ: game (như trên) và trang admin → **Kỳ Lân** (cần Super Admin; chỉ chạy khi đăng ký đóng). Trên bàn cờ của trang, ô
viền đậm là chỗ kỳ lân đang đứng; các ô sáng là 16 ô kỳ lân tới được ở ván đang cược.

| # | Làm gì | Phải thấy |
|---|---|---|
| 15 | Trong lúc phiên đang cược, cược Lam 10K ở game, rồi bấm một ô sáng màu Lam ở trang admin | Báo "Đã đặt ô … cho ván #…"; hết giờ: kỳ lân dừng đúng ô đó; tiền trả theo Lam (1:3); "Nhật ký cần gạt" có dòng "Chỉnh cầu: ô …, Đã áp (xúc xắc ra ô …)" |
| 16 | Tích "Bộ ba", bấm một ô sáng | Chỉ còn các ô cách 3, 6, 9, 12, 15, 18 sáng; hết giờ: ba xúc xắc giống nhau, kỳ lân dừng ô đó, cửa thắng ×1,5 |
| 17 | Bấm ô khi đồng hồ game còn dưới 1 giây | Bị từ chối ("còn dưới 1 giây"); ván đó chạy ngẫu nhiên |
| 18 | Đặt ô rồi bấm "Huỷ lệnh chờ" | "Đã huỷ lệnh đang chờ"; ván chạy ngẫu nhiên |
| 19 | Đặt Auto thua 100 %, cược một cửa | Kỳ lân dừng ở ô không thắng cửa mình cược (nhà cái giữ nhiều nhất); nhật ký có dòng "Auto thua"; đặt lại 0 % sau khi thử |
| 20 | Đặt ô (bước 15) khi Auto thua đang 100 % | Kỳ lân dừng đúng ô đã đặt: chỉnh cầu được ưu tiên hơn auto thua |
| 21 | Vào game xem ô hũ | Số hũ 50.000.000 (mầm); sau mỗi ván có cược, số hũ tăng 6,5 % tiền cược của ván |
| 22 | Cược Lam 10K, rồi ở thẻ "Hũ" của trang admin bấm **Lam** | Báo "Đã hẹn nổ hũ cửa Lam ở ván #…"; hết giờ: kỳ lân dừng ở một ô Lam, máy hiện 3 viên Lam, hoạt cảnh nổ hũ; số dư = trước − 10K + 30K (×1,5 nếu bộ ba) + cả hũ (mình là người duy nhất cược Lam); số hũ về 50.000.000; thẻ "Hũ" ghi "Đã nổ … người thật 1" |
| 23 | Bấm nổ hũ một cửa **không ai cược** | Ván chạy bình thường; thẻ "Hũ" ghi "Đã huỷ · … không có ai cược cửa nổ" |
| 24 | Đặt ô (bước 15) rồi bấm nổ hũ cùng ván | Nổ hũ bị từ chối ("đã đặt ô"); hẹn nổ trước rồi mới đặt ô thì lúc đóng lệnh nổ bị huỷ, kỳ lân theo ô đã đặt |
| 25 | Mở Lịch sử hũ trong game sau bước 22 | Một dòng: giờ nổ, số hũ, 3 viên Lam, tên mình với tiền cược Lam và tiền hũ |
| 26 | Về sảnh, mở hồ sơ → lịch sử chơi sau bước 22 | Có dòng của ván và dòng "Nổ hũ Lam" mã `#KL…` |

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, 9 phép kiểm của Kỳ Lân (phép thứ 9: mỗi ví cược cửa nổ có đúng một suất, đúng tiền cược) và 2 phép chung của hũ:
  - ký quỹ ván đã xong = 0, ván đang chạy giữ đúng tổng cược;
  - vị thế khớp cược;
  - mỗi người nhận đúng phần của mình, ván trả đúng cửa thắng của ô đã lưu × tỷ lệ (× 1,5 khi bộ ba);
  - không cược nào sau giờ đóng;
  - game giữ đúng lịch;
  - ván sau bắt đầu đúng ô ván trước dừng.
- Log gamehost không có dòng `Error` của `Qilin` (một dòng "the database refused the levers" nghĩa là cần gạt bị DB từ chối và ván chạy
  ngẫu nhiên — gửi làn xem).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
