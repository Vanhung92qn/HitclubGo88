# Thiết kế Giftcode (mã quà tặng → tiền vào ví)
Ngày: 2026-11-27 · Trạng thái: 🟢 XONG + KIỂM (2 vòng soát, 17 đột biến ĐỎ, e2e 33/33) — chờ lead gộp · Làn: Nạp/Rút (`H:\game-admin-money`, nhánh `admin/giftcode`)

Xu ảo, không có tiền thật (`TINH-NANG-CHO-PHEP.md`). Đây là **đường tiền** ⇒ mọi quy tắc `CLAUDE.md` §3.
Số do lead cấp: **V520–V529** (dùng V520, V521), mốc EF **20261127100000 … 20261127109000** (dùng `20261127100000_Giftcodes`,
`20261127101000_GiftcodeAdmin`), **`LedgerReferenceKind.Giftcode` = 36**, vai NOLOGIN **`giftcode_admin`** (ghi), đọc qua
**`admin_board_reader`**. Không AccountKind mới. **Không nén P7b tham chiếu 36** (giao dịch đứng riêng như chuyển két, cộng/trừ tiền).

## Mục lục
1. Chủ dự án yêu cầu · 2. Mô hình · 3. Giao thức client · 4. Tiền · 5. Xét nhận · 6. Chữ người chơi thấy · 7. Chống dò mã
8. Bất biến + mã lỗi · 9. Trang admin · 10. Đối soát · 11. Các bước + hiện vật

## 1. Chủ dự án yêu cầu (2026-11-27, trực tiếp)

"Mã giftcode tương đương mệnh giá bao nhiêu đó cho user nhập họ sẽ được số tiền tương ứng. Nhiều loại giftcode khác nhau: theo ngày theo giờ,
số lượng bao nhiêu người sử dụng, 1 người được bao nhiêu giftcode, 1 giftcode được bao nhiêu người, loại giftcode, chiến dịch… Phân tích và
làm luôn." Bản đầu KHÔNG có vòng cược bắt buộc trước khi rút (cần theo dõi doanh số mọi game — đề xuất đợt sau nếu chủ muốn).

## 2. Mô hình

| Khái niệm | Bảng (V520) | Nội dung |
|---|---|---|
| Chiến dịch | `game.giftcode_campaign` | tên, ghi chú, **kiểu**, trạng thái (1 chạy · 2 tạm dừng · 3 kết thúc — cuối), tiền **cố định** hoặc **ngẫu nhiên** [ít nhất, nhiều nhất] bước 1.000, bí mật 32 byte (rút số), hiệu lực **từ–đến**, **khung giờ hằng ngày** (phút trong ngày VN, qua nửa đêm được), **tổng lượt**, **ngân sách tiền**, **mã/người**, **lượt/ngày**, đối tượng (**tài khoản mới N ngày**, **đã xác minh SĐT**, **đã nạp ≥ X**, **nhãn**), gửi thư; bộ đếm `used`, `paid`; `request_id` + `request_hash` (một lần bấm) |
| Mã | `game.giftcode_code` | chuỗi mã (UNIQUE toàn hệ, `^[A-Z0-9]{4,24}$`), chiến dịch, **lượt/mã**, `used`, người được chỉ định (mã đích danh), thu hồi, `request_id` (lần bấm tạo ra nó) |
| Lượt nhận | `game.giftcode_redemption` | chiến dịch, mã, người, số tiền, lúc nhận (đồng hồ DB); **UNIQUE (code_id, player_id)** — một người một mã một lần |
| Lần nhập sai | `game.giftcode_miss` | người, địa chỉ (IPv4 hoặc /64), lúc — cho giới hạn chống dò (§7) |

Ba **kiểu** (`GiftcodeKind`): **mã chung** (một mã admin gõ hoặc để trống cho sinh, vd `TET2027`; lượt/mã = số người được dùng), **lô mã**
(N mã sinh ngẫu nhiên có tiền tố, mỗi mã `lượt/mã` người), **mã đích danh** (mỗi tài khoản được chỉ định một mã, chỉ tài khoản đó nhập được).

