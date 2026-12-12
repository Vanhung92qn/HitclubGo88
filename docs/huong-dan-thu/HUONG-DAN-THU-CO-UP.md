# Thử Cờ Úp như người chơi

Viết cho: chủ dự án. Làn `game/coup`, Cờ Úp (gid 402, cc30 `"7993"`) đủ lõi A–B của `THIET-KE-CO-UP.md` §14: luật cờ tướng úp, bàn và sảnh,
ký quỹ + quyết toán, đồng hồ, cầu hoà / xin thua, chơi lại, bàn riêng, lịch sử + xem lại, đối soát, nén P7b, bot ba mức (C), và trang admin
"Chỉnh cầu → Cờ Úp" (D: cần gạt thế xếp, Siêu cao thủ, nhả, huỷ – hoàn — mục **Trang admin** dưới).
Bước B5 đã chạy client thật hai người trên Chrome cục bộ (`e2e/coup-flow.mjs`): các dòng đánh ✅ dưới đây agent đã thấy chạy đúng; chủ dự án
thử lại trên production.

## Trước khi thử

1. Lead gộp nhánh `game/coup` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 402 open` (migration V330 mang game vào ở trạng thái **đóng**).
3. Không cần vá client: bundle `cc30-co-up-7993` đã có trong bản client đang phát hành, biểu tượng Cờ Úp đã có ở sảnh.
4. Cần **hai tài khoản** (hai trình duyệt, hoặc một cửa sổ ẩn danh) — hoặc bật bot (mục **Bot** dưới) để chơi với máy.
5. 🔴 Cho lead: khi 402 đã mở mà không ai chơi, **probe triển khai báo BAD cho 402** (game có lease thì phải có ván mới trong 30 s; Cờ Úp chỉ
   có ván khi hai người ngồi). Cần quyết ở tầng chung trước lần deploy sau khi mở (xem `NHAT-KY.md`, mục B4).

## Luật để đối chiếu

- Quân úp (mặt trơn) đi theo **quân gốc của ô** nó đứng lúc đầu; đi xong thì lật ra quân thật (xếp ngẫu nhiên lúc mở ván). Sĩ úp chỉ đi trong
  cung; Sĩ, Tượng đã lật đi khắp bàn. Chiếu bí hay ép bí (hết nước) đều thua. Chiếu nháy lần 3, dọa bắt quá 6 lượt ⇒ nước bị từ chối.
  60 nước không ăn quân ⇒ hoà. Cầu hoà: mỗi người một lần, khi đã mất ít nhất 5 quân.
- Tiền: mỗi người bị giữ **10 lần tiền bàn** lúc mở ván. Thắng ăn tiền bàn + tiền ăn quân (≤ 4 lần) + tiền chiếu (≤ 5 lần), tối đa 10 lần;
  xin thua / hết giờ / bỏ đấu ⇒ mất đủ 10 lần; hoà ⇒ chỉ tiền ăn quân. Phế 2 % phần được. Luật bảo vệ người thắng như ảnh luật.
- Đồng hồ: bàn 5 phút (30 s một nước, quá 30 s thì quỹ giờ chạy ×2) hoặc 10 phút (60 s, ×3).

## Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Hai tài khoản bấm biểu tượng Cờ Úp ở sảnh | ✅ Vào game; sảnh 20 nhóm (10 mức × 5' / 10'), mỗi nhóm số người đang chơi |
| 2 | Cả hai bấm cùng một nhóm (vd. 1K · 5') | ✅ Ngồi cùng bàn; pha xác nhận tự qua (client tự gửi); bàn đếm 3 s rồi vào ván; người Đỏ đi trước; ví mỗi người bớt 10 lần tiền bàn |
| 3 | Đỏ bấm một quân úp, chấm gợi ý hiện; bấm chấm | ✅ Quân đi và **lật ra quân thật** ở cả hai màn; bàn khoá với Đỏ, mở với Đen |
| 4 | Nhìn bàn của mình suốt ván | ✅ Mọi quân chưa đi vẫn là mặt trơn (agent quét mọi bàn hai trình duyệt nhận được) |
| 5 | Ăn một quân úp của đối thủ | Người ăn thấy loại thật của quân bị ăn ở khay; **người bị ăn thấy mặt trơn** tới hết ván |
| 6 | Chiếu tướng | Chữ "Chiếu"; tiền chiếu cộng ở màn kết quả |
| 7 | Bấm "Xin thua" rồi xác nhận | ✅ Ván kết thúc "Xin thua"; người thắng +10 lần tiền bàn trừ phế 2 %, người thua −10 lần (ví khớp từng xu) |
| 8 | Màn kết quả | Tiền bàn, tiền ăn quân, tiền chiếu, phế; chi tiết quân ăn của mỗi bên; thế chiếu (PT, XPM…) khi thắng bằng chiếu bí |
| 9 | Hai bên bấm "Đồng ý" tái đấu | Ván mới, **người thua đi trước**; một người từ chối ⇒ người kia về sảnh |
| 10 | Để hết giờ một nước (không đi) | Quỹ giờ chạy nhanh ×2 sau 30 s; hết quỹ ⇒ thua "Hết giờ" mất 10 lần |
| 11 | Khi đã mất ≥ 5 quân, "Cầu hoà"; bên kia đồng ý / từ chối | Đồng ý ⇒ hoà, chỉ tiền ăn quân đổi chủ; từ chối ⇒ chơi tiếp, không cầu được lần nữa |
| 12 | Đi một nước chiếu lặp lại lần 3 | Toast "NƯỚC ĐI KHÔNG HỢP LỆ!", quân về chỗ cũ |
| 13 | "Tạo bàn" (bàn riêng) ⇒ đưa mã 4 số cho tài khoản kia nhập | Vào đúng bàn; chủ bàn bấm sẵn sàng / bắt đầu như client hiện |
| 14 | Tắt Wi-Fi 5–10 s giữa ván rồi bật lại | Client tự nối lại, bàn đúng thế cờ, đồng hồ đúng; không mất lượt |
| 15 | Menu → Lịch sử: mở một ván, bấm "Xem lại" | Danh sách 5 dòng một trang; chi tiết đúng tiền; xem lại chạy đủ nước, **quân chưa từng đi không bao giờ hiện loại** |
| 16 | Về sảnh, hồ sơ → lịch sử chơi | Dịch vụ "Cờ Úp", dòng `#CU…` với tiền và lý do (Chiếu bí, Xin thua…) |
| 17 | Tắt công tắc (`game-switch 402 close`) giữa ván | Ván đang chơi chơi nốt và quyết toán; không mở ván mới |

