# Thử Baccarat Live như người chơi

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — chủ dự án thử Baccarat Live (gid 324, trang C5 `c5_baccaratlivestream`, bàn 77778) trên prod sau
khi lead gộp, deploy, phát hành client và mở công tắc. Cược bằng xu của ta trên kết quả Dealer, quyết toán qua lớp tiền Live của lõi; bàn ảo chỉ
hiển thị; chat của ta + khách ảo nói và tip ảo; tip thật về nhà cái. Thiết kế: `THIET-KE-BACCARAT-LIVE.md`; hợp đồng client:
`HOP-DONG-BACCARAT-LIVE.md`.

## Trước khi thử

1. Lead gộp nhánh `game/live-baccarat` và deploy (làn không tự gộp, không tự deploy). Thêm 324 vào kho tên đám đông làm tên khách ảo / người đua của
   327, 329 và các game gid lớn hơn dời một lần ở lượt deploy đó.
2. Lead phát hành bản client có **vá #48 và #49** (`VA-CLIENT.md`, nhánh client `live-baccarat/client`). Không có #48 thì trang gọi lệnh đăng nhập
   của nhà vận hành cũ và **không vào được**.
3. Feed C5 của lõi đang chạy (bàn 77778 có ván Dealer trong `game.live_round`).
4. Mở công tắc: `game-switch 324 open` (9 game Live vào ở trạng thái **đóng**).
5. Video là của lõi. Ô video đen thì báo lead; phần còn lại vẫn chạy.
6. **Hũ:** số hũ trên bàn là số của Dealer. Lúc Dealer nổ hũ, mọi trang thấy hoạt cảnh hũ. Phần hũ chỉ trả cho người của ta từ khi lõi xong
   **bước B** (tiền hũ C5) và làn thêm lại một dòng khai báo. Trước đó không ai được trả, và popup lịch sử hũ chưa có gì.

## Luật để đối chiếu

- Kết quả là **ván bài của Dealer** (lá Con, lá Cái, rút lá thứ 3 theo luật Baccarat), không do ta chia. Trả đúng tỷ lệ in trên bàn ("1:N" = về N
  lần, gồm vốn):

  | Cửa | Thắng khi | Về (gồm vốn) |
  |---|---|---|
  | Con (Player) | điểm Con cao hơn | ×2 — **Hoà thì hoàn vốn** |
  | Cái (Banker) | điểm Cái cao hơn | ×1,95 — **Hoà thì hoàn vốn** |
  | Hoà | hai bên bằng điểm | ×10 |
  | Con Đôi · Cái Đôi | hai lá đầu của bên đó cùng mặt (vd 5 ♠ + 5 ♦) | ×13 |

  Ví dụ (ván thử của làn): Cái 20K, Con Đôi 10K, Hoà 10K; Dealer ra Con 5-5 (0 điểm), Cái A-7 (8 điểm) ⇒ về 39K + 130K = 169K, Hoà mất.
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 2,5 tỷ một ván. **Được** cược cả Con và Cái cùng một ván (như trang gốc).
  Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer vài giây: "Ngưng đặt cược!" hiện đúng lúc ta khoá.
