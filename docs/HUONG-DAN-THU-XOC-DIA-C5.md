# Thử Xóc Đĩa Techplay (321) và Xóc Đĩa Jackpot (329) như người chơi

Viết cho: chủ dự án. Làn `game/live-c5xocdia`: hai bản Xóc Đĩa trên trang C5 — **Xóc Đĩa Techplay** (gid 321, bundle `c5-xocdialivestream`,
bàn 77786) và **Xóc Đĩa Jackpot** (gid 329, bundle `c5-xocdiajackpot`, bàn 77785). Cược bằng xu của ta trên kết quả Dealer (số mặt đỏ),
quyết toán qua lớp tiền Live của lõi; chat của ta + bot chat ảo; tip bằng tiền thật về nhà cái; bàn ảo chỉ hiển thị. Thiết kế:
`THIET-KE-XOC-DIA-C5.md`; hợp đồng client: `HOP-DONG-XOC-DIA-C5.md`.

## Trước khi thử

1. Lead gộp nhánh `game/live-c5xocdia` và deploy (làn này không tự gộp, không tự deploy).
2. Lead phát hành bản client có **vá #43** (321) và **vá #44** (329) (`VA-CLIENT.md`, nhánh client `live-c5xocdia/client`). Không có vá thì
   trang gọi lệnh đăng nhập của nhà vận hành cũ và **không vào được**.
3. Feed C5 của lõi đang chạy (bàn 77786 và 77785 có ván Dealer trong `game.live_round`; 329 có thêm hai số hũ của ván).
4. Mở công tắc: `game-switch 321 open`, `game-switch 329 open` (migration của lõi mang 9 game Live vào ở trạng thái **đóng**).
5. Video: vé video của lõi đã có trên prod. Ô video đen thì báo lead; phần còn lại vẫn chạy.
6. **329 — tiền hũ:** phần B của lõi (chia hũ thật) chưa xong. Tới khi xong: số hũ và cuộn slot là của Dealer, hoạt cảnh nổ (nếu Dealer nổ)
   vẫn hiện, nhưng **chưa ai ở bàn ta nhận phần hũ**. Muốn mở 329 trước phần B hay chờ — chủ dự án chọn.

## Luật để đối chiếu

- Kết quả là **số mặt đỏ của Dealer** (0–4), không do ta xóc.
- Cửa thắng theo số mặt đỏ: **Chẵn** 0 / 2 / 4 đỏ · **Lẻ** 1 / 3 đỏ · **4 Đỏ** 4 đỏ · **4 Trắng** 0 đỏ · **3 Đỏ** 3 đỏ · **3 Trắng** 1 đỏ ·
  **Sấp Đôi** 2 đỏ.
- Tiền về (gồm vốn) — đúng số in trên ô cược:

  | Cửa | 321 Techplay | 329 Jackpot |
  |---|---|---|
  | Chẵn, Lẻ | 1,96 | 1,95 |
  | Sấp Đôi | 2,55 | 2,6 |
  | 3 Đỏ, 3 Trắng | 3,7 | 3,9 |
  | 4 Đỏ, 4 Trắng | 14,5 | 15,5 |

  Ví dụ 321: Lẻ 10K + 3 Đỏ 20K, Dealer ra 3 đỏ ⇒ nhận về 19.600 + 74.000 = 93.600. Cùng ván ở 329 ⇒ 19.500 + 78.000 = 97.500.
- Không có "Siêu thắng lớn" (chủ chốt XC2 = A): không bao giờ có huy hiệu hệ số trên ô cược.
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 3.500.000.000 một ván. Phế 0. **Được** cược cả Chẵn và Lẻ cùng ván.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer 3 giây: chữ "Ngưng cược" hiện đúng lúc ta khoá.

