# Thử Sicbo Live như người chơi

Ngày: 2026-11-17 · Trạng thái: 🟢 HIỆN HÀNH — chủ dự án thử Sicbo Live (gid 322, trang C5 `c5-sicbo-livestream`) trên prod sau khi lead gộp, deploy,
phát hành client và mở công tắc. Cược bằng xu của ta trên kết quả Dealer, quyết toán qua lớp tiền Live của lõi; bàn ảo chỉ hiển thị; chat của ta +
khách ảo nói và tip ảo; tip thật về nhà cái. Thiết kế: `THIET-KE-SICBO-LIVE.md`; hợp đồng client: `HOP-DONG-SICBO-LIVE.md`.

## Trước khi thử

1. Lead gộp nhánh `game/live-sicbo` và deploy (làn không tự gộp, không tự deploy). Thêm 322 vào kho tên đám đông làm tên khách ảo / người đua của
   323 và các game gid lớn hơn dời một lần ở lượt deploy đó.
2. Lead phát hành bản client có **vá #46 và #47** (`VA-CLIENT.md`, nhánh client `live-sicbo/client`). Không có #46 thì trang gọi lệnh đăng nhập của
   nhà vận hành cũ và **không vào được**.
3. Feed C5 của lõi đang chạy (bàn 77783 có ván Dealer trong `game.live_round`).
4. Mở công tắc: `game-switch 322 open` (9 game Live vào ở trạng thái **đóng**).
5. Video là của lõi (vé video đã chạy prod từ đợt Live #1). Ô video đen thì báo lead; phần còn lại vẫn chạy.

## Luật để đối chiếu

- Kết quả là **ba xúc xắc của Dealer**, không do ta lắc. Trả đúng bảng "Trả thưởng" trong ảnh luật của trang ("1:N" = về N lần, gồm vốn):

  | Cửa | Thắng khi | Về (gồm vốn) |
  |---|---|---|
  | Tài / Xỉu | tổng 11–17 / 4–10 — **ra bão thì thua** | ×2 |
  | Chẵn / Lẻ | tổng chẵn / lẻ — **ra bão thì thua** | ×2 |
  | Đôi N | ít nhất hai viên ra N — **ra bão N vẫn thắng** | ×9 |
  | Bão bất kỳ · Bão N | ba viên trùng · ba viên đều N | ×30 · ×150 |
  | Cặp a-b | có cả a và b | ×6 |
  | Mặt N | N ra 1 / 2 / 3 viên | ×2 / ×3 / ×4 |
  | Tổng | đúng tổng — **ra bão vẫn thắng** (vd 4-4-4 thắng Tổng 12) | 4,17: ×51 · 5,16: ×25 · 6,15: ×16 · 7,14: ×11 · 8,13: ×8 · 9–12: ×7 |

  Ví dụ (ván thử của làn): Tài 10K, Đôi 4 20K, Tổng 12 10K, Mặt 4 10K, Dealer ra 4-4-4 ⇒ về 180K + 70K + 40K = 290K, Tài mất.
- Không có "Siêu thắng lớn": ảnh luật vẫn nhắc tới nó, nhưng bàn ta không bao giờ hiện hay trả hệ số (Q1 = A).
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 26 tỷ một ván. **Không cược được Tài và Xỉu, hay Chẵn và Lẻ, cùng một ván.**
  Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer 3 giây: "Ngưng Đặt Cược!" hiện đúng lúc ta khoá.

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Sicbo Live ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; cầu nhỏ và bảng lịch sử phiên có các ván trước |
| 2 | Lúc "Bắt Đầu Đặt Cược!": chọn phỉnh, bấm một cửa (vd Tài 10K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng 10K |
| 3 | Đặt thêm vài cửa (Đôi, Tổng, Mặt…); ván sau thử "Cược lại", "x2" | Mỗi cửa cộng dồn đúng; số dư khớp |
| 4 | Đã đặt Tài, bấm Xỉu (hoặc Chẵn rồi Lẻ) | "Không thể cược hai cửa đối nhau trong một ván!"; số dư không đổi |
| 5 | Xem tổng cược các cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo đặt phỉnh theo nhịp ván, nhiều nhất ở Tài/Xỉu và Tổng); tiền của mình không đổi |
| 6 | Chờ hết giờ | "Ngưng Đặt Cược!" khi đồng hồ về 0 (sớm hơn Dealer 3 s); bấm cược lúc này bị "Hết thời gian cược!" |
| 7 | Xem kết quả | Ba xúc xắc của Dealer; cửa thắng sáng, cửa thua tối; "+tiền" = tổng về của các cửa thắng (gồm vốn); số dư cập nhật; ván sau bàn được xoá sạch |
| 8 | Chờ một ván ra bão (hiếm, ~1/36) | Tài/Xỉu/Chẵn/Lẻ tối (thua); Bão, Bão đúng mặt, Đôi và Mặt của mặt đó, Tổng đúng tổng sáng |
| 9 | Đặt phỉnh lớn hơn số dư; đặt một cửa quá 500M | Trang tự báo "Số dư không đủ để đặt cược!" / "Bạn không thể cược quá 500M một cửa!"; số dư không đổi |
| 10 | Giữa lúc cược, chuyển sang tab khác vài giây rồi quay lại | Video **chạy tiếp, không tải lại**, không màn đen; bàn hiện lại cược của mình trên từng cửa (vá #47); khung chat không có dòng nào hiện hai lần — câu và tip đã có trước khi chuyển tab vẫn chỉ một lần (vá #46) |
| 11 | Chuyển tab khác hơn 2 phút rồi quay lại | Video tải lại (như bản gốc); bàn đúng |
| 12 | Mở Lịch sử cược | 20 ván gần nhất đã có kết quả, mỗi cửa một dòng với tiền thắng/thua; ván bị huỷ không hiện (như bản gốc) |
| 13 | Gõ một câu trong chat (vd "Tài đi ae") | Câu hiện dưới tên mình, cả khi phòng chưa có ai nói gì (vá #46) |
| 14 | Chat khi số dư từ 50.000 trở xuống | "Số dư phải nhiều hơn 50.000đ để có thể chat!" |
| 15 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt, đọc cầu thật (bệt Tài/Xỉu, gãy cầu, 1-1, bão vừa ra), "ăn rồi / toang / dcm cay" sau kết quả, câu vu vơ hợp giờ ("ai còn thức" chỉ khuya), nói với dealer xưng "em/chị" và gọi tên dealer (không bao giờ chữ "dealer"); không ai trả lời ai; tip ảo dày (1K nhiều nhất, có lúc bấm liền nhiều lần) |
| 16 | Bấm Tip, chọn một món quà (vd 10K) | Số dư giảm đúng giá món quà; chat hiện "[tên mình] đã tip [tên dealer của ván]" kèm hình món quà (từ Live polish #1, 17/11), người khác trong phòng cũng thấy |
| 17 | Mở Xếp hạng (bảng thắng) | Người thắng **hôm nay**: người thật theo tiền thắng ròng của ngày, xen khoảng 20 tên khách ảo; 10 dòng (vá #46 mới mở được bảng này) |
| 18 | Mở Top tip | Người tip nhiều nhất hôm nay (giờ Việt Nam), có mình; tài khoản thử không có |
| 19 | Tắt công tắc (`game-switch 322 close`) giữa ván | Ván đang chạy vẫn kết theo kết quả Dealer; sau đó bàn không nhận cược |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số ván Dealer.

## Ván hoàn

- Dealer không ra kết quả kịp (10 phút), ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả ván. Người có cược thấy
  "Ván #N đã bị huỷ, tiền cược đã được hoàn" và số dư về đúng như trước khi cược (Q9); kết quả (nếu có) hiện mà không "+tiền".
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id ván ta> --by <tên> --note <lý do>` (lệnh worker của lõi) — cũng hoàn cả ván.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0; ván chưa kết giữ đủ cược; mỗi người được trả đúng như kết quả Dealer
  nói; cược chỉ nhận lúc mở; tiền tip chỉ đi theo tip).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Khách ảo không bao giờ có dòng `game.live_bet`, `game.live_chat`, `game.live_tip` hay bút toán nào.
- Log gamehost không có dòng `Error` của `Sicbo Live` ("gates do not add up" nghĩa là tiền về từng cửa không khớp tổng ván trả — gửi làn xem; tiền vẫn
  đúng, chỉ khung 104 không kể chi tiết).