- Hũ nổ khi **bên thắng có hai lá đầu là K và 9 cùng chất** (thắng tự nhiên 9 điểm); phần hũ chia cho người cược bên thắng đó theo tiền cược.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Baccarat Live ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; số hũ của Dealer; bảng cầu có 10 ván gần nhất |
| 2 | Lúc bắt đầu đặt cược: chọn phỉnh, bấm một cửa (vd Cái 20K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng 20K |
| 3 | Đặt thêm Con Đôi, Hoà; ván sau thử "Cược lại", "x2" | Mỗi cửa cộng dồn đúng; số dư khớp |
| 4 | Xem tổng cược các cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo đặt phỉnh theo nhịp ván, phần lớn ở Con/Cái, ít ở Hoà và Đôi); tiền của mình không đổi |
| 5 | Chờ hết giờ | "Ngưng đặt cược!" khi đồng hồ về 0; bấm cược lúc này bị "Hết thời gian cược!" |
| 6 | Xem kết quả | Lá bài của Dealer; cửa thắng sáng; "+tiền" = tổng về của các cửa thắng (gồm vốn); số dư cập nhật; cầu thêm một ô |
| 7 | Chờ một ván Hoà | Con và Cái **hoàn vốn** (tiền về đúng bằng tiền đặt), Hoà ×10 |
| 8 | Đặt phỉnh lớn hơn số dư; đặt một cửa quá 500M | "Số dư không đủ để đặt cược!" / "Bạn không thể cược quá 500M một cửa!"; số dư không đổi |
| 9 | Giữa lúc cược, chuyển sang tab khác vài giây rồi quay lại | Video **chạy tiếp, không tải lại**, không màn đen; bàn hiện lại cược của mình trên từng cửa (vá #49) |
| 10 | Chuyển tab khác hơn 2 phút rồi quay lại | Video tải lại (như bản gốc); bàn đúng |
| 11 | Mở Lịch sử cược | 20 ván gần nhất đã có kết quả, mỗi cửa một dòng với tiền thắng/thua; ván bị huỷ không hiện (như bản gốc) |
| 12 | Gõ một câu trong chat (vd "Cái về đi ae") | Câu hiện dưới tên mình, cả khi phòng chưa có ai nói gì (vá #48); quá 100 ký tự thì bị từ chối |
| 13 | Chat khi số dư từ 50.000 trở xuống | "Số dư phải nhiều hơn 50.000đ để có thể chat!" |
| 14 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt, đọc cầu thật (bệt Con/Cái từ 4 tay, gãy bệt, 1-1, Hoà ra nhiều, đôi vừa ra), "bú đẹp / dcm cay" sau kết quả, câu vu vơ hợp giờ ("ai còn thức" chỉ khuya), nói với dealer xưng "em/chị" và gọi tên dealer (không bao giờ chữ "dealer"); không ai trả lời ai; tip ảo dày (1K nhiều nhất, có lúc bấm liền nhiều lần) |
| 15 | Bấm Tip, chọn một món quà (vd 10K) | Số dư giảm đúng giá món quà; chat hiện mình đã tip 10K, người khác trong phòng cũng thấy |
| 16 | Mở Xếp hạng (bảng thắng) | Người thắng **hôm nay**: người thật theo tiền thắng ròng của ngày, xen khoảng 20 tên khách ảo |
| 17 | Mở Top tip | Người tip nhiều nhất hôm nay (giờ Việt Nam), có mình; tài khoản thử không có |
| 18 | Khi Dealer nổ hũ (bên thắng K + 9 cùng chất; vài giờ một lần) | Mọi trang thấy hoạt cảnh hũ. Từ bước B của lõi: người cược bên thắng thấy phần hũ cộng vào "+tiền", popup Lịch sử hũ liệt kê lần nổ và người trúng ở bàn ta |
| 19 | Tắt công tắc (`game-switch 324 close`) giữa ván | Ván đang chạy vẫn kết theo kết quả Dealer; sau đó bàn không nhận cược |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số ván Dealer.

## Ván hoàn

- Dealer không ra kết quả kịp, ra kết quả trước giờ khoá của ta, hoặc kết quả có lá bài trái luật Baccarat ⇒ lõi huỷ và hoàn cả ván. Trang gốc
  không có thông báo riêng cho việc này: khi kết quả (nếu có) hiện, không có "+tiền", và số dư về đúng như trước khi cược.
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id ván ta> --by <tên> --note <lý do>` (lệnh worker của lõi) — cũng hoàn cả ván.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0; ván chưa kết giữ đủ cược; mỗi người được trả đúng như kết quả Dealer
  nói; cược chỉ nhận lúc mở; tiền tip chỉ đi theo tip; lần nổ hũ đứng trên lời nổ của Dealer).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Khách ảo không bao giờ có dòng `game.live_bet`, `game.live_chat`, `game.live_tip` hay bút toán nào.
- Log gamehost không có dòng `Error` của `Baccarat Live` ("gates do not add up" nghĩa là tiền về từng cửa không khớp tổng ván trả — gửi làn xem;
  tiền vẫn đúng, chỉ khung 104 không kể chi tiết).