## Thử (làm cho cả 321 và 329)

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng game ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; bảng cầu có các ván trước |
| 2 | Lúc "Xin mời đặt cược": chọn chip, bấm một cửa (vd. Lẻ 10K) | Số trên cửa = tổng mình đặt cửa đó; số dư giảm đúng 10K |
| 3 | Đặt thêm vài cửa, vài lần (cả Chẵn lẫn Lẻ); thử "Cược lại", "x2" ở ván sau | Mỗi cửa cộng dồn đúng; số dư khớp |
| 4 | Xem tổng cược mỗi cửa và số người khi mình chưa cược | Đã có tiền và người (khách ảo đặt phỉnh theo nhịp ván, lúc đông nhất khoảng 60 người); không bao giờ tăng sau khi khoá; tiền của mình không đổi |
| 5 | Chờ hết giờ | "Ngưng cược" hiện khi đồng hồ về 0 (sớm hơn Dealer 3 s); bấm cược lúc này bị từ chối, số dư không đổi |
| 6 | Xem kết quả | Số mặt đỏ của Dealer; các cửa thắng sáng lên; "+tiền" = cược × tỷ lệ ở bảng trên; số dư cập nhật; cửa thua mất cược |
| 7 | Đặt chip lớn hơn số dư; đặt một cửa quá 500M | Trang tự báo thiếu tiền / "Cược tối đa 500M/cửa"; số dư không đổi |
| 8 | Đóng trang giữa lúc cược rồi mở lại | Bàn hiện lại cược của mình trên từng cửa; kết quả và tiền đúng |
| 9 | Chuyển sang tab khác vài giây rồi quay lại | **Không** tải lại cả game, không màn đen; video vẫn chạy; bàn về trạng thái hiện tại sau 1–2 s |
| 10 | Chuyển tab khác hơn 2 phút rồi quay lại | Video tải lại (vài giây), bàn chạy tiếp; không màn đen trừ khi mạng chậm |
| 11 | Mở Lịch sử cược | 30 ván gần nhất, mỗi cửa một dòng: Thắng / Thua với tiền về; ván đang chơi "Chờ Kết Quả" |
| 12 | Gõ một câu trong chat (vd. "Lẻ đi ae") | Câu hiện lại dưới tên mình, **mới nhất ở dưới cùng, mỗi câu một lần** |
| 13 | Gõ một từ dài hơn 8 chữ (vd. "ngonnnnnn") | "Bạn không thể spam chat"; câu không hiện ở ai |
| 14 | Chat khi số dư dưới 20.000 | "Số dư của bạn phải trên 20.000 để có thể chat" |
| 15 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt, "ăn rồi / toang" sau kết quả, đọc cầu (bệt, 1-1), câu theo giờ trong ngày, nói với dealer bằng em/chị (gọi tên khi dealer có tên riêng), **không bao giờ chữ "dealer"**, không trả lời nhau; tip ảo vài lần mỗi phút, đôi khi một tràng cùng món quà nhỏ; không bao giờ có từ dài hơn 8 chữ |
| 16 | Bấm Tip, chọn một món quà (vd. 10K) | Số dư giảm đúng giá món quà; chat hiện "[tên mình] đã tip 10K" kèm hình món quà, cả người khác trong phòng cũng thấy |
| 17 | Chọn món quà lớn hơn số dư | Trang tự báo không đủ tiền; số dư không đổi |
| 18 | Mở Xếp hạng → Top tip | Người tip nhiều nhất **hôm nay** (giờ Việt Nam), có mình với tổng tiền đã tip; tip ảo của khách không vào bảng này |
| 19 | Mở Xếp hạng (bảng thắng) | Người thắng **hôm nay**: người thật theo tiền thắng ròng của ngày (mình có mặt nếu thắng ròng > 0), xen với khoảng 20 tên khách ảo; tối đa 10 dòng; số của tên ảo tăng dần trong ngày (người dẫn đầu cuối ngày 200–800 triệu) |
| 20 | Tắt công tắc (`game-switch 321 close` / `329 close`) giữa ván | Ván của ta đang chạy kết thúc theo kết quả Dealer; sau đó bàn không nhận cược |

### Thêm cho 329 (Jackpot)

| # | Làm gì | Phải thấy |
|---|---|---|
| J1 | Nhìn khung hũ ở đầu bàn | Hai số hũ GRAND và MINOR của Dealer, cập nhật mỗi ván |
| J2 | Lúc đang cược | Cuộn slot quay, không dừng |
| J3 | Lúc có kết quả | Cuộn dừng ở slot của ván (ba hình + cửa thưởng); ba hình giống nhau mà Dealer không nổ ⇒ chỉ sáng, không hoạt cảnh nổ |
| J4 | Mở Lịch sử hũ | Các lần Dealer nổ hũ (mới nhất trên cùng, 5 một trang); bấm một lần nổ ⇒ người trúng ở bàn ta (rỗng tới khi phần B của lõi chia hũ) |

Thấy sai ở bước nào: gửi **game (321 / 329)**, **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó trong DB theo số ván Dealer.

## Ván hoàn

- Dealer không ra kết quả kịp, hoặc ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được ⇒ lõi huỷ và hoàn cả ván; trang hiện kết
  quả (nếu có) với "không thắng", số dư về đúng như trước khi cược.
- 329: kết quả có mà slot của ván không đọc được ⇒ trang đứng ở "Ngưng cược" thay vì hiện kết quả (tránh trang lỗi khi dừng cuộn); tiền vẫn
  quyết toán theo số mặt đỏ.
- Người vận hành huỷ tay một ván kẹt: `live-void <id ván>` (lệnh worker của lõi) — cũng hoàn cả ván.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi:
  - ký quỹ ván đã kết = 0, ván chưa kết giữ đủ cược;
  - mỗi người được trả đúng như kết quả Dealer nói (luật 321 / 329 của làn);
  - cược chỉ nhận lúc mở; phế vào đúng tài khoản (phế 0);
  - tiền tip chỉ đi theo tip, đúng số tiền của tip.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Log gamehost không có dòng `Error` của `Xóc Đĩa Techplay` / `Xóc Đĩa Jackpot` (dòng "does not add up" nghĩa là tiền về từng cửa không
  khớp tổng ván trả — gửi làn xem; tiền vẫn đúng, chỉ khung 104 không kể).
- Bàn ảo, bot chat, tip ảo, top ảo: 0 dòng `game.live_*` của khách, 0 bút toán sổ cái (chỉ hiển thị).

## Chạy lại bằng máy (agent)

`e2e/xocdiac5-local.mjs` dựng DB thử + ba host + client thật trên máy này, ván Dealer giả bằng `live-fake-round`:
- `E2E_GAME=321` hoặc `329`; luồng chơi mặc định (`xocdiac5-flow.mjs`), luồng chuyển tab: `E2E_FLOW=xocdiac5-tab.mjs`; `E2E_VIRTUAL=1` bật
  bàn ảo và bot chat.
- Biến môi trường bắt buộc và đường dẫn: đầu tệp `xocdiac5-local.mjs`. Không bí mật nào trong repo; mật khẩu DB thử chỉ qua biến môi trường.
