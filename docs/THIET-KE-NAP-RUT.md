# Thiết kế Nạp / Rút xu (admin cộng–trừ + yêu cầu của người chơi)
Ngày: 2026-11-22 (pha 3–5: 2026-11-23) · Trạng thái: 🟢 HIỆN HÀNH — làn "Nạp Rút": pha 1 (admin cộng/trừ, V475), pha 2 (người chơi xin từ cashier gốc, admin duyệt, V476), pha 3 (ngân hàng cấu hình + thư khi cộng + tách tab, V477 — §7), pha 4 (nhiều ngân hàng + QR VietQR + 3 trang + chữ "tiền", V478 — §8), pha 5 (mã giao dịch không đếm được, chữ người chơi không "duyệt"/"xu", hàng chờ dạng bảng tự làm mới — V479 chỉ dữ liệu, §9) đã làm.

Xu ảo, không có tiền thật: chính sách ở `TINH-NANG-CHO-PHEP.md`, không bàn lại ở đây. Đây là đường tiền ⇒ mọi quy tắc `CLAUDE.md` §3.

## Mục lục
1. Chủ dự án đã chốt
2. Kiến trúc chung (cả hai pha)
3. Pha 1 — admin cộng/trừ (luồng A) — ĐÃ LÀM
4. Pha 2 — người chơi xin, admin duyệt (luồng B) — ĐÃ LÀM
5. Kiểm và đột biến
6. Triển khai và vận hành

## 1. Chủ dự án đã chốt (2026-11-22, trực tiếp với làn và qua lead)

| | Quyết định |
|---|---|
| Hai luồng | **A** — admin tự cộng/trừ, một bước, có lý do và nhật ký kiểm toán. **B** — người chơi gửi yêu cầu nạp/rút từ client, admin **duyệt / từ chối** |
| Áp cho ai | Người chơi (`identity.player.kind = 1`: user và tài khoản thử). **Không bot** (kind 2), không tên đám đông (kind 3) |
| Ví | Chỉ ví chính. Két, ví bàn để sau |
| Giới hạn luồng A | Chỉ trần kỹ thuật **1.000.000.000.000 xu một lệnh**: `coin_issuance` chỉ nợ được tổng 2^53 − 1 (`HOP-DONG-DANG-NHAP.md` §2), một lệnh khổng lồ làm hỏng mọi lần phát xu sau |
| Giới hạn luồng B | Nạp 10.000 – 500.000.000; rút 50.000 – 500.000.000; khoảng 3 yêu cầu chờ mỗi loại. **Chỉnh được trong cài đặt admin, không gán cứng trong mã** |
| Rút (B) | **Giữ xu ngay khi gửi**: ví chính → khoản giữ; duyệt ⇒ huỷ xu; từ chối ⇒ trả lại ví |
| Duyệt (B) | Duyệt đúng số người chơi xin, hoặc từ chối kèm lý do. Không sửa số |
| Báo người chơi | Lịch sử nạp/rút có sẵn của client + số dư tự cập nhật (cmd 310). Không gửi thư |
| Màn client (B) | Dùng màn Nạp/Rút gốc của client (tab Ngân hàng), một "ngân hàng" giả XU ẢO, tab khác ẩn. Sau lần báo đầu: **bỏ sàn rút
  200.000 của client, rút theo mức tối thiểu của server (50.000)** — vá client #61; tab "Thẻ cào" để sau |
| Trang admin (sau lần báo đầu) | **Tách rõ:** "Nạp / rút" chỉ yêu cầu người chơi, Nạp và Rút riêng; "Cộng / trừ xu" (admin tự làm) trang riêng |
| Hai người duyệt (`KE-HOACH-NEN-TANG.md` §10.4) | B tự thoả (người chơi xin, admin duyệt). A là ngoại lệ một bước có kiểm toán |

## 2. Kiến trúc chung

- **Host admin không chạm sổ cái.** `backoffice_app` không bao giờ là `platform_app` (`V030_backoffice_auth_foundation.sql:7`). Admin
  ghi **LỆNH** qua hàm `SECURITY DEFINER`; **worker** (có quyền sổ cái) thực hiện lệnh trong MỘT giao dịch sổ cái cùng với việc đóng
  dòng lệnh. Khuôn có sẵn: lệnh đặt tiền hũ Trên Dưới (`V182_trenduoi_admin.sql:8-9`, `TrenDuoiSessionStore.cs:633-706`) và lệnh huỷ
  ván game bài (`CardVoidOrderService.cs:9-19`).
- **Sổ cái:** `TransactionKind.CoinIssue` cho mọi đường vào/ra `coin_issuance` — trigger `V002_ledger_foundation.sql:278-279` chỉ cho
  giao dịch `coin_issue` chạm tài khoản này. Rút = `coin_issue` đảo chiều (đốt xu), như `THIET-KE-BOT-CHUNG.md` đã dự liệu.
- **Tham chiếu** `LedgerReferenceKind.AdminAdjustment = 35` (id = id dòng lệnh). Giao dịch đứng riêng, không bao giờ bị nén P7b
  (nén chỉ lấy ván; `ledger.compact_rounds` từ chối mọi bút toán trên `coin_issuance`, `V016_ledger_compaction.sql:548-557`).
- **Không hiện trong "Lịch sử chơi"** của người chơi: lịch sử chỉ có ván (`GameHistory.cs:17-18, 271-284`), như xu tặng đăng ký.
- **Số dư trên client** tự cập nhật: `LedgerBalancePublisher` đẩy cmd 310 cho mọi giao dịch chạm ví chính/két (`LedgerBalancePublisher.cs:9-12`).

## 3. Pha 1 — admin cộng/trừ (luồng A) — ĐÃ LÀM

### 3.1 Bảng `game.admin_money_adjust` (V475)

| Cột | Nghĩa |
|---|---|
| `id` | PK; cũng là id tham chiếu sổ cái `(35, id)` và khoá `admin-adjust:<id>` |
| `request_id` uuid `UNIQUE` | Một cú bấm trên trang. Cùng id cùng nội dung ⇒ cùng lệnh; khác nội dung ⇒ lỗi `ADJ01` (quy tắc 3) |
| `player_id`, `amount` (có dấu, ≠ 0, ≤ 1.000 tỷ mỗi chiều), `reason` (1–200 ký tự) | Ai, bao nhiêu, vì sao. Không vai trò runtime nào sửa được (quyền theo cột) |
| `source` | 1 admin trực tiếp · 2 yêu cầu người chơi (pha 2) |
| `requested_by` | Người chơi xin (pha 2); NULL ⇔ `source` 1; luôn = `player_id` |
| `created_by`, `created_at` | `admin:<tên>`, giờ DB |
| `status` | 0 chờ duyệt (chỉ `source` 2) · 1 chờ worker · 2 đã làm · 3 từ chối · 4 kẹt |
| `balance_after`, `done_at`, `note` | Số dư ví chính sau lệnh (⇔ status 2); lúc kết thúc; lý do từ chối/kẹt (bắt buộc với 3, 4) |

Vai trò: hàm ghi `game.admin_order_money_adjust` thuộc vai trò NOLOGIN mới **`money_adjuster`** (không thành viên của ai, chỉ INSERT
và đọc lại cột nó so); hàm đọc `game.admin_money_adjust_list` thuộc `admin_board_reader`. `backoffice_app` chỉ EXECUTE hai hàm.
`platform_app` (worker) đọc bảng và chỉ sửa `status, balance_after, done_at, note`.

### 3.2 Worker — `MoneyAdjustmentService` / `MoneyAdjustmentStore`

Nhịp 1 s, lệnh cũ trước, tối đa 20 lệnh một lượt. Mỗi lệnh (`MoneyAdjustmentStore.CarryOutAsync`):

