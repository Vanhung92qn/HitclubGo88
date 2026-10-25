---
name: reset-du-lieu-nap-rut
description: "2026-10-05 ĐÃ RESET SẠCH 8 bảng nạp/rút người chơi (16.229 dòng, kể cả 797 lệnh rút chờ 670 tỷ xoá KHÔNG hoàn); đường lùi zz_Reset20261005_* + .bak; bẫy deadlock chụp-rồi-khoá"
metadata:
  node_type: memory
  type: project
  originSessionId: 87bf994f-a918-4112-a019-e9738aee72ae
  modified: 2026-10-04T19:54:19.622Z
---

**Owner chốt 2026-10-05** (qua 3 câu hỏi, chọn rõ ràng): reset sạch TOÀN BỘ dữ liệu nạp/rút
người chơi — kể cả 17 khách nạp thật qua CTT, dấu X2, và mọi lệnh rút chờ **xoá KHÔNG hoàn**, gồm
cả 11 lệnh (~59 triệu) của 7 khách đã nạp tiền thật (haotran207, emvui223, nguyenle76, duonghy123,
ngoc1235, ongkhe2010, namvan123111). Khách khiếu nại → tra `dbo.zz_Reset20261005_CasoutBank`.

**Đã xoá (BettingGameCore):** CasoutBank 2.072 · UserBankRequest 1.717 · UserTransactionHistory
12.140 · CasinPayment 100 · UserGatewayDeposit 183 · PromoFirstDepositBonus 14 · UserCardSwap 1 ·
UserCardCashoutSumary 2 = **16.229**. Lệnh rút chờ lúc xoá: 797 lệnh / 670.274.525.116đ / 108 người.
Tiền đã bị trừ ví lúc tạo lệnh (`SP_Casout_Bank` → `SP_UserBalance_Exchange`) nên **mất hẳn**; sổ
cái `Transactions` còn dòng trừ không có lệnh đi kèm — chủ đích, Owner đã chấp nhận.
**KHÔNG đụng:** Transactions, BalanceLogs, WalletLogs, UserBalance, led.*, QuestProgress, bảng cấu
hình (Banks, BankPartners, Cards, Momos, USDTPartners…).

**Đường lùi:** 8 bảng chụp `dbo.zz_Reset20261005_<Bảng>` (vẫn nằm trong BettingGameCore, CHƯA xoá
— Owner quyết khi nào drop) + `C:\SQLBackup\BettingGameCore_20261005_before_reset_deposit_withdraw.bak`
(2,1 GB, `RESTORE VERIFYONLY` đạt) + log chạy `C:\SQLBackup\BettingGameCore_20261005_R1_reset_apply.log`.
Script: `Database/BettingGameCore/_migrations/2026-10-05_R1_reset_player_deposit_withdraw_data.sql`
+ `2026-10-05_R1.rollback.reset_player_deposit_withdraw_data.sql` — mặc định `@_Commit = 0` (chạy
thử). Đã thử trọn vòng trong một transaction: reset → khôi phục khớp **số dòng + checksum** cả 8
bảng → ROLLBACK. Khôi phục KHÔNG cần đụng số dư (reset không di chuyển tiền). CHƯA commit git.

**DELETE, không TRUNCATE:** TRUNCATE đặt lại IDENTITY, mà `FN_Account_TotalBank` join
`Transactions.FromTransID = UserBankRequest.RequestID` ⇒ ID tái dùng sẽ gắn sổ cái cũ vào lệnh mới.
Sau reset IDENT_CURRENT = max cũ (CasoutBank 29041, UBR 2174, UTH 22092, UGD 197).

🔴 **BẪY deadlock (đã dính, tự ROLLBACK sạch, không mất gì):** lần thử đầu `SELECT INTO` bảng chụp
rồi mới khoá bảng kế tiếp ⇒ vừa giữ khoá catalog vừa chờ khoá bảng ⇒ `1205 lock | communication
buffer` ở bảng thứ 3. Có tiến trình đọc UBR liên tục: `fn_Vip_Get_TotalDeposit` (2.520 lần, từ
`SP_UserPrivilege_Calculate_Rank` trong job đồng bộ lịch sử mỗi phút). **Chữa: khoá HẾT bảng trước
(`TABLOCKX, HOLDLOCK`, thứ tự cố định theo `SP_Casout_Bank_Transaction_Create`) rồi mới chụp/xoá +
`MAXDOP 1` + `DEADLOCK_PRIORITY LOW`** ⇒ chạy được ngay. Đừng đào deadlock graph: file system_health
chưa kịp ghi, ring buffer rỗng.

**Hệ quả phải nhớ:**
- `PromoFirstDepositBonus` rỗng ⇒ **bật lại X2 thì 14 người cũ nhận lần 2.** Xem [[promo-first-deposit-x2]].
- Điều kiện nạp để lên VIP về 0 cho mọi người.
- 🔴 Lỗi có sẵn (CHƯA sửa, đã báo): `fn_Vip_Get_TotalDeposit` và `SP_Account_CheckNapTien` lọc
  `Status = 1` nhưng **không lọc `RequestType`** ⇒ cộng cả tiền RÚT thành công vào "nạp" (bằng chứng:
  user 200154331 ra 8.682.235.000 = 1,56 tỷ nạp + 7,12 tỷ rút); và **bỏ sót nạp CTT**
  (`SP_Gateway_Deposit_Callback` không chép sang UBR). Dữ liệu đang rỗng = lúc rẻ nhất để sửa.
  Xem [[vip-vippoint-system]].
- Repo dùng `RAISERROR(..., 16, 1)` (12 chỗ), không dùng `THROW`; IDE gạch đỏ `BEGIN THROW` dù SQL
  Server chạy được.

**Sự thật về dữ liệu (đo trước reset):** `UserTransactionHistory` là bảng CHỈ GHI — 13 SP ghi,
không SP/C#/JS nào đọc. Endpoint `api/Account/CheckNap` (đòi tổng nạp > 200K) không được client
gọi. 3.274 tài khoản có dữ liệu tiền nhưng chỉ 319 còn hồ sơ (2.955 tài khoản đã xoá vẫn còn
10.878 dòng, toàn bộ trước 29/04/2026). Các bảng này không có FK, không có trigger.

Liên quan: [[napthe-rut-flow-audit]] (số liệu ở đó giờ đã cũ), [[admin-money-dashboard]],
[[casout-bulk-cancel-sp-hardening]], [[db-bao-tri-dung-luong]].
