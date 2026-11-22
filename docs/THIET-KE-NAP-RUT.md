# Thiết kế Nạp / Rút xu (admin cộng–trừ + yêu cầu của người chơi)
Ngày: 2026-11-22 · Trạng thái: 🟢 HIỆN HÀNH — thiết kế làn "Nạp Rút": pha 1 (admin cộng/trừ) đã làm; pha 2 (người chơi xin, admin duyệt) đã duyệt plan, chưa làm.

Xu ảo, không có tiền thật: chính sách ở `TINH-NANG-CHO-PHEP.md`, không bàn lại ở đây. Đây là đường tiền ⇒ mọi quy tắc `CLAUDE.md` §3.

## Mục lục
1. Chủ dự án đã chốt
2. Kiến trúc chung (cả hai pha)
3. Pha 1 — admin cộng/trừ (luồng A) — ĐÃ LÀM
4. Pha 2 — người chơi xin, admin duyệt (luồng B) — CHƯA LÀM
5. Kiểm và đột biến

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
| Màn client (B) | Dùng màn Nạp/Rút gốc của client (tab Ngân hàng), một "ngân hàng" giả XU ẢO, tab khác ẩn |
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
- `GET /api/admin/money-adjustments?player=&id=&before=&size=` — phiên; mới nhất trước.
- SPA: mục **Quản lý › Nạp / rút** (`Cashflow.tsx`: tìm người chơi + lịch sử lệnh) và nút **Xu** trên dòng người thật ở trang Người chơi
  (`Players.tsx`). Hộp thoại `AdjustDialog` (`MoneyAdjust.tsx`, `money.css`, tiền tố `mn-`): Cộng/Trừ, số xu, lý do, bước xác nhận,
  rồi hỏi lệnh mỗi giây (tối đa 30 s) tới khi worker trả lời. Một cú bấm một `requestId`; sửa form ⇒ id mới; gửi lại sau lỗi mạng ⇒ cùng id.
- Danh sách người chơi trả thêm `main` (ví chính riêng) cạnh `balance` (ví + két) — để admin thấy trừ được bao nhiêu (chỉ để xem).

### 3.4 Đối soát

- `MoneyAdjustmentMovedAsItsOrderSays` (`LedgerReconciler.AdminMoney.cs`): mọi giao dịch tham chiếu 35 là đúng một `coin_issue` khoá
  `admin-adjust:<id>` của một lệnh status 2 — hai bút toán, ví chính của đúng người chơi ±amount để lại đúng `balance_after`,
  `coin_issuance` ∓amount; và mọi lệnh status 2 có giao dịch đó.
- Thông báo (không phải vi phạm): lệnh chờ worker quá 5 phút, lệnh kẹt.

## 4. Pha 2 — người chơi xin, admin duyệt (luồng B) — CHƯA LÀM

### 4.1 Giao thức cashier của client (đã khảo sát, `file:dòng`)

- Mọi lệnh đi `GET <paygate>?command=…` (`CTTdomainURL = services.paygate`, `BEConfigLoaderView.ts:398`). Backend đã có cổng này cho
  két và trả "chưa hỗ trợ" cho lệnh khác (`PaygateEndpoints.cs:14-17, 88-92`) ⇒ chỉ thêm lệnh vào đây.
- `fetchBankAccounts` (`GameConfigManager.ts:649-651`): tab nào hiện **do dữ liệu server quyết** (`TopupPopup.ts:695-709`). Chỉ trả
  `items` (một ngân hàng giả) ⇒ chỉ tab "Ngân hàng tạo phiếu". Biểu tượng ngân hàng là ảnh `rs_domain + "static/lb_icon_bank_<tên>.png"`,
  ngân hàng chỉ hiện khi ảnh tải được (`TopupPopup.ts:365`, `NganHangTaoPhieuTopupView.ts:299-321`).
- Nạp: `createTransactionSlip&bankAccountId&slipType=1&amount&accountName&transactionCode&type` (`GameConfigManager.ts:369-375`,
  `NganHangTaoPhieuTopupView.ts:241-284`); form gốc bắt buộc số tiền, người gửi, ghi chú.
- Rút: `createTransactionSlip&bankId&slipType=2&amount&accountName&accountNumber` (`GameConfigManager.ts:774-782`). Client làm mới số dư
  ngay sau khi gửi (`NganHangCashoutView.ts:241`). Cờ `use2FA` (mặc định true) đổi sang đường hai bước có OTP (`OTPCashoutHandler.ts:69-144`);
  server đặt `use2FA: false` trong get-bid (`BEConfigLoaderView.ts:402-405`) ⇒ một bước.
- Lịch sử: `fetchTransactionSlipHistory&slipType&limit&skip` (`GameConfigManager.ts:823-837`); dòng `time, amount, bank, type,
  transactionCode, state, status, notes` (`NapNganHangHistoryItemView.ts:150-185`, `RutNganHangHistoryItemView.ts:138-169`).
  `fetchDepositComplains` ⇒ rỗng. Tab rút thẻ cào luôn hiện (`CashoutPopup.ts:590-591`) ⇒ danh sách rỗng. Client không có nút huỷ yêu cầu.
- ⇒ Có thể **không cần vá mã client**: cần ảnh biểu tượng ở rs_domain + `use2FA: false` (hạ tầng/cấu hình, lead lo lúc deploy). Bắt buộc
  chạy client thật đầu–cuối trước khi báo xong; màn gốc không chạy được thì mới tính vá client (báo lead, cần chủ duyệt + build).

### 4.2 Thiết kế (V476, AccountKind 91, EF `20261123001000+` — lead đã giữ chỗ)

- Bảng cài đặt một dòng: bật/tắt, nạp min/max, rút min/max, số yêu cầu chờ tối đa mỗi loại; admin sửa qua hàm `SECURITY DEFINER`; API
  người chơi đọc lúc nhận yêu cầu. Trần kỹ thuật 1.000 tỷ vẫn là `CHECK`.
- Yêu cầu nạp: API (`platform_app`) ghi dòng `source 2, status 0`, không tiền. Duyệt ⇒ `1` ⇒ worker phát xu như luồng A. Từ chối ⇒ `3`.
- Yêu cầu rút: API ghi dòng + MỘT giao dịch `transfer` ví chính → **khoản giữ của yêu cầu** (AccountKind 91, không âm, chủ = id yêu cầu),
  quyết dưới khoá, thiếu ⇒ từ chối không ghi gì. Duyệt ⇒ worker `coin_issue` khoản giữ → `coin_issuance`. Từ chối ⇒ worker `transfer`
  khoản giữ → ví chính. Mỗi bước một khoá riêng, idempotent.
- Thêm cột duyệt (`decided_by`, `decided_at`) và các ô phiếu của client (người gửi, ghi chú, số TK, tên TK).
- Đối soát khoản giữ: yêu cầu rút đang chờ giữ đúng số xin; xong ⇒ về 0; Σ khoản giữ = Σ yêu cầu rút chờ; 91 chỉ dịch theo yêu cầu của nó.
- Admin: trang hàng chờ (Duyệt / Từ chối + lý do, số chờ trên menu) + thẻ cài đặt.

## 5. Kiểm và đột biến (pha 1)

Test trên PostgreSQL thật, vai trò thật: `MoneyAdjustmentTests` (18 bài), `MoneyAdjustmentReconciliationTests` (8 bài). Chín đột biến,
mỗi cái làm đúng bài nhắm tới ĐỎ (ghi ở `NHAT-KY.md` 2026-11-22):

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
