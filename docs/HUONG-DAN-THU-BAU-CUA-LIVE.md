# Thử Bầu Cua Live như người chơi

Viết cho: chủ dự án. Làn `game/live-baucua` (gid 323, trang C5 `c5-baucua-livestream`): cược bằng xu của ta trên kết quả Dealer, quyết
toán qua lớp tiền Live của lõi; chat của ta + bot chat ảo; tip bằng tiền thật về nhà cái; bàn ảo chỉ hiển thị. Thiết kế:
`THIET-KE-BAU-CUA-LIVE.md`; hợp đồng client: `HOP-DONG-BAU-CUA-LIVE.md`.

## Trước khi thử

1. Lead gộp nhánh `game/live-baucua` và deploy (làn này không tự gộp, không tự deploy). Lead deploy chung các làn Live có bàn ảo:
   tên khách ảo của các game gid > 323 (404 … 508) dời một lần ở lượt deploy đó.
2. Lead phát hành bản client có **vá #35** (`VA-CLIENT.md`, nhánh client `live-baucua/client`). Không có vá thì trang gọi lệnh đăng nhập
   của nhà vận hành cũ và **không vào được**.
3. Feed C5 của lõi đang chạy (bàn 77784 có ván Dealer trong `game.live_round`).
4. Mở công tắc: `game-switch 323 open` (migration của lõi mang 9 game Live vào ở trạng thái **đóng**).
5. Video: vé video của lõi (C3a.2) đã có trên prod (đợt Live #1). Ô video đen thì báo lead; phần còn lại vẫn chạy.

## Luật để đối chiếu

- Kết quả là **ba con của Dealer** (nai, bầu, gà, cá, cua, tôm), không do ta quay.
- Một cửa ra **1 / 2 / 3** mặt ⇒ nhận về **2× / 3× / 4×** tiền cược (gồm vốn); không ra ⇒ mất cược. Ví dụ: Gà 10K, Dealer ra gà–gà–cua
  ⇒ nhận về 30K.
- Không có "Siêu thắng lớn": ảnh hướng dẫn của client vẫn nói tới nó, nhưng không bao giờ có hệ số (chủ dự án chốt BL1 = A).
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 3.000.000.000 một ván. Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer 3 giây: chữ "Ngưng cược" hiện đúng lúc ta khoá.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Bầu Cua Live ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; bảng cầu có các ván trước |
| 2 | Lúc "Xin mời đặt cược": chọn chip, bấm một cửa (vd. Gà 10K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng 10K |
| 3 | Đặt thêm vài cửa, vài lần; thử "Cược lại", "x2" ở ván sau | Mỗi cửa cộng dồn đúng; số dư khớp |
| 4 | Xem tổng cược mỗi cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo đặt phỉnh theo nhịp ván); không bao giờ tăng sau khi khoá; tiền của mình không đổi |
| 5 | Chờ hết giờ | "Ngưng cược" hiện khi đồng hồ về 0 (sớm hơn Dealer 3 s); bấm cược lúc này bị từ chối, số dư không đổi |
| 6 | Xem kết quả | Ba con của Dealer; cửa ra sáng lên; "+tiền" = cược × 2/3/4 gồm vốn; số dư cập nhật; cửa thua mất cược |
| 7 | Đặt chip lớn hơn số dư; đặt một cửa quá 500M | Trang tự báo thiếu tiền / "Cược tối đa 500M/cửa"; số dư không đổi |
| 8 | Đóng trang giữa lúc cược rồi mở lại | Bàn hiện lại cược của mình trên từng cửa; kết quả và tiền đúng |
| 9 | Mở Lịch sử cược | 30 ván gần nhất, mỗi cửa một dòng: Thắng / Thua với tiền về; ván đang chơi "Chờ Kết Quả" |
| 10 | Gõ một câu trong chat (vd. "Cua đi ae") | Câu hiện lại dưới tên mình (trang không tự hiện câu của mình: server gửi lại cho cả phòng) |
| 11 | Gõ một từ dài hơn 8 chữ (vd. "ngonnnnnn") | "Bạn không thể spam chat"; câu không hiện ở ai |
| 12 | Chat khi số dư dưới 20.000 | "Số dư của bạn phải trên 20.000 để có thể chat" |
| 13 | Ngồi xem vài phút | Khách ảo nói dày như trang live (khoảng 6–18 câu mỗi phút tuỳ số khách, không quá 20 câu một phút): gọi con vừa đặt, "ăn rồi / toang" sau kết quả, câu vu vơ, biểu tượng cảm xúc; không bao giờ có từ dài hơn 8 chữ |
| 14 | Bấm Tip, chọn một món quà (vd. 10K) | Số dư giảm đúng giá món quà; chat hiện "[tên mình] đã tip [tên dealer của ván]" kèm hình món quà, cả người khác trong phòng cũng thấy (ván không có tên dealer thì "đã tip 10K") |
| 15 | Chọn món quà lớn hơn số dư | Trang tự báo không đủ tiền; số dư không đổi |
| 16 | Mở Xếp hạng → Top tip | Người tip nhiều nhất **hôm nay** (giờ Việt Nam), có mình với tổng tiền đã tip; tài khoản thử không có trong bảng; mở lại game: tên mình trong chat có "[TIP n]" phía trước |
| 16b | Mở Xếp hạng (bảng thắng, không phải Top tip) | Người thắng **hôm nay**: người thật theo tiền thắng ròng của ngày (mình có mặt nếu thắng ròng > 0), xen với khoảng 20 tên khách ảo; tối đa 10 dòng, nhiều nhất trên cùng; số của tên ảo tăng dần trong ngày (người dẫn đầu cuối ngày 200–800 triệu), tiền của mình không đổi |
| 17 | Tắt công tắc (`game-switch 323 close`) giữa ván | Ván của ta đang chạy kết thúc theo kết quả Dealer; sau đó không mở ván của ta: bàn không nhận cược |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số ván Dealer.

## Ván hoàn

- Dealer không ra kết quả kịp, hoặc ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả ván; trang hiện kết
  quả (nếu có) với "không thắng", số dư về đúng như trước khi cược.
- Người vận hành huỷ tay một ván kẹt: `live-void <id ván>` (lệnh worker của lõi) — cũng hoàn cả ván.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi:
  - ký quỹ ván đã kết = 0, ván chưa kết giữ đủ cược;
  - mỗi người được trả đúng như kết quả Dealer nói;
  - cược chỉ nhận lúc mở;
  - phế vào đúng tài khoản;
  - tiền tip chỉ đi theo tip, đúng số tiền của tip.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Log gamehost không có dòng `Error` của `Bầu Cua Live` (dòng "gates do not add up" nghĩa là tiền về từng cửa không khớp tổng ván trả —
  gửi làn xem; tiền vẫn đúng, chỉ khung 104 không kể).