Ràng buộc DB (không bằng quy ước): `ck_giftcode_campaign_uses` `used ≤ most_uses`, `ck_giftcode_campaign_budget` `paid ≤ budget`,
`ck_giftcode_campaign_paid` `used·least ≤ paid ≤ used·most`, `ck_giftcode_code_uses` `used ≤ most_uses`; lượt nhận khoá ngoại ghép
`(code_id, campaign_id)` → mã; mã khoá ngoại `(campaign_id, kind)` → chiến dịch và `ck_giftcode_code_named` (kiểu 3 ⇔ có người); mã đích danh
khoá ngoại `(player_id, player_kind=1)` → `identity.player (id, kind)` (không bao giờ bot, đám đông). Mọi bảng có khoá chính.

## 3. Giao thức client (không vá client)

Popup Nạp, tab **Giftcode** (`lobby/_restored_scripts/r006/GiftCodeView.ts`; tab luôn hiện: `TopupPopup.ts` không bao giờ ẩn `tog_phuongThucNap[5]`):
- `POST <paygate>` (`GameConfigManager.CTTdomainURL`, `GiftCodeView.ts:118`), header `Authorization` = access token, `Content-Type:
  application/json` (`GameHTTPNetwork.ts:260-262`), thân `{"command":"preUseGiftCodeWeb"` (native `"preUseGiftCode"`)`,"code":<chữ gõ>,"hash":MD5(code+HSK)}`
  (`GiftCodeView.ts:120-131`). `hash` không chứng minh gì (HSK nằm trong client) ⇒ server **bỏ qua**; người là của access token.
- Trả `{"status":0,"data":{"message":…}}` ⇒ popup + `sendRefreshMoney` (`GiftCodeView.ts:141-152`); status khác 0 và khác 500 ⇒ toast
  `data.message` (`:153-155`). **Không bao giờ trả 500** (client hiểu là "làm mới token" rồi gửi lại 5 lần — `GameHTTPNetwork.ts:229-232`).
- `GiftcodeCommand` (Api): chỉ thân JSON (`HasJsonContentType`, ≤ 2 KB, một object có `command` là một trong hai tên) — trang khác gửi
  `text/plain` không preflight bị "chưa hỗ trợ", không tra mã, không ghi lần sai. Lệnh POST khác vẫn "chưa hỗ trợ". `MoveLimiter` 30/phút/người.
- Chữ ghi chú trên tab là của client ("Vui lòng theo dõi fanpage của Sun.Win…", `GiftCodeView.ts:107`) — không đổi (muốn đổi là vá client, đề xuất riêng).

## 4. Tiền — một lượt nhận = MỘT giao dịch sổ cái

- Ở **API** (vai `platform_app`): `PostgresLedger.PostWithinLockedAsync`, **khoá `giftcode:<code_id>:<player_id>`**, `TransactionKind.CoinIssue`:
  `coin_issuance` → ví chính người chơi (như admin cộng tiền), **tham chiếu (36, code_id)**, intent `giftcode|<code_id>|<player_id>|<amount>`.
- **Số tiền tất định**: cố định ⇒ số đó; ngẫu nhiên ⇒ `GiftcodeAmount.Of` = HMAC-SHA256(bí mật chiến dịch, code_id‖player_id) lấy mẫu loại bỏ
  (đều tuyệt đối) trên các bội 1.000 trong khoảng. Bí mật 32 byte từ RNG mật mã lúc tạo chiến dịch, không bao giờ ra trang admin, **không bao
  giờ đổi** (trigger §8). ⇒ cùng người cùng mã luôn cùng số ⇒ mọi lần thử của mọi yêu cầu (kể cả yêu cầu HTTP mới sau câu trả lời không tới)
  mang **cùng intent, cùng khoá** ⇒ sổ cái phát lại đúng điều đã làm (quy tắc 3, 10); không ai đoán trước được số (quy tắc 15). Không có khoá thứ
  hai nào để "bù" — bù trừ không thể xảy ra theo thiết kế.
