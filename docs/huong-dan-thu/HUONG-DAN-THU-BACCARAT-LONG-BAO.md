# Thử Baccarat Long Bảo như người chơi

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — chủ dự án thử Baccarat Long Bảo (gid 328, trang C5 `c5_baccaratlongbao`, bàn 77779) trên prod sau khi
lead gộp, deploy, phát hành client và mở công tắc. Cược bằng xu của ta trên kết quả Dealer, quyết toán qua lớp tiền Live của lõi; bàn ảo chỉ hiển
thị; chat của ta + khách ảo nói và tip ảo; tip thật về nhà cái. Thiết kế: `THIET-KE-BACCARAT-LONG-BAO.md`; hợp đồng client:
`HOP-DONG-BACCARAT-LONG-BAO.md`.

## Trước khi thử

1. Lead gộp nhánh `game/live-c5longbao` và deploy (làn không tự gộp, không tự deploy). Migration V453 thêm 328 vào cài đặt bot (bản mới, có hiệu lực
   90 s sau khi áp); thêm 328 vào kho tên đám đông làm tên của 329 và các game gid lớn hơn dời một lần (dần trong 20 phút).
2. Lead phát hành bản client có **vá #52** (`VA-CLIENT.md`, nhánh client `live-c5longbao/client`, đang ở trạng thái CHỜ GÓI). Không có #52 thì
   trang gọi lệnh đăng nhập của nhà vận hành cũ và **không vào được**, video không phát.
3. Feed C5 của lõi đang chạy và đã có bản ghi bàn 77779 (`C5GameOptions` 328): bàn có ván Dealer trong `game.live_round`.
4. Mở công tắc: `game-switch 328 open` (328 vào ở trạng thái **đóng**).
5. Video là của lõi (vé ràng tên miền operator). Ô video đen thì báo lead; phần còn lại vẫn chạy.

## Luật để đối chiếu

- Kết quả là **ván bài của Dealer** (lá Con, lá Cái, rút lá thứ 3 theo luật Baccarat), không do ta chia. Trả đúng ảnh "Hướng dẫn" trong game
  ("1 ăn N" = về N lần, gồm vốn):

  | Cửa | Thắng khi | Về (gồm vốn) |
  |---|---|---|
  | Con / Cái | bên đó cao điểm hơn | ×2 / ×1,95 — **Hoà thì hoàn vốn** |
  | Hoà | hai bên bằng điểm | ×9 |
  | Con Đôi · Cái Đôi | hai lá đầu bên đó cùng mặt (vd 5 ♠ + 5 ♦) | ×12 |
  | Đôi Bất Kỳ | bên nào có đôi cũng được | ×6 |
  | Đôi Hoàn Hảo | hai lá đầu cùng mặt **và cùng chất** — một bên / cả hai bên | ×25 / ×200 |
  | Con / Cái Long Bảo | bên đó thắng tự nhiên (8–9 trên hai lá) | ×2 |
  | | bên đó thắng không tự nhiên, cách 4 / 5 / 6 / 7 / 8 / 9 điểm | ×2 / ×3 / ×5 / ×7 / ×11 / ×31 (cách 1–3: thua) |
  | | Hoà tự nhiên | hoàn vốn (Hoà thường: thua) |

  Ví dụ (ván thử của làn): Cái 20K, Cái Long Bảo 10K, Đôi Hoàn Hảo 10K, Hoà 10K; Dealer ra Con 10-K-10 (0 điểm), Cái 3♥-3♥ (6 điểm) ⇒ về 39K + 50K +
  250K = 339K, Hoà mất.