1. Tìm ví chính (không mở ví mới — mở ở đây sẽ thành ví chính không có két). Không có ⇒ từ chối.
2. `PostWithinLockedAsync` khoá `[ví chính, coin_issuance]` (tăng dần). Trong giao dịch: đọc `kind` người chơi (≠ 1 ⇒ từ chối);
   số dư sau = số dư dưới khoá + amount; < 0 ⇒ từ chối "ví không đủ"; > 2^53 − 1 ⇒ từ chối; rồi
   `UPDATE … SET status = 2, balance_after … WHERE id = … AND status = 1 AND player_id = … AND amount = …` phải đúng 1 dòng (không thì
   ném, không tiền); trả hai bút toán. ⇒ **"đã làm" khi và chỉ khi xu đã đi.**
3. Từ chối ⇒ không giao dịch nào, khoá chưa dùng; lệnh `1 → 3` bằng cập nhật có điều kiện. Hai lượt cùng một lệnh (một từ chối, một
   thấy đủ xu sau đó): lượt áp thấy lệnh đã 3 ⇒ không tiền; lượt từ chối thấy lệnh đã 2 ⇒ không ghi gì.
4. `LedgerOutcomeUnknownException` / `LedgerUnavailableException` / lỗi lạ ⇒ lệnh giữ "chờ", lượt sau gửi lại **cùng khoá** (quy tắc 10).
   COMMIT mất phản hồi ⇒ lệnh đã là 2 trong chính giao dịch đó, không bị chọn lại. `IdempotencyConflictException` ⇒ 4 "kẹt", log Critical, không bù trừ.

### 3.3 API và trang

- `POST /api/admin/players/{id}/adjust` `{requestId, amount, reason}` — phiên + **superadmin** + CSRF; 202 `{orderId}`; 400
  `bad_request`/`bad_amount`/`bad_reason`; 404 `not_found`; 409 `request_conflict`; 422 `not_a_person`. Kiểm toán `player.money.adjust`
  cùng giao dịch với dòng lệnh (`MoneyAdjustmentAdmin.OrderAsync`).
- `GET /api/admin/money-adjustments?player=&id=&before=&size=&source=&status=&direction=` — phiên; mới nhất trước (`direction` 1 xu vào ví,
  −1 xu ra ví; pha 2).
- SPA: mục riêng **Quản lý › Cộng / trừ xu** (`Coins.tsx`: tìm người chơi + lịch sử lệnh của admin, lọc Tất cả · Cộng · Trừ — không bao giờ
  lẫn yêu cầu của người chơi) và nút **Xu** trên dòng người thật ở trang Người chơi
  (`Players.tsx`). Hộp thoại `AdjustDialog` (`MoneyAdjust.tsx`, `money.css`, tiền tố `mn-`): Cộng/Trừ, số xu, lý do, bước xác nhận,
  rồi hỏi lệnh mỗi giây (tối đa 30 s) tới khi worker trả lời. Một cú bấm một `requestId`; sửa form ⇒ id mới; gửi lại sau lỗi mạng ⇒ cùng id.
- Danh sách người chơi trả thêm `main` (ví chính riêng) cạnh `balance` (ví + két) — để admin thấy trừ được bao nhiêu (chỉ để xem).

### 3.4 Đối soát

- `MoneyAdjustmentMovedAsItsOrderSays` (`LedgerReconciler.AdminMoney.cs`): mọi giao dịch tham chiếu 35 là đúng một `coin_issue` khoá
  `admin-adjust:<id>` của một lệnh status 2 — hai bút toán, ví chính của đúng người chơi ±amount để lại đúng `balance_after`,
  `coin_issuance` ∓amount; và mọi lệnh status 2 có giao dịch đó.
- Thông báo (không phải vi phạm): lệnh chờ worker quá 5 phút, lệnh kẹt.

## 4. Pha 2 — người chơi xin, admin duyệt (luồng B) — ĐÃ LÀM

### 4.1 Giao thức cashier của client (`file:dòng`; viết tắt ở đầu `Platform.Api/Paygate/Cashier.cs`)

- Mọi lệnh đi `GET <paygate>?command=…` (`CTTdomainURL = services.paygate`, `BEConfigLoaderView.ts:398`), cổng có sẵn của két
  (`PaygateEndpoints.cs`). Lệnh mới: `fetchBankAccounts`, `createTransactionSlip`, `fetchTransactionSlipHistory`, `fetchDepositComplains`.
- **`fetchBankAccounts`** (`TopupPopup.ts:336-722`, `CashoutPopup.ts:537-936`): client lặp KHÔNG kiểm null `items`, `accounts`,
  `suggestedTransCode`, `depositTypes`, `digitalWallets`, `telcos` ⇒ luôn trả đủ, có thể rỗng. Tab nào hiện do dữ liệu quyết
  (`TopupPopup.ts:695-709`): chỉ `items` ⇒ chỉ tab "Ngân hàng tạo phiếu". Một ngân hàng `XuAo` (id 1, `supportWithdraw: true`), một tài khoản
  "QUỸ XU ẢO". `needVerifyBankAccount: false`. Không `verifiedBankAccounts` ⇒ ô số tài khoản/tên ở màn rút tự nhập.
- **Biểu tượng ngân hàng:** `rs_domain + "static/lb_icon_bank_" + tên.toLowerCase() + ".png"` (`TopupPopup.ts:365`, `CashoutPopup.ts:610`); ngân hàng
  **chỉ được liệt kê khi ảnh tải được** (`Downloader.loadRemoteSpriteFrame2` chỉ gọi lại khi không lỗi; `NganHangTaoPhieuTopupView.ts:299-321`).
  Trên VPS `rs_domain` là `./rs/` ⇒ `/rs/static/lb_icon_bank_xuao.png`, Caddy phục vụ từ `deploy/caddy/rs/static` (route mới
  `handle /rs/static/lb_icon_bank_*`, cùng khuôn `/rules/*`). Route **chỉ** ảnh ngân hàng: phần còn lại của `rs/static` (banner mặc định,
  avatar) là của bản phát hành client (`tools/client_release.py:72-73`) — route rộng `/rs/static/*` từng che mất chúng (e2e bắt được).
- **Nạp:** `createTransactionSlip&bankAccountId&slipType=1&amount&accountName&transactionCode&type` (`GameConfigManager.ts:369-375`,
  `NganHangTaoPhieuTopupView.ts:241-284`); form gốc bắt buộc số tiền, người gửi, ghi chú. `status 0` + `data.message` ⇒ popup, rồi lịch sử.
- **Rút:** `createTransactionSlip&bankId&slipType=2&amount&accountName&accountNumber` (`GameConfigManager.ts:774-782`, `NganHangCashoutView.ts:192-246`).
  `use2FA` mặc định true đổi sang đường hai bước có OTP; **get-bid nay trả `use2FA: false`** (`BootWireModels.cs`, khung vàng
  `BootRouteGoldenTests`) ⇒ một bước. Client gốc còn tự chặn dưới 200.000 ("Số tiền rút tối thiểu là 200,000 VNĐ",
  `NganHangCashoutView.ts:133`); chủ chốt bỏ ⇒ **vá client #61** (`VA-CLIENT.md`, CHỜ GÓI): client gửi phiếu, server xét theo cài đặt
  và từ chối dưới mức tối thiểu bằng lời của nó ("Số xu rút tối thiểu là 50.000.", hiện như mọi lời từ chối).