- Trước giao dịch: giới hạn lần sai (§7) → chuẩn hoá + tra mã → **lượt đã ghi thì kể lại** (số, giờ) không hỏi sổ cái → thu hồi / đích danh người
  khác ⇒ lần sai → ví chính → số rút → **xét sơ bộ** (soát vòng 1, phát hiện 3): đúng các câu đọc và `Admit` như trong giao dịch nhưng không khoá,
  trên kết nối riêng ⇒ lời từ chối (hết lượt, tạm dừng, không dành cho tài khoản…) trả ngay, **không nhận khoá sổ cái, không khoá `coin_issuance`**
  (dòng mọi coin issue của nền tảng xếp hàng). Chỉ là lời khuyên: không bao giờ trả tiền theo lần đọc này; lượt nhận được xét lại dưới khoá.
  Các câu đọc của bước này trên **một ảnh chụp** (giao dịch `REPEATABLE READ READ ONLY`; soát vòng 2, phát hiện 3).
- Trong work (cùng giao dịch, sau khi sổ cái khoá hai tài khoản theo id): `FOR UPDATE` chiến dịch rồi mã; đọc người chơi (loại, ngày tạo, nhãn
  `coalesce(label, kind)`, SĐT đã xác minh, tổng nạp đã duyệt — `admin_money_adjust` nguồn 2, xong, dương), lượt của người trong chiến dịch,
  đã nhận mã này chưa, **đồng hồ DB** (`clock_timestamp()` sau các khoá — cùng đồng hồ ghi `redeemed_at`); lượt hôm nay của chiến dịch từ
  đầu ngày nghiệp vụ (`BusinessCalendar`, một chỗ duy nhất); `GiftcodeRules.Admit` (thuần) quyết; từ chối ⇒ ném, lùi hết, không ghi gì. Nhận ⇒
  một câu: tăng `used` của mã, `used`/`paid` của chiến dịch (CHECK chặn vượt), chèn lượt nhận; chèn **thư** (nếu chiến dịch bật) — thư trong
  giao dịch tiền, đúng một lần (outbox cùng bút toán, quy tắc 6). Không `NOTIFY` trong giao dịch tiền: chuông đánh thức **sau** commit, nuốt lỗi.
- **Thứ tự khoá**: tài khoản (sổ cái, id tăng dần) → chiến dịch → mã. Hàm admin chỉ khoá **một** chiến dịch hoặc **một** mã ⇒ không vòng chờ.
  Mọi lượt nhận (và mọi lệnh cộng/trừ của admin) cùng khoá dòng `coin_issuance` ⇒ chúng xếp hàng ở đó; giao dịch ngắn (5 câu đọc + 1 câu ghi
  + thư). Bài đua có lệnh cộng tiền admin chạy cùng lúc: cả hai xong.
- **Hợp đồng lỗi** (CLAUDE.md §3.3, ba loại): `LedgerOutcomeUnknownException` / `LedgerUnavailableException` ⇒ gửi lại **cùng khoá** trong yêu
  cầu, tối đa 3 lần (200 ms, 1 s — như cashier); từ chối (`RefusedException` của work) ⇒ "không ghi gì"; mọi lỗi khác, kể cả huỷ không phải
  của người gọi ⇒ `Unknown` ("đang được xử lý…") — **không bao giờ** "mã sai"/"đã dùng"; huỷ của người gọi (trang đã đi) ⇒ ném lại, không ai
  để trả lời. Phát lại trong cùng yêu cầu ⇒ "thành công" **chỉ khi** lần thử trước của chính yêu cầu này là COMMIT không có trả lời
  (`CommitUnanswered`); khoá đang bị lần thử khác giữ (bấm đúp) ⇒ "đã nhận rồi" — không hai popup thành công (soát vòng 1, phát hiện 2). Hết lượt
  thử mà từng có "không rõ" ⇒ `Unknown`, không "bận". Còn lại (chấp nhận, soát vòng 2 phát hiện 5): lần thử của A báo `CommitUnanswered`
  nhưng thật ra đã lùi, rồi yêu cầu B commit cùng khoá ⇒ A và B cùng hiện "thành công" — tiền vẫn đúng một lần, chỉ hai popup.
- Trả lời paygate **chỉ sau COMMIT**.

## 5. Xét nhận (`GiftcodeRules.Admit`, thuần) — lý do đầu tiên theo thứ tự

đã nhận mã này (quá khứ của chính người chơi đứng TRƯỚC thu hồi: nhập lại sau câu "đang xử lý" phải luôn nói thật) · thu hồi ⇒ *không đúng* ·
không phải người (bot, đám đông) · mã đích danh của người khác ⇒ *không đúng* · kết thúc/quá hạn · tạm dừng · chưa tới giờ bắt đầu · ngoài khung
giờ · không phải tài khoản mới · chưa xác minh SĐT · chưa nạp đủ · nhãn không hợp · đủ mã/người · hết lượt (mã, chiến dịch, hay ngân sách không
đủ cho số rút) · hết lượt hôm nay.

