# Thử Chắn như người chơi

Viết cho: chủ dự án. Làn `game/chan` (gid 408, bundle `cc30-chan-7992`): `THIET-KE-CHAN.md` §12 bước 1–11 — sảnh, bàn công khai và bàn riêng
có mã, sẵn sàng / chủ bàn bắt đầu, bốc cái, chia, ăn / bốc / dưới / đánh / chíu / trả cửa, báo ù / bỏ ù / chíu ù / ù đè, hoà, xướng cước, lỗi
"bắt báo", tiền theo điểm × tiền bàn có trần, phế 2 %, lịch sử, **bot** (ngồi cùng người ngồi một mình ở bàn công khai), **trang admin + can thiệp** (bước 11, mục "Trang admin"). Một tài khoản là thử được
(bot vào cùng); hai tài khoản để thử bàn riêng có mã.

## Trước khi thử

1. Lead gộp nhánh `game/chan` và deploy (làn này không tự gộp, không tự deploy).
2. Mở công tắc: `game-switch 408 open` (migration V320 mang game vào ở trạng thái **đóng**).
3. Phát hành **vá client** của Chắn (`VA-CLIENT.md`, nhánh `chan/client`): không có vá, danh sách bàn ở sảnh dừng ở ô bàn 2 người đầu tiên
   (lỗi có sẵn của prefab) và màn chơi có thể đứng ở hộp chờ.

## Thử một ván (hai tài khoản A, B)

| # | Làm gì | Phải thấy |
|---|---|---|
| 1 | A bấm biểu tượng Chắn ở sảnh | Sảnh Chắn: ba loại sảnh Nhà tranh / Mái ngói / Biệt phủ, có đền làng / không đền làng; các ô bàn theo luật (Tự do, 4-11, Suông, 4-7), mức cược, bàn 2 hoặc 4 người |
| 2 | A bấm một ô bàn **2 người** (vd. Nhà tranh, Tự do, 1K) | Vào bàn, chỉ một mình; hộp "Bắt đầu" chờ đối thủ |
| 2b | A ngồi chờ ~4 giây | Một **bot** vào bàn và sẵn sàng; A bấm Bắt đầu chơi với bot (bot đánh như người: nghĩ 1–2 giây mỗi nước, không phạm lỗi, ù được thì ù, xướng đúng). Bàn hết người thì bot rời |
| 3 | B vào cùng ô bàn đó (bàn chưa có bot) | A thấy B vào; B có nút **Sẵn sàng**; nếu B không sẵn sàng **30 s** thì B bị mời ra (thông báo rồi về sảnh) |
| 4 | B bấm Sẵn sàng | A thấy B sẵn sàng; A có nút **Bắt đầu** (chủ bàn = người vào trước). A không bấm trong **30 s** thì A bị mời ra |
| 5 | A bấm Bắt đầu | Đếm ngược ngắn (pha "bắt đầu ván", 3 s); số dư mỗi người **giảm** tiền giữ (trần × (số người − 1); ví 10 tr ở bàn 1K Tự do: giữ 20.000) |
| 6 | Bốc cái: A kéo phần bài dư thả vào một nhóm (nọc), rồi chạm một nhóm khác | Lá trên cùng nhóm đó lật lên; đếm từ người bốc ra người cầm cái (Chi Chi / 5 / 9: chính mình — 2 người: hàng lẻ là mình, hàng chẵn là đối thủ). Không làm gì 10 s thì máy bốc hộ |
| 7 | Chia bài | Người cầm cái 20 lá, người kia 19 lá; nọc còn số lá đúng; **mỗi người chỉ thấy bài của mình** |
| 8 | Người cầm cái đánh một lá | Lá vào cửa trì người đánh; người kế: **Ăn** (nếu thành chắn/cạ với lá trên tay) hoặc **Bốc** |
| 9 | Bốc nọc | Lá bốc lật ngửa ở cửa trì người bốc (màu xám); nút **Ăn** (nếu thành cặp) / **Dưới** |
| 10 | Ăn | Cặp ăn hạ xuống trước mặt; phải **Đánh** một lá |
| 11 | Có 3 lá giống nhau trên tay, người khác đánh/bốc ra lá thứ 4 | Hiện **Chíu** / **Bỏ chíu** (đồng hồ 5 s ở ghế mình); người bị giữ lượt thấy "Có người đang chíu."; chíu xong phải **Trả cửa** |
| 12 | Một lá bốc làm tròn bài (10 cặp, ≥ 6 chắn) | Hiện **Ù** / **Bỏ Ù** (12 s). Ù ⇒ hiện người ù, rồi bảng **Xướng** cho người ù (20 s) |
| 13 | Người ù xướng cước (vd. Thông, Bạch Thủ…) | Kết quả: cước đúng (vàng) / sai (đỏ), điểm, tiền thắng thua mỗi người; hết ván về bàn chờ |
| 14 | Xướng sai một cước | "Xướng Sai: …"; người ù **đền** cho làng theo điểm đã xướng |
| 15 | Không ai ù tới khi nọc còn 1 lá | "Hoà Cả Làng"; mọi người nhận lại đủ tiền giữ |
| 16 | Đánh lỗi (vd. ăn một lá rồi đánh đúng lá cùng mặt) | Cả bàn thấy "phạm lỗi …"; người phạm lỗi mặt "Báo", từ đó máy đánh hộ, không ù được; đền làng ở bàn có đền làng |
| 17 | Tắt trình duyệt giữa ván, mở lại vào game | Vào thẳng bàn đang chơi, đủ bài trên tay, cửa trì, lá đang nằm |
| 18 | Một người không làm gì tới hết giờ | Máy đánh hộ: bốc → dưới → đánh lá què; không bao giờ ù / chíu hộ |
| 19 | Mở **Lịch sử** trong game (menu) | Mỗi ván đã chơi một dòng: số ván `#…`, tiền bàn, luật, tiền thắng/thua; bấm xem chi tiết: bài người ù chia chắn / cạ, cước, điểm |
| 20 | Về sảnh, mở hồ sơ → lịch sử chơi | Dòng `#CN… - Cược bàn 1,000, Kết quả : Ù, Thắng …` (hoặc "Nhà khác ù", thua); ván hoà không có dòng (không đổi tiền) |
| 21 | Tạo bàn riêng (nút Tạo bàn) | Bàn có **mã 4 số**; người khác gõ mã ở sảnh → hộp xác nhận (luật, mức cược, số người) → vào đúng bàn đó |
| 22 | Ngồi một mình ở bàn 5 phút | Bị mời ra (về sảnh) |