- **Lịch sử:** `fetchDepositComplains` phải `status 0` và `items: []` (null ⇒ lệnh sau gửi `limit=0`, `NapNganHangHistoryPopup.ts:229-270`);
  `fetchTransactionSlipHistory&slipType&limit&skip` — dòng `requestTime` (mili-giây), `amount`, `transactionCode` (`#id`), `statusDescription`,
  `status` (1 chờ · 2 xong · 3 từ chối: màu, `NapNganHangHistoryItemView.ts:185-192`) — chữ: chờ (admin chưa duyệt, đã duyệt chờ worker,
  kẹt) là **"Đang xử lý"**, xong "Thành công", từ chối "Từ chối" / "Từ chối, đã hoàn xu". ⚠️ Chữ chờ BẮT BUỘC là "Đang xử lý": sau
  khi gửi phiếu rút, client mở lịch sử bằng `autoShowPopup` → `fetchRespones`, hỏi lại 1,5 giây một lần **tới khi** JSON có chữ đó
  rồi mới hiện (`RutNganHangHistoryPopup.ts:255-298`); chữ khác ⇒ popup không bao giờ mở, client hỏi mãi (e2e lượt 4 bắt được với
  "Chờ duyệt"). Còn một cạnh của client gốc: yêu cầu được quyết TRƯỚC lần hỏi đầu (khoảng 1 giây) ⇒ cũng hỏi mãi tới khi tải lại —
  với người duyệt bằng tay thì không xảy ra. `bankReceive.{bankId, accountName, accountNumber}` (chuỗi:
  client đọc `.length`), `type`, `notes` (khác rỗng ⇒ nút chi tiết: lý do từ chối), `cryptoAmount: 0`, `rate: 0`.

### 4.2 Tiền

| Bước | Ai | Giao dịch (tham chiếu `(35, id)`) |
|---|---|---|
| Xin nạp | API | Không có. Dòng `source 2, status 0` |
| Xin rút | API | `money-request:<id>:hold` · `transfer` · ví chính −a → khoản giữ (AccountKind 91, chủ = id) +a. Thiếu ⇒ từ chối, không ghi gì (ràng buộc không âm) |
| Duyệt nạp | admin → worker | `admin-adjust:<id>` · `coin_issue` · `coin_issuance` −a → ví chính +a (như pha 1) |
| Duyệt rút | admin → worker | `admin-adjust:<id>` · `coin_issue` · khoản giữ −a → `coin_issuance` +a (đốt xu) |
| Từ chối nạp | admin | Không có. `status 3` ngay, kèm lý do |
| Từ chối rút | admin → worker | `money-request:<id>:return` · `transfer` · khoản giữ −a → ví chính +a; `status 3` |

- **Xét nhận** (`MoneyRequestStore.AdmitAsync`): trong giao dịch của chính yêu cầu, dưới khoá tư vấn của người chơi
  (`pg_advisory_xact_lock(hashtextextended('money-request:' || id, 0))`) ⇒ hai yêu cầu đồng thời không cùng qua được phép đếm. Người chơi phải là
  người (kind 1); cài đặt đọc trong giao dịch — không có dòng hoặc đang đóng ⇒ đóng (quy tắc 16); min/max theo chiều; số yêu cầu chờ (status 0, 1)
  mỗi chiều < `pending_most`.
- Id yêu cầu rút được **rút trước** từ sequence (khoản giữ thuộc nó, sổ cái tham chiếu nó) và chèn bằng `OVERRIDING SYSTEM VALUE` ⇒ lần thử lại sau
  "không rõ" dùng **cùng khoá, cùng id** (tối đa 3 lần), không bao giờ thành hai yêu cầu.
- **Quyết định** (`game.admin_decide_money_request`, chủ `money_adjuster`): cập nhật có điều kiện `status = 0` (quy tắc 18). Từ chối bắt buộc
  lý do (`ck_admin_money_adjust_refused_note`). Duyệt rút / từ chối rút ⇒ `status 1` + `decision`; worker làm.
- **Worker** (`MoneyAdjustmentStore.SettleHoldAsync`): khoá `[ví chính, khoản giữ(, coin_issuance)]`; khoản giữ phải đúng bằng số xin, lệch ⇒
  không chi gì, `status 4` "kẹt", log Critical (quy tắc 16). Đóng dòng trong cùng giao dịch như pha 1.
- **Cài đặt** `game.money_request_settings` (một dòng): `open`, nạp/rút min–max, `pending_most` (1–20). Mặc định khi migrate: **ĐÓNG**,
  10.000–500.000.000 / 50.000–500.000.000 / 3 (số chủ chốt). Admin sửa ở thẻ "Cài đặt yêu cầu nạp/rút".

### 4.3 Trang admin

Hai mục riêng (chủ chốt sau lần báo đầu: "nạp rút riêng, cộng trừ tiền riêng"):

- **Quản lý › Nạp / rút** (`Cashflow.tsx`) — CHỈ yêu cầu của người chơi. Hai tab **Nạp** · **Rút** (mỗi tab một số đếm chờ duyệt; bên cạnh là
  tổng xu đang giữ cho yêu cầu rút), mỗi tab có thẻ "Yêu cầu nạp/rút chờ duyệt" (`MoneyRequests.tsx`: mỗi yêu cầu một thẻ — số xu, người chơi,
  ví chính, số đang giữ, ô phiếu; Duyệt / Từ chối có bước xác nhận, từ chối bắt buộc lý do; tự làm mới 5 giây) và bảng "Lịch sử nạp/rút"
  (cột Phiếu: chủ TK · số TK · ghi chú người chơi gõ). Dưới cùng thẻ "Cài đặt nạp / rút". Số yêu cầu chờ hiện thành huy hiệu trên mục menu
  (hỏi 30 giây/lần).
- **Quản lý › Cộng / trừ xu** (`Coins.tsx`) — CHỈ lệnh admin tự làm (pha 1): tìm người chơi → hộp thoại; bảng "Lịch sử cộng / trừ xu" lọc
  Tất cả · Cộng · Trừ (cột Lý do).
- Lọc theo chiều ở DB (`game.admin_money_adjust_list(…, p_direction)`, `sign(amount)`), để mỗi danh sách phân trang đúng.

Endpoint: `POST /api/admin/money-adjustments/{id}/decide`, `GET|POST /api/admin/money-requests/settings` (`AdminMoneyRequestEndpoints.cs`),
`GET /api/admin/money-adjustments?source=&status=&direction=`.

### 4.4 Đối soát

- `MoneyAdjustmentMovedAsItsOrderSays` (viết lại): mọi giao dịch tham chiếu 35 được xét theo **vai trò của khoá** — `admin-adjust:<id>` (lệnh
  `status 2`; ví chính ±a đúng `balance_after`, hoặc khoản giữ của yêu cầu rút) · `:hold` (yêu cầu rút) · `:return` (yêu cầu rút bị từ chối) —
  hai bút toán, đúng tài khoản, đúng số; khoá lạ ⇒ vi phạm. Chiều ngược: lệnh xong có `admin-adjust`, yêu cầu rút có `:hold`, yêu cầu rút bị
  từ chối có `:return`.
- `MoneyRequestHoldHoldsItsRequest` (mới): mỗi khoản giữ thuộc một yêu cầu rút, giữ đúng số xin khi chờ (status 0, 1), về 0 khi xong (2, 3), và
  chỉ dịch theo giao dịch của chính yêu cầu đó.
- Thông báo lệnh chờ worker quá 5 phút tính từ lúc quyết định (`decided_at`) với yêu cầu.

## 5. Kiểm và đột biến

### 5.1 Pha 1

Test trên PostgreSQL thật, vai trò thật: `MoneyAdjustmentTests` (18 bài), `MoneyAdjustmentReconciliationTests` (8 bài). Chín đột biến,
mỗi cái làm đúng bài nhắm tới ĐỎ (ghi ở `NHAT-KY.md` 2026-11-22; chạy lại trên mã pha 2, vẫn 9/9 ĐỎ):

