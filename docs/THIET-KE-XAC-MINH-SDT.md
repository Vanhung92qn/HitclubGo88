# Xác minh số điện thoại qua bot Telegram — phân tích (Pha 0)

Ngày: 2026-11-24 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế xác minh SĐT của làn `account/phone-telegram`. Lead soát Pha 0 ĐẠT, điều kiện ở §16;
chủ chốt Q1–Q4 và đổi cách đặt token sang trang admin (§16 điểm 10). Pha 1a–1e LÊN PROD 25/11 (merge `b60ec802`); bot CHẠY trên prod từ 25/11.
1f (get-bid `telegramBot`) + lời bot Telegram HTML (§11) LÊN PROD 25/11 (merge `430ea836`). Vá client #63 và #63b (§2.6, §2.7) PHÁT HÀNH
25/11 (release `594955fd771aee36`). Pha 2 (admin xem/gỡ SĐT, V491, §9.1) LÊN PROD 25/11 (merge `49192e26`). Link riêng của bot + email không
xác thực (V492, vá #64, §2.8, §2.9) xong 25/11 trên nhánh `account/phone-deeplink`, chờ lead gộp: server lên trước, client sau.

Làn: worktree `H:\game-phone-telegram`, nhánh `account/phone-telegram` (cắt từ `6b1ccb7c`). Số giữ cho làn: SQL V490–V499, mốc EF
`20261124100000` trở đi (đã so `origin/main` 24/11: mới nhất là V487 · `20261123170000_LobbyAutoMail`). Không AccountKind / RefKind mới —
tính năng không chạm tiền.

🔴 **Dòng Hitclub + Go88 (repo này), 2026-12-27 — gói 4 của phiếu 03 đợt 4.** Tệp này viết cho client Sunwin (popup KHSP/OTP, V490–V492).
Ở đời B, popup kích hoạt là `T613/PopupActivePhone.ts` và hai đường REST là `/api/pay/phone/{send-otp,verify-otp}` — hợp đồng dây ở
`cong/go88/HOP-DONG-DANG-NHAP.md` §2.12. Phần **giữ nguyên** ở đây: bảng `identity.phone_link` / `phone_code` / `phone_request` /
`phone_event`, `PhoneStore`, bot long polling trong worker (§4), trang admin *Bot Telegram*, khoá `TELEGRAM_BOT_KEY`, câu chữ §11. Phần
**đổi** ở V824: số điện thoại chỉ có MỘT nhà là `identity.phone_link`, nên hai cột `telegram_user_id` / `telegram_chat_id` của bảng ấy (và
`phone_event.telegram_user_id`) **nhận null** khi mã đến qua Hộp thư thay vì qua bot — cùng null hoặc cùng có, không bao giờ nửa vời — và
`identity.admin_unlink_phone` ghi `notice = 2` khi không có chat để báo. "Một số ↔ một tài khoản" vẫn là `uq_phone_link_phone`, nay phân xử
cả cuộc đua giữa hai đường.

Viết tắt (dưới `Client/assets/`): **KHSP** `base-popup/_restored_scripts/r000/KichHoatSDTPopup.ts` · **OTP** `base-popup/_restored_scripts/r000/OTPPopup.ts`
· **PP** `base-popup/_restored_scripts/r001/ProfilesPopup.ts` · **GHN** `base/_restored_scripts/r001/GameHTTPNetwork.ts` · **GCM**
`base/_restored_scripts/r000/GameConfigManager.ts` · **LVC** `lobby/_restored_scripts/r002/LobbyViewController.ts` · **TVC**
`base-tableview/_restored_scripts/r000/TableViewController.ts` · **BV** `lobby/_restored_scripts/r001/BannerView.ts`. Đường dẫn server tính từ
`backend/src/`.

**Mục lục:** 1 Kết luận nhanh · 2 Hợp đồng client · 3 Luồng người chơi · 4 Thiết kế bot (A/B) · 5 Mạng · 6 An toàn · 7 Dữ liệu ·
8 `ph` trên dây · 9 Admin · 10 Test và đột biến · 11 Câu chữ (nháp) · 12 Câu hỏi cho chủ · 13 Việc chủ tự làm · 14 Chia pha · 15 Để sau ·
16 Điều kiện của lead.

---

## 1. Kết luận nhanh

- **Server chạy được với client hiện tại** (không vá): client có sẵn đủ luồng Kích hoạt (`getOTPCode` type 1 ⇒ popup OTP ⇒ `activePhone`),
  Hủy (`getOTPCode` type 2 ⇒ popup OTP ⇒ `deactivePhone`), hồ sơ đọc `ph` của USER_INFO; người chơi thấy hướng dẫn bằng chữ (tên bot `@…`).
- **Chủ muốn nút "Lấy OTP" bấm là nhảy sang bot** (24/11) ⇒ vá client #63 **dùng lại popup Kích hoạt SĐT** (đổi chữ nút, mở bot Telegram ngay
  trong lần bấm), không làm prefab mới — §2.6. Server không đổi gì cho vá này ngoài một khoá get-bid.
- **Bot chạy long polling trong worker** (phương án B, §4): không mở route công khai, không đụng Caddy; một poller nhờ khoá tư vấn PostgreSQL
  (mẫu `SlotBotDriver`); không xử lý trùng nhờ bảng `update_id`.
- **Mã kích hoạt do bot phát** khi người chơi chia sẻ **số của chính mình** (`contact.user_id == from.id`). Game chỉ ghi "tài khoản này muốn số
  X"; mã bot phát cho X dùng được ở tài khoản nào có yêu cầu với X — mà chỉ chủ số mới thấy mã.
- **Mã hủy do Api gửi thẳng** tới chat đã liên kết (`sendMessage`), và chỉ trả `status 0` khi Telegram trả `ok: true` (rule 19). Bị chặn bot
  ⇒ nói thật.
- **Một số ↔ một tài khoản bằng UNIQUE** trong DB; bot game (kind 2/3) không thể có số, cũng bằng ràng buộc.
- **Mạng đã kiểm thật:** VPS và mạng docker `platform_backend` (mạng của api/worker) tới được `api.telegram.org` qua IPv4 (§5).
- **`ph` gửi dạng đã che** (`*****` + 5 số cuối), đúng thứ hồ sơ hiện — người chơi không thấy khác gì (§8).

---

## 2. Hợp đồng client (đã đối chiếu JS gốc `Client/_reference_original_js/base-popup.js`)

### 2.1 Lệnh

Mọi lệnh đi `GET` tới `services.paygate` (`/gw/paygate/`, là `GameConfigManager.CTTdomainURL`), kèm access token thô trong
`Authorization` (GHN:154). Hậu tố `?command=` (GCM:166).

| Lệnh | Client gọi khi | URL client dựng | Tham số |
|---|---|---|---|
| `getOTPCode` type 1 (ACTIVATE) | bấm "KÍCH HOẠT" trong popup Kích hoạt SĐT, ô số không rỗng (KHSP:42-47) | `?command=getOTPCode&type=1&phone=<chuỗi gõ>` (GCM:862-866 + GHN:25-30) | `phone` **không URL-encode** (GHN:28): `+84…` tới server thành `" 84…"` (dấu `+` trong query là khoảng trắng) |
| `getOTPCode` type 2 (DEACTIVATE) | bấm "Hủy SĐT" rồi xác nhận "Bạn có chắc chắn muốn hủy số điện thoại này?" (PP:379-389) | `?command=getOTPCode&type=2` | **không** kèm số (GHN:28 chỉ thêm `phone` cho type 1) |
| `activePhone` | bấm gửi trong popup OTP sau type 1 (OTP:72-95) | `?command=activePhone&otp=<mã gõ>` (GCM:880-884) | `otp` = chuỗi gõ, không encode |
| `deactivePhone` | bấm gửi trong popup OTP sau type 2 | `?command=deactivePhone&otp=<mã gõ>` (GCM:874-878) | như trên |

Ô nhập: số điện thoại `inputMode` 2 (NUMERIC), tối đa 15 ký tự (`base-popup/data/prefabs/popup/kichHoatSDTPopup.prefab`, EditBox
`lb_edit_box_sdt`); mã OTP NUMERIC, tối đa 15 (`otpPopup.prefab`, `lb_edit_box_otp`). Các type 3–8 của `OTPcode` (`base/_restored_scripts/r000/Define.ts:1115-1124`)
giữ "chưa hỗ trợ" (§15).

### 2.2 Client đọc gì từ câu trả lời

Thân `{status, data}`, HTTP 200 (HOP-DONG-TAI-KHOAN-SANH §0). Xử lý chung của `sendGET` (GHN:109-158): `status 500` ⇒ refreshToken rồi gửi lại
**cùng URL** (tối đa 4 lần); `503` ⇒ toast bảo trì; HTTP lỗi ⇒ toast "Có lỗi xảy ra khi kết nối…".

| Câu trả lời của | `status 0` | `status` khác 0 và 500 |
|---|---|---|
| `getOTPCode` type 1 | popup Kích hoạt **đóng**, mở popup OTP với câu `data.message` làm hướng dẫn (KHSP:75-81) | toast `data.message` (KHSP:82-85), popup Kích hoạt vẫn mở |
| `activePhone` | toast thành công `data.message` (kiểu `noti_succeed`) và `phoneNumber = data.phone \|\| số đã gõ` (KHSP:56-64) | toast `data.message` (KHSP:65-68) |
| `getOTPCode` type 2 | mở popup OTP với `data.message` (PP:409-418) | toast `data.message` (PP:419-422) |
| `deactivePhone` | toast thành công `data.message`, `phoneNumber = ""` (PP:396-402) | toast `data.message` (PP:403-406) |

🔴 **Popup OTP tự đóng ngay sau khi gửi mã** (OTP:90-92: `sendGET(...)` rồi `t.hide()`), bất kể kết quả. Gõ sai ⇒ toast lỗi và popup đã đóng ⇒
người chơi phải bấm Kích hoạt / Hủy lại từ đầu. Thiết kế phải cho lần bấm lại **không** làm mất mã còn hạn (§3.4).

Popup OTP (OTP:107-131) được gọi với ảnh `null`, mã QR `null` (KHSP:79, PP:416) ⇒ chế độ chữ: chỉ `lbl_messge_1` (650 × 80, chữ 24,
`RESIZE_HEIGHT`) + ô mã + nút gửi. Câu hướng dẫn nên ≤ 2 dòng (~90 ký tự) để không đè ô mã — kiểm bằng ảnh chụp e2e.