## 6. Chữ người chơi thấy (NGUYÊN VĂN — chủ duyệt 2026-11-27 qua lead; `GiftcodePureTests.Every_word_is_the_one_the_owner_approved` ghim)

| Khi | Chữ |
|---|---|
| Nhận được (popup) | Nhận giftcode thành công! Bạn được cộng 50.000đ vào tài khoản. |
| Nhập lại mã đã nhận / phát lại | Bạn đã nhận giftcode này rồi: +50.000đ lúc 20:15 27/11/2026. |
| Mã không có / thu hồi / đích danh người khác | Mã giftcode không đúng. Vui lòng kiểm tra lại. |
| Bot / đám đông | Tài khoản này không dùng được giftcode. |
| Hết hạn / kết thúc | Giftcode đã hết hạn sử dụng. |
| Tạm dừng | Chương trình giftcode đang tạm dừng, vui lòng quay lại sau. |
| Chưa tới giờ | Giftcode chưa tới thời gian sử dụng. Bắt đầu lúc 20:00 01/12/2026. |
| Ngoài khung giờ | Giftcode chỉ dùng được từ 20:00 đến 22:00 mỗi ngày. |
| Tài khoản mới | Giftcode chỉ dành cho tài khoản mới tạo trong 7 ngày. |
| SĐT | Giftcode chỉ dành cho tài khoản đã xác minh số điện thoại. |
| Đã nạp | Giftcode chỉ dành cho tài khoản đã nạp từ 100.000đ trở lên. |
| Nhãn | Giftcode không dành cho tài khoản của bạn. |
| Đủ mã/người | Bạn đã nhận đủ giftcode của chương trình này. |
| Hết lượt / ngân sách | Giftcode đã hết lượt sử dụng. |
| Hết lượt hôm nay | Giftcode đã hết lượt hôm nay, vui lòng quay lại vào ngày mai. |
| Nhập sai quá nhiều | Bạn nhập sai mã quá nhiều lần, vui lòng thử lại sau 15 phút. |
| Không rõ kết quả | Giftcode đang được xử lý. Vui lòng nhập lại mã để xem kết quả. |
| DB bận | Hệ thống đang bận, vui lòng thử lại. (`IdentityMessages.Busy`) |
| Bấm quá nhanh | Bạn thao tác quá nhiều, vui lòng thử lại sau ít phút. (`IdentityMessages.TooManyRequests`) |
| **Thư** | Tiêu đề "Nhận giftcode thành công" — "Bạn đã nhận giftcode TET2027 của chương trình "Lì xì Tết": +50.000đ. Số dư hiện tại: 1.250.000đ. Chúc bạn chơi vui vẻ!" |

Không chữ "xu", "duyệt", "admin" (bài thuần + bước quét chữ của e2e).

## 7. Chống dò mã

- Mã sinh: 10 ký hiệu / 32 (≈ 2^50) từ RNG mật mã ⇒ không đoán được.
- **Giới hạn lần nhập sai**: "sai" = mã không đúng (không có, sai dạng, thu hồi, đích danh người khác). Trước khi tra mã: đếm `giftcode_miss` 15 phút
  qua (đồng hồ DB, cùng đồng hồ ghi lần sai) của **người** (≥ 10) và của **địa chỉ** (IPv4 / IPv6 /64 — `ClientAddress.PartitionOf`, ≥ 30) ⇒ "nhập
  sai quá nhiều lần", **không tra mã**.
- **Bảng tự dọn**: mỗi lần ghi một lần sai, cùng câu lệnh xoá tối đa **100** lần sai cũ hơn **1 ngày** ⇒ bảng nhỏ mà không cần việc nền. Mỗi lúc
  chỉ **một** người dọn (`pg_try_advisory_xact_lock`; người khác chỉ ghi lần sai của mình): hai lượt dọn cùng các dòng cũ có thể deadlock (soát
  vòng 1, phát hiện 5). Lỗi khi đếm hay ghi lần sai không bị nuốt: yêu cầu trả "bận" (phanh hỏng thì đóng — quy tắc 16). Đếm và ghi không
  nguyên tử: một loạt song song có thể vượt 10 một chút — `MoveLimiter` 30/phút chặn trên.