| # | Đột biến | Bài đỏ |
|---|---|---|
| M1 | Bỏ `UNIQUE (request_id)` | cùng request là cùng lệnh |
| M2 | Hàm trả lệnh cũ cho nội dung khác | cùng request là cùng lệnh |
| M3 | Bỏ `AND status = 1` ở cập nhật "đã làm" | lệnh đã từ chối không bao giờ được làm |
| M4 | Bỏ chặn số dư dưới khoá | trừ quá số dư bị từ chối |
| M5 | Coi "không rõ" là "từ chối" | lần thử bị cắt trước COMMIT |
| M6 | Worker bỏ kiểm người chơi | chỉ người chơi được cộng/trừ |
| M7 | Đối soát quên "ví của ai" | đối soát: xu sang người khác |
| M8 | Đối soát quên lệnh "đã làm" mà không có xu | đối soát: lệnh đã làm không có xu |
| M9 | Worker được sửa cả `amount` | quyền theo cột |

### 5.2 Pha 2

- **PostgreSQL thật:** `MoneyRequestTests` (12 bài: nạp/rút qua mọi đường, giữ xu, hoàn, đua yêu cầu cùng người, khoản giữ lệch ⇒ kẹt,
  "không rõ" gửi lại cùng khoá, cài đặt đóng/min/max/số chờ), `MoneyRequestReconciliationTests` (6 bài: mọi đường sạch; mỗi kiểu sai
  báo đúng **tập** phép kiểm, không thừa không thiếu). Cùng pha 1 + `LiveMigrationTests` + `SafeReconciliationTests`: 63/63.
- **Hợp đồng cashier** (`CashierEndpointContractTests`, đi qua API thật): cùng paygate, schema admin, danh sách người chơi — Identity 170/170.
  Khung vàng get-bid có `use2FA:false` — Api 94/94. Kiến trúc 76/76. Cả solution 0 lỗi 0 cảnh báo.
- **Client thật đầu–cuối** (`e2e/naprut-local.mjs` + `naprut-flow.mjs`: migrator, Api, GameHost, Worker, Admin thật sau Caddy giả https,
  Chrome chạy bản build client, admin đăng nhập bằng TOTP và bấm trên trang): đăng ký → Nạp 20.000 (popup, lịch sử "Đang xử lý") → admin
  duyệt ở tab Nạp → ví +20.000 (cmd 310) → Rút 250.000 (giữ ngay, popup, lịch sử tự mở) → admin từ chối ở tab Rút "Sai thông tin tài khoản"
  → xu về, lịch sử "Từ chối, đã hoàn xu" + nút chi tiết đúng lý do → Rút 300.000 duyệt → đốt xu → Rút 30.000 (dưới mức 50.000 của server):
  không giữ gì — client có #61 thì server từ chối, bản build trước #61 tự chặn ở 200.000 (bản đã chạy là bản trước #61) → trang "Cộng / trừ
  xu" riêng: admin cộng 5.000, trừ 2.000 trên trang, sảnh theo đúng, lịch sử lọc Cộng / Trừ chỉ có lệnh admin. Không 5xx, không lỗi trang;
  đối soát của worker sau lượt chạy sạch. **41/41.**
- **Đột biến** (mỗi cái sửa một chỗ, build 0 lỗi, bài nhắm tới ĐỎ, rồi khôi phục):

| # | Đột biến | Bài đỏ |
|---|---|---|
| P1 | Bỏ khoá tư vấn theo người chơi khi xét nhận | đua yêu cầu cùng người không vượt luật |
| P2 | Khoản giữ lệch vẫn chi | khoản giữ không giữ đúng số ⇒ không chi, kẹt |
| P3 | Hàm quyết định bỏ `AND a.status = 0` | yêu cầu nạp bị từ chối kết thúc ngay (quyết lần hai phải hụt) |
| P4 | Giữ xu "không rõ" không gửi lại | khoản giữ bị cắt trước COMMIT gửi lại cùng khoá, giữ một lần |
| P5 | Đối soát khoản giữ quên yêu cầu đã kết | yêu cầu/khoản giữ dịch sai bị báo |
| P6 | Đối soát quên giao dịch hoàn của yêu cầu bị từ chối | yêu cầu/khoản giữ dịch sai bị báo |
| P7 | Đối soát khoản giữ quên giao dịch lạ | yêu cầu/khoản giữ dịch sai bị báo (dòng "dịch ra rồi dịch về": thêm sau khi P7 lần đầu XANH) |

P1–P7 7/7 ĐỎ; M1–M9 chạy lại 9/9 ĐỎ.

## 6. Triển khai và vận hành

Pha 1 và pha 2 là hai đơn vị gộp + deploy riêng. Pha 2 thêm:

1. **Migration** V476 (EF `20261123001000_MoneyRequests`): AccountKind 91 vào danh sách đóng, cột quyết định + phiếu, bảng cài đặt, ba hàm.
   Migrator chạy như mọi lần deploy.
2. **Caddy:** `deploy/caddy/rs/static/lb_icon_bank_xuao.png` + route `handle /rs/static/lb_icon_bank_*` trong `Caddyfile`. Compose gắn cả
   `./caddy` vào `/etc/caddy` (`compose.yml:509`) và `rollout.sh` nạp lại Caddy ⇒ không có bước tay. Kiểm sau deploy:
   `/rs/static/lb_icon_bank_xuao.png` trả 200 ảnh PNG, và `/rs/static/sun_default_banner/banner0.png` (của bản phát hành) VẪN 200.
3. **get-bid** trả `use2FA: false` — là MÃ backend (`ClientConfigEndpoints.cs`, `BootWireModels.cs`), không phải cấu hình; đi cùng bản Api.
4. **Mở cho người chơi:** migrate xong yêu cầu **ĐÓNG**. Admin mở ở *Quản lý › Nạp / rút › Cài đặt yêu cầu nạp/rút* (bật "Mở", kiểm số).
   Đóng lại bất cứ lúc nào: yêu cầu mới bị từ chối ("Chức năng nạp/rút đang tạm đóng."), yêu cầu đang chờ vẫn duyệt/từ chối được.
5. **Client:** luồng chính chạy trên bản client hiện có. **Vá #61** (bỏ sàn rút 200.000 của client; nhánh client `naprut/client`
   `a318f6a6`) **CHỜ GÓI** — đi cùng lần build client kế; tới lúc đó màn gốc vẫn chặn rút dưới 200.000 (server nhận từ 50.000). Tab **"Thẻ
   cào"** ở màn rút luôn hiện (`CashoutPopup.ts:590`, theo thương hiệu); không có thẻ (`cashoutGiftCards` rỗng) mà bấm vào ⇒ client ném
   `TypeError … reading 'rates'` (`TheCaoCashoutView.ts:174-178`), màn thẻ trống — lỗi sẵn của client gốc, không đụng tiền; **chủ: để sau**.
6. **Theo dõi:** đối soát báo `MoneyRequestHoldHoldsItsRequest` / `MoneyAdjustmentMovedAsItsOrderSays`; thông báo lệnh chờ worker quá 5
   phút hoặc kẹt (`status 4`: khoản giữ lệch — xem log Critical, KHÔNG tự chi lại).

## 7. Pha 3 — ngân hàng cấu hình + thư khi cộng + tách tab Cộng/Trừ (V477, 2026-11-23) — ĐÃ LÀM