## Bot

Bot tắt sẵn (V332). Lead hoặc agent bật bằng SQL với vai trò chủ DB: `UPDATE game.coup_bot_settings SET enabled = true WHERE game_id = 402;`
(cột `skill` 1 Mới tập · 2 Mốc (mặc định) · 3 Cao thủ · 4 Siêu cao thủ — nhìn được quân úp thật, chỉ khi đăng ký đóng; `give_percent` 0–100 —
phần ván bot chơi để thua người; `join_min_ms`/`join_max_ms`, `rounds_min`/`rounds_max`, `rematch_percent`, `stake_max`).
Bot là tài khoản kho bot (ví thật, cần ít nhất 20 lần tiền bàn); chỉnh trên trang admin (mục dưới) thay cho SQL.

| # | Làm gì | Phải thấy |
|---|---|---|
| 18 | Một tài khoản ngồi **một mình** ở một nhóm thường | ✅ Sau 3–10 s một bot vào bàn; pha xác nhận; ván mở; ví bot bớt 10 lần tiền bàn |
| 19 | Chơi với bot | ✅ Bot đi sau 1–6 s mỗi nước (Cao thủ lâu hơn), không bao giờ quá hạn nước; nước của bot hiện như của người |
| 20 | Cầu hoà (khi đã mất ≥ 5 quân) | Bot chỉ đồng ý khi nó đang kém rõ (≥ 3 điểm quân), sau 2–6 s |
| 21 | Hết ván | ✅ Bot tái đấu khoảng 70 % trong 1–5 ván rồi từ chối và về sảnh; người thua/thắng được trả đúng như với người |
| 22 | Tạo bàn riêng và ngồi chờ | Bot **không** vào bàn riêng |
| 23 | Tắt bot (`enabled = false`) giữa ván | Bot đánh hết ván đang chơi, từ chối ván sau; không bot mới nào vào |
| 24 | `skill = 4` (Siêu cao thủ) | Bot nhắm đúng quân úp thật là Xe/Pháo để ăn; màn của người vẫn chỉ thấy mặt trơn (quét khung ✅ ở bài cổng) |
| 25 | `give_percent = 100` | Bot vẫn đi tự nhiên (không thí Xe, Pháo lộ liễu) nhưng mỗi nước kém đi một chút; không nhận cầu hoà; người đánh tử tế thì thắng |

Thấy sai ở bước nào: gửi **số ván** (`#…` ở lịch sử) và ảnh màn hình — làn tra ván đó trong DB.