- Không cho biết mã có tồn tại với người không được dùng: thu hồi và **đích danh của người khác** trả đúng chữ "mã không đúng" và tính là lần sai.
  Các điều kiện khác (mới, SĐT, nạp, nhãn, giờ) nói rõ lý do — mã chiến dịch là mã công khai, lý do giúp người chơi (xác minh SĐT, nạp).
- Thêm: `MoveLimiter` 30 yêu cầu/phút mỗi người của paygate (dùng chung với két, cashier).

## 8. Bất biến + mã lỗi

- **Trigger BEFORE UPDATE chỉ khẳng định** (RAISE, không ghi gì — CLAUDE.md §3.3): chiến dịch — `kind`, `amount_least`, `amount_most`, `secret`,
  `request_id/hash`, người/lúc tạo **không bao giờ đổi** (luôn, không chỉ sau lượt đầu — chặt hơn điều kiện của lead); kết thúc thì ở kết thúc;
  bộ đếm không bao giờ giảm. Mã — chuỗi, chiến dịch, kiểu, người, lượt/mã, `request_id` không đổi; thu hồi thì giữ nguyên lúc thu hồi; `used`
  không giảm. Lượt nhận — không sửa, không xoá (`BEFORE UPDATE OR DELETE`). Hàm admin không có tham số nào cho kiểu/tiền/bí mật; trigger là lưới
  sau cùng (bài: đổi tiền sau lượt đầu, kể cả bằng vai chủ DB ⇒ `GFT01`).