Chủ chốt (2026-11-23, trực tiếp): (a) tab **Cộng** riêng, tab **Trừ** riêng; (b) khi admin **cộng** xu thì **gửi thư** cho người chơi "bạn
đã được cộng tiền" — **cả khi duyệt nạp** (nạp-được-duyệt cũng là cộng), KHÔNG gửi khi trừ; (c) nạp phía người chơi vẫn "như thật": **tên +
số tài khoản ngân hàng hiển thị cấu hình trong admin**, bỏ nhãn "xu ảo" phía client — thực chất vẫn xu ảo.

### 7.1 Ngân hàng hiển thị (`game.money_request_settings` + V477)

- Thêm 5 cột vào bảng cài đặt: `bank_key`, `account_name`, `account_number`, `bank_branch`, `bank_note` (CHECK độ dài; tên + số không rỗng).
  Hai hàm SECURITY DEFINER đổi theo: `admin_set_money_request_settings` (12 tham số, `money_adjuster`) và `admin_money_request_settings`
  (trả thêm các khoá ngân hàng, `admin_board_reader`).
- **Danh mục ngân hàng ở C#** (`BankCatalog.cs`, một nguồn): `vietcombank` · `techcombank` · `mbbank` · `acb`. `bank_key` phải thuộc danh
  mục (admin endpoint từ chối key lạ; SQL chỉ chặn độ dài — key lạ chỉ làm ẩn ngân hàng, KHÔNG đụng tiền). Tên hiển thị = `DisplayOf(key)`;
  client tải icon `static/lb_icon_bank_<tên.toLowerCase()>.png` = `lb_icon_bank_<key>.png` ⇒ **mỗi key có một ảnh ship sẵn**
  (`deploy/caddy/rs/static/lb_icon_bank_{vietcombank,techcombank,mbbank,acb}.png`). Client chỉ liệt kê ngân hàng có icon tải được
  (NTP:299-321) ⇒ danh mục cố định là cách duy nhất "cấu hình được + trông thật + icon luôn có" mà KHÔNG vá client.
- `fetchBankAccounts` (`Cashier.BankAccountsAsync`, đọc như runtime role) trả tên + chủ TK + số TK + chi nhánh + ghi chú **từ cài đặt**
  (trước ghi cứng "XuAo"/"QUỸ XU ẢO"/ghi chú "xu ảo"). Mặc định V477 seed `vietcombank` + ghi chú không có chữ "xu ảo".
- Trang: thẻ "Cài đặt nạp / rút" (`MoneyRequests.tsx`) thêm phần **"Ngân hàng hiển thị cho người chơi khi nạp"**: dropdown ngân hàng (4) +
  chủ TK + số TK + chi nhánh + ghi chú. Danh sách 4 ngân hàng ở `api.ts` (`BANKS`). **Lead ship logo thật** cùng tên file khi deploy (bản
  tạm trong repo là wordmark trên nền màu).

### 7.2 Thư khi cộng (tác dụng phụ trên đường tiền — cẩn thận)

- Chèn một dòng `lobby.mail` ("Bạn đã được cộng tiền" + số dư) **trong chính giao dịch tiền** của `MoveMainAsync` khi `amount > 0`
  (hộp thư đi cùng bút toán, rule 6) ⇒ ghi **đúng một lần** với xu: replay `AlreadyApplied` không chạy work ⇒ không gửi hai lần. Work chạy
  bằng `platform_app` (nó đã UPDATE `game.admin_money_adjust`), mà `platform_app` có `INSERT (…) ON lobby.mail` (V035) ⇒ hợp lệ.
- **KHÔNG `NOTIFY` trong giao dịch tiền** (khoá toàn cụm lúc COMMIT, bài học P1): chuông người chơi được đánh thức **sau commit**
  (`WakeInboxAsync`, `LobbyBadges.TellAsync` trên kết nối khác, nuốt lỗi — mất báo thức thì sảnh vẫn đọc huy hiệu lúc LogIn/nối lại).
- Gửi cả khi admin tự cộng (`AdminDirect`) lẫn khi **duyệt nạp** (`PlayerRequest`, `amount > 0`) vì cả hai đi qua `MoveMainAsync amount>0`.
  Trừ (`amount < 0`) không gửi.

### 7.3 Tách tab Cộng / Trừ

- `Coins.tsx`: hai tab `mn-tabs` **Cộng** · **Trừ** (thay bộ lọc cũ). Mỗi tab: thẻ "Chọn người chơi để {cộng|trừ}" (hộp thoại mở đúng
  chiều — `AdjustDialog initialMode`, vẫn đổi được trong hộp thoại) + "Lịch sử {cộng|trừ} xu" lọc theo chiều ở DB (`p_direction`, pha 2).

### 7.4 Kiểm và đột biến (pha 3)

- **PostgreSQL thật:** `MoneyAdjustmentTests` thêm 2 bài (cộng gửi thư đúng một lần kể cả replay; trừ không gửi thư),
  `MoneyRequestTests` mở rộng (duyệt nạp cũng gửi thư; cài đặt lưu + đọc ngân hàng; key lạ bị từ chối; `ReadBankDisplayAsync`). Money 32/32.
- **Hợp đồng cashier:** `CashierEndpointContractTests` đổi kỳ vọng sang ngân hàng mặc định (Vietcombank, không "xu ảo") + kiểm đọc động
  (admin UPDATE sang Techcombank ⇒ `fetchBankAccounts` theo). Identity (cashier) 9/9.
- **Client thật đầu–cuối:** `naprut-flow.mjs` **45/45**, đối soát sạch — client hiện đúng ngân hàng cấu hình (Techcombank + icon + số TK từ
  cài đặt); thẻ cài đặt hiện đúng ngân hàng; duyệt nạp và admin cộng đều gửi thư, trừ không; tab Cộng/Trừ và lịch sử theo chiều.
- **Đột biến (5/5 ĐỎ, `scratchpad/mutate_bank_mail.py`):** MA1 thư gửi cả khi trừ → "trừ không gửi thư" đỏ · MA2 chèn thư hai lần → "gửi
  một lần kể cả replay" đỏ · MA3 sai tiêu đề thư → bài nội dung đỏ · MA4 `BankCatalog.Has` nhận mọi key → "key lạ bị từ chối" đỏ · MA5
  cashier bỏ qua cài đặt (ghi cứng tên) → "đọc động" đỏ.

### 7.5 Triển khai (pha 3)

- **Migration** V477 (EF `20261123002000_MoneyRequestBank`): 5 cột ngân hàng + đổi hai hàm. Migrator chạy như mọi lần.
- **Ảnh logo:** 4 file `deploy/caddy/rs/static/lb_icon_bank_{vietcombank,techcombank,mbbank,acb}.png` (bản tạm wordmark; **lead thay logo
  thật cùng tên khi deploy**). Route Caddy `/rs/static/lb_icon_bank_*` đã có từ pha 2 ⇒ phục vụ sẵn.