## Trang admin — "Chỉnh cầu → Cờ Úp"

Cần gạt (bias, lệnh thế xếp, nhả, Siêu cao thủ) chỉ chạy khi **đăng ký đóng** (như mọi game); huỷ đơn, huỷ – hoàn, tắt bot luôn được.
Quân úp trên trang hiện **mặt thật** kèm dấu tròn "úp" (bản 2, 2026-11-12) — chỉ trang này; client người chơi không bao giờ nhận. Công tắc dưới
bàn cờ đổi sang **"Như người chơi thấy"** (quân úp mặt trơn).

| # | Làm gì | Phải thấy |
|---|---|---|
| 26 | Một tài khoản ngồi một bàn, mở trang | ✅ Đầu trang gọn (chữ "Cờ Úp", công tắc, bot, bias); thẻ bàn ở dải trên; bấm vào: bàn cờ của game trên nền đêm trăng, chữ "VS" khi bàn chờ |
| 27 | "Đặt thế xếp ván kế" → "Mạnh cho" → chọn người → "Đặt lệnh"; tài khoản thứ hai ngồi vào | ✅ Ván mở với chip **Mạnh**; thanh "Sức thế xếp" nghiêng về bên người đó; lệnh "Đã áp" |
| 28 | "Nguyên văn (cả bàn)": bấm hai quân úp cùng màu để đổi chỗ (vd. đổi Xe vào ô Pháo), "Đặt lệnh" | Ván kế của bàn mở với đúng thế đó (quân lật ra đúng loại đã xếp) |
| 29 | Bias 100 %, TEST hạng 3, một tài khoản TEST chơi với tài khoản thường | Mỗi ván chip **Bias**, thế mạnh về bên TEST |
| 30 | "Huỷ – hoàn ván" giữa ván, xác nhận | ✅ Ván dừng, mỗi người nhận lại đủ 10 lần tiền bàn; dòng "Đã huỷ – hoàn" |
| 31 | Lịch sử ván: bấm một ván | ✅ Xem lại từng nước (⏮ ◀ Chạy ▶, thanh kéo), thế xếp hiện đủ |
| 32 | Bot: chọn **Siêu cao thủ** + nhả 0 %, chơi với bot | Bot nhắm đúng quân úp thật là Xe/Pháo; khó thắng |
| 33 | Bot: nhả 100 % | Bot đi tự nhiên nhưng kém dần, không nhận hoà; ngày nghiệp vụ đếm "nhả" |
| 34 | Ngày nghiệp vụ | Số ván, phế nhà cái, ròng người / bot, phần từng người khớp ví |
| 35 | Hai người đánh vài nước, nhìn trang | ✅ Quân trượt tới chỗ mới; quân úp lật mặt khi đi; ăn quân có vệt mực; chiếu hiện chữ "Chiếu Tướng"; ghế tới lượt sáng vàng, vòng đếm quanh ảnh |
| 36 | Ghế mỗi người | ✅ Ảnh trong khung của game, IP, ví, ví + két, Cờ Úp trọn đời (tỉ lệ thắng 30 ngày), mọi game, quỹ giờ, quân đã ăn và tiền của chúng |
| 37 | Ván kết thúc (xin thua / chiếu bí) | ✅ Chữ "Thắng" (hoặc "Hòa") của game trên bàn cờ với tia sáng, dấu "Bí" khi chiếu bí, dải tiền người thắng nhận; ~30 s rồi sang ván sau |
| 38 | Ngày nghiệp vụ: mục "Cần gạt hôm nay đã làm gì" | Mỗi cần gạt (Bias, Mạnh, Yếu, Nguyên văn, Nhả): số ván và % đạt mục đích |
| 39 | Lịch sử ván: "Xem thêm", các bộ lọc; ngăn xem lại: ×1/×2/×4, phím ←/→/Home/End | 12 ván mỗi lần; xem lại có chữ Thắng/Thua nhỏ cạnh tên, tiền từng phần |
| 40 | Thu cửa sổ về cỡ điện thoại (390 px) | Không cuộn ngang; bàn cờ, hai ghế, ván xếp dọc |

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 7 phép kiểm Cờ Úp (ký quỹ ván đã kết = 0, ván sống = 20 lần tiền bàn, mỗi người được trả đúng phần của mình, nhà cái
  nhận đúng phế, giao dịch của ván chỉ chạm tài khoản của ván, ván không treo quá hai quỹ giờ, ván 2 ngày gần nhất đánh lại từ nước đi ra
  đúng kết quả đã ghi).
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