- Mã lỗi của hàm admin (SQLSTATE riêng, admin host đổi thành chữ): `GFT01` bất biến · `GFT02` cùng lần bấm khác nội dung · `GFT03` mã đã tồn tại
  (mã sinh ⇒ sinh lại, tối đa 3 lần; mã gõ ⇒ nêu tên) · `GFT04` không phải người chơi / không có tài khoản · `GFT05` tài khoản đã có mã trong chiến
  dịch · `GFT06` mã không hợp kiểu (lưới sau kiểm của C#) · `GFT07` chiến dịch đã kết thúc · `GFT08` mã/người dưới số mã một người đã nhận
  (đếm dưới khoá chiến dịch, và chỉ khi mã/người **giảm** — tăng hay giữ không bao giờ phạm luật; soát vòng 2, phát hiện 6). Trần dưới số đã dùng ⇒ CHECK `23514` ⇒ "below_used". `GFT08` vì "mã/người" không có bộ đếm để CHECK: hạ nó dưới
  số đã nhận làm `GiftcodeWithinItsLimits` báo mãi ⇒ sổ "không sạch" chặn nén P7b đêm (soát vòng 1, phát hiện 1).
- Một lần bấm xếp hàng theo `request_id` (`pg_advisory_xact_lock`) trong hàm tạo và hàm thêm mã: cùng một yêu cầu gửi vào hai chiến dịch cùng lúc
  ⇒ một nơi nhận, nơi kia `GFT02` (soát vòng 1, phát hiện 6).
  Tên liệt kê nằm trong câu báo (`…: A, B`) vì Npgsql che DETAIL.

## 9. Trang admin "Giftcode" (nhóm Quản lý, phong cách Kim khố vàng, tiền tố `gc-`)

**Bản dễ dùng (chủ, 27/11 sau khi LIVE: "khó sài khó dùng quá… tạo 10 mã, 1 mã 1 user, tôi tự trao tay"; rồi "vẫn giữ gửi thư, SĐT, khung
giờ… mà dễ hiểu dễ sử dụng nhất"):**
- Nút "Tạo mã". Ba thẻ loại mã ở đầu, mỗi thẻ một câu: **Mã trao tay** (mặc định — nhiều mã, mỗi mã 1 người, admin tự gửi) · **Mã chung** (một mã
  nhiều người) · **Mã theo tài khoản**. Ô chính chỉ: tên, số mã (mặc định 10), tiền mỗi lần nhận (nút "Ngẫu nhiên"), dùng từ – đến hết (mặc định 30
  ngày). Mã sinh 8 ký hiệu.
- Mọi tuỳ chọn cũ vẫn còn, gập dưới một dòng, nhóm theo câu hỏi bằng lời thường: **Ai được dùng** (đã xác minh SĐT · mới tạo trong N ngày · đã
  nạp từ X · nhãn) · **Dùng lúc nào** (khung giờ) · **Giới hạn** (mỗi người tối đa, tổng lượt, mỗi ngày, tổng tiền; số người/mã, chữ đầu mã, độ
  dài) · **Thông báo** (gửi thư vào hộp thư khi nhận; ghi chú). Điều kiện là ô tick, tick mới hiện ô nhập. Gập lại vẫn thấy dòng tóm tắt
  những gì đang bật.
- Tạo xong: hộp **"Đã tạo N mã"** hiện ngay mọi mã (theo thứ tự tạo) — chạm để chép, "Sao chép tất cả", "Tải .txt", "Xem chiến dịch".
- Bảng mã: cột **Người dùng** + **Lúc** (V522: `admin_giftcode_codes` trả `takenBy`, `takenAt` — lần dùng mới nhất; tìm được theo người dùng),
  lọc **Tất cả / Chưa dùng / Đã dùng**, nút "Sao chép mã chưa dùng"; tự làm mới 10 s; CSV thêm `taken_by`, `taken_at` (giờ VN).

- `Giftcode.tsx` + `giftcode.css`: ô chiến dịch dạng thẻ vàng (kiểu, trạng thái, tiền, thanh lượt dùng, đã phát/ngân sách, hôm nay, hạn), lọc
  theo trạng thái; chi tiết: tạm dừng / tiếp tục / kết thúc (xác nhận tại chỗ), sửa (kiểu + tiền khoá, có biểu tượng khoá), thêm mã, KPI, điều
  kiện dạng thẻ, bảng mã (tìm, chạm để chép, tải CSV, thu hồi có xác nhận), bảng lượt nhận. Hộp thoại tạo/sửa một màn; không câu hướng dẫn thừa.
- `AdminGiftcodeEndpoints` (`/api/admin/giftcodes…`): đọc cần phiên — **danh sách mã, CSV và lượt nhận (có chữ mã) cần superadmin** (mã chưa hết
  lượt là tiền cho bất kỳ ai gõ; soát vòng 1 phát hiện 4, vòng 2 phát hiện 1); ghi cần superadmin + CSRF, mỗi lần ghi một dòng `audit.event`
  (`giftcode.campaign.create|status|change`, `giftcode.codes.add`, `giftcode.code.revoke`; lần bấm phát lại không kiểm toán lần hai).
- `GiftcodeAdmin` (vai `backoffice_app`): ghi qua hàm `SECURITY DEFINER` chủ `giftcode_admin` (NOLOGIN, không thành viên hai chiều, chỉ quyền
  cột cần); đọc qua hàm chủ `admin_board_reader` (đọc theo tên cột, không bao giờ `secret`/`request_hash`); `backoffice_app` không đọc bảng nào.
  Đầu ngày nghiệp vụ cho "hôm nay" tính ở C# (`BusinessCalendar`). Tự làm mới: danh sách 15 s, chi tiết 10 s (trong 60 lượt/phút của admin host).

## 10. Đối soát (`LedgerReconciler.Giftcode.cs`)

1. `GiftcodePaidAsItsRedemptionSays` — mỗi giao dịch tham chiếu 36 (đọc theo chỉ mục tham chiếu) là coin issue đúng **hai** bút toán: `coin_issuance`
   −X và **ví chính của chính người nhận** +X, người nhận **kind 1**, khoá `giftcode:<code>:<player>` khớp **một** lượt nhận (mã = reference_id,
   đúng người, đúng số); mỗi lượt nhận có giao dịch của nó; **không giao dịch nào mang khoá `giftcode:…` dưới tham chiếu khác** (đọc tiền tố
   trên chỉ mục của khoá, cột `COLLATE "C"`; soát vòng 1, phát hiện 7).
2. `GiftcodeCountersAreItsRedemptions` — `used`/`paid` của chiến dịch và `used` của mã = đếm/cộng lượt nhận.
3. `GiftcodeWithinItsLimits` — trên chính các lượt nhận: không quá tổng lượt, ngân sách, lượt/mã, mã/người; số tiền trong khoảng của chiến dịch;
   chỉ người (kind 1); mã đích danh do đúng chủ nhận. (Lượt/ngày không kiểm ở đây: cần ngày nghiệp vụ.)

Mỗi kiểm tra có bài "hỏng" riêng (`GiftcodeReconciliationTests`, 10 kiểu hỏng, mỗi kiểu chỉ đúng kiểm tra của nó đỏ) — giữ như phép đột biến.
**Không nén P7b tham chiếu 36**: `LedgerCompactor` chỉ nén các loại nó liệt kê; giftcode không ở đó.

## 11. Các bước + hiện vật

| # | Bước | Hiện vật |
|---|---|---|
| 1 | Phần thuần: `GiftcodeCodes`, `GiftcodeAmount`, `GiftcodeRules`, `GiftcodeWords` | `GiftcodePureTests` (chuẩn hoá, sinh mã, số rút tất định + phủ đều + ghim, thứ tự lý do, chữ nguyên văn) |
| 2 | V520 + V521 + EF 20261127100000/101000 + `LedgerReferenceKind.Giftcode = 36` | migrate DB mới; `GiftcodeSchemaTests` (vai NOLOGIN, thành viên hai chiều, chủ + SECURITY DEFINER từng hàm, EXECUTE chỉ backoffice_app, bất biến kể cả chủ DB, trần là CHECK, runtime chỉ bộ đếm, admin host không đọc bảng/bí mật) |
| 3 | `GiftcodeStore` + lệnh POST | `GiftcodeStoreTests` (nhận + thư + outbox, phát lại, số rút, 10 điều kiện, 5 trần, lần sai theo người/địa chỉ/hết cửa sổ/tự dọn, đích danh, **đua**: hai người lượt cuối ×10, một người 4 yêu cầu ×10, cùng lúc lệnh cộng tiền admin; huỷ giữa chừng); `GiftcodeEndpointContractTests` (JSON web/native, kể lại, không đúng, thân không phải JSON, token lạ ⇒ 500 trước khi đọc gì); bài paygate cũ đổi POST sang lệnh khác |
| 4 | Đối soát 3 kiểm tra | `GiftcodeReconciliationTests` (sạch + 10 kiểu hỏng) |
| 5 | Admin: `GiftcodeAdmin` + endpoint + trang | `GiftcodeAdminTests` (lần bấm phát lại, xung đột, mã gõ trùng, không phải người, đặt tên hai lần, trần dưới số đã dùng, đổi không chạm tiền, đọc), `GiftcodeEndpointTests` (HTTP thật, đăng nhập TOTP thật, CSRF, CSV); SPA `npm run build` sạch |
| 6 | e2e client thật (`e2e/giftcode-local.mjs` + `giftcode-flow.mjs`) | **PASS 33/33**, đối soát của worker sạch: admin tạo "Lì xì Tết" trên trang, người chơi gõ "tet 2027" ở tab Giftcode ⇒ popup đúng chữ, số dư +50.000, thư; gõ lại ⇒ "đã nhận rồi" đúng giờ; mã sai ⇒ toast; trang admin tự hiện lượt nhận; lô 3 mã ngẫu nhiên tạm dừng ⇒ "tạm dừng", tiếp tục ⇒ số bội 1.000 trong khoảng; quét chữ |
| 7 | Soát đối kháng 2 vòng (đường tiền), đột biến trên mã cuối, NHAT-KY, bảng thuật ngữ | vòng 1: 1 quan trọng + 6 nhỏ, vòng 2 (soi bản vá): 1 quan trọng + 5 nhỏ — đã sửa, mỗi sửa có bài; vòng 2 phát hiện 5 chấp nhận (§4). Đột biến: xem NHAT-KY |

Ghi chú e2e: bản build client mặc định `C:\SourceCode\Client\build\web-mobile` (25/11) không đăng ký được qua popup trong bộ chạy (bộ `naprut-local`
cũng hỏng ở đúng bước đó — môi trường, không phải giftcode). Flow giftcode tạo người chơi qua `/id` rồi đăng nhập bằng **popup đăng nhập của
client**; phần được kiểm (tab Giftcode) đi trọn bằng client thật.