### 2.3 Mọi chỗ ghi / đọc `GameConfigManager.phoneNumber` (khởi tạo `""`, GCM:156)

| Chỗ | Ghi / đọc | Ghi chú |
|---|---|---|
| LVC:2201-2218 | **ghi** `= ph` của cmd 100 trên socket sảnh | |
| TVC:463-474 | **ghi** `= ph` của cmd 100 khi đang ở màn bàn | cùng socket sảnh, `handleMessage` của màn hiện tại |
| KHSP:64 | **ghi** `= data.phone \|\| số gõ` sau `activePhone` | |
| PP:402 | **ghi** `= ""` sau `deactivePhone` | |
| KHSP:92 | đọc: có số ⇒ tiêu đề "Đổi SĐT", câu "Vui lòng nhập SĐT muốn đổi" | |
| PP:425-446 `setProfiles` | đọc (qua tham số): che mọi ký tự trừ 5 cuối (PP:432-437); có số ⇒ hiện số + nút "Hủy SĐT", ẩn "Kích hoạt" (PP:440-445) | `.length` trên giá trị ⇒ `ph` phải là **chuỗi** |
| LVC:531, `base-tableview/_restored_scripts/r000/TopHeaderPopup.ts:57` | đọc: truyền vào `showProfilePopup` ⇒ `fetchInfo` ⇒ `setProfiles` | |
| PP:385 | đọc: truyền vào `sendGetOTP(DEACTIVATE…)` — GHN bỏ qua | |
| PP:454-464 `refresh` | đọc, hiện **nguyên chuỗi** | **mã chết**: không chỗ nào gọi `refresh()` của hồ sơ (các `refresh()` của PopupController :244, :1165 là của popup cài đặt / tin nhắn); hồ sơ chỉ mở qua `fetchInfo` (PopupController:615-627, TVC:134-135) |
| BV:322 | đọc: banner `banner_activate` bị bỏ khi đã có số hoặc gold > 100.000 | |

"Đổi SĐT" (KHSP:92) **gần như không tới được**: popup Kích hoạt chỉ mở từ nút "Kích hoạt" của hồ sơ (PP:365-368, nút ẩn khi đã có số) hoặc
từ banner `banner_activate` (BV:140-144) — mà banner chỉ có khi `fetchBanner` trả mục đó; server trả rỗng (`Platform.Api/Lobby/LobbyEndpoints.cs:86`).
Trong JS gốc chỉ có một lời gọi `showActivePhonePopup()` ngoài lớp popup (`base-popup.js`, nút hồ sơ). ⇒ Đổi số thực tế = Hủy rồi Kích hoạt
lại; server vẫn phải trả lời type 1 khi tài khoản đã có số (tab cũ, banner sau này) — chủ chọn cách ở §12 Q1.

### 2.4 Mọi khung USER_INFO (cmd 100) và ô `ph`

Chỉ hai chỗ ghi `phoneNumber` từ `ph` (LVC, TVC — đều là socket sảnh). Các bộ đọc cmd 100 khác **không** đụng `phoneNumber` (grep `phoneNumber`
toàn `Client/assets` chỉ ra các dòng ở §2.3): `NetworkStandaloneBrigde.ts:184` và `MiniGameNodeController.ts:887` đọc `ph` rồi bỏ; Dual
(`dual/_restored_scripts/r000/DualSocket.ts:107`) phát `ON_DUAL_USER_INFO` cho Tứ Linh (`XocDiaTuLinhGameView.ts:465`) và Bầu Cua Lộc Thú
(`BauCuaController.ts:504`) — chỉ lấy tên, tiền, ảnh.

| Khung server | `ph` hiện | Ai ghi vào `phoneNumber` | Làm gì |
|---|---|---|---|
| `Platform.GameHost/Realtime/ServerFrames.cs:39-58` (`ph` :48), gọi ở `SocketSession.cs:732` (trang Live 305/306) và `:740` (sảnh) | `""` | LVC, TVC | **mang số đã che** của phiên (§8) |
| `Platform.Protocol/XocDia/TuLinh/XocDiaTuLinhFrames.cs:100-110` (`ph` :108) | `""` | không ai | mang **cùng giá trị** (rẻ: cùng `Session`) — để mọi khung có `ph` nói một điều |
| `Platform.Protocol/Aviator/SunPhung/AviatorSunPhungFrames.cs:288` · `Platform.Protocol/Qilin/QilinFrames.cs:23` | không có `ph` | không ai | giữ nguyên (không thêm ô client không đọc) |
| `PokerFrames.cs:402`, `XiDachFrames.cs:571` | `ph` là **bài / tay đã xét**, không phải SĐT | — | không đụng |

### 2.5 Câu chữ client tự hiện

"Vui lòng nhập số điện thoại" (KHSP:46) · "Kích Hoạt SĐT" / "Vui lòng nhập SĐT của bạn" / "Đổi SĐT" / "Vui lòng nhập SĐT muốn đổi" (KHSP:88-96) ·
"Bạn có chắc chắn muốn hủy số điện thoại này?" (PP:380) · "Vui lòng nhập mã OTP." (OTP:93) · tiêu đề "Xác Thực OTP" (otpPopup.prefab) · banner
"Admin khuyến khích bạn nên kích hoạt sđt để bảo vệ tài khoản…" (BV:142) · "Không thể lấy thông tin người chơi mới!" (GHN, hết 4 lần refresh).

### 2.6 Vá client #63 — nút "Lấy OTP" mở bot Telegram (chủ yêu cầu 24/11; số vá do lead cấp khi gộp)

Chủ: *"popup hiện tại thiết kế cho SMS trước kia … nên có ô nhập số điện thoại, rồi nút lấy OTP, ấn vào nhảy qua bot Telegram"* — giao agent
quyết cách làm.

**Quyết định: dùng lại popup Kích hoạt SĐT, không làm popup mới.** Popup này đã đúng là "ô nhập số + một nút" (KHSP:27-34, prefab
`kichHoatSDTPopup.prefab`); popup mới nghĩa là dựng prefab bằng tay trong Cocos Creator — rủi ro uuid / tên thuộc tính (CLAUDE.md §7) mà người
chơi không thấy hơn gì. Nhập mã vẫn ở popup OTP có sẵn.

| Chỗ | Vá | Lý do |
|---|---|---|
| KHSP `show()` (:88-96) | nút đổi chữ "KÍCH HOẠT" ⇒ **"LẤY MÃ OTP"**; câu mặc định dưới tiêu đề ⇒ "Nhập SĐT rồi bấm Lấy mã OTP. Telegram sẽ mở bot để gửi mã cho bạn." (khi làm 1f: bỏ `@{bot}` và câu "Chia sẻ số" để câu nằm gọn trong hai dòng của nhãn 620 px — bot tự hiện nút Chia sẻ, popup OTP nêu `@bot`) | người chơi biết bước kế là Telegram |
| KHSP nút (:42-47) | khi có tên bot: **trong chính lần bấm** mở `https://t.me/<bot>?start=otp` bằng `window.open(…, "_blank")`, rồi gửi `getOTPCode` như cũ | trình duyệt chỉ cho mở cửa sổ mới **trong** cử chỉ người dùng; mở sau khi XHR trả lời sẽ bị chặn trên di động. `location.href` (cách BV:88-92 mở link) bị loại: rời trang game |
| `lobby/_restored_scripts/r002/BEConfigLoaderView.ts:402-404` (chỗ đọc `use2FA` của get-bid) | đọc thêm khoá `telegramBot` (chuỗi, tên bot không `@`) vào `GameConfigManager` | client cần tên bot **trước** lần bấm. Server gửi `""` khi tính năng đóng ⇒ client không mở gì, luồng chữ như cũ |
| popup OTP | không vá; câu `data.message` của server đã nói mở Telegram, bấm Chia sẻ số, nhập mã | |

- Tham số `start=otp` cố định, **không** mang dữ liệu: bot chỉ cần hiện nút Chia sẻ số; mã vẫn phát theo số đã xác minh (§3). Không thêm trạng
  thái server nào cho vá này.
- Hủy SĐT không vá: mã do server gửi vào chat, người chơi tự mở Telegram (câu `data.message` nói rõ).
- Không mở được Telegram (máy tính không cài, trình duyệt chặn) ⇒ người chơi vẫn đọc được `@tênbot` trong câu hướng dẫn của popup OTP.
- 🔴 **Phải kiểm trên máy thật**: Cocos có phát sự kiện bấm nút **đồng bộ trong** sự kiện chạm của DOM không (nếu phát ở khung hình sau thì Safari
  iOS chặn `window.open`). e2e Chromium kiểm được một phần; chủ thử trên iPhone + Android. Không đạt ⇒ phương án lùi: bấm lần một hiện link, bấm lần
  hai mới mở (luôn trong cử chỉ).
- Vá nhỏ ⇒ **chờ gói** cùng #60i, #61, #62 tới lần build client lớn kế tiếp (trừ khi lead/chủ muốn build sớm). Server Pha 1 chạy đúng cả trước lẫn
  sau vá. Ghi `docs/VA-CLIENT.md` khi làm.

### 2.7 Vá client #63b — popup OTP không tự đóng, nút "MỞ TELEGRAM" (chủ yêu cầu 25/11, sau khi thử bot thật; lead cấp số)

- **Lỗi chủ gặp**: đang ở popup "Xác Thực OTP", sang app Telegram lấy mã rồi quay lại thì popup đã đóng, lần nào cũng vậy.
  - Nguyên nhân: khi trang quay lại, socket sảnh và socket minigame đăng nhập lại. Mỗi lần đăng nhập, sảnh gọi `hideOTPPopup()`
    (LVC:1729/1745 trong `onLoggedIn`, LVC:1896 trong `onMinigameLoggedIn`). Lời gọi đó vốn để đóng popup OTP của màn đăng nhập.
  - Sửa: `PopupController.hideOTPPopup` chừa lại popup có `OTP_URL` là `activateAccURL()` hoặc `deactivateAccURL()`
    (`OTPPopup.isPhoneOTP`).
  - Popup được giữ lại vẫn gửi mã bằng token mới nhất: GHN:154 đọc `serverAccessToken` lúc gửi, URL của popup không chứa token.
