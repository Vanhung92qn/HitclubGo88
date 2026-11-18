# Thử Rồng Hổ Live như người chơi

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — cách chủ dự án thử Rồng Hổ Live (gid 320) trên prod sau khi lead gộp, deploy, phát hành vá
client #50 và mở công tắc. Làn `game/live-rongho` (trang C5 `c5-rongho-livestream`): cược bằng xu của ta trên kết quả Dealer, quyết toán qua
lớp tiền Live của lõi; chat của ta + bot chat ảo + tip ảo; tip thật về nhà cái; bàn ảo chỉ hiển thị. Thiết kế: `THIET-KE-RONG-HO-LIVE.md`;
hợp đồng client: `HOP-DONG-RONG-HO-LIVE.md`.

## 1. Trước khi thử

1. Lead gộp `game/live-rongho` và deploy. Tên khách ảo của 323, 404 … 508 dời một lần ở lượt deploy đó (320 đứng trước trong thứ tự chia tên).
2. Lead phát hành bản client có **vá #50** (`VA-CLIENT.md`, nhánh client `live-rongho/client`). Không có vá thì trang gọi lệnh đăng nhập của nhà
   vận hành cũ và **không vào được**; số dư cũng đứng im sau ~15 phút.
3. Feed C5 của lõi đang chạy: bàn 314 có ván Dealer trong `game.live_round`.
4. Mở công tắc: `game-switch 320 open` (lõi mang 9 game Live vào ở trạng thái **đóng**).

## 2. Luật để đối chiếu (ảnh hướng dẫn trong game + quyết định của chủ 2026-11-17)

- Kết quả là **của Dealer**: lá Rồng, lá Hổ; điểm lớn hơn thắng (A nhỏ nhất, K lớn nhất); bằng điểm là Hoà, bằng điểm và cùng chất là Hoà đồng
  hoa. Không do ta quay.
- Tiền về (gồm vốn): Rồng thắng ⇒ cửa Rồng **2×**; Hổ thắng ⇒ cửa Hổ **2×**; Hoà ⇒ cửa Hoà **11×**, Rồng và Hổ **hoàn ½**; Hoà đồng hoa ⇒ Hoà
  đồng hoa **51×**, cửa Hoà cũng **11×**, Rồng và Hổ **hoàn ½**. Ví dụ: Rồng 100K + Hoà 10K, ra Hoà đồng hoa ⇒ nhận về 50K + 110K = **160K**.
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 2.000.000.000 một ván. Được cược cả Rồng lẫn Hổ trong một ván. Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer 3 giây: chữ "Ngưng cược" hiện đúng lúc ta khoá.
- Không hũ. Bảng cầu không xoá khi Dealer đổi hộp bài (ta không biết lúc đổi hộp): luôn 35 ván gần nhất.