Thấy sai ở bước nào: gửi **số ván** (`#…`) và ảnh màn hình — làn phát lại ván đó từ nhật ký nước (`chan_move`) theo số ván.

## Trang admin + can thiệp (Chỉnh cầu → Chắn)

Cần gạt chỉ chạy khi **đăng ký đóng**. Mọi cần gạt chạy **lúc lật cái** của ván kế (lệnh đặt giữa ván thì chờ ván sau).

| # | Làm gì | Phải thấy |
|---|---|---|
| A1 | Mở trang "Chỉnh cầu → Chắn" khi có người đang chơi | Mỗi bàn: **mọi lá** — tay từng ghế, bài đã hạ, cửa trì, **nọc theo thứ tự** (lá viền là lá sẽ bốc kế tiếp), ai cầm cái, ai tới lượt; người chơi trên client không thấy gì khác thường |
| A2 | Đặt lệnh **Thiên Ù** cho người B (chọn trong danh sách người đang ngồi, hoặc gõ id) | Lệnh "Chờ ván kế". Ván kế: B **cầm cái**, 20 lá tròn bài, client hiện nút **Ù** ngay khi chia; B bấm Ù, xướng **Thiên Ù** ⇒ thắng. Lệnh thành "Đã áp · ván #… · **Đạt**"; lịch sử có nhãn "Thiên Ù" |
| A3 | Lệnh **Ù sớm** cho B | B được bài mạnh; khi B chờ ù, lần bốc kế tiếp (của bất kỳ ai) ra đúng lá B cần; ghế khác không ù được bằng nọc. Đo: ~3/4 số ván B ù |
| A4 | Lệnh **Không ù** cho B | B được bài yếu, lá B chờ bị đẩy xuống đáy nọc. Đo: B còn ù ~5 % số ván (cuối nọc khi chỉ còn lá B chờ, chíu ù lá đánh) |
| A5 | **Auto thua** (trang Auto thua chung, dòng Chắn) 100 %, ngồi cùng bot | Nọc nuôi bot, chặn người: bot ù phần lớn các ván; người còn ù ~5 % |
| A6 | **Bias** 100 %, gắn nhãn TEST cho một tài khoản | Tài khoản TEST thường được bài nhiều cặp hơn (không chắc thắng: Chắn ù bằng lá nọc) |
| A7 | Tắt **Bot ngồi cùng người** rồi lưu | Trong ~5 s không bot nào ngồi mới; bot ở bàn chờ rời bàn; ván đang chơi bot đánh nốt |
| A8 | Bấm "Xem" một ván trong lịch sử | Bài chia từng ghế, diễn biến từng nước bằng chữ (bốc, ăn, đánh, dưới, chíu, ù, xướng, máy đánh hộ), nọc còn lại, lời xướng |
| A9 | Mở đăng ký rồi đặt lệnh / bias > 0 | Bị từ chối "Chỉ dùng được khi đăng ký đóng" (huỷ lệnh, bias 0 và công tắc bot vẫn được) |

## Tiền — để tự tính khi thử

- Tiền bàn S; trần mỗi người C = ví nhỏ nhất trong bàn kẹp trong [10 × S, 20 × S] (Suông: 10 × S); tiền giữ = min(ví, (số người − 1) × C).
- Ù đúng: mỗi người khác trả min(điểm, 20) × S (tối đa C). Có đền làng mà có người bị báo: chỉ người bị báo trả (số người − 1) phần.
- Phế 2 % trên phần lãi của mỗi người lãi (làm tròn xuống). Ví dụ bàn 1K, 2 người, Thiên Ù 4 điểm: người ù +3.920, người kia −4.000, phế 80.

## Kiểm tiền (lead hoặc agent chạy, chủ dự án không cần)

- `reconcile` sạch: 7 phép của Chắn (ký quỹ ván đã kết = 0; ván đang chơi giữ đủ ΣH; mỗi ghế bị trừ H, được trả H + net; giao dịch của ván
  chỉ chạm tiền của nó; phế khớp; ván không đứng quá giờ; **quyết toán lại từ bài** khớp net và phế đã lưu).
- Log gamehost không có dòng `Error` của `Chan`.
- Ván kẹt (đối soát `ChanGameKeepsItsSchedule` báo ván đứng quá giờ): `chan-void --round <id> --by <tên> --note <lý do>` trong container worker
  (`docs/VAN-HANH.md`) — mọi tiền giữ về ví, chạy lại không trả hai lần.
- Số dư người thử = số trong `ledger.account` (loại 1) sau mỗi ván.