- **Nút "MỞ TELEGRAM"** cạnh OK (chủ chọn "cạnh nút OK"), chỉ hiện khi popup dành cho mã SĐT và get-bid có tên bot (#63).
  - Nút là bản nhân của OK làm bằng mã, không sửa prefab. `clickEvents` của bản nhân được xoá, nên nút không bao giờ gửi mã.
  - Nút là con của OK: layout dọc dời OK thì nút đi theo. OK dịch sang phải để cặp nút nằm giữa, và trở về chỗ cũ với mọi loại OTP khác.
  - Kích hoạt mở `t.me/<bot>?start=otp`; Hủy SĐT mở `t.me/<bot>` (mã hủy đã nằm trong chat đó). Từ #64: `?start=<mã link>` (§2.8).

### 2.8 Link riêng của mỗi yêu cầu — bot chào đúng tài khoản (V492 + vá client #64; chủ chốt 25/11)

Chủ thử gói `594955fd771aee36` và chốt: "LẤY MÃ OTP" chỉ gửi số và mở popup Xác thực OTP; chỉ nút "MỞ TELEGRAM" mới sang Telegram; vào bot
bằng nút đó thì bot chào tên tài khoản; người chơi tự tìm bot thì như cũ. Hỗ trợ cả hai đường.

- **Mã link** (`PhoneStarts`): 24 byte RNG mật mã, viết base64url ⇒ 32 ký tự `A–Z a–z 0–9 _ -` (Telegram cho tối đa 64). Mỗi lần
  `getOTPCode` type 1 cấp một mã mới, kể cả khi giữ lại yêu cầu cũ cùng số. Mã đi trong câu trả lời (`data.telegramStart`) và KHÔNG đi đâu
  khác, không vào log. DB chỉ giữ `phone_request.start_hash` = SHA-256 của 24 byte. `/start` tìm yêu cầu qua chỉ mục UNIQUE
  `uq_phone_request_start`, không so chuỗi trong C#.
- **`/start <mã>`** (`PhoneStore.OpenStartAsync`): một `UPDATE … SET telegram_user_id = <người mở> … WHERE start_hash = $1 AND state = 0 AND
  expires_at > now RETURNING display_name, phone`, cùng giao dịch với việc nhận update (rule 18: số dòng quyết định). Có dòng ⇒ bot chào
  "Xin chào <tên>! Bạn đang xác minh số 09•••••678 …" + nút Chia sẻ số. Không có ⇒ "Link này đã hết hạn hoặc đã dùng rồi…" + nút Chia sẻ số.
  `/start`, `/start otp` (client chưa có #64) và chữ khác ⇒ lời chào cũ.
- **Người mở sau cùng thắng** (chủ ý, lead hỏi 25/11): B mở link của A thì B được chào bằng tên A (chỉ ai cầm link mới thấy, game chỉ đưa
  link cho trang của A). Link của A KHÔNG bị đốt: A mở lại thì gắn về A. Mở link không cho mã của số A: mã vẫn chỉ phát cho chủ số
  (`contact.user_id == from.id`, §6.2). B chỉ chia sẻ được số của chính B.
- **Chia sẻ số sau khi mở link** (`IssueLinkCodeAsync`): tìm yêu cầu còn mở mà người chia sẻ mở link sau cùng (khoá dòng: yêu cầu trước mã,
  cùng thứ tự với `activePhone`).
  - Khác số đã nhập trong game ⇒ "Số Telegram của bạn khác số đã nhập trong game" + hai số đã che, KHÔNG phát mã (mã đó cũng không dùng được
    cho yêu cầu này).
  - Trùng số ⇒ phát mã như cũ; lời mã thêm dòng "👤 Tài khoản: <tên>". Cùng giao dịch, `start_hash = NULL`: link đã cho mã thì hết mở.
    Yêu cầu vẫn mở cho mã; người chơi chia sẻ lại không cần link.
  - Không mở link ⇒ như trước V492 (mã theo số, mọi tài khoản đã xin số đó dùng được).
- **Vá client #64**:
  - KHSP không mở Telegram trong lần bấm nữa; chữ dưới tiêu đề "Nhập SĐT rồi bấm Lấy mã OTP. Mã gửi qua bot Telegram.";
  - `activateCallback` giữ `data.telegramStart` (chỉ khi đúng dạng 32 ký tự) vào `GameConfigManager.telegramStart`;
  - `OTPPopup.openTelegramBot` mở `t.me/<bot>?start=<mã>`, hoặc `?start=otp` khi server không gửi mã.
- **Thứ tự lên prod**: server trước (client cũ bỏ qua ô mới; nút #63b vẫn mở `?start=otp`), rồi gói client có #64.

### 2.9 Email lưu thẳng, không mã (V492 + vá client #64; chủ chốt 25/11: "người dùng điền email, game ghi nhận, không cần xác thực")

- `ActiveEmailPopup` gửi `POST /id {command:"registerEmail", email}` kèm `Authorization` (GHN `sendPOST`). Server
  (`IdentityEndpoints`, `EmailAddresses.Normalize`): cắt khoảng trắng, đuôi tên miền viết thường, ≤ 254 ký tự, ≤ 64 trước `@`, tên miền gồm
  các nhãn `[a-z0-9-]` cách nhau một dấu chấm, đuôi ≥ 2 chữ. CHECK `ck_player_email_form` của DB nói đúng điều đó.
  - Sai dạng ⇒ status 1 "Địa chỉ email không hợp lệ!" (đúng lời của client).
  - Hết phiên ⇒ status 1 "Phiên đăng nhập đã hết, vui lòng đăng nhập lại.".
  - Được ⇒ status 0 "Đã lưu email của bạn." Nhập lại thì thay email cũ. Chỉ tài khoản người (FK `(player_id, kind=1)`).
- Bảng `identity.player_email` (PK `player_id`). Email đầy đủ không vào log, không lên dây.
- **cmd 100 thêm ô `em`** = email đã che như `StringUtils.maskEmail` (`a***z@gmail.com`; `""` khi chưa có), đọc ở mỗi LogIn socket cùng câu
  với `ph`. Client gốc chỉ lấy email từ JWT, mà `wsToken` không phải JWT ⇒ trước #64 hồ sơ không bao giờ hiện email.
- **Vá client #64**: `registerEmail` status 0 ⇒ `GameConfigManager.email = maskEmail(email)`, không mở `OTPMailPopup`; LVC USER_INFO đọc `em`
  khi khung có ô đó (khung cmd 100 của Aviator, Kỳ Lân, Tứ Linh không có `em` ⇒ không xoá).
- Hồ sơ client ẩn `btn_change_email` (bản gốc) ⇒ đã có email thì người chơi không đổi được từ game. Muốn mở nút đổi là việc người chơi thấy
  ⇒ chủ chọn sau. `verifyEmail` / `sendEmailOTP` vẫn "chưa hỗ trợ".

---

## 3. Luồng người chơi (game ⇄ bot)

### 3.1 Khái niệm

- **Yêu cầu kích hoạt** (`PhoneRequest`): tài khoản T muốn số X; tạo ở `getOTPCode` type 1; sống 15 phút; mỗi tài khoản một yêu cầu đang mở.
- **Mã kích hoạt** (`PhoneCode`, mục đích *gắn*): bot phát cho số X **khi chủ số chia sẻ số của chính mình**; 6 số, sống 5 phút, dùng một lần;
  mỗi số một mã sống (mã mới thay mã cũ).
- **Mã hủy** (mục đích *gỡ*): Api phát cho tài khoản T đang có liên kết, gửi tới chat Telegram đã liên kết; sống 5 phút, dùng một lần.
- **Liên kết** (`PhoneLink`): tài khoản ↔ số ↔ người dùng Telegram + chat. UNIQUE trên số.

`activePhone(mã)` thành công khi: T có yêu cầu đang mở với số X, X có mã gắn còn sống, mã khớp ⇒ trong **một giao dịch**: mã ⇒ đã dùng, yêu
cầu ⇒ xong, tạo liên kết (UNIQUE quyết nếu hai tài khoản đua), ghi nhật ký.

### 3.2 Luồng chuẩn (game trước)

1. Hồ sơ ⇒ "Kích hoạt" ⇒ gõ `0912345678` ⇒ KÍCH HOẠT ⇒ `getOTPCode&type=1&phone=0912345678`.
2. Server chuẩn hoá số (§6.3), mở yêu cầu (T, 84912345678) ⇒ `status 0`, câu hướng dẫn: *"Mở bot @TenBot trên Telegram, bấm Chia sẻ số điện
   thoại rồi nhập mã 6 số bot gửi vào đây."* ⇒ popup OTP mở. (Sau vá #63, cùng lần bấm đã mở `t.me/TenBot?start=otp`.)
3. Telegram: `/start` (hoặc `/start otp`) ⇒ bot chào + bàn phím một nút "📱 Chia sẻ số điện thoại" (`request_contact`). Bấm ⇒ bot nhận `contact`.
4. Bot kiểm `contact.user_id == from.id`, chat riêng, số Việt Nam, giới hạn tần suất ⇒ phát mã ⇒ gửi *"Mã xác minh: 123456 …"*.
5. Người chơi gõ mã ⇒ `activePhone&otp=123456` ⇒ `status 0` "Kích hoạt SĐT thành công.", `data.phone` = số đã che ⇒ hồ sơ hiện số.
6. Không gửi tin "Đã gắn số" vào Telegram. Lead chỉ cho phép tin này nếu nó không làm chậm hay đổi câu trả lời; bỏ hẳn là đơn giản nhất,
   và người chơi đã thấy toast thành công trong game.

### 3.3 Các ca

| Ca | Xử lý |
|---|---|
| **Chia sẻ với bot trước, bấm trong game sau** | bot luôn phát mã khi nhận số hợp lệ (không cần yêu cầu có sẵn) ⇒ người chơi vào game, gõ số, nhập mã còn hạn ⇒ được. Quá 5 phút ⇒ bấm chia sẻ lại. Bot không bao giờ nói "chưa có yêu cầu" ⇒ không lộ gì về game. |
| **Số gõ trong game khác số chia sẻ** | yêu cầu ghi số X, bot phát mã cho Y ⇒ `activePhone` không tìm thấy mã sống của X ⇒ `status 1` *"Mã không đúng hoặc đã hết hạn. Số nhập trong game phải trùng số Telegram của bạn."* Mã gửi cho Y kèm số Y (đã che) để người chơi tự so. |
| **Mã hết hạn** | như mã sai (không nói mã từng có); bấm chia sẻ lại trong bot ⇒ mã mới. |
| **Nhập sai nhiều lần** | sai 5 lần trên một mã ⇒ mã bị huỷ; sai 10 lần trong 1 giờ trên một tài khoản ⇒ `activePhone` / `deactivePhone` từ chối tới hết giờ: *"Bạn nhập sai quá nhiều lần, vui lòng thử lại sau."* (đếm trong DB, sống qua restart). |
| **Popup OTP đã đóng sau một lần sai** (OTP:90-92) | bấm Kích hoạt lại với cùng số ⇒ yêu cầu cũ còn mở được giữ, mã còn hạn **không** bị huỷ ⇒ gõ lại đúng mã là được. |
| **Đổi SĐT khi đã có** | UI thực tế không có (§2.3). Type 1 khi tài khoản đã có số: **từ chối** (chủ chốt Q1 = A) *"Tài khoản đã kích hoạt SĐT. Muốn đổi số, hãy Hủy SĐT trước."* — giữ nguyên sức bảo vệ của Hủy (cần mã ở Telegram cũ). |
| **Hủy SĐT** | type 2 ⇒ Api phát mã hủy ⇒ `sendMessage` tới chat đã liên kết ⇒ Telegram trả `ok: true` ⇒ `status 0` *"Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây."* ⇒ `deactivePhone` đúng mã ⇒ xoá liên kết + nhật ký ⇒ `status 0` "Hủy SĐT thành công.". |
| **Đã chặn / xoá bot** | `sendMessage` trả 403 (*bot was blocked by the user*) hoặc 400 (*chat not found*) ⇒ huỷ mã vừa phát ⇒ `status 1` *"Không gửi được mã tới Telegram: bạn đã chặn hoặc xoá bot @TenBot. Mở bot, bấm Bắt đầu rồi thử lại."* — không bao giờ nói "đã gửi". |
| **Không rõ đã gửi chưa** (hết thời gian chờ, mạng đứt giữa chừng) | huỷ mã ⇒ `status 1` *"Chưa chắc mã đã tới Telegram, vui lòng thử lại sau ít phút."* (client chỉ mở ô mã khi `status 0` ⇒ không thể "mở mà không hứa"). |
| **Mất Telegram** | không tự hủy được ⇒ admin gỡ hộ (Pha 2, §9). |
| **Số đã gắn tài khoản khác** | game **không nói** ở bước gõ số (chống dò, §6.6). Chủ số chia sẻ với bot ⇒ bot nói thật với chính chủ: *"Số này đang dùng cho một tài khoản game. Muốn dùng cho tài khoản khác, hãy Hủy SĐT ở tài khoản cũ trước."* và không phát mã. Hai tài khoản đua cùng số trống ⇒ UNIQUE quyết, bên thua nhận *"Số điện thoại này đã được dùng cho tài khoản khác."* (chỉ người cầm mã — tức chủ số — thấy câu này). |
| **Người chơi gõ số người khác** | yêu cầu mở rồi hết hạn; chủ số không bao giờ bị nhắn (bot không chủ động nhắn ai khi kích hoạt). |
| **Tài khoản bot game (kind 2/3)** | không có phiên đăng nhập web; dù vậy ràng buộc DB cấm liên kết (§7). |

### 3.4 Thứ tự lệnh và "không rõ"

- `getOTPCode` type 1 không chạm Telegram ⇒ không có trạng thái "không rõ".
- `activePhone` / `deactivePhone`: một giao dịch DB. DB không trả lời ⇒ `status 1` "Hệ thống đang bận…" (`IdentityMessages.Busy`); lần gửi lại
  của client sau `500` dùng cùng mã — mã đã dùng ⇒ kiểm "tài khoản đã có đúng liên kết này" ⇒ trả lại thành công (idempotent), không báo sai.
- `getOTPCode` type 2: phát mã (COMMIT) **rồi** gọi Telegram — không bao giờ gọi mạng khi đang giữ giao dịch. Kết quả gửi ghi lại vào dòng mã.
  - Nếu client ngắt giữa lúc gửi (`http.RequestAborted`), mã sống tới khi hết hạn hoặc bị lần Hủy kế thay. Vô hại: không ai thấy ô nhập mã
    (lead ghi nhận khi soát 1c).

---

## 4. Thiết kế bot — A (webhook) / B (long polling)

| | **A — webhook** | **B — long polling `getUpdates`** (đề xuất) |
|---|---|---|
| Đường vào | route HTTPS công khai qua Caddy, kiểm `X-Telegram-Bot-Api-Secret-Token` | không route mới; worker gọi ra ngoài |
| Hạ tầng đổi | Caddyfile + bài `DeployConsistencyTests` + `setWebhook` một lần | không |
| Ai giữ token | Api (nhận) + nơi gửi | worker (poll) + Api (gửi mã hủy) |
| Một người nhận | Telegram tự đảm bảo | cần khoá: hai `getUpdates` cùng lúc ⇒ `409 Conflict` |
| Qua deploy | Telegram tự gửi lại khi trả lỗi; Api blue/green không có (một container) | update xếp hàng ở Telegram tới 24 h; worker mới đọc tiếp |
| Trễ | tức thì | ≤ 1 vòng long poll (trả ngay khi có update) |
| Rủi ro | route công khai mới bị quét; secret thêm một bí mật | mất khoá ⇒ 409, tự lùi |

**Chọn B** (đồng ý hướng lead). Lý do chính: không mở thêm mặt tấn công công khai, không đụng Caddy (đang có luật "không access log" và bài
kiểm cấu hình), worker đã là nơi chạy các vòng một-tiến-trình (`LobbyPostingService`, `BotLoginKeeper`, `LiveIngestionService`). Bác bỏ cho B
chỉ có độ trễ — không đáng kể vì long poll trả ngay khi có tin.

### 4.1 Tiến trình nào, một poller thế nào

- **Worker** chạy `TelegramPlayerBotService` (`BackgroundService`). Worker là một container (`deploy/compose.yml:450`, không `replicas`).
- Vẫn khoá cho chắc (lệnh `docker exec` một lần, máy dev lỡ cầm token…): **khoá tư vấn phiên** trên một nguồn kết nối **không pool** — đúng
  mẫu `Platform.GameHost/Games/Slots/Bots/SlotBotDriver.cs:19-31, 79-87` (khoá `"TGPLAYER"`, kiểm còn giữ qua `pg_locks`, thử lại mỗi 15 s).
  Đóng kết nối = nhả khoá. Không dùng `game.lease` (bảng đó theo game, admin/đối soát đọc nó).
- Gặp 409 dù có khoá (webhook ai đó lỡ đặt, máy khác cầm token) ⇒ lúc khởi động gọi `deleteWebhook` một lần; vẫn 409 ⇒ nghỉ 30 s, log cảnh
  báo tối đa 1 dòng/phút.

### 4.2 Không mất, không trùng

- `getUpdates?offset=<id cuối + 1>&timeout=50&allowed_updates=["message"]`. Telegram giữ update chưa xác nhận 24 h; gọi với `offset` lớn hơn
  là xác nhận các update trước.
- Mỗi update một giao dịch: `INSERT INTO identity.telegram_update(bot_id, update_id) … ON CONFLICT DO NOTHING` (mỗi bot tự đánh số update
  của nó, nên đổi bot không đụng khoá cũ) — 0 dòng ⇒ đã xử lý, bỏ qua; rồi
  nghiệp vụ (phát mã…) ⇒ COMMIT ⇒ **sau đó** mới `sendMessage` trả lời. Restart giữa chừng ⇒ Telegram gửi lại update chưa xác nhận ⇒ khoá chính
  chặn làm lại. Bảng dọn sau 2 ngày.
- Chết sau COMMIT, trước khi trả lời ⇒ người dùng không thấy mã; bấm chia sẻ lại ⇒ mã mới thay mã cũ. Chấp nhận (mã rẻ, không tiền).
- Đọc update theo thứ tự, tuần tự (một poller, lưu lượng sandbox rất nhỏ).

### 4.3 Chỉ chat riêng, người lạ

- `chat.type != "private"` ⇒ bỏ qua. Chủ tắt "cho vào nhóm" ở @BotFather (`/setjoingroups` ⇒ Disable).
- Bot công khai: ai cũng nhắn được. Mọi người lạ chỉ có thể: nhận lời chào; chia sẻ số **của chính họ** và nhận mã cho số đó (vô hại nếu
  không có tài khoản game gõ số đó). Bot không bao giờ trả lời câu hỏi về số khác ⇒ không dò được.
- Danh bạ chuyển tiếp / gửi tay (`contact.user_id` thiếu hoặc khác `from.id`) ⇒ *"Chỉ nhận số của chính bạn…"*. Số ngoài +84 ⇒ *"Hiện chỉ hỗ trợ
  số điện thoại Việt Nam."*. Chữ khác ⇒ lời hướng dẫn (tối đa 1 lần/phút mỗi người).
- Chống xả: mỗi người dùng Telegram ≤ 20 tin xử lý/phút (quá thì im), ≤ 5 mã gắn/giờ, cách nhau ≥ 30 s.

### 4.4 Mã hủy: ai gửi, Api biết bằng cách nào

**Api gửi thẳng** `sendMessage` (gửi tin không xung đột với poller — chỉ `getUpdates` mới độc quyền). Api biết kết quả **đồng bộ** từ câu trả
lời của Telegram ⇒ trả `status 0` chỉ khi `ok: true`. Hạn chờ 10 s. Phương án khác (Api ghi đơn, worker gửi, Api thăm DB chờ kết quả) thêm một
vòng và độ trễ mà không mua được gì; hiện không có tiền lệ Api chờ worker (Api không LISTEN bus).

### 4.5 Tắt / thiếu cấu hình ⇒ ĐÓNG (rule 16)

Tính năng chỉ **mở** khi đủ cả bốn điều kiện:
1. admin đã bật ở trang "Bot Telegram";
2. đã có token;
3. worker đã thấy token của **version hiện tại** tốt (`getMe` trả lời);
4. host giữ khoá `TELEGRAM_BOT_KEY` mở được token.

Thiếu một điều kiện ⇒ ba lệnh paygate trả `status 1` *"Xác minh SĐT đang tạm đóng."*; worker không chạy poller. Mỗi host ghi một dòng cảnh báo,
không sập. `ph` vẫn hiện liên kết đã có.

---

## 5. Mạng — đã kiểm thật (24/11, chỉ đọc, không token)

| Kiểm | Kết quả |
|---|---|
| DNS trên VPS | `api.telegram.org` ⇒ `149.154.166.110` (+ IPv6 `2001:67c:4e8:f004::9`) |
| `curl https://api.telegram.org/bot/getMe` từ host VPS, 3 lần | `404 {"ok":false,"error_code":404,"description":"Not Found"}` (đúng: không token), connect 0,16 s, TLS 0,32 s, tổng ~0,48 s |
| Cùng lệnh từ mạng docker `platform_backend` (mạng của `platform-api-1`, `platform-worker-1`; container dùng một lần `curlimages/curl:8.10.1` đã có sẵn trên máy) | 3/3 lần `404`, ~0,49 s |
| IPv6 từ `platform_backend` | hỏng **ngay** (0 ms, "Could not connect") ⇒ không treo; .NET thử IPv4 |

⇒ Không cần proxy. Nếu sau này bị chặn: `Live:ProxyUrl` (`socks5://live-gost:1080`, `compose.yml:480`, chỉ worker) là đường vòng có sẵn
(`Platform.Infrastructure/Games/Live/LiveServiceCollectionExtensions.cs:223-227`) — báo lead trước khi dùng. Container api/worker không có shell
(ảnh chiseled) ⇒ kiểm từ mạng của chúng bằng container dùng một lần như trên.

---

## 6. An toàn

### 6.1 Token bot

- **Chủ đổi cách đặt token (24/11, sau khi lead duyệt Pha 0; lead đồng ý):** token **nhập ở trang admin "Bot Telegram"**, không qua `.env`.
  Đổi bot sau này cũng ở đó.
  - Token lưu **bọc AES-256-GCM** trong `identity.telegram_bot.token_sealed`. Mỗi lần bọc dùng nonce mới; dữ liệu kèm (AAD) gắn mục đích,
    nên thứ khác bọc cùng khoá không mở ra thành token (`TelegramTokenSealer`).
  - Khoá bọc là biến `.env` **riêng** `TELEGRAM_BOT_KEY` (64 hex), đưa vào admin (bọc), api và worker (mở) qua `Telegram__BotKey`. Không dùng
    chung `ADMIN_TOTP_KEY`: nếu dùng chung, api và worker (hai tiến trình phía người chơi) sẽ mở được bí mật 2FA của admin.
  - Bản sao lưu DB không lộ token. Trang admin ghi được token nhưng **không đọc lại**; chỉ hiện @username do `getMe` trả.
  - Host admin bọc token trong C# **trước** khi gọi hàm definer: hàm chỉ nhận `bytea` đã bọc, nên token thuần không bao giờ nằm trong tham số
    SQL hay log lỗi của Postgres. `audit.event` chỉ ghi "đổi token, version N".
  - Kiểm dạng token (`TelegramTokens.IsWellFormed`, `\A[0-9]{5,15}:[A-Za-z0-9_-]{30,64}\z`) ở C# trước khi bọc. Dùng `\z`, không `$`: trong
    .NET `$` khớp được trước một `
` cuối — bài test đã bắt lỗi này.
  - Khoá thiếu, sai độ dài, hoặc mở không được (vd. khoá đã đổi) ⇒ tính năng đóng, và trang admin nói "khoá không mở được token, hãy nhập
    lại token". Mất hoặc đổi khoá thì chỉ cần nhập lại token, không mất dữ liệu nào khác.
- `.env.example` chỉ có tên biến `TELEGRAM_BOT_KEY`, giá trị rỗng. Compose dùng `${TELEGRAM_BOT_KEY:-}` cho admin, api, worker.
- 🔴 **Bẫy URL**: Bot API đặt token trong đường dẫn (`/bot<token>/getUpdates`). Hiện **không host nào lọc** `System.Net.Http.HttpClient.*`
  (`Platform.Infrastructure/Hosting/PlatformHostingExtensions.cs:22-41` chỉ hạ `Microsoft.AspNetCore.Hosting.Diagnostics`), không có
  `appsettings*.json` ⇒ mức mặc định Information ⇒ log của `IHttpClientFactory` in URI (bản .NET mới chỉ che **query**, không che đường dẫn).
- Token thuần có ở **ba** nơi: worker (poll và `getMe`), Api (gửi mã hủy), host admin (thân POST lúc nhập token). Ở host admin: không log
  thân request; câu trả lời và lời từ chối không bao giờ lặp lại token đã gửi.
- Chặn ba lớp:
  1. HttpClient tên `telegram-player` đăng ký với `RemoveAllLoggers()`;
  2. lớp `TelegramBotApi` bắt mọi ngoại lệ mạng và ném ngoại lệ **của mình** chỉ mang loại lỗi + mã HTTP — **không** giữ `InnerException`
     (thông điệp gốc có thể mang URI); mọi dòng log đi qua một hàm che token (phòng hờ);
  3. bài test **ở cả ba nơi**: chạy thật qua một máy chủ Bot API giả (Kestrel cục bộ), bắt **mọi** log ở mức Trace qua mọi đường lỗi (401,
     404, 409, 429, 500, từ chối kết nối, hết giờ) và đòi không dòng nào chứa token — khuôn `No_credential_reaches_the_logs_even_the_refresh_token_sent_in_a_query`
     (`backend/tests/Platform.Identity.Tests/IdEndpointContractTests.cs:113-130`, bắt log bằng `CapturedLogs`, có phép "đã thấy dữ liệu").
- Mã OTP đi trong query `activePhone&otp=` như refresh token đi trong `/id`: dòng "Request starting" đã tắt; Caddy **không có access log** có chủ
  đích (`deploy/caddy/Caddyfile:98-99`) — thêm `/gw/paygate/` vào câu cảnh báo đó.

### 6.2 `contact.user_id == from.id`

Chỉ nhận `message.contact` có `user_id` **bằng** `message.from.id` và `chat.type == "private"`. Thiếu `user_id` (danh bạ gõ tay) hoặc khác ⇒ từ
chối. Đây là thứ duy nhất chứng minh người nhắn sở hữu số (Telegram đã xác minh số của tài khoản họ).

### 6.3 Chuẩn hoá số Việt Nam (một hàm thuần `PhoneNumbers.Normalize`)

- Bỏ khoảng trắng (gồm `+` đã thành khoảng trắng do client không encode), `.`, `-`, `(`, `)`; bỏ `+` đầu hoặc `00` đầu.
- `84` + 9 số ⇒ phần quốc gia là 9 số sau; `0` + 9 số ⇒ 9 số sau; còn lại ⇒ không hợp lệ.
- 9 số phải bắt đầu bằng `3`, `5`, `7`, `8`, `9` (đầu số di động sau 2018: 03x, 05x, 07x, 08x, 09x). Không giữ danh sách nhà mạng chi tiết
  (đổi theo thời gian, Telegram đã xác minh số thật).
- Dạng lưu: `84` + 9 số (CHECK `^84[35789][0-9]{8}$`). Dạng hiện cho người chơi: `0` + 9 số. Dạng trên dây: đã che (§8).
- Số Telegram gửi về (`contact.phone_number`, có hoặc không `+`) đi qua cùng hàm.

### 6.4 Một số ↔ một tài khoản bằng ràng buộc

`UNIQUE (phone)` trên bảng liên kết; khoá chính `player_id` (một tài khoản một số). Hai tài khoản đua cùng số ⇒ một bên `23505` ⇒ câu "đã được
dùng". Không có phép "kiểm rồi mới chèn" trong mã.

### 6.5 Mã 6 số

- `RandomNumberGenerator.GetInt32(0, 1_000_000)`, in đủ 6 chữ số (giữ số 0 đầu).
- Lưu **băm** `SHA-256(muối 16 byte ngẫu nhiên ‖ mã)`, so bằng `CryptographicOperations.FixedTimeEquals`. (1 triệu mã nên băm không chống
  được người đọc được DB; nó giữ mã khỏi mọi màn admin, bản dump, câu SQL tay.)
- Hạn 5 phút, dùng một lần (UPDATE có điều kiện `state = 0 AND expires_at > $now`, kiểm 1 dòng — rule 18).
- Sai: 5 lần/mã ⇒ mã chết; 10 lần/giờ/tài khoản ⇒ khoá nhập tới hết giờ.
  - Hệ quả biết trước (lead ghi nhận 24/11): một tài khoản gõ số của người khác rồi nhập sai 5 lần sẽ giết mã đang sống của chủ số. Đây là
    một kiểu phá nhỏ; chủ số chỉ cần chia sẻ số lại để lấy mã mới. Sandbox chấp nhận.
- Tần suất xin mã: `getOTPCode` ≤ 5 lần/10 phút/tài khoản (bộ giới hạn trong RAM kiểu `MoveLimiter`, `Platform.Api/Paygate/PaygateEndpoints.cs:144`);
  mã gắn ≤ 5/giờ/người dùng Telegram và ≤ 5/giờ/số (đếm trong DB); mã hủy ≤ 3/giờ/tài khoản (đếm trong DB — chống dùng bot để xả tin vào chat
  người khác).
- Mã, token, số đầy đủ **không bao giờ vào log**; log chỉ mang id nội bộ và số đã che.

### 6.6 Không lộ số đã đăng ký

- **Bot**: chỉ nói về số của chính người nhắn (đã xác minh bởi Telegram) ⇒ không dò được.
- **Game**: bước gõ số luôn trả cùng một câu hướng dẫn, dù số trống, đã gắn tài khoản khác hay chính là số của mình ở tài khoản khác. Câu "đã
  được dùng" chỉ hiện ở `activePhone` với **mã đúng** — người cầm mã chính là chủ số. Đánh đổi: người gõ số đã gắn ở tài khoản khác của mình chỉ
  biết điều đó khi vào bot (bot nói thật với chủ số) — chủ đã chọn cách này (§12 Q4 = A).

### 6.7 Thời gian

- **Một đồng hồ: `TimeProvider` của tiến trình**, truyền vào SQL làm tham số `$now` cho mọi phép so và mọi mốc ghi (mẫu
  `PostgresIdentityService.AddClock`, `V003_identity.sql:116`). SQL **không** gọi `now()` / `clock_timestamp()` trong logic, cột thời gian không
  dùng `DEFAULT now()` cho thứ logic đọc lại. Test ghim `FakeTimeProvider` ⇒ không thành bom giờ (bài học `docs/NHAT-KY.md:166-170`).
- Api và worker cùng chạy trên một máy (cùng đồng hồ hệ thống). Lưu `timestamptz` (UTC).

### 6.8 Chuyển trạng thái

Mã: sống ⇒ đã dùng / chết vì sai / bị thay / không gửi được; yêu cầu: mở ⇒ xong / hết hạn / bị thay — mọi bước là `UPDATE … WHERE id = $1 AND
state = <cũ>` rồi kiểm đúng 1 dòng, cùng giao dịch với việc tạo / xoá liên kết.

---

## 7. Dữ liệu (V490, schema `identity`)

SĐT là thuộc tính danh tính của người chơi ⇒ schema `identity`. Ghi bởi vai runtime `platform_app` (Api: yêu cầu, mã hủy, liên kết; worker: update,
mã gắn). Admin (Pha 2) chỉ qua hàm `SECURITY DEFINER` (§9).

| Bảng | Cột chính | Ràng buộc |
|---|---|---|
| `identity.phone_link` | `player_id` PK, `kind` (luôn 1), `phone`, `telegram_user_id`, `telegram_chat_id`, `linked_at` | `UNIQUE (phone)`; CHECK dạng số; `kind = 1` + FK `(player_id, kind)` ⇒ `identity.player (id, kind)` (thêm `UNIQUE (id, kind)` trên `player`) ⇒ bot (kind 2/3) **không thể** có số |
| `identity.phone_request` | `id` PK, `player_id`, `phone`, `created_at`, `expires_at`, `state` (0 mở · 1 xong · 2 hết hạn/bị thay), `wrong_attempts` | một yêu cầu mở mỗi tài khoản (`UNIQUE (player_id) WHERE state = 0`) |
| `identity.phone_code` | `id` PK, `purpose` (1 gắn · 2 gỡ), `phone`, `telegram_user_id`, `telegram_chat_id`, `player_id` (chỉ mã gỡ), `salt`, `hash`, `created_at`, `expires_at`, `wrong_attempts`, `state` (0 sống · 1 đã dùng · 2 chết vì sai · 3 bị thay · 4 không gửi được), `sent` (kết quả gửi) | một mã gắn sống mỗi số (`UNIQUE (phone) WHERE purpose = 1 AND state = 0`); một mã gỡ sống mỗi tài khoản; CHECK `purpose = 2 ⇔ player_id IS NOT NULL` |
| `identity.phone_event` | `id` PK, `player_id`, `kind` (1 gắn · 2 người chơi gỡ · 3 admin gỡ), `phone`, `telegram_user_id`, `at`, `admin_id`, `reason` | nhật ký vĩnh viễn (Pha 2 đọc) |
| `identity.telegram_update` | PK (`bot_id`, `update_id`), `received_at` | chống xử lý trùng; dọn sau 2 ngày |
| `identity.telegram_bot` | một dòng: `enabled`, `token_sealed`, `version` (admin ghi qua hàm của vai NOLOGIN `telegram_bot_admin`); `checked_version`, `bot_id`, `username`, `check_error` (worker ghi kết quả `getMe`, `WHERE version = $v`); `last_poll_at`, `poll_error` | `enabled` ⇒ có token; trang admin đọc mọi thứ trừ token (`identity.admin_telegram_bot()`) |

Dọn: yêu cầu/mã hết hạn quá 7 ngày, update quá 2 ngày — vòng dọn trong worker. Quyền: `platform_app` SELECT/INSERT/UPDATE/DELETE đúng cột cần;
không ai khác. `ph` đọc cùng câu phiên: hai câu SQL cấp `Session` (`Platform.Infrastructure/Identity/PostgresIdentityService.cs:592`, `:614`)
`LEFT JOIN identity.phone_link` ⇒ `Session.Phone` (cạnh `AvatarId`, `Platform.Core/Identity/IdentityContracts.cs:175-179`) ⇒ mỗi lần LogIn
socket đọc **mới** từ DB, không thêm lượt hỏi.

---

## 8. `ph` và `data.phone` trên dây

**Đề xuất: gửi dạng đã che** `*****` + 5 số cuối của dạng `0…` (ví dụ `0912345678` ⇒ `*****45678`), ở mọi khung có `ph` và ở `data.phone`.

- Hồ sơ chỉ hiện qua `setProfiles`, vốn tự che mọi thứ trừ 5 ký tự cuối (PP:432-437) ⇒ hiện **y hệt** khi gửi số đầy đủ.
- `refresh()` (chỗ duy nhất hiện nguyên chuỗi, PP:459) là mã chết (§2.3).
- Mọi chỗ khác chỉ dùng `.length` (KHSP:92, PP:440-445, BV:322) ⇒ chuỗi che vẫn đúng nghĩa "đã có số".
- Hủy không gửi số (GHN:28) ⇒ client không cần số thật.
- Lợi: số đầy đủ không bao giờ rời server (khung WebSocket bị chụp, chia sẻ màn hình, công cụ dev).
- `data.phone` của `activePhone` cùng dạng ⇒ hồ sơ sau kích hoạt và sau LogIn lại giống nhau.

---

## 9. Admin (Pha 2, V491)

- **Danh sách người chơi** (`backend/src/Platform.Admin/web/src/Players.tsx`, dữ liệu `Backoffice/PlayerDirectory.cs`): thêm cột "SĐT" (đã che +
  dấu Telegram) và bộ lọc "đã / chưa kích hoạt".
- **Chi tiết một người**: số đầy đủ, Telegram user id, lúc gắn, nhật ký gắn/gỡ.
- **Gỡ liên kết hộ** (người chơi mất Telegram): nút + lý do bắt buộc ⇒ hàm `identity.admin_unlink_phone` `SECURITY DEFINER` thuộc vai NOLOGIN
  mới `phone_admin` (khuôn `V475_admin_money_adjust.sql:25-46` / `V480_news_mail.sql:23-42`: tạo vai, kiểm thành viên **hai chiều**, `NOLOGIN
  NOSUPERUSER … NOINHERIT`, `REVOKE ALL … FROM PUBLIC`, `GRANT EXECUTE … TO backoffice_app`) ⇒ ghi `identity.phone_event` (kind 3) + `audit.event`
  (`player.phone.unlink`) cùng giao dịch (`Backoffice/BackofficeAudit.cs:11-33`).
- **Mục "Bot Telegram"** — làm **ngay Pha 1** (chủ chốt 24/11): bật/tắt, nhập token mới (chỉ ghi), @username và bot id từ `getMe`, trạng
  thái kiểm token, poller còn sống (`last_poll_at`, `poll_error`). Pha 2 thêm số liệu hôm nay: mã phát / dùng / sai / không gửi được.
- Giao diện theo mẫu chủ khen `SunRong.tsx` + `sunrong.css`.

### 9.1 Đã làm (Pha 2, 25/11; chủ chốt ba điểm, lead soát kế hoạch ĐẠT kèm bốn điểm)

- **Chủ chốt:**
  - số đầy đủ và nút gỡ **chỉ superadmin**; admin khác thấy số đã che và nhật ký;
  - khi admin gỡ, **bot báo** chủ số;
  - làm đủ bốn phần.
- **V491** (`V491_phone_admin.sql`, mốc `20261124110000`):
  - vai NOLOGIN `phone_admin`, kiểm thành viên hai chiều;
  - bốn hàm definer: `admin_phone_links(p_player)` · `admin_phone_events(p_player)` · `admin_unlink_phone(p_admin, p_player, p_reason,
    p_at)` · `admin_phone_stats(p_from, p_to)`;
  - `phone_event` thêm cột `telegram_chat_id`, `admin_id`, `reason` (1–500 ký tự), `notice` (0 chờ · 1 đã báo · 2 không báo được · 3 quá hạn)
    và `notice_at`. Hai CHECK buộc: các cột này có khi và chỉ khi kind = 3;
  - `platform_app` chỉ được ghi `notice` và `notice_at`.
- **Gỡ hộ** (`PhoneAdmin.UnlinkAsync`): cùng một giao dịch gồm
  - huỷ mã hủy đang sống;
  - `DELETE` liên kết theo `player_id` (không có dòng ⇒ trả rỗng, host rollback);
  - ghi event kind 3;
  - ghi `audit.event` `player.phone.unlink` với `{player, event, phone: số đã che, reasonLength}`, không ghi số đầy đủ hay lý do (lead điểm 2).
  - Giờ của event lấy từ `TimeProvider` của host admin (`p_at`), cùng đồng hồ với event của Api/worker.
  - **Thứ tự khoá**: mã trước, liên kết sau, đúng thứ tự `PhoneStore.UnlinkAsync`. Thứ tự ngược đã bị bài đua bắt **deadlock 40P01**.
    `phone_admin` không khoá được `identity.player` như đường người chơi (cần quyền UPDATE).
- **Bot báo** (`TelegramPlayerBotService.TellUnlinksAsync`, worker giữ khoá): trước mỗi `getUpdates`, gửi tối đa 5 tin `notice = 0` tới
  `telegram_chat_id` của event.
  - Lời trung tính (`PhoneBotWords.AdminUnlinked`), không bao giờ kèm lý do.
  - Đánh dấu bằng `UPDATE … WHERE id = $1 AND notice = 0`.
  - 403 / chat not found / 400 ⇒ 2; quá 1 ngày ⇒ 3. Lỗi tạm thời ⇒ dừng bước này, poll vẫn đi, lượt sau gửi lại (ít nhất một lần).
  - Host admin không gọi Telegram.
- **Trang**:
  - Người chơi: cột "SĐT" (chip số đã che) + bộ lọc "Mọi SĐT / Đã / Chưa kích hoạt";
  - ngăn chi tiết `PlayerPhone.tsx` (`playerphone.css`, tiền tố `pp-`): số, Telegram ID, lúc gắn, gỡ hộ (lý do + xác nhận), nhật ký gắn/gỡ
    kèm trạng thái tin báo;
  - Bot Telegram: thẻ "Hôm nay" (`GET /api/admin/telegram-bot/today`).
- **Endpoint**:
  - `GET /api/admin/players/{id}/phone`: cần phiên; số đầy đủ nếu superadmin;
  - `POST /api/admin/players/{id}/phone/unlink` {reason}: superadmin + CSRF. Trả 200 {eventId, phone đã che} · 400 `bad_reason` · 409
    `not_linked`.

---

## 10. Test và chốt kiểm đột biến

- **Thuần** (không DB): chuẩn hoá số (bảng ~30 dạng: `0…`, `84…`, `+84…`, `" 84…"`, `0084…`, số bàn `02…`, 9/11 chữ số, chữ cái); sinh mã 6 chữ
  số (số 0 đầu); che số.
- **PostgreSQL thật** (cụm pg-test `127.0.0.1:55433`, `ConnectionStrings__PlatformTest` + `PLATFORM_REQUIRE_DATABASE=1`; đếm số bài đã chạy —
  thiếu env là SKIP mà vẫn "xanh"): gắn đúng đường; **đua** hai tài khoản cùng số ⇒ đúng một; **đua** hai lần nộp cùng mã ⇒ một lần; mã dùng lại
  bị từ chối; sai 5 lần ⇒ mã chết; 10 lần/giờ ⇒ khoá; hết hạn (FakeTimeProvider); bot kind 2/3 bị ràng buộc từ chối; update trùng bị bỏ; hủy.
- **Bot với Bot API giả** (máy chủ giả cục bộ, base URL cấu hình `Telegram:PlayerBot:ApiBase`): danh bạ chuyển tiếp bị từ chối; số ngoài VN;
  nhóm bị bỏ qua; người lạ xả tin; 409 ⇒ lùi; restart giữa update ⇒ không trùng; 403 khi gửi mã hủy ⇒ `status 1`, mã chết.
- **Hợp đồng Api** (`ApiOverDatabase`): JSON đúng từng byte của ba lệnh; token sai ⇒ 500 trước mọi việc; tính năng đóng ⇒ `status 1`; log không chứa
  mã / token / số đầy đủ.
- **GameHost**: cmd 100 mang `ph` đã che sau khi gắn (`SocketProtocolTests`), cả MessagePack lẫn JSON; Tứ Linh cùng giá trị.
- **e2e client thật** — `e2e/phone-local.mjs` + `e2e/phone-flow.mjs` (cục bộ, Bot API giả bằng Node trong bộ chạy; luồng đọc tin bot đã "gửi"
  để lấy mã). Các bước:
  - trang admin: dán token, kiểm, bật;
  - kích hoạt; ảnh chụp popup OTP (câu ≤ 2 dòng, không đè ô mã); nạp lại trang ⇒ hồ sơ vẫn hiện số (cmd 100 `ph` của LogIn mới); hủy;
  - danh bạ chuyển tiếp bị từ chối;
  - quét log của bốn host: có dòng biết trước; không có token, phần sau ":", `bot<id>` hay số.

  Bỏ "vào bàn rồi về": bàn dùng chung socket sảnh, nên đi và về không có LogIn mới, không có cmd 100 mới. Đường `ph` thật đã được bước nạp
  lại trang phủ. Chạy lại trên prod: chủ tự thử bằng Telegram thật.
- **Đột biến (5)**: bỏ `UNIQUE (phone)`; bỏ kiểm `user_id == from.id`; cho dùng lại mã (bỏ điều kiện `state = 0`); bỏ trần sai; cho token vào log
  (bỏ `RemoveAllLoggers`). Mỗi phép phải ĐỎ; khôi phục bằng **ghi tệp mới** (mtime = bây giờ) rồi chạy lại `--no-incremental` (CLAUDE.md §4).

---

## 11. Câu chữ (nháp — chủ sửa)

**Trong game** (`data.message`):

| Khi | Câu |
|---|---|
| type 1 nhận | Mở bot @{bot} trên Telegram, bấm Chia sẻ số điện thoại rồi nhập mã 6 số bot gửi vào đây. (một câu dùng được cả trước lẫn sau vá #63) |
| số không hợp lệ | Số điện thoại không hợp lệ. Chỉ nhận số di động Việt Nam. |
| đã có số (Q1 = A) | Tài khoản đã kích hoạt SĐT. Muốn đổi số, hãy Hủy SĐT trước. |
| kích hoạt xong | Kích hoạt SĐT thành công. |
| mã sai / hết hạn | Mã không đúng hoặc đã hết hạn. Số nhập trong game phải trùng số Telegram của bạn. |
| số đã dùng (lúc nộp mã) | Số điện thoại này đã được dùng cho tài khoản khác. |
| sai quá nhiều | Bạn nhập sai quá nhiều lần, vui lòng thử lại sau. |
| chưa có số (type 2) | Tài khoản chưa kích hoạt SĐT. |
| mã hủy đã gửi | Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây. |
| bị chặn bot | Không gửi được mã tới Telegram: bạn đã chặn hoặc xoá bot @{bot}. Mở bot, bấm Bắt đầu rồi thử lại. |
| không rõ | Chưa chắc mã đã tới Telegram, vui lòng thử lại sau ít phút. |
| hủy xong | Hủy SĐT thành công. |
| tính năng đóng | Xác minh SĐT đang tạm đóng. |
| quá nhiều yêu cầu | Bạn thao tác quá nhiều, vui lòng thử lại sau ít phút. (`IdentityMessages.TooManyRequests`) |

**Trong bot** — chủ chọn kiểu "nổi bật, nhiều emoji" ngày 25/11; nguồn là `PhoneBotWords`.
- Mọi câu là Telegram HTML (`parse_mode` HTML), chỉ dùng hai thẻ `<b>` và `<code>`.
- Mọi phần chèn vào câu (mã, số đã che, tên miền) đều qua `PhoneBotWords.Html`, tức escape `& < >`.
- Mã nằm trong `<code>`, nên người chơi chạm vào là sao chép.
- Telegram không đọc được HTML thì trả 400 và tin không đi. Có hai lớp chặn:
  - bài `Every_bot_message_is_html_telegram_parses_…` kiểm từng câu;
  - Bot API giả của bài test cũng từ chối HTML hỏng.

Câu đúng như gửi đi: mỗi dòng dưới đây là một dòng trong Telegram; `<b>…</b>` hiện in đậm, `<code>…</code>` là khung chạm-để-sao-chép.

- `/start`, hoặc người chơi gõ chữ khác:
  ```
  👋 <b>Xin chào!</b>
  Đây là bot xác minh số điện thoại của <b>{TÊN MIỀN}</b>.

  📲 <b>Cách nhận mã:</b>
  1️⃣ Bấm nút <b>📱 Chia sẻ số điện thoại</b> ở dưới
  2️⃣ Bot gửi bạn mã 6 số
  3️⃣ Nhập mã vào game là xong ✅

  🔒 Bot chỉ nhận số của chính bạn và không bao giờ hỏi mật khẩu.
  ```
- Mã gắn:
  ```
  🔐 <b>MÃ XÁC MINH CỦA BẠN</b>

  <code>{mã}</code>  👈 chạm để sao chép

  📱 Số: <b>{09•••••678}</b>
  ⏳ Hiệu lực <b>5 phút</b> · dùng <b>1 lần</b>

  ⚠️ Không đưa mã cho bất kỳ ai, kể cả người xưng là admin.
  ```
- Mã hủy (Api gửi):
  ```
  🗑 <b>MÃ HỦY SỐ ĐIỆN THOẠI</b>

  <code>{mã}</code>  👈 chạm để sao chép

  ⏳ Hiệu lực <b>5 phút</b> · dùng <b>1 lần</b>

  ❗ Không phải bạn yêu cầu? Hãy đổi mật khẩu game ngay.
  ```
- Các câu một–hai dòng:

| Khi | Câu (`↵` = xuống dòng) |
|---|---|
| danh bạ không phải của mình | ⛔ Bot chỉ nhận số điện thoại của <b>chính bạn</b>. ↵ Bấm nút <b>📱 Chia sẻ số điện thoại</b> ở dưới nhé. |
| ngoài VN | 🇻🇳 Hiện bot chỉ hỗ trợ <b>số điện thoại Việt Nam</b>. |
| số đã gắn tài khoản khác | 📌 Số này <b>đang dùng cho một tài khoản game</b>. ↵ Muốn dùng cho tài khoản khác, hãy vào tài khoản cũ bấm <b>Hủy SĐT</b> trước. |
| mã cũ còn hiệu lực | ⏳ Mã vừa gửi ở trên <b>vẫn còn hiệu lực</b>. ↵ Cần mã mới? Đợi 30 giây rồi chia sẻ lại. |
| quá nhiều | 🚫 Bạn đã lấy mã quá nhiều lần. ↵ Vui lòng thử lại sau ít phút. |

---

## 12. Câu hỏi cho chủ (đề xuất sẵn)

| # | Câu | Phương án | Đề xuất |
|---|---|---|---|
Chủ trả lời ngày 2026-11-24 (trong phiên làn):

| # | Câu | Phương án | Chủ chốt |
|---|---|---|---|
| Q1 | Tài khoản đã có số mà gửi Kích hoạt số mới (UI thường không cho, §2.3) | **A** từ chối, bảo Hủy trước · B đổi ngay khi số mới được xác minh · C đổi khi xác minh số mới + mã từ Telegram cũ | ✅ **A** |
| Q2 | Vá client QR / nút mở bot | A không vá, chỉ chữ `@tênbot` · B vá nhỏ: QR + copy link trong popup OTP | ✅ **khác cả hai**: chủ muốn ô nhập số + nút "Lấy OTP" bấm là nhảy sang bot, giao agent quyết ⇒ §2.6 (dùng lại popup Kích hoạt, vá #63 chờ gói) |
| Q3 | Con số | mã 5 phút · sai 5 lần/mã · 10 lần sai/giờ/tài khoản · 5 mã/giờ/số · yêu cầu 15 phút | ✅ theo đề xuất |
| Q4 | Gõ số đã gắn tài khoản khác | **A** game trả lời trung tính, chỉ bot (chủ số) biết · B game nói thẳng ngay khi gõ số | ✅ **A** |

Bot đã tạo (chủ, 24/11): `@lienhetelegramvarder4_bot` (username không phải bí mật). Còn mở: câu chữ §11 (chủ sửa khi duyệt).

---

## 13. Việc chủ tự làm

1. **Tạo bot**: Telegram ⇒ `@BotFather` ⇒ `/newbot` ⇒ đặt tên hiển thị (ví dụ "Xác minh SĐT") ⇒ đặt username kết thúc bằng `bot`. BotFather trả
   token — **không gửi token vào chat với agent**.
2. Ở `@BotFather`: `/setjoingroups` ⇒ chọn bot ⇒ **Disable** (không cho thêm vào nhóm); `/setdescription` và `/setabouttext` (câu giới thiệu);
   `/setcommands` ⇒ `start - Lấy mã xác minh`. Ảnh đại diện tuỳ ý (`/setuserpic`).
3. **Nhập token ở trang admin** (sau khi lead gộp, thêm khoá và deploy; chủ chốt 24/11): Hệ thống › **Bot Telegram** ⇒ dán token ⇒ Lưu ⇒
   đợi trang hiện @username (worker kiểm `getMe` trong vài giây) ⇒ bật. Không cần SSH, không cần deploy lại.
   - Token anh đã dán vào chat ngày 24/11 coi như **đã lộ**: `/revoke` ở `@BotFather` rồi dán token **mới** vào trang.
4. **Đổi bot / xoay token**: `@BotFather` ⇒ `/revoke` (hoặc `/newbot` cho bot khác) ⇒ dán token mới vào trang. **Tắt nhanh**: công tắc trên
   trang.
   - Đổi sang bot khác: liên kết cũ vẫn giữ, nhưng người chơi phải bấm Start ở bot mới thì mới nhận được mã hủy.
5. Lưu ý: bốn tài khoản `admingame`…`admingame4` dùng chung một số của chủ ⇒ chỉ **một** tài khoản kích hoạt được (luật một số ↔ một tài khoản).

---

## 14. Chia pha và ước lượng

| Pha | Việc | Verify | Ước lượng |
|---|---|---|---|
| 1a | V490 (+ `identity.telegram_bot`, vai `telegram_bot_admin`) + `PhoneNumbers` + `PhoneCodes` + `PhoneStore` + `TelegramBotStore` + `TelegramTokenSealer` | PG thật: đua số, đua mã, sai, hết hạn, kind 2/3, quyền từng vai, token chỉ ghi; đột biến UNIQUE, dùng lại mã, trần sai | 1 phiên |
| 1b | `TelegramBotApi` (HttpClient an toàn log) + `TelegramPlayerBotService` trong worker (khoá tư vấn, chống trùng, chỉ chat riêng) + Bot API giả | bài log token (đột biến ĐỎ); bot: `user_id == from.id` (đột biến ĐỎ), 409, restart | 1 phiên |
| 1c | Ba lệnh paygate + gửi mã hủy từ Api + `Session.Phone` + `ph` ở `ServerFrames` / Tứ Linh + compose / `.env.example` | hợp đồng Api byte-đúng; `SocketProtocolTests` hai mã hoá | 1 phiên |
| 1d | Trang admin "Bot Telegram" (chủ chốt 24/11): nhập token (bọc trong C#), bật/tắt, trạng thái `getMe` + poller; khoá không mở được ⇒ nói rõ | bài log token ở host admin; trang không bao giờ trả token; e2e trang | 1 phiên |
| 1e | e2e client thật (Bot API giả Node) + docs (HOP-DONG-TAI-KHOAN-SANH §4, VAN-HANH, NHAT-KY, thuật ngữ CLAUDE.md, README) | e2e xanh + ảnh popup; `git status` sạch | 1 phiên |
| 1f | Vá client #63 (§2.6, repo `Client`): chữ nút + mở bot trong lần bấm + khoá get-bid `telegramBot`; server gửi khoá đó | e2e Chromium: bấm nút mở đúng `t.me/<bot>?start=otp` (bắt sự kiện cửa sổ mới) và vẫn ra popup OTP; khoá `""` ⇒ không mở gì; chủ thử iPhone + Android | ½ phiên, **chờ gói** build — ✅ xong 25/11 (HOP-DONG §4.2b, VA-CLIENT #63); phần có #63 của e2e chạy khi có bản build |
| 2 | Admin: cột SĐT, chi tiết, gỡ hộ (V491 `phone_admin`), số liệu bot hôm nay | test hàm definer + kiểm thành viên hai chiều; e2e trang | 1 phiên — ✅ xong 25/11 (§9.1) |

Không thêm thư viện: Bot API là JSON đơn giản ⇒ `HttpClient` + `System.Text.Json` (Telegram.Bot không mua được gì, lại thêm một tầng có thể tự
log URI). Không Redis, không hàng đợi mới, không dịch vụ trả phí.

---

## 15. Để sau (chỉ liệt kê)

- OTP Telegram cho Quên mật khẩu (`FORGOT_PW` 6, kèm `username`) và Đổi mật khẩu (3).
- Đăng nhập hai lớp (`submitOTP` / `status 110`, `lobby/_restored_scripts/r005/LoginPopup.ts:396`).
- Bot báo admin (Q19, `TELEGRAM_ADMIN_BOT_TOKEN`, `TELEGRAM_ADMIN_CHAT_ID`) — bot riêng, dùng lại `TelegramBotApi`.
- Xác thực email bằng mã (`verifyEmail`, `sendEmailOTP` vẫn "chưa hỗ trợ"); `registerEmail` lưu thẳng từ V492 (§2.9).
- Nút "Đổi email" của hồ sơ (bản gốc ẩn `btn_change_email`): người chơi thấy khác ⇒ chủ chọn.
- Banner `banner_activate` (`fetchBanner` hiện trả rỗng).

---

## 16. Điều kiện của lead (soát Pha 0 ngày 2026-11-24: ĐẠT)

Lead "Prompt Game" duyệt cả 4 điểm xin ý kiến, kèm các điều kiện dưới đây. Code phải theo đúng các điều kiện này.

1. **Api gửi mã hủy thẳng tới Telegram.**
   - Không giữ kết nối hay giao dịch DB trong lúc gọi HTTP.
   - Hạn chờ 10 s. Hạn này không đua với client: `sendGET` không đặt `.timeout` (GHN:109-150 chỉ có `ontimeout`, XHR mặc định 0).
   - Không gửi tin "Đã gắn số" (§3.2 bước 6).
2. **Khoá get-bid `telegramBot`.**
   - Khai báo `[JsonPropertyName("telegramBot")]`; gửi `""` khi tính năng đóng.
   - Thêm khoá vào bài hợp đồng get-bid và vào `HOP-DONG-TAI-KHOAN-SANH`.
   - Dòng #63 ở `docs/VA-CLIENT.md` phải dẫn được `file:dòng` của bản vá.
3. ~~Token chỉ vào api và worker qua `.env`.~~ **Thay bằng điểm 10** (chủ đổi cách đặt token, lead đồng ý). Giữ cách viết compose:
   `<<: *app-env` rồi thêm khoá riêng (`deploy/compose.yml:376-380` api, `:461-470` worker), giá trị `${…:-}`; chạy `DeployConsistencyTests`.
4. ~~Chủ tự ghi `.env`.~~ **Thay bằng điểm 10.** Lead không xin token.
5. **Vá #63** (số lead cấp).
   - Dùng lại popup, không thêm prefab.
   - Chữ "KÍCH HOẠT" là Label con của `btn_kichhoat` (`kichHoatSDTPopup.prefab:1274`), script không có thuộc tính trỏ tới nó ⇒ lấy bằng
     `getComponentInChildren(Label)` trong mã. Không sửa prefab (CLAUDE.md §7).
   - Vá chờ gói cùng #60i, #61, #62.
6. **V490 tạo `UNIQUE (id, kind)` trên `identity.player`**, để làm chỗ dựa cho FK của `phone_link` (§7).
   - Hiện bảng chỉ có PK `id` và các UNIQUE `username`, `display_name`, `invite_code` (`V003_identity.sql:33-52`).
   - Bảng nhỏ, chỉ khoá ghi trong chốc lát. Ghi rõ lý do trong comment của migration.
7. **Bài "token không vào log" chạy ở cả hai nơi giữ token**: poller trong worker và đường gửi mã hủy trong Api, qua mọi đường lỗi.
   - Lead đã grep `backend/src`: không có `ConfigureHttpClientDefaults`, OpenTelemetry hay resilience handler.
   - Vì vậy ba lớp chặn ở §6.1 là đủ.
8. **Test.**
   - Đột biến: 5 phép ở §10 là đủ (không phải đường tiền).
   - Không chạy trọn bộ; chỉ chạy các bộ test bị chạm và `DeployConsistencyTests`.
9. **Trước mỗi lần báo xong.**
   - `git status` của worktree phải sạch.
   - Mốc EF lấy trong dải `20261124100000+`, so lại với `origin/main` lúc báo.
   - Push nhánh khi xong 1a.
   - Báo lead kèm số bài chạy trên PG thật và kết quả đột biến.
10. **Token đặt ở trang admin** (chủ đổi 24/11 sau Pha 0; lead đồng ý cùng ngày, sáu điểm):
    1. khoá `TELEGRAM_BOT_KEY` **riêng**, không dùng chung `ADMIN_TOTP_KEY`;
    2. host admin bọc token trong C# trước khi gọi hàm definer; hàm chỉ nhận `bytea`; `audit.event` chỉ ghi "đổi token, version N";
    3. host admin là nơi thứ ba thấy token thuần ⇒ bài "token không vào log" phủ cả host admin; không log thân request; câu trả lời và lời từ
       chối không lặp lại token;
    4. worker ghi kết quả `getMe` bằng `UPDATE … WHERE version = $v` và kiểm số dòng (`TelegramBotStore.RecordCheckAsync`); `getMe` đi cùng
       HttpClient đã `RemoveAllLoggers`;
    5. khoá thiếu, sai độ dài hoặc mở không được ⇒ tính năng đóng, mỗi host một dòng cảnh báo, trang admin nói rõ; VAN-HANH ghi "mất/đổi
       khoá ⇒ nhập lại token";
    6. Api đọc dòng bot qua bộ đệm ≤ 15 s (hoặc mỗi lệnh); đổi token có hiệu lực trong khoảng đó.

    Thứ tự lên prod:
    1. lead gộp;
    2. lead tạo khoá, ghi thẳng vào `.env` mà không in ra (`printf 'TELEGRAM_BOT_KEY=%s\n' "$(openssl rand -hex 32)" >> .env`);
    3. lead deploy (tính năng ĐÓNG);
    4. chủ `/revoke` token đã lộ trong chat, dán token mới vào trang admin, bật;
    5. worker kiểm `getMe`;
    6. chủ thử.
