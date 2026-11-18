# Thử Roulette C5 như người chơi

Ngày: 2026-11-18 · Trạng thái: 🟢 HIỆN HÀNH — cách chủ dự án thử Roulette C5 (gid 435, bàn Dealer 77886) trên prod sau khi lead gộp, deploy,
phát hành vá client #53 và mở công tắc. Làn `game/live-c5roulette` (trang C5 `c5-roullet`, Lightning Roulette): cược bằng xu của ta trên
số bi Dealer, quyết toán qua lớp tiền Live của lõi; số may mắn trả theo hệ số Dealer (chủ chọn RL1 = B); chat của ta + bot chat ảo + tip ảo;
tip thật về nhà cái; bàn ảo chỉ hiển thị. Thiết kế: `THIET-KE-ROULETTE-C5.md`; hợp đồng client: `HOP-DONG-ROULETTE-C5.md`.

## 1. Trước khi thử

1. `live-core-11` (feed C5 giữ hệ số số may mắn; không nhận cược khi Dealer đã khoá) và `live-core-12` (chẩn đoán kết quả không đọc
   được) đã ở `origin/main`; lead gộp `game/live-c5roulette` và deploy. Bản ghi feed của bàn 77886 do làn thêm (`C5GameOptions`,
   `HasLightning: true`). Ván hoàn vì kết quả không đọc được thì log gamehost có một dòng cảnh báo kèm mã (vd. `multiplier-out-of-range`).
2. Ở lượt deploy có V455 (cài đặt bot của 435): tên khách ảo của 501, 502 … 508 dời một lần (435 đứng trước trong thứ tự chia tên).
3. Lead phát hành bản client có **vá #53** (`VA-CLIENT.md`, nhánh client `live-c5roulette/client`, dấu "CHỜ GÓI"). Không có vá thì trang gọi
   lệnh đăng nhập của nhà vận hành cũ và **không vào được**; số dư cũng đứng im sau ~1 giờ; video tải lại từ đầu mỗi 9 phút.
4. Feed C5 của lõi đang chạy: bàn 77886 có ván Dealer trong `game.live_round`.
5. Mở công tắc: `game-switch 435 open` (lõi mang game vào ở trạng thái **đóng**).

## 2. Luật để đối chiếu (ảnh hướng dẫn trong game `Tut.png` + quyết định của chủ 2026-11-18)

- Kết quả là **của Dealer**: số bi về 0–36. Không do ta quay. Bảng châu Âu (một ô 0).
- Tiền về gồm vốn ("1:N" của trang = nhận về N lần tiền cược):

  | Cửa | Thắng khi | Nhận về |
  |---|---|---|
  | Số đơn | bi = số | **30×**; số đó là **số may mắn** của ván ⇒ **hệ số Dealer** (30–1000×, vd. X200 ⇒ 200×) |
  | Đôi | bi ∈ 2 số | 18× |
  | Dãy, Bộ ba 0-1-2 / 0-2-3 | bi ∈ 3 số | 12× |
  | Góc | bi ∈ 4 số | 9× |
  | Hai hàng | bi ∈ 6 số | 6× |
  | Cột, Tá | bi ∈ 12 số | 3× |
  | Đỏ/Đen, Chẵn/Lẻ, Xỉu/Tài | bi ∈ 18 số | 2× |

  Bi về **0**: mọi cửa ngoài thua (chỉ cửa có số 0 thắng). Hệ số chỉ nâng cửa **số đơn** của chính số may mắn — đôi/góc/… chứa số đó vẫn trả
  như bảng. Ví dụ: số đơn 17 10K + Đen 20K + Tá 1 10K, bi về 17, số may mắn 17 X200 ⇒ nhận 2.000.000 + 40.000 = **2.040.000**.
- Mức cược: tối thiểu 10.000, bội 10.000, tối đa 500.000.000 một cửa, 3.000.000.000 một ván. Tối đa **32 số đơn khác nhau** một ván (cửa khác
  không tính). Được cược cả Đỏ lẫn Đen. Phế 0.