- **"Siêu thắng lớn" không có ở bàn ta** (chủ dự án chốt Q2): không hiện hệ số "X…" trên ô, không trả thêm. Đoạn chữ trong ảnh Hướng dẫn là ảnh
  tĩnh của trang gốc.
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 4,5 tỷ một ván. **Được** cược cả Con và Cái cùng một ván. Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer vài giây: "Ngưng Đặt Cược!" hiện đúng lúc ta khoá.
- Không có hũ.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Baccarat Long Bảo ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; bảng cầu có tới 50 ván gần nhất; nhãn tỷ lệ Hoà "1:9", đôi "1:12" |
| 2 | Lúc bắt đầu đặt cược: chọn phỉnh, bấm một cửa (vd Cái 20K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng 20K |
| 3 | Đặt thêm Cái Long Bảo, Đôi Hoàn Hảo, Hoà; ván sau thử "Đặt lại", "X2" | Mỗi cửa cộng dồn đúng; số dư khớp |
| 4 | Xem tổng cược các cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo: phần lớn Cái/Con và Long Bảo cùng bên, ít ở Hoà và các cửa đôi); tiền của mình không đổi |
| 5 | Chờ hết giờ | "Ngưng Đặt Cược!" khi đồng hồ về 0; bấm cược lúc này bị "Hết thời gian cược!" |
| 6 | Xem kết quả | Điểm hai bên trên video; cửa thắng sáng (Long Bảo sáng khi bên đó thắng đủ cách hoặc thắng tự nhiên); "+tiền" = tổng về của các cửa (gồm vốn); số dư cập nhật; cầu thêm một ô |
| 7 | Chờ một ván Hoà | Con và Cái **hoàn vốn**, Hoà ×9, Long Bảo thua — trừ **Hoà tự nhiên** (hai bên cùng 8 hoặc cùng 9 trên hai lá, ~1,8 % số ván): Long Bảo hai bên cũng **hoàn vốn**, ô Long Bảo không sáng. **Lỗi hiển thị gốc (chủ duyệt giữ, Q9):** trong ván Hoà, mọi ô có cược của mình (kể cả ô đôi thua) hiện "+<tiền cược>"; tiền thật vẫn đúng luật — đối chiếu "+tiền" tổng và số dư |
| 8 | Đặt phỉnh lớn hơn số dư; đặt một cửa quá 500M | "Số dư không đủ để đặt cược!" / "Bạn không thể cược quá 500M một cửa!"; số dư không đổi |
| 9 | Giữa lúc cược, chuyển sang tab khác vài giây rồi quay lại | Video **chạy tiếp, không tải lại**, có tiếng lại (nếu trình duyệt cho); bàn hiện lại cược của mình trên từng cửa (vá #52) |
| 10 | Chuyển tab khác hơn 2 phút rồi quay lại | Video tải lại (như bản gốc); bàn đúng |
| 11 | Mở Lịch sử cược | 20 ván gần nhất đã có kết quả, mỗi cửa một dòng với tiền thắng/thua và "X<bội số>"; ván bị huỷ không hiện (như bản gốc) |
| 12 | Gõ một câu trong chat (vd "Long Bảo Cái về") | Câu hiện dưới tên mình, cả khi phòng chưa có ai nói gì (vá #52); từ 50 ký tự trở lên thì trang báo "Bạn không thể spam chat!" (như bản gốc) |
| 13 | Chat khi số dư từ 50.000 trở xuống | "Số dư phải nhiều hơn 50.000đ để có thể chat!" |
| 14 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt (cả Long Bảo, đôi hoàn hảo), đọc cầu thật (bệt Con/Cái từ 4 tay, gãy bệt, 1-1, Hoà dày, đôi vừa ra), slang sau kết quả, câu vu vơ hợp giờ, nói với dealer xưng "em/chị" + tên dealer (không bao giờ chữ "dealer"); không ai trả lời ai; tip ảo dày (1K nhiều nhất, có lúc bấm liền nhiều lần); mọi câu ngắn dưới 50 ký tự |
| 15 | Bấm Tip, chọn một món quà (vd 10K) | Số dư giảm đúng giá món quà; chat hiện mình đã tip **tên dealer**, người khác trong phòng cũng thấy |
| 16 | Mở Xếp hạng (bảng thắng) | Người thắng **hôm nay**: người thật theo tiền thắng ròng của ngày, xen khoảng 20 tên khách ảo |
| 17 | Mở Top tip | Người tip nhiều nhất hôm nay (giờ Việt Nam), có mình; tài khoản thử không có |
| 18 | Quay lại tab sau khi để máy ngủ / rớt mạng | Chat không hiện trùng dòng (lịch sử thay khung, vá #52); bàn đúng |
| 19 | Tắt công tắc (`game-switch 328 close`) giữa ván | Ván đang chạy vẫn kết theo kết quả Dealer; sau đó bàn không nhận cược |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số ván Dealer.

## Ván hoàn

- Dealer không ra kết quả kịp, ra kết quả trước giờ khoá của ta, hoặc kết quả **sai** (lá trái luật rút, bên thắng hay cửa phụ không khớp lá, dạng lạ)
  ⇒ lõi huỷ và hoàn **100 %** cả ván. Trên trang: không có "+tiền", số dư về đúng như trước khi cược, ván kế mở trên bàn sạch.
- **Đôi Hoàn Hảo cả hai bên** (~0,03 % số ván): có mẫu chuỗi thật từ 2026-12-14 (`perfect_pair:2_pairs:200`) ⇒ trả đúng luật, Đôi Hoàn Hảo
  ×200 (gồm vốn); trước đó hoàn cả ván (chủ duyệt Q3). Hoà tự nhiên đã có mẫu (2026-11-18) và được trả đúng luật (bước 7).
- **Loại sự cố được ghi rõ** (chủ dự án Q3): mỗi ván hoàn vì kết quả không đọc được có `void_reason = 3` và chuỗi kết quả giữ mãi; hàm
  `BaccaratLongBaoRules.Diagnose` cho biết loại — Dạng hỏng · Bài không thể chia · Dạng chưa biết · Bên thắng sai · Cửa phụ sai · Thứ tự lạ — kèm chi
  tiết; log gamehost (host lái ván) có một dòng cảnh báo của lõi "Live game 328: round <id ván ta>'s result does not read: <mã> (<chi tiết>)" sau khi
  ván đóng băng để hoàn (live-core-12). Trang admin quản lý game Live sau này đọc đúng hàm đó.
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id ván ta> --by <tên> --note <lý do>` (lệnh worker của lõi) — cũng hoàn cả ván.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0; ván chưa kết giữ đủ cược; mỗi người được trả đúng như kết quả Dealer
  nói; cược chỉ nhận lúc mở; tiền tip chỉ đi theo tip).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Khách ảo không bao giờ có dòng `game.live_bet`, `game.live_chat`, `game.live_tip` hay bút toán nào.
- Log gamehost không có dòng `Error` của `Baccarat Long Bảo` ("gates do not add up" nghĩa là tiền về từng cửa không khớp tổng ván trả — gửi làn xem;
  tiền vẫn đúng, chỉ khung 104 không kể chi tiết).