- **Không vá client** cho pha 3: nhãn "xu ảo" là chữ server trả (`fetchBankAccounts`), sửa server là đủ. (#61 pha 2 vẫn CHỜ GÓI như cũ.)
- Mặc định sau deploy: ngân hàng `vietcombank`, admin chỉnh trong *Nạp / rút › Cài đặt*. Thư bật ngay (không công tắc).

## 8. Pha 4 — nhiều ngân hàng người chơi tự chọn, mã QR, tách 3 trang, phong cách Kim khố vàng (V478, 2026-11-23) — ĐÃ LÀM

Chủ chốt (2026-11-23, trực tiếp): (a) hiển thị **NHIỀU ngân hàng**, người chơi tự chọn, không cố định một; (b) có **mã QR** ở màn nạp
(chủ chọn **tự tạo VietQR**); (c) admin **tách 3 trang riêng** — Nạp tiền, Rút tiền, Cài đặt nạp/rút — thiết kế rõ ràng, nhiều hiệu ứng,
hiện đại, có chất riêng; (d) chữ: user tạo lệnh được duyệt → "Nạp tiền thành công", admin tự cộng → "Cộng tiền thành công", **bỏ "xu" dùng
"tiền"/"đ"** cho quen thuộc. Số: V478, EF `20261123003000`. KHÔNG RefKind/AccountKind mới. Logo: chủ chốt **tải một lần từ CDN upstream
`staticmt.net` rồi tự host** (không hot-link), đúng tên `lb_icon_bank_<key>.png` — 24 logo thật trong `deploy/caddy/rs/static`.

### 8.1 Nhiều ngân hàng — `game.money_request_bank` (V478)

- Bảng mới: một dòng mỗi ngân hàng admin cấu hình — `deposit_open` (kèm `account_name`/`account_number`/`bank_branch`/`bank_note`),
  `withdraw_open`, `sort_order`. Ngân hàng chưa cấu hình lấy **mặc định danh mục**: rút MỞ (TK người chơi ở ngân hàng nào cũng được), nạp
  ĐÓNG. Hàm ghi `game.admin_set_money_request_bank` (`money_adjuster`), đọc trong `game.admin_money_request_settings` (trả `banks[]`).
- **Danh mục 24 ngân hàng ở C#** (`BankCatalog.cs`): mỗi dòng `(id cố định, key, tên hiển thị, BIN NAPAS)`. `id` = id trên dây
  (`bankAccountId`/`bankId`), không đổi không tái dùng. Tên.toLowerCase() = key = tên file icon ⇒ mỗi key một ảnh ship sẵn. Client chỉ hiện
  ngân hàng có icon tải được (NTP:299-321) ⇒ danh mục cố định là cách duy nhất "cấu hình được + trông thật + icon luôn có" không vá client.
- `fetchBankAccounts` (`Cashier.BankAccountsAsync`) trả **mọi** ngân hàng danh mục: ngân hàng nhận nạp kèm một tài khoản (id = id ngân hàng)
  + QR; ngân hàng nhận rút có `supportWithdraw`; mọi ngân hàng đều liệt kê để lịch sử tra tên theo id. Màn nạp của client dựng danh sách từ
  các tài khoản (chỉ ngân hàng nhận nạp), màn rút từ `supportWithdraw`.
- **Ngân hàng người chơi chọn ghi vào yêu cầu**: cột `game.admin_money_adjust.bank_key` (V478), CHECK `(source=2)=(bank_key IS NOT NULL)`
  (admin tự cộng/trừ không có ngân hàng). Backfill điền `bank_key` cho yêu cầu cũ (= ngân hàng V477, coalesce 'vietcombank') **TRƯỚC** khi
  thêm CHECK — không gãy migrate trên prod. Xét nhận (`AdmitAsync`) kiểm ngân hàng mở cho chiều đó trong giao dịch của yêu cầu; off danh mục
  ⇒ từ chối (rule 16). `bank_key` là một phần nội dung yêu cầu: khoá giữ rút (`money-request:<id>:hold`) + intent mang `bankKey`, id sinh mới
  mỗi lần ⇒ gửi lại cùng yêu cầu = cùng ngân hàng; cấp `INSERT (bank_key)` chỉ cho `platform_app`.

### 8.2 Mã QR — VietQR tự tạo (`VietQr.cs`)

- Chuỗi **VietQR tĩnh** (chuẩn EMVCo / NAPAS 247): GUID `A000000727`, BIN ngân hàng, số TK, dịch vụ `QRIBFTTA`, VND, VN, CRC-16/CCITT-FALSE;
  **không có số tiền** (người chơi tự nhập). Ảnh PNG dựng **trong tiến trình** bằng **`Net.Codecrete.QrCodeGenerator` 3.2.1** (MIT, 0 phụ
  thuộc, PngBitmap thuần managed — **KHÔNG** `System.Drawing`; QRCoder bị loại vì kéo `System.Drawing.Common` trên net6.0+, CLAUDE.md §1).
  Không gọi API ảnh ngoài ⇒ không nới CSP cho host ngoài.
- Client lấy `qrCodeImage` base64 và vẽ từ `data:image/jpeg;base64,…` (NTP:351-396) ⇒ CSP site game nới `img-src 'self' data:`
  (`deploy/caddy/Caddyfile`, chỉ thêm `data:`, không đụng script/default; ảnh data: không chạy mã). Admin xem trước QR qua
  `GET /api/admin/money-requests/qr?key=&account=` (PNG cùng origin, hợp CSP admin).
- **QR là VietQR THẬT**: app ngân hàng thật quét được, điền lệnh chuyển tới số TK admin nhập — chủ đã chọn biết điều này (AskUserQuestion). Hệ
  vẫn không nhận tiền thật (xu chỉ vào ví khi admin duyệt). Trang Cài đặt có dòng nhắc admin **nên nhập số TK giả** cho sandbox.

### 8.3 Ba trang admin + Kim khố vàng

- `Deposits.tsx` (Nạp tiền) · `Withdrawals.tsx` (Rút tiền): mỗi trang hàng chờ + lịch sử một chiều (`RequestsPage` dùng chung); thẻ yêu cầu
  hiện chip ngân hàng. `MoneySettings.tsx` (Cài đặt nạp/rút): `RulesCard` (mở/đóng, mức, số chờ) + `BankManager` (lưới 24 ngân hàng, mỗi thẻ
  bật nhận nạp/rút + số TK + QR xem trước). Mục "Cộng / trừ tiền" (`Coins.tsx`) giữ. Nav `App.tsx`: `deposits`/`withdrawals`/`moneysettings`,
  huy hiệu chờ duyệt tách nạp/rút.
- Phong cách **Kim khố vàng** (`money.css`, token `--mng` sáng/tối): tiêu đề chải vàng, nút vàng ánh kim, thẻ ngân hàng nở dần + sáng vàng khi
  đã cấu hình, QR bật hiện; mọi chuyển động dừng dưới `prefers-reduced-motion`. Logo ngân hàng ở rs_domain (khác origin admin) ⇒ admin hiện
  **chip tên vàng**, không ảnh (CSP admin `default-src 'self'`).
- Chữ "tiền"/"đ" phía người chơi (cashier, thư, lịch sử) và cả trang admin; thư phân nguồn (§8.4).

### 8.4 Thư khi cộng — phân nguồn, chữ "tiền"

`MoneyAdjustmentStore.CreditMail(source, …)`: duyệt nạp của người chơi (source 2) → "Nạp tiền thành công / Yêu cầu nạp …đ của bạn đã được
duyệt thành công"; admin tự cộng (source 1) → "Cộng tiền thành công / Tài khoản vừa được cộng …đ". Vẫn chèn `lobby.mail` TRONG giao dịch
tiền khi `amount>0`, đúng một lần. Thư **kết quả rút** (rút duyệt/từ chối, nạp từ chối) do **làn tin-thư** làm (đọc sau sự kiện), không ở đây.

### 8.5 Kiểm và đột biến (pha 4)

- **PostgreSQL thật:** Ledger **51/51** — `MoneyRequestTests` (nhiều ngân hàng: cấu hình, mở/đóng theo chiều, key lạ từ chối, liệt kê 24),
  `VietQrTests` (CRC-16/CCITT-FALSE, chuỗi VietQR, PNG, từ chối BIN/TK sai), `BankCatalogTests` (bất biến tên→key, BIN, id, **mỗi key có ảnh
  ship**), `MoneyAdjustmentTests` + `MoneyRequestReconciliationTests`. Cashier contract **10/10** (24 ngân hàng + QR base64 + đọc cấu hình +
  chữ "tiền"đ + ngân hàng đóng nạp từ chối). `dotnet list package --include-transitive | grep drawing` RỖNG. Solution + SPA sạch.
- **Client thật đầu–cuối** (`naprut-flow.mjs`): client hiện Techcombank (icon + số TK + QR), 3 trang nav, duyệt nạp/rút, thẻ cài đặt đánh dấu
  ngân hàng cấu hình + QR sống trong trình sửa, thư duyệt nạp, tab Cộng/Trừ. Đối soát sạch.
- **Đột biến (4/4 ĐỎ, `scratchpad/mutate_banks.py`):** bỏ chặn ngân hàng-đóng · đảo chữ thư nạp/cộng · danh mục nhận mọi key · sai mầm CRC QR.

### 8.6 Triển khai (pha 4)

- **Migration** V478 (EF `20261123003000_MoneyRequestBanks`): bảng `money_request_bank` + cột `bank_key` + hàm `admin_set_money_request_bank`
  + đổi hàm đọc. Backfill trước, CHECK sau.
- **24 logo thật** `deploy/caddy/rs/static/lb_icon_bank_<key>.png` (tải một lần từ staticmt.net, tự host). Route Caddy đã có.
- **CSP** `deploy/caddy/Caddyfile` site game: `img-src 'self' data:` (cho QR). Deploy cùng batch (đừng deploy Caddy lẻ).
- **Gói ghim** `Net.Codecrete.QrCodeGenerator` 3.2.1 ở `Directory.Packages.props`, chỉ tham chiếu ở `Platform.Infrastructure`.
- Mặc định sau deploy: vietcombank nhận nạp (TK backfill từ V477, nên admin đặt TK thật/giả lại), các ngân hàng khác nhận rút. Cổng vẫn ĐÓNG.

## 9. Pha 5 — mã giao dịch, chữ người chơi, hàng chờ dạng bảng (2026-11-23) — ĐÃ LÀM

Chủ giao trực tiếp (2026-11-23), 7 điểm: (1) lời popup gửi yêu cầu bỏ "Admin duyệt xong, tiền sẽ vào tài khoản" / "Số tiền đã được tạm giữ,
chờ admin duyệt"; (2) huy hiệu chờ duyệt ở menu admin là **vòng tròn đỏ**; (3) hàng chờ nạp/rút dễ nhìn khi vài chục – vài trăm lệnh;
(4) duyệt xong **tự làm mới**, không tải lại tay; (5) mọi chữ người chơi đọc: "tiền" không "xu", **bỏ hết chữ "duyệt"** (thư "đã được duyệt
thành công" → "đã thành công"); (6) mã giao dịch không còn `#1, #2, #3` (lộ số lệnh) mà mỗi lệnh một mã kiểu `5JH4XR`, `#id` chỉ còn ở admin;
(7) bỏ các câu hướng dẫn dài trên trang admin (chủ tự rõ), chỉ giữ chỗ thật cần và ngắn nhất. **Không đổi lược đồ**; một migration chỉ dữ
liệu (V479, §9.6) dọn câu ghi chú cũ có "xu"/"duyệt".

### 9.1 Mã giao dịch — `MoneyCode` (`Platform.Infrastructure/MoneyAdjustments/MoneyCode.cs`)

- `MoneyCode.Of(id)`: id đưa qua một **hoán vị cố định 30 bit** (mạng Feistel 4 vòng trên hai nửa 15 bit) rồi viết bằng 6 ký hiệu trong
  bảng 32 ký tự (`2–9`, `A–Z` bỏ `I`, `O`; không `0`, `1`). Hoán vị ⇒ một id một mã, một mã một id: **không bao giờ trùng, không lưu gì,
  không đổi DB**; `MoneyCode.TryRead(code)` đọc ngược ra id (không phân biệt hoa thường, bỏ khoảng trắng hai đầu; sai độ dài / ký tự ngoài
  bảng ⇒ không phải mã). Miền: id 1 … 2^30 − 1 (hơn một tỷ lệnh); ngoài miền ném `ArgumentOutOfRangeException` (không id thật nào chạm).
- Đây là **che** — giấu số lượng lệnh khỏi mắt người chơi — không phải bảo vệ: lệnh chỉ đọc được qua phiên của chính người chơi hoặc admin;
  khoá các vòng nằm trong mã nguồn là đúng ý.
- 🔴 **Ánh xạ là hợp đồng:** mã đã hiện cho người chơi (lịch sử, thư) phải mãi chỉ đúng lệnh đó ⇒ không đổi bảng ký hiệu, số vòng, khoá
  (`MoneyCodeTests` ghim: #1 `DZRQUS`, #2 `P2HH47`, #5 `N2KMTB`, #9 `XFYDE5`, #1000 `8TQQ8K`).
- Dùng ở: popup gửi yêu cầu (`CashierMessages.Requested`), ô `transactionCode` của lịch sử (`Cashier.LineOf` — **tên ô giữ nguyên**, chỉ đổi
  giá trị), thư cộng tiền (`MoneyAdjustmentStore.CreditMail`), danh sách admin (`MoneyAdjustmentAdmin.WithCodes` thêm `code` vào mỗi dòng; tìm
  theo `GET /api/admin/money-adjustments?code=` → `TryRead` → id; mã lạ ⇒ `[]`).
- **Thư trong giao dịch tiền không được ném:** mã của thư tính **trước** khi vào closure sổ cái (`MoveMainAsync`), closure chỉ ghép chuỗi ⇒
  bảo đảm "payload thư không bao giờ ném" của pha 3 vẫn đúng.

### 9.2 Chữ người chơi đọc

| Chỗ | Trước | Sau |
|---|---|---|
| Popup gửi nạp | Đã gửi yêu cầu nạp tiền 100.000đ (#5). Admin duyệt xong, tiền sẽ vào tài khoản. | Đã gửi yêu cầu nạp tiền 100.000đ thành công! Mã giao dịch: N2KMTB. Theo dõi trạng thái trong mục Lịch sử. |
| Popup gửi rút | Đã gửi yêu cầu rút tiền 100.000đ (#5). Số tiền đã được tạm giữ, chờ admin duyệt. | Đã gửi yêu cầu rút tiền 100.000đ thành công! Mã giao dịch: N2KMTB. Theo dõi trạng thái trong mục Lịch sử. |
| Vượt số yêu cầu chờ | Bạn đang có 3 yêu cầu nạp chờ duyệt. Vui lòng chờ admin xử lý. | Bạn đang có 3 yêu cầu nạp đang xử lý. Vui lòng đợi các yêu cầu này hoàn tất. |
| Lịch sử rút bị từ chối | Từ chối, đã hoàn xu | Từ chối, đã hoàn tiền |
| Thư nạp thành công | Yêu cầu nạp …đ của bạn đã được duyệt thành công. Số dư hiện tại: …đ. Chúc bạn chơi vui vẻ! | Yêu cầu nạp …đ của bạn đã thành công. Mã giao dịch: N2KMTB. Số dư hiện tại: …đ. Chúc bạn chơi vui vẻ! |
| Thư cộng tiền | Tài khoản của bạn vừa được cộng …đ. Số dư hiện tại: …đ. … | Tài khoản của bạn vừa được cộng …đ. Mã giao dịch: N2KMTB. Số dư hiện tại: …đ. … |
| Mã GD lịch sử nạp | `#5` | `N2KMTB` |

"Bỏ chữ duyệt" là **phía người chơi**: trang admin vẫn có nút "Duyệt" (việc của admin). Thư **kết quả** rút/từ chối nạp là của làn Tin tức &
Thư — lead đã chuyển luật chữ này + `MoneyCode` cho làn đó. Phía admin "xu" → "tiền" cả ở hộp thoại, lỗi, nút "Tiền" ở trang Người chơi, ghi
chú lệnh ("ví chính không đủ tiền để trừ"), lý do lưu của yêu cầu mới ("Người chơi xin nạp tiền"; dòng cũ giữ nguyên chữ cũ).

### 9.3 Trang admin — bảng hàng chờ, tự làm mới, huy hiệu đỏ, bỏ hướng dẫn

- **Hàng chờ là bảng** (`MoneyRequests.tsx` `RequestQueue`/`QueueRow`): một dòng một yêu cầu — Mã GD (mã + `#id` nhỏ), thời gian + đã chờ bao
  lâu (≥ 15 phút vàng, ≥ 1 giờ đỏ), người chơi (+ TEST), ngân hàng, người gửi · ghi chú / chủ TK · số TK, số dư, số tiền, nút Duyệt / Từ chối.
  Thanh trên: tìm (mã, tài khoản, tên, ID, STK, ngân hàng — lọc tại chỗ), sắp xếp (cũ nhất · mới nhất · số tiền lớn nhất), đếm + tổng tiền đang
  lọc. Xác nhận ngay dưới dòng (một dòng mở một lúc); dòng vừa đến loé vàng, dòng vừa duyệt/từ chối loé xanh/đỏ rồi rời bảng. Tiêu đề bảng
  dính khi cuộn. Đọc tối đa 1.000 yêu cầu chờ (trang 200 — cực đại của hàm danh sách).
- **Lịch sử** (`MoneyAdjust.tsx` `AdjustmentTable`): thêm cột Mã GD, ô tìm (mã · `#số lệnh` · ID người chơi · tên tài khoản qua danh sách người
  chơi), chip trạng thái (Tất cả · Thành công · Từ chối). Trạng thái vừa đổi thì nảy.
- **Tự làm mới, tiết kiệm lượt gọi** (admin host giới hạn **60 lượt/phút/địa chỉ**, `AdminAuthEndpoints`): hàng chờ 5 s, cài đặt 20 s, lịch sử
  30 s; sau một lần duyệt, lịch sử đọc lại sau 1,5 s rồi mỗi 2 s tới khi lệnh vừa duyệt kết thúc (tối đa 8 lần, gộp khi duyệt liền tay), rồi
  cài đặt đọc lại một lần (số đang giữ, số chờ). Lỗi đọc nền không xoá dữ liệu đang hiện. Dòng vừa duyệt bị loại khỏi kết quả đọc trễ trong 1 phút
  (không nhấp nháy quay lại).
- **Huy hiệu menu đỏ** (`index.css` `.nav-badge.hot`): vòng tròn đỏ nảy khi số đổi; thu menu (desktop) còn chấm đỏ trên icon. Trang nạp/rút
  báo số ngay qua sự kiện cửa sổ `api.AWAITING_EVENT` (`tellAwaiting`) — huy hiệu theo tức thì, không thêm lượt gọi.
- **Bỏ hướng dẫn:** phụ đề trang Nạp/Rút/Cài đặt/Cộng–trừ, các dòng "sub" của thẻ, hai đoạn nhắc ở lưới ngân hàng (kể cả nhắc "nên nhập số tài
  khoản giả" — chủ tự rõ), câu "Số tiền đang giữ sẽ được trả lại". Giữ: nhãn ô, lỗi kiểm hợp lệ ngắn, ô lý do từ chối "(người chơi thấy)".
  Số tiền đang giữ (Rút) thành ô số trên đầu trang thay dải chữ.
- **Sửa lỗi có từ pha 4:** hộp sửa ngân hàng nằm trong thẻ "Ngân hàng" (thẻ có animation ⇒ là khối chứa của `position: fixed`) nên bị nhốt
  trong thẻ — chỉ phủ mờ thẻ, căn giữa theo thẻ, nút "Lưu" có thể rơi dưới màn hình. Giờ vẽ ra `document.body` (`createPortal`), token vàng
  khai thêm cho `.mn-bankmodal`.

### 9.4 Vá client #62 (CHỜ GÓI)

Lịch sử RÚT của client ghi cứng `transactionCode = "N/A"` và `type = "Rút"` (`RutNganHangHistoryPopup.ts:209/212`, `:276/279`) ⇒ #62 lấy mã
server gửi (`|| "N/A"`) và "Rút tiền" (như lịch sử nạp hiện "Nạp tiền"). Chi tiết `VA-CLIENT.md`. Không có #62 thì lịch sử rút vẫn chạy, chỉ
hiện "N/A" như cũ.

### 9.5 Kiểm (pha 5)

- **Thuần:** `MoneyCodeTests` 25/25 (đọc ngược 200.000 id + biên + rải cả miền; không trùng; mã liền nhau không có thứ tự — tỉ lệ đi lên
  trong 850…1.150 / 1.999, không cặp liền nào chung 3 ký tự đầu; mã ghim; chuỗi không phải mã; ngoài miền ném). `CashierWordsTests` 2/2
  (mọi lời từ chối × hai chiều, mọi trạng thái lịch sử × hai chiều, popup, thư hai nguồn: không "xu" (đúng từ, không bắt "xuất"), không
  "duyệt", không "admin"; đòi thấy ≥ N câu và có câu "Từ chối, đã hoàn tiền").
- **PostgreSQL thật:** `MoneyAdjustmentTests` 20/20 (thư có mã; danh sách có `code`), `MoneyRequestTests` 14/14 (thư nạp nguyên văn có mã; V479),
  `MoneyRequestReconciliationTests` 6/6, cashier contract 10/10 (popup + lịch sử nạp + lịch sử rút mang mã, không `#id`).
- **Client thật** (`e2e/naprut-flow.mjs`): popup có mã đúng dạng, lịch sử nạp hiện đúng mã; dòng admin `data-code` = mã người chơi được; huy
  hiệu đỏ (`rgb(229, 72, 77)`) giảm một **không tải lại**; lịch sử tự hiện "Thành công"/"Từ chối" **không tải lại**; tìm theo mã ra đúng một
  dòng; trang cài đặt không còn câu hướng dẫn; mọi câu người chơi nhận (trả lời cashier + thư) không "xu"/"duyệt"/"admin". Lịch sử rút: có
  #62 thì đúng mã, chưa có thì "N/A" (bước tự nhận). Số đang giữ về 0đ không tải lại; hộp sửa ngân hàng phủ cả trang. **65/65**, đối soát sạch.
- **Đột biến (6/6 ĐỎ, `scratchpad/mutate5.py`):** đổi một khoá vòng (mã đã phát đổi) · chạy vòng ngược sai thứ tự (mã không đọc ngược) · "hoàn
  xu" · "được duyệt" · lịch sử trả "#id" · V479 xoá mọi ghi chú có "xu" (cả ghi chú admin).

### 9.6 Triển khai (pha 5)

- **Migration V479** (EF `20261123120000_MoneyRequestBankNote`) — **chỉ dữ liệu**: dòng `game.money_request_bank` còn đúng nguyên văn ghi chú
  mặc định của V477 ("Nhập số xu muốn nạp… Admin duyệt xong, xu vào ví.", V478 chép sang Vietcombank) ⇒ ghi chú rỗng, `changed_by =
  'migration V479'`. Ghi chú admin tự gõ giữ nguyên. Prod (kiểm chỉ đọc 23/11): 3 ngân hàng admin đã lưu với ghi chú rỗng ⇒ 0 dòng đổi.
- Không cấu hình, không Caddy, không gói mới. SPA build cùng Admin như thường lệ.
- **Vá client #62** CHỜ GÓI (lead build cùng #60i + #61). Chưa có #62: lịch sử rút vẫn chạy, ô mã hiện "N/A" như cũ.