- Đồng hồ đếm tới **giờ khoá của ta**, sớm hơn Dealer 3 giây: chữ "Ngưng cược" hiện đúng lúc ta khoá. Số may mắn lộ SAU khi khoá
  ("Tỉ lệ siêu thắng lớn", huy hiệu "X…" trên số) — lúc đó không ai cược được nữa.
- Không hũ.

## 3. Thử

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | Bấm biểu tượng Roulette ở sảnh | Vào bàn, không bắt đăng nhập lại; tên và số dư của mình; số phiên `#…` là số ván Dealer; lịch sử số + thống kê nóng/lạnh của các ván trước (ván có số may mắn trúng mang dấu "X"); tên dealer |
| 2 | Lúc "Xin mời đặt cược": chọn chip, bấm một số (vd. 17 với 10K) | Số trên ô = tổng mình đặt ô đó; số dư giảm đúng |
| 3 | Đặt thêm cửa ngoài (Đỏ, Tá 2…), cửa trong (đôi, góc, hai hàng); ván sau thử "Đặt lại", "X2" | Mỗi ô cộng dồn đúng; số dư khớp |
| 4 | Bấm số đơn thứ 33 khác nhau trong một ván | "Bạn chỉ được cược tối đa 32 số"; số dư không đổi; cửa ngoài vẫn đặt được |
| 5 | Xem bàn khi mình chưa cược | Đã có phỉnh và người (khách ảo — giờ cao điểm hàng trăm người, 9/10 khách đứng có đặt; nhiều nhất ở Đỏ/Đen/Chẵn/Lẻ, rồi Tá/Cột, số đơn, ít cửa trong); không tăng sau khi khoá |
| 6 | Chờ hết giờ | "Ngưng cược" khi đồng hồ về 00; sau đó hoạt cảnh "Tỉ lệ siêu thắng lớn" và huy hiệu "X…" trên các số may mắn; bấm cược lúc này: "Hết thời gian đặt cược" |
| 7 | Xem kết quả | Ô số về và các cửa ngoài thắng sáng; "+tiền" = tổng tiền về; số dư cập nhật; lịch sử + thống kê thêm ván mới |
| 8 | Trúng số may mắn (đặt rải số đơn vài ván) | "+tiền" = tiền cược × hệ số trên huy hiệu (vd. 10K × 200 = 2.000.000) |
| 9 | Đặt chip lớn hơn số dư; một cửa quá 500M | "Số dư của bạn không đủ" / lời từ chối; số dư không đổi |
| 10 | Đóng trang giữa lúc cược rồi mở lại | Bàn hiện lại cược của mình trên từng ô; kết quả và tiền đúng |
| 11 | Chuyển tab < 2 phút rồi quay lại | **Video vẫn chạy, không màn tải đen, không tải lại** (vá #53); bàn đúng các ván đã ra lúc vắng |
| 12 | Chuyển tab > 2 phút rồi quay lại | Video tải lại (vé mới), không màn đen. Chat: mỗi câu, mỗi tip hiện **một lần** |
| 13 | Ngồi xem liên tục hơn 20 phút | **Video không tải lại mỗi 9 phút** (RL7; trang tự làm mới kết nối 9 phút một lần, sau màn hình); số dư vẫn cập nhật sau mỗi ván (vá #53 K2) |
| 14 | Mở Lịch sử cược | 30 ván gần nhất (kể cả ván đang chơi: ô tiền trống), mỗi cửa một dòng: giờ, cửa, tiền cược, tiền thắng; ván hoàn không hiện |
| 15 | Gõ một câu trong chat | Câu hiện lại dưới tên mình. Số dư ≤ 50.000: "Số dư của bạn phải trên 50.000 để có thể chat" (RL8). Tối đa 40 ký tự, mỗi từ ≤ 8 ký tự |
| 16 | Ngồi xem vài phút | Khách ảo nói như người: gọi cửa vừa đặt, "ăn rồi / toang", đọc cầu chỉ khi cầu thật có (số nóng, Đỏ/Đen hay Chẵn/Lẻ bệt ≥ 4, vừa gãy, 1-1, số 0 vừa ra, số may mắn vừa trúng "17 nổ x200"), nói với dealer "em …" / "chị …" bằng tên dealer, **không bao giờ chữ "dealer"**, không ai trả lời ai; câu đêm chỉ buổi khuya. Nhịp như các trang live khác |
| 17 | Xem chat | Khách ảo tip dealer khoảng 12–18 giây một lần, phần lớn 1K, đôi khi bấm cùng một quà liền 2–3 lần. **Tip ảo không trừ tiền ai, không có dòng nào trong DB** |
| 18 | Bấm Tip, chọn một quà (vd. 10K) | Số dư giảm đúng giá quà; chat hiện "[tên mình] đã tip [TÊN DEALER]" kèm hình quà, cả người khác cũng thấy; quà lớn hơn số dư: "Số dư của bạn không đủ" |
| 19 | Xếp hạng → "Đại gia tip" | Người tip nhiều nhất hôm nay (giờ VN), có mình; tài khoản thử không có |
| 20 | Xếp hạng (bảng thắng) | Người thắng ròng hôm nay (mình nếu > 0) xen ~20 tên ảo; tối đa 10 dòng; tiền của mình đúng |
| 21 | Tắt công tắc (`game-switch 435 close`) giữa ván | Ván đang chạy kết thúc theo kết quả Dealer; sau đó bàn không nhận cược (chỉ xem) |

Thấy sai ở bước nào: gửi **số phiên** (`#…`) và ảnh màn hình — làn tra ván đó theo số ván Dealer.

## 4. Ván hoàn

- Dealer không ra kết quả kịp (10 phút), hoặc ra kết quả trước giờ khoá của ta, hoặc kết quả không đọc được (thiếu hệ số số may mắn, số lạ)
  ⇒ lõi huỷ và hoàn cả ván; trang hiện kết quả Dealer (nếu đọc được) không "+tiền"; số dư về như trước khi cược (lần đọc số dư kế).
- Người vận hành huỷ tay một ván kẹt: `live-void --round <id> --by <ai> --note <vì sao>` (lệnh worker của lõi).

## 5. Kiểm tiền (lead hoặc agent chạy)

- `reconcile` sạch, các phép kiểm `Livestream*` của lõi (ký quỹ ván đã kết = 0, ván chưa kết giữ đủ cược, mỗi người được trả đúng như kết quả
  Dealer nói — kể cả hệ số số may mắn —, cược chỉ nhận lúc mở, tiền tip chỉ đi theo tip).
- Số dư người thử = `ledger.account` (loại 1) sau mỗi ván và mỗi lần tip.
- Log gamehost không có dòng `Error` của `Roulette C5` ("gates do not add up" = tiền về từng cửa không khớp tổng ván trả — gửi làn; tiền vẫn
  đúng, chỉ khung 104 không kể).

## 6. Đã chạy trên client thật (máy viết code, trước khi gộp)

Chạy lại: `E2E_ADMIN_PG=… E2E_APP_PASSWORD=… E2E_BACKOFFICE_PASSWORD=… E2E_ARTIFACTS_DIR=<ngoài repo> [E2E_VIRTUAL=1]
[E2E_FLOW=roulettec5-tab.mjs] node e2e/roulettec5-local.mjs` (bản build có vá #53 ở `H:\client-live-c5roulette\build\web-mobile`, hoặc
`E2E_CLIENT_ROOT`). Kết quả 2026-11-18 (bản build `6f0621f7`): luồng chính 37/37, luồng chuyển tab 25/25 — chi tiết `NHAT-KY.md` mục
G3 + G4 của Roulette C5.

Ngân sách tin của trang (`live-core-13`, `RouletteLiveGame.MessageBudget`): 60 tin tức thì, rồi 10 tin/giây; vượt thì socket giữ tin
lại (chậm đi), không đóng, không bỏ. Bấm nhanh bao nhiêu cũng không mất phỉnh.