## 3. Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Rồng Hổ Live ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; bảng cầu và số Rồng / Hổ / Hoà của các ván trước; tên dealer |
| 2 | Lúc "Xin mời đặt cược": chọn chip, bấm một cửa (vd. Rồng 100K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng |
| 3 | Đặt thêm vài cửa, vài lần (cả Hoà, Hoà đồng hoa); ván sau thử "Đặt lại", "Đặt X2" | Mỗi cửa cộng dồn đúng; số dư khớp. "Đặt lại" / "X2" sáng khi ván trước là ván liền trước có cược |
| 4 | Xem tổng cược mỗi cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo đặt phỉnh theo nhịp ván — giờ cao điểm hàng trăm người, 9/10 khách đứng có đặt; Rồng/Hổ nhiều, Hoà ít, Hoà đồng hoa ít hơn); không tăng sau khi khoá |
| 5 | Chờ hết giờ | "Ngưng cược" hiện **một lần** khi đồng hồ về 00 (sớm hơn Dealer 3 s); bấm cược lúc này: trang báo "Đã hết thời gian cược" |
| 6 | Xem kết quả | Cửa thắng sáng (Hoà đồng hoa sáng cả Hoà); "+tiền" = tiền về các cửa; số dư cập nhật; bảng cầu thêm ván mới, số Rồng/Hổ/Hoà tăng đúng |
| 7 | Đặt chip lớn hơn số dư; một cửa quá 500M | "Không đủ số dư" / "Bạn không thể cược quá 500M một cửa"; số dư không đổi |
| 8 | Đóng trang giữa lúc cược rồi mở lại | Bàn hiện lại cược của mình trên từng cửa; kết quả và tiền đúng |
| 9 | Chuyển sang tab khác < 2 phút rồi quay lại | **Video vẫn chạy, không màn tải, không tải lại** (vá #50); bảng cầu đúng các ván đã ra lúc vắng |
| 10 | Chuyển tab > 2 phút rồi quay lại | Như bản gốc: màn tải ngắn, video tải lại. Chat: mỗi câu, mỗi tip hiện **một lần** — kể cả lúc phòng ít câu (vá #50 R10; bản gốc vẽ chồng lịch sử gửi lại ⇒ dòng hiện hai lần) |
| 11 | Chơi liên tục hơn 20 phút | Số dư vẫn cập nhật sau mỗi ván (vá #50: bản gốc đứng im sau ~15 phút) |
| 12 | Mở Lịch sử cược | 30 ván đã kết gần nhất: "#phiên", giờ, tổng cược, "Tiền thắng" = về − cược (âm thì đỏ), chi tiết từng cửa. Ô hai lá bài để trống (chủ chọn R5 = A) |
| 13 | Gõ một câu trong chat | Câu hiện lại dưới tên mình. Số dư dưới 10.000: "Số dư của bạn phải trên 10,000 để có thể chat" |
| 14 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt, "ăn rồi / toang", đọc cầu chỉ khi cầu thật có (bệt ≥ 4, gãy bệt, 1-1), nói với dealer "em …" / "chị …" bằng tên dealer, **không bao giờ chữ "dealer"**, không ai trả lời ai; câu "ai còn thức" chỉ buổi tối/khuya. Nhịp như các trang live khác (305/306, 321/329; ghi chú thứ 7 của chủ 2026-11-17): phòng nói đều — lúc đông (~21–22 h) khoảng 15–20 câu mỗi phút, lúc vắng vài câu mỗi phút, không phút nào quá 25 câu; tip ảo (bước 15) đi riêng |
| 15 | Xem chat | Khách ảo tip dealer khoảng 12–18 giây một lần, phần lớn 1K, đôi khi một người bấm cùng một quà liền 2–8 lần. **Tip ảo không trừ tiền ai, không có dòng nào trong DB** |
| 16 | Bấm Tip, chọn một quà (vd. 10K) | Số dư giảm đúng giá quà; chat hiện "[tên mình] đã tip [TÊN DEALER]" (tên dealer của ván, chữ hoa) kèm hình quà 10K, cả người khác cũng thấy; quà lớn hơn số dư: "Không đủ số dư" |
| 17 | Xếp hạng → "Đại gia tip" | Người tip nhiều nhất hôm nay (giờ VN), có mình; tài khoản thử không có |
| 18 | Xếp hạng (bảng thắng) | Người thắng ròng hôm nay (mình nếu > 0) xen ~20 tên ảo; tối đa 10 dòng; tiền của mình đúng |
| 19 | Tắt công tắc (`game-switch 320 close`) giữa ván | Ván đang chạy kết thúc theo kết quả Dealer; sau đó bàn không nhận cược (chỉ xem) |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó theo số ván Dealer.

## 4. Ván hoàn

- Dealer không ra kết quả kịp (10 phút), hoặc ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả ván; trang hiện
  kết quả Dealer (nếu có) với "Trả kết quả", không "+tiền"; số dư về như trước khi cược (qua lần đọc số dư kế, ≤ 3 giây).
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id> --by <ai> --note <vì sao>` (lệnh worker của lõi).

## 5. Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0, ván chưa kết giữ đủ cược, mỗi người được trả đúng như kết quả
  Dealer nói, cược chỉ nhận lúc mở, tiền tip chỉ đi theo tip).
- Số dư người thử = `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Log gamehost không có dòng `Error` của `Rồng Hổ Live` ("gates do not add up" = tiền về từng cửa không khớp tổng ván trả — gửi làn; tiền vẫn
  đúng, chỉ khung 104 không kể).
