# Hợp đồng — tài khoản ở sảnh (két, lịch sử chơi, hộp thư/tin tức, chữ chạy, xác minh SĐT, banner, CSKH)

Ngày: 2026-10-18 (phiên server-fd). Nguồn: mã client đã dịch ngược (`Client/assets/**/_restored_scripts/**`, prefab cạnh đó) và mã
server (`backend/src`). Mâu thuẫn giữa tài liệu này và mã client ⇒ **mã client thắng**, sửa tài liệu ngay.

Viết tắt (dưới `Client/assets/`): **SP** `base-popup/_restored_scripts/r001/SafePopup.ts` · **GCM** `base/_restored_scripts/r000/GameConfigManager.ts`
· **GHN** `base/_restored_scripts/r001/GameHTTPNetwork.ts` · **GHP** `base-popup/_restored_scripts/r000/GameHistoryPopup.ts` · **PS**
`base-popup/_restored_scripts/r001/PrivacySettings.ts` · **MP** `base-popup/_restored_scripts/r000/MessagePopup.ts` · **LVC**
`lobby/_restored_scripts/r002/LobbyViewController.ts`.

Chủ dự án chốt nghiệp vụ ngày 2026-10-18 (Q1–Q6 của bản giao lead); trả lời ghi ở `docs/KE-HOACH-NEN-TANG.md` §9.

## 0. Chung cho mọi lệnh REST của sảnh đã đăng nhập

- Client gửi access token **thô** trong `Authorization` (GHN:154 cho GET, :261 cho POST), không "Bearer".
- Client đọc thân `{status, data}` (GHN:116-139): `status` 500 ⇒ gọi `refreshToken` rồi gửi lại cùng yêu cầu (tối đa 4 lần);
  503 ⇒ popup bảo trì; số khác ⇒ việc của từng popup (thường là toast `data.message`). Thân rỗng hoặc không phải JSON ⇒ client
  **im lặng** — một 404 của ASP.NET có thân rỗng.
- Server: **HTTP 200** với `{status, data}`. `status` 500 **chỉ** khi access token sai/hết hạn, trả lời **trước** khi chạm
  tiền (để lần gửi lại của client không bao giờ chuyển tiền hai lần). Lỗi nghiệp vụ = `status` 1 + `data.message`. HTTP 503 +
  `status` 1 "Hệ thống đang bận, vui lòng thử lại." chỉ khi không kiểm được token (DB) hoặc gặp lỗi lập trình
  (`LobbyEndpoints.AuthenticatedAsync`).

## 1. Két sắt — `services.paygate` (`/gw/paygate/`)

get-bid trả `services.paygate = https://<origin>/gw/paygate/` (`ClientConfigEndpoints.cs`); client ghép `?command=…`
(GCM:619-621 `catTienURL`, GCM:650-654 `rutTienURL`). Mã: `backend/src/Platform.Api/Paygate/PaygateEndpoints.cs`,
`backend/src/Platform.Infrastructure/Lobby/PlayerSafe.cs`.

### 1.1 Lệnh

| Lệnh | Client gọi khi | Thành công |
|---|---|---|
| `GET ?command=cattienvaoket&money=N` | Gửi két (SP:55-89): đã kiểm rỗng, ≤ 0, > số dư; gửi `Math.round(+x)` | `{"status":0,"data":{"message":"Gửi két thành công.","newBalance":<main sau>,"safe":<két sau>}}` |
| `GET ?command=withdraw&money=N` | Rút két (SP:91-127): chỉ kiểm rỗng và > két — **0 và số âm lọt qua** (SP:94-96) | như trên, `message` "Rút két thành công." |
| mọi lệnh khác, GET hay POST | nạp, phiếu rút, thẻ, `getOTPCode`…; giftcode đi **POST** JSON lên paygate (`lobby/_restored_scripts/r006/GiftCodeView.ts:114-133`) | `{"status":1,"data":{"message":"Chức năng này chưa được hỗ trợ."}}` — không bao giờ 404 |

🔴 `withdraw` là **rút két** (chỉ SP gọi). Rút tiền ra ngoài của client là `initWithdrawalSlip`/`confirmWithdrawalSlip`/`cashout`.
P8 Pha 4 (nạp qua kênh người chơi, server-b8) thêm lệnh của mình thành nhánh mới trong cùng bộ phân lệnh, mã ở tệp riêng.

### 1.2 Client làm gì với câu trả lời

- `status` 0: toast `data.message`; `GameConfigManager.gold = newBalance`, `goldSafe = safe`; phát `CallRefreshMoney` ⇒ `cmd 310`
  trên socket sảnh (SP:70-78, 107-115). Thiếu `message` thì toast hiện rỗng — luôn gửi. Bản gốc hiện toast thành công bằng biểu
  tượng LỖI (không ghi kiểu ⇒ `noti_error`); vá client #10 (`215342cc`) đổi sang `noti_succeed` từ lần build kế tiếp.
- `status` ≠ 0 và ≠ 500: toast `data.message` (SP:79-82, 116-119).
- Popup két **tự đóng trước khi gửi** (SP:63-64, 100-101) ⇒ không bấm đúp được; nhưng hai tab/hai thiết bị vẫn gửi song song.

### 1.3 Luật server

- **`money`**: đúng một giá trị, chỉ chữ số, chữ số đầu khác 0, tối đa 16 chữ số, từ 1 tới 2^53−1 — đúng thứ
  `Math.round(+x).toString()` viết ra. Sai (rỗng, 0, dấu, thập phân, số mũ `1e+21`, khoảng trắng, hai giá trị, quá trần) ⇒
  `status` 1 "Vui lòng nhập số tiền hợp lệ." (câu của SP:58). Chủ dự án chốt: tối thiểu 1, không trần ngoài số dư, không hạn
  mức ngày, **không PIN/OTP khi rút** (`OTPcode.RUT_KET = 5` có trong `Define.ts:1120` nhưng không chỗ nào dùng).
- **Người chơi** = người của access token. Yêu cầu không mang tham số người chơi nào.
- **Tiền**: MỘT giao dịch sổ `Transfer` gồm 2 bút toán giữa `player_main` và `player_safe` của **cùng** người chơi, tham chiếu
  `SafeTransfer` (8, id người chơi), khoá `safe:<id người chơi>:<guid 32 hex sinh cho mỗi yêu cầu HTTP>`. Client không gửi mã
  yêu cầu nào (SP:65-67, 102-104) và chỉ tự gửi lại sau `status` 500 ⇒ **một yêu cầu = một lần chuyển**.
- **Thiếu tiền** ⇒ ràng buộc không âm của sổ cái từ chối, không ghi gì ⇒ "Vượt quá số tiền bạn có." (gửi, SP:58) / "Vượt quá số
  tiền bạn có trong két." (rút, SP:95). Hai lần chuyển cùng lúc vượt số dư ⇒ đúng một lần qua; cược và gửi két tranh cùng một
  khoản ⇒ đúng một bên qua (lô cược quyết trên số dư main đã khoá).
- **DB không trả lời** ⇒ gửi lại **cùng khoá**, tối đa 3 lần (nghỉ 0,2 s rồi 1 s). Hết lần: có lần **có thể đã COMMIT** ⇒
  `status` 1 "Giao dịch đang được xử lý. Vui lòng kiểm tra số dư trước khi thử lại." (không bao giờ nói "chưa chuyển"); chắc
  chưa ghi gì ⇒ "Hệ thống đang bận, vui lòng thử lại.". Một lần "có thể đã COMMIT" rồi lần sau hỏng kiểu hợp đồng sổ cái không
  gọi tên ⇒ cũng "đang xử lý" (không phải HTTP 503 "thử lại"). Số dư thật tới sảnh qua `cmd 310` như mọi giao dịch.
- **Giới hạn**: 30 lần chuyển mỗi người chơi mỗi phút (mỗi lần là một giao dịch sổ không bao giờ bị nén); quá ⇒ `status` 1 "Bạn thao
  tác quá nhiều, vui lòng thử lại sau ít phút.", trước khi hỏi sổ cái.
- **Bấm đúp (client)**: nút OK của popup xác nhận (`base/_restored_scripts/r001/CommonPopup.ts:110-111`) còn nhận bấm suốt 0,3 s ẩn
  dần sau khi màn chờ của yêu cầu đã tắt ⇒ bấm đúp thật nhanh có thể gửi hai yêu cầu = hai lần chuyển (không mất/không đẻ xu). Đã
  vá trong mã client #10 (`215342cc`: OK bỏ qua khi popup đang đóng), có hiệu lực từ lần build client kế tiếp (`docs/VA-CLIENT.md`).
- **`newBalance`/`safe`** = `balance_after` của chính hai bút toán — không đọc lại sau COMMIT.
- **Đẩy số dư**: giao dịch sổ ghi outbox như mọi giao dịch ⇒ `LedgerBalancePublisher` ⇒ `player.balance` ⇒ `cmd 310` tới mọi sảnh
  của người chơi (THIET-KE-P4 §4.6). Không thêm đường nào.
- **Két không bao giờ dính đường cược**: phép đối soát `SafeMovesOnlyWithItsOwnMain` — mọi bút toán trên `player_safe` nằm trong
  một `Transfer` đúng 2 bút toán, bút toán kia trên `player_main` của **cùng** chủ, ngược dấu; nhận mọi tham chiếu (giao dịch
  `e2e-transfer:` cũ của bộ e2e không có tham chiếu). Và `SafeTransferIsItsPlayersOwn` — mọi giao dịch mang tham chiếu
  `SafeTransfer` là `Transfer` đúng 2 bút toán trên main và két của **đúng** người chơi tham chiếu nêu (bắt "chuyển két" giữa hai
  main, hay mang tên người khác). Cả hai là phép kiểm về **sổ sách**: một vi phạm là nén sổ cái dừng.
- Đang ngồi bàn bài mà chuyển hết vào két ⇒ ván sau bàn từ chối giữ tiền ghế đó (`CannotCover`,
  `Platform.Infrastructure/Tables/CardTableStore.Money.cs:229`) — đường có sẵn, két không thêm rủi ro.

### 1.4 Chứng minh

- `Platform.Ledger.Tests.Lobby.PlayerSafeTests` (PostgreSQL thật, vai runtime): chuyển hai chiều đúng bút toán + tham chiếu +
  khoá + outbox; thiếu tiền hai chiều; cùng yêu cầu chuyển một lần; **đua** hai lần chuyển vượt số dư (12 người chơi, mỗi chiều)
  ⇒ đúng một qua; 40 lần chuyển hai chiều cùng lúc ⇒ không âm, cộng đúng; **cược Tài Xỉu đua gửi két** (10 người, một ván) ⇒ đúng
  một bên qua; phiên chết trước COMMIT ⇒ gửi lại cùng khoá, chuyển một lần; COMMIT xong mà mất câu trả lời ⇒ cùng khoá tìm thấy
  "đã ghi", không chuyển hai lần; "không rõ" rồi DB không dùng được ⇒ Unknown; DB không dùng được mọi lần ⇒ Unavailable, không
  ghi gì; số dư trả về là của chính giao dịch dù có giao dịch khác chen ngay sau; thiếu két ⇒ lỗi bất biến; số tiền ngoài 1…2^53−1;
  mất câu trả lời khi chuyển TRỌN số dư ⇒ vẫn "đã chuyển" (khoá được giành trước khi kiểm tiền); "có thể đã COMMIT" rồi lỗi lạ ⇒ Unknown.
- `Platform.Ledger.Tests.Reconciliation.SafeReconciliationTests`: chuyển của sảnh + của bộ e2e ⇒ sạch; két sang main người khác,
  két trong giao dịch cược, ba bút toán, đúc xu thẳng vào két ⇒ báo đúng giao dịch, không gì khác; giao dịch tham chiếu 8 giữa
  hai main, hay mang tên người khác ⇒ báo đúng giao dịch.
- `Platform.Identity.Tests.PaygateEndpointContractTests` (API thật): khung JSON đúng từng byte; 14 kiểu `money` xấu; thiếu tiền
  hai chiều; chỉ đụng người của token (hai người đứng cạnh id không đổi); token sai ⇒ 500 và không ghi gì; lệnh khác GET/POST ⇒
  "chưa hỗ trợ" HTTP 200; sổ cái không trả lời ⇒ "bận" / "đang xử lý", không bao giờ 500; lần thứ 31 trong một phút ⇒ "thao tác
  quá nhiều", không chuyển.
- Chưa có bài đầu–cuối bằng client thật qua Caddy cho tuyến này (CLAUDE.md §4): chủ dự án thử trên prod theo cách ở NHAT-KY.

## 2. Lịch sử chơi — `fetch-user-transaction3`, `history/config`, `history/cleanup` (Bước 2)

Popup `base-popup/data/prefabs/popup/gameHistoryPopup.prefab`: 5 dòng mỗi trang (GHP:62), cột **Thời Gian | Dịch Vụ | Chi Tiết Chơi
| Thay Đổi | Số Tiền**; dòng mẫu đặt sẵn trong prefab: Dịch vụ "Xóc dĩa", Chi tiết "#XD4426407 - Đặt Lẻ(100), Kết quả : Sấp đôi,
Thua 100" ⇒ **mỗi ván một dòng**, tiền ròng. Chủ dự án chốt: mọi game, đọc từ sổ cái; sau khi thử trên prod (2026-10-18):
**"lịch sử chơi = lịch sử cược"** — CHỈ các ván; két, quà đăng ký, cộng xu không hiện ở popup này (có thể ở chỗ khác sau, ví dụ
lịch sử nạp/rút, hoặc không). Mã:
`backend/src/Platform.Api/Lobby/LobbyEndpoints.History.cs`, `backend/src/Platform.Infrastructure/Lobby/GameHistory.cs`,
`HistoryRounds.cs`; cài đặt trong `lobby.player_setting` (V035).

### 2.1 Lệnh

| Lệnh | Client gọi khi | Trả lời |
|---|---|---|
| `GET /gw/sa/?command=fetch-user-transaction3&limit=5&skip=(trang−1)×5&assetName=gold` (GCM:608, GHP:128-169) | mở popup, sang trang | `{"status":0,"data":{"items":[{"createdTime","serviceName","description","exchangeValue","closingValue"}…]}}`, mới nhất trước |
| `GET /api100/gameapi/public/history/config` (PS:116-127) | mở cài đặt bảo mật | `{"status":0,"data":{"timeCountDown":15}}` — phút |
| `POST` cùng đường, thân JSON `{"timeCountDown":n}` (PS:141-153, GHN:260-263) | chọn 0 / 2 / 15 / 60 | `{"status":0,"data":{"timeCountDown":n}}` |
| `GET /api100/gameapi/public/history/cleanup` (GCM:636, GHP:100-117) | "Xoá lịch sử" + xác nhận | `{"code":0,"status":0,"message":"Xoá thành công lịch sử cược"}` — ở **tầng ngoài cùng**, không có `data` |

### 2.2 Client làm gì với câu trả lời

- Trang: `status` ≠ 0 ⇒ toast "Đã xảy ra lỗi!" (GHP:136-138). Mỗi mục thành một dòng: giờ = `createdTime` × 1000 (**giây**,
  GHP:149-151); `exchangeValue` > 0 in "+" xanh, còn lại "-" đỏ (`GameHistoryItemView.ts:46-48`; 0 ⇒ "-0"); `closingValue` = cột
  Số Tiền. Ít hơn `limit` mục ⇒ hết trang; trang 1 rỗng ⇒ ảnh "chưa phát sinh cược".
- POST giờ giữ: client hiện số **nó đã gửi**, bất kể trả lời (PS:147-152) — chỉ `status` 500 làm nó làm mới token và gửi lại.
- Cleanup: `code` 0 và `status` 0 ⇒ ẩn mọi dòng + toast "Xoá thành công lịch sử cược" của chính client; khác ⇒ toast `message`.
- Sự kiện `ON_UPDATE_PRIVACY_SETTING` không ai phát (kể cả JS gốc) ⇒ đổi giờ giữ xong popup vẫn giữ dòng cũ tới khi mở lại.
  Vá client #11 (`fdd7d108`, từ lần phát hành client kế tiếp): `PrivacySettings` phát sự kiện khi POST trả `status` 0 ⇒ popup
  đang mở đọc lại trang 1 ngay, rồi lần nữa khi cửa sổ trôi qua (`docs/VA-CLIENT.md`).

### 2.3 Luật server

- **Dòng của một ván**: ván **đã kết thúc** (Tài Xỉu, Sicbo, Bầu Cua, Xóc Đĩa: trạng thái 3 đã quyết toán; bàn bài: trạng thái 2)
  có tiền của người chơi ⇒ MỘT dòng. `exchangeValue` = tổng mọi bút toán của ván trên **ví chính** (cược, hoàn cân cửa, trả
  thưởng; bàn bài: giữ chỗ + quyết toán) = tiền ròng; `closingValue` = số dư sau bút toán **cuối** của ván; `createdTime` = giờ
  bút toán đó. Ván chưa kết thúc ⇒ chưa có dòng. Ván ròng 0 (cược một mình được hoàn trọn, ván huỷ) ⇒ không dòng.
- **Chỉ ván**: bút toán không thuộc ván nào (chuyển két, quà đăng ký, đúc/huỷ xu, chuyển) được đọc qua, không bao giờ thành dòng.
- **Chi tiết chơi**: `#<mã><số ván> - <Đặt…>[, Kết quả : <kết quả>], Thắng|Thua <|ròng|>`, tiền có dấu phẩy nghìn; cửa của một
  ván cộng dồn theo từng cửa, xếp theo số cửa. Chữ của client:

| Game (gid) | Dịch vụ | Mã | Đặt | Kết quả |
|---|---|---|---|---|
| Tài Xỉu (100) | Tài Xỉu | `TX<sid>` | `Đặt Tài(6,000)` + `, Hoàn 3,000` nếu có hoàn cân cửa | `2-5-6(Tài)` (TaiXiuBetHistoryItemView.ts:98-100) |
| Sicbo (407) | Sicbo | `SB<gn>` | `Đặt Tài(1,000), Đôi(2)(1,000), Tổng(9)(3,000)`; cửa: Chẵn, Lẻ, Tài, Xỉu, Đôi(n), Bão Bất Kì, Bão(n), Cặp(a-b), NHẤT…LỤC, Tổng(n) (cc-common BTPopupHistory.ts:411-596) | `9 / XỈU`, `12 / TÀI`, `3 / BÃO` (PopupHistory3979.ts:500-523) |
| Bầu Cua Lộc Thú (16), Bầu Cua (12) | Bầu Cua Lộc Thú, Bầu Cua | `BC<gn>` | `Đặt Nai(10,000), Bầu(5,000)` (BauCuaController.ts:1710-1726) | `Nai,Nai,Cua` (:674-678) |
| Xóc Đĩa Tứ Linh (14), Xóc Đĩa (9) | Xóc Dĩa Tứ Linh, Xóc Dĩa | `XD<gn>` | `Đặt 4 Đỏ(10,000), Chẵn(10,000)` (XocDiaFullScreenGameView.ts:723) | `Chẵn/4 Đỏ`, `Lẻ/3 Trắng`…; hai trắng = `Chẵn/Sấp Đôi` **chỉ ở bàn 7 cửa** — Tứ Linh phòng 1, 2 (`XocDiaTuLinhOptions.Production`); phòng 0, 3 và gid 9 (6 cửa, `XocDiaClassicWire.Gates`) chỉ `Chẵn` (:717; XocDiaTuLinhGameView.ts:886-903) |
| Bàn bài: Tiến Lên (1), khác | Tiến Lên MN, Game bài | `TL<id ván>`, `GB<id ván>` | `Cược bàn 1,000` | không (client bàn bài không ghi kết quả) |

  Tên dịch vụ của gid 12, 14, 9, 1 theo `base-popup/_restored_scripts/r000/InvitePopup.ts:68-82`; Tài Xỉu, Sicbo, Bầu Cua 16
  không có tên chữ trong client (ảnh "TÀI XỈU", "SICBO TÀI PHÚ"; "Lộc Thú" là tên dự án đặt) ⇒ chữ tự chọn, đổi được khi chủ
  dự án muốn. Danh sách phòng 7 cửa sao chép từ
  `XocDiaTuLinhOptions.Production` (không cấu hình được: đổi là một quyết định) — đổi ở đó thì đổi ở `HistoryRounds` theo.
- **Cửa sổ**: chỉ hiện dòng có giờ ≥ max(bây giờ − giờ giữ, lần xoá gần nhất). Giờ giữ ∈ {0, 2, 15, 60} phút, **mặc định 15**
  (ảnh `base-popup/data/sprites/privacy_popup/baomat_3.png`); 0 ⇒ không hiện gì. Ván được xét theo bút toán **cuối**: cược trước
  cửa sổ vẫn tính vào tiền ròng của ván kết thúc trong cửa sổ. Xoá lịch sử chỉ đổi những gì được **xem** — sổ cái giữ tất cả.
  Người chơi chưa đặt/xoá gì thì không có hàng trong `lobby.player_setting`.
- **Đọc**: một snapshot REPEATABLE READ. Quét ngược ví chính theo chỉ mục `(account_id, account_seq)`, lô 500, dừng ở bút toán
  cũ hơn cửa sổ **một phút** (giờ bút toán là giờ BẮT ĐẦU giao dịch, một giao dịch sống tối đa 30 s ⇒ thứ tự giờ có thể lệch thứ
  tự vị trí chút ít). Tiền ròng mỗi ván: `ix_transaction_reference` + `uq_entry_transaction_account`. Nén sổ cái (P7b) chỉ chạm ván
  > 30 ngày, cửa sổ ≤ 60 phút.
- **Tham số trang**: `limit` 1–50, `skip` 0–100.000, mỗi cái đúng một giá trị chỉ gồm chữ số; sai ⇒ `status` 1 "Chức năng này
  chưa được hỗ trợ."; `assetName` khác "gold" ⇒ danh sách rỗng.
- **POST giờ giữ**: chỉ nhận `Content-Type` JSON (trang web khác gửi được text/form mà không cần preflight), thân ≤ 1 KiB,
  `timeCountDown` là số nguyên ∈ {0, 2, 15, 60}; sai ⇒ `status` 1 "Chức năng này chưa được hỗ trợ.", không đổi gì.
- Người chơi = người của access token; token sai ⇒ `status` 500 trước khi đọc/ghi gì (§0).

### 2.4 Chứng minh

- `Platform.Ledger.Tests.Lobby.GameHistoryTests` (24 bài, PostgreSQL thật, vai runtime, ván chơi thật qua store của từng game):
  Tài Xỉu (thắng có hoàn cân cửa, thua; chưa dòng khi mở/đóng chưa quyết toán; giờ dòng = bút toán cuối); ván ròng 0 (hoàn trọn,
  huỷ) không dòng; Sicbo hai lệnh cộng dồn từng cửa; Bầu Cua 16 và 12; Xóc Đĩa 14 cửa/kết quả; "Sấp Đôi" theo 4 phòng Tứ Linh
  + 2 phòng gid 9; Tiến Lên hai ghế; chỉ ván thành dòng (két, chuyển, xu cấp không), thứ tự, số dư của từng ván, trang, người
  khác tách biệt; quét qua 520 bút toán két để tới một ván (quá một lô); giờ giữ mặc định/đặt/từ chối số lạ; cửa sổ 2/15/60
  (ván trong/ngoài nửa phút); 0 phút; bút toán đặt sau mà giờ cũ hơn không cắt quét sớm; ván cược trước cửa sổ kết thúc trong cửa
  sổ ⇒ đủ tiền ròng; ván kết thúc trước cửa sổ ⇒ không dòng (hiện lại khi giờ giữ 60); xoá lịch sử hai lần, người khác không bị xoá.
- `Platform.Identity.Tests.HistoryEndpointContractTests` (API thật, ván Tài Xỉu thật trên DB của API): khung mục đúng tên trường,
  giây, mới nhất trước, gửi/rút két qua API không thành dòng, trang 2, trang quá cuối, người khác tách biệt; 11 kiểu trang xấu;
  trang nhỏ/lớn nhất; tài sản khác; giờ giữ mặc định 15, POST đặt, 0 ẩn hết, 2 hiện lại; 11 kiểu POST xấu + thân > 1 KiB; cleanup
  đúng từng byte ở tầng ngoài, ẩn ván cũ, ván mới hiện, người khác không bị xoá; token sai ⇒ 500 ở mọi lệnh, không ghi gì.
  `LobbyEndpointContractTests`: mặc định 15.
- Chưa có bài đầu–cuối bằng client thật qua Caddy: chủ dự án thử trên prod (mở hồ sơ ⇒ Lịch sử chơi; cài đặt bảo mật; xoá).

## 3. Hộp thư, tin tức, chữ chạy (Bước 3) — phần 1 (REST + lệnh) LIVE; phần 2 (lõi `cmd 104` theo sảnh) ĐÃ LÀM, chờ lead soát; nguồn chữ chạy chờ chủ dự án

Chủ dự án đã chốt (Q3, 2026-10-18): thư soạn bằng lệnh worker (sau này trang admin P8 gọi CÙNG service), gửi **từng người** theo
tên đăng nhập, "Từ:" = "Hệ thống", không có thư tự động; chữ chạy **tự động từ dữ liệu hệ thống, ảo lẫn thật**. Bảng: V035 đã
LIVE (`lobby.mail`, `lobby.news`, `lobby.player_setting.news_seen_at`). Lead duyệt thiết kế 2026-10-18; phần 1 (§3.2–§3.3) làm
trước, giao riêng, LIVE (main = prod `54697de6`); phần 2 (§3.4) sau.

### 3.1 Client làm gì (bằng chứng)

- `sa?command=fetchInbox` (GCM:661-664, MP:147-180): `data.unread` gán thẳng `unreadMessages`; `data.items[]` =
  `{sendTime, title, content, sender, id, read}`, `sendTime` qua `new Date(x)` ⇒ **mili-giây**; mỗi thư một ô nhân bản, không giới hạn.
- `readMessage&id=` (`MessageItemView.ts:56-66`, khi bấm thư chưa đọc): `status` 0 ⇒ ô thành "đã đọc", `unreadMessages -= 1`, vẽ lại
  chấm; khác ⇒ toast `data.message`. `deleteMessage&id=` (`:68-86`, sau hộp xác nhận): `status` 0 ⇒ ẩn ô (KHÔNG trừ `unreadMessages`).
- `getTopNews&type=2` (GCM:656-659, MP:112-145): `{title, content, url, createdTime}`, `createdTime` **mili-giây**; prefab có đúng
  **20** ô tin — mục thứ 21 làm `showNews` ném lỗi, popup không mở (MP:223-229); mở tab Tin tức ⇒ `newNews = false`.
- `cmd 104` (LVC:2052-2068, đọc lại 23/11): MỖI lần nhận ⇒ `unreadMessages = ur`, dòng chữ chạy = `bcm` (thay hẳn), `na > 0` ⇒ `newNews = true` (104
  không bao giờ tắt nó). Chấm chuông ở sảnh = `unreadMessages > 0` (LVC:2036-2061); chấm tab Tin tức = `newNews`. Không chỗ nào hiện
  con số — nhưng đọc thư thì client tự trừ 1 ⇒ `ur` phải là số thật; `na` chỉ cần 0/1.
- Chữ chạy: node `floating_message` (`FloatStringCmp`) của sảnh — bật khi đã đăng nhập — quay vòng `bcm`, mỗi dòng mờ vào, đứng 5 s, mờ
  ra (LVC:1942-1969); thanh đầu danh sách bàn (`TopHeaderPopup`) cùng nội dung. Client tự tách tên miền ra một đoạn riêng nếu dòng chứa
  host của `S_GAME_CONFIG.lp_domain` viết hoa (LVC:1953-1963) — đó là chỗ tô vàng gốc, nhưng chỉ tô khi đoạn đúng bằng chuỗi cứng
  "SUN.WIN" (FloatStringCmp.ts:57-73). Bản triển khai đặt `lp_domain: "/"` (`deploy/client/swebv363.template.json:5`) ⇒ host rỗng ⇒
  KHÔNG bao giờ tách: mọi dòng hiện thường, một nhãn. `lp_domain` còn dùng ở TaiAppPopup.ts:40-50 và GameConfigManager.ts:316-317 ⇒ đổi
  nó để tô màu không phải thuần thẩm mỹ (muốn tô tên miền ⇒ vá client, đề xuất riêng với chủ).

### 3.2 REST trên `/gw/sa/` (API — ngoài lõi realtime)

| Lệnh | Server làm |
|---|---|
| `fetchInbox` | 50 thư mới nhất chưa xoá của người của token; `unread` = MỌI thư chưa đọc chưa xoá (không chỉ 50); `sender` = cột `sender` ("Hệ thống") |
| `readMessage&id=n` | Chỉ thư của người đó, chưa xoá: `read_at = coalesce(read_at, now)` (lặp lại vô hại) ⇒ `{"status":0,"data":{}}`; không thấy ⇒ `status` 1 "Không tìm thấy thư." (chữ tự chọn) |
| `deleteMessage&id=n` | Xoá mềm `deleted_at = coalesce(deleted_at, now)` ⇒ `{"status":0,"data":{}}`, lặp lại vô hại; không phải thư của người đó ⇒ như trên |
| `getTopNews&type=2` | ≤ 20 tin chưa thu hồi, mới nhất trước, `url` rỗng khi không có; ghi `news_seen_at = now` (UPSERT) — người chơi đã xem tin; `type` khác ⇒ danh sách rỗng, không ghi gì |

`id` đúng một giá trị chữ số, 1–18 chữ số, > 0; sai ⇒ `status` 1 "Chức năng này chưa được hỗ trợ.". Phần 2: đọc/xoá thư và xem tin
phát `player.inbox` trong cùng giao dịch (§3.4) ⇒ mọi tab của người đó đúng theo.

### 3.3 Soạn — một service cho lệnh worker và P8

- `LobbyMailbox.SendAsync(username, title, content, sentBy)` ⇒ `Sent(mailId, playerId)` | `NoSuchPlayer`; `sender` luôn "Hệ thống";
  phát `player.inbox` của người nhận (§3.4). `LobbyNews.PublishAsync(title, content, url?, publishedBy)` ⇒ id, phát
  `lobby.news`; `RetractAsync(id, retractedBy)` (không phát gì: người chơi đọc lại danh sách khi mở); `ReadShownAsync`,
  `ReadForPlayerAsync` (đọc + ghi đã xem, một giao dịch). Độ dài theo CHECK của V035, báo trước khi hỏi DB (`ArgumentException`).
- Lệnh worker `lobby-mail <username> --by … --title … --content …` và `lobby-news publish|retract|list` (docs/VAN-HANH.md "Thư và tin
  tức"): tham số theo kiểu `game-switch` (không qua stdin — `docker exec -i` của công cụ nuốt stdin; thư không phải bí mật), một
  dòng JSON, mã thoát 0 / 3 (không có người chơi / tin đó) / 4 như `GameCommands`.
- **P8 — trang admin "Tin tức & Thư" (V480, LIVE Pha 1 2026-11-23):** quyết định 2026-10-18 dự tính cấp `backoffice_app` quyền trên
  schema `lobby` và gọi service trực tiếp; thực tế (lead duyệt phương án A 2026-11-23) **đảo lại cho chặt ranh giới V030**:
  `backoffice_app` **KHÔNG BAO GIỜ** ghi schema `lobby`. Admin ghi một **ĐƠN** vào `game.lobby_post_order` (hoặc **lịch**
  `game.lobby_news_schedule`) qua hàm `SECURITY DEFINER` thuộc vai trò NOLOGIN mới `news_mail_writer` (member của không ai, kiểm hai
  chiều); **worker** (`platform_app`, đã có quyền `lobby` từ V035) đọc đơn và gọi CÙNG service `LobbyNews`/`LobbyMailbox` qua overload
  `(connection, transaction)` — ghi lobby + dấu đúng-một-lần + `TransactionalNotify` trong MỘT giao dịch. "Gọi cùng service" vẫn đúng:
  worker gọi thay admin. Đăng ngay / hẹn giờ / lặp (giờ VN qua `BusinessCalendar`); thư gửi một người / danh sách tên / tất cả người
  thật (kind=1, không bot/đám đông), đúng một lần theo (đơn, người) nhờ dấu `game.lobby_mail_delivery`. Chi tiết: `docs/NHAT-KY.md`
  2026-11-23. **Thư/tin TỰ ĐỘNG** (nổ hũ, bảng vàng, chữ chạy, chào mừng, thắng lớn, kết quả nạp/rút) — đảo quyết định 18/10 "không
  thư tự động" — là Pha 2–3 của làn này: tin nổ hũ thật/ảo (V481, V482), chữ chạy = câu admin (V483, §3.5), thư kết quả nạp/rút
  (V484, §3.5b), bảng vàng (V485, §3.5c), thư chào mừng · trúng hũ · thắng lớn (V487, §3.5d) — **đã làm cả**.

### 3.4 LÕI `cmd 104` theo sảnh — ĐÃ LÀM (phần 2; lead duyệt 2026-10-18; vùng `Platform.GameHost/Realtime`, lead soát)

Vì sao: trước phần này `TickerBoard` mã hoá 104 MỘT lần với `ur = 0, na = 0` cho mọi sảnh, mà client gán `unreadMessages = ur` ở
MỌI 104 ⇒ có thư rồi thì mỗi lượt đẩy chữ chạy xoá chấm thư của mọi người.

- **Trạng thái mỗi sảnh:** `(ur, na)` = `InboxBadge` trên `LobbyMember` (mất cùng nó), cạnh số dư đã hiện. Mọi 104 sau trả lời
  LogIn — chữ chạy đổi, thư, tin, đọc lại — mang `(ur, na)` CỦA sảnh đó lúc gửi (`SocketSession.SendTicker`).
- **Trả lời LogIn giữ nguyên** (`ur = 0, na = 0`; đường LogIn đã đo tải không thêm câu nào — phương án A). SAU trả lời, sảnh xin đọc
  (`BadgeQueue`, tối đa 32.768 chờ — trên 25.000 socket một host; đầy ⇒ bỏ, đếm `realtime.badge.asks|dropped`, một dòng/phút).
  `LobbyPush` đọc theo lô ≤ 1.000 sảnh một câu (`LobbyBadges`) trên **làn nền** của cửa DB: 2 quyền riêng, KHÔNG thuộc 24 quyền ⇒
  `DatabaseGate.ReadersAtWorst` vẫn 18 (lead bỏ `CoalescingReader` riêng: nó nâng 18 lên 21). Đọc ra khác cái đang hiện ⇒ một 104
  nữa; `(0, false)` (đa số) ⇒ không khung nào. Đọc lỗi ⇒ bỏ lô, một dòng/phút; chuông tới với sự kiện thư / lần xem tin / LogIn sau.
  Câu đọc: `unnest($1::bigint[])` ⇒ đếm thư `read_at IS NULL AND deleted_at IS NULL` (`ix_mail_player`) + `coalesce(news_seen_at,
  '-infinity') < max(published_at)` của tin chưa thu hồi (`ix_news_published`, quét chỉ mục); đã soát EXPLAIN trên schema V035.
- **Đọc cũ hơn sự kiện thì bỏ:** mỗi sảnh đếm sự kiện chuông đã tới nó; lần đọc nhớ số đếm lúc xin; lúc trả mà số đếm đã khác ⇒ có
  sự kiện mới hơn lần đọc ⇒ bỏ lần đọc.
- **Bus — 2 loại mới, vài chục byte:**
  - `player.inbox` `{"t":"player.inbox","p":42,"u":3,"n":1}` (`PlayerInboxChanged`): chuông và chấm tin của người `p` như giao dịch
    thay đổi chúng thấy ⇒ mọi sảnh của `p` trên mọi host (mọi tab) nhận, đẩy 104 nếu khác cái đang hiện. Có `n` (lead duyệt
    `{p, u, n}`): client KHÔNG BAO GIỜ tắt chấm tin bằng `na` 0 — người đã xem tin mà các lượt đẩy sau vẫn mang 1 thì chấm sáng lại.
  - `lobby.news` `{"t":"lobby.news"}` (`LobbyNewsPublished`): mọi sảnh `na = 1`.
- **Phát trong giao dịch** (lead chọn (c)): `pg_notify` trên CÙNG kết nối và giao dịch ghi (`TransactionalNotify`, kênh và codec của
  `PostgresClusterBus`) — PostgreSQL giữ NOTIFY tới COMMIT, bỏ khi ROLLBACK ⇒ sự kiện có đúng khi thay đổi có; không outbox.
  Phát: gửi / đọc / xoá thư ⇒ `player.inbox` của người đó (số đếm lại trong giao dịch; đọc/xoá lặp lại cũng phát, cùng số — sảnh
  không đổi thì không khung); đăng tin ⇒ `lobby.news`; xem tin (`getTopNews`) ⇒ `player.inbox` với `n = 0`. Không phát: tên không
  có, thư người khác, thư đã xoá, thu hồi tin (client không tắt chấm tin; danh sách đọc lại khi mở). Không bao giờ trong giao dịch
  tiền: NOTIFY lấy khoá toàn cụm lúc COMMIT.
- **Mất sự kiện** (bus nhanh, không đúng): bus nối lại ⇒ `LobbyPush` đọc lại số dư RỒI chuông của mọi người có sảnh (lô 1.000) và đẩy
  nơi đã đổi. Đọc sau LogIn và resync chung một vòng lặp nền, **lần lượt**: không bên nào chờ hết phần tồn của bên kia (cả host đăng
  nhập lại sau đổi màu = 25 lô).
- **Mã hoá:** `TickerBoard.Push(codec, badge)` — `bcm` dùng chung; khung cache theo `(codec, ur, na)` với `ur` 0–20 (tối đa 2 × 21 × 2
  = 84 khung mỗi bộ dòng, tạo lần đầu có sảnh cần, không closure trên đường của từng sảnh); `ur > 20` mã hoá riêng mỗi lần.
- **Chữ chạy:** `lobby.ticker` không cắt được (`ClusterEventCodec.Check` từ chối gói quá 7.900 byte) ⇒ nguồn chữ chạy giữ ≤ 20 dòng ×
  ≤ 200 ký tự (≈ 5 KB tiếng Việt) và tự `Check` trước khi phát.

### 3.5 Nguồn chữ chạy — câu ADMIN soạn ("Notify", V483, 2026-11-23; thay Pha 2a)

**Chủ dự án đổi ý 23/11** (trực tiếp ở phiên làn): chữ chạy KHÔNG hiện dòng thắng nào nữa (ảo hay thật — "tomxinh vừa thắng 308 triệu ở
Sicbo" là sai ý); chỉ các câu **thông báo admin tự thêm**, ví dụ "Xu ảo, bảo mật tối đa tại DOMAIN.COM". `DOMAIN.COM` = tên miền web
hiện tại, **VIẾT HOA** (chủ chọn). Phần sinh dòng ảo/thật của Pha 2a đã GỠ (`LobbyTickerLines` ảo + đọc tên/pop của `LobbyTickerStore`).
Tin nổ hũ trong POPUP Tin tức (§3, V481–V482) KHÔNG đổi — chủ giữ.

- **Bảng `game.lobby_notify_line`** (V483): mỗi câu một dòng, theo thứ tự (`position`, rồi `id`), bật/tắt từng câu. Tối đa **10 câu**
  (hàm thêm từ chối `NTF01` dưới khoá tư vấn); mỗi câu **1–100 ký tự**, đã cắt khoảng trắng, chữ thuần — CHECK cấm ký tự điều khiển và
  mọi ký tự ngoài BMP (emoji: client có thể ra ô vuông, cắt chuỗi có thể chẻ đôi). Admin ghi qua hàm SECURITY DEFINER của
  `news_mail_writer` (thêm / sửa chữ + bật-tắt / xoá — trả lại chữ đã xoá cho dòng kiểm toán / lên-xuống), đọc qua
  `admin_notify_lines()` của `admin_board_reader`, mỗi thay đổi một dòng `audit.event` (`lobby.notify.*`). Không đơn + worker: chỉ là
  cấu hình, không ghi `lobby` (như cài đặt tin tự động V481). `backoffice_app` không SELECT/INSERT thẳng bảng.
- **Tên miền**: một nguồn duy nhất — host của `Platform:PublicOrigin` qua đúng MỘT bộ phân tích (`PublicOrigin`, chuyển từ Platform.Api
  xuống `Platform.Infrastructure.Hosting`), VIẾT HOA, thay chỗ giữ `DOMAIN.COM` (không phân biệt hoa thường) lúc **hiện**, không bao giờ
  lưu vào bảng ⇒ đổi miền thì câu tự đổi theo. `deploy/compose.yml`: dòng `Platform__PublicOrigin` chuyển từ khối `api` vào anchor
  `&app-env` (api, admin, gamehost-blue/green, worker đều nhận; vẫn đúng MỘT dòng — `DeployConsistencyTests` đòi vậy). Thiếu cấu hình ⇒
  câu có chỗ giữ bị BỎ (không bao giờ in "DOMAIN.COM" cho người chơi); có mà sai dạng ⇒ host từ chối khởi động (như Api).
- **Một luật cho một câu** (`LobbyTickerLines.RefusalOf` / `Render` / `Build`): trang admin kiểm trước khi lưu (với tên miền của nó),
  GameHost kiểm lại trước khi hiện — ≤ 100 ký tự tính CẢ khi viết LẪN sau khi thay tên miền (câu lưu dưới miền ngắn có thể quá dài dưới
  miền dài hơn ⇒ bị bỏ, không cắt). Thanh của client mờ vào / đứng / mờ ra, KHÔNG cuộn ⇒ câu dài bị cắt, nên chặn ở nguồn.
- `LobbyTickerPump` (GameHost, phương án B giữ nguyên — mỗi host tự đọc, không lease/bus): đọc câu bật NGAY lúc khởi động + mỗi
  **15 s** (`LobbyTicker:Period`); CHỈ `TickerBoard.Set` + `LobbyDirectory.TickerChanged()` (cmd 104 tới mọi sảnh) khi bộ dòng ĐỔI. Đọc
  lỗi ⇒ giữ bộ cũ (hiển thị, không phanh). Đường bus `lobby.ticker` vẫn giữ, không dùng.
- **Số câu thay đổi tuỳ ý — client an toàn** (đọc mã 23/11, lead xác minh lại): cmd 104 dựng lại `news` từ `bcm` (LVC:2056-2061);
  `showNews()` mỗi 5 s đọc `news[idx]` rồi `if (++idx >= news.length) idx = 0` — chỉ số quấn theo độ dài HIỆN TẠI (LVC:1965); dòng
  thiếu / rỗng ⇒ `showMessage([undefined])` ⇒ FloatStringCmp.ts:55-56 `o = t[0]?.trim(); if (o)` không vẽ gì, không ném. Tệ nhất: MỘT ô
  trống 5 s ngay sau khi admin bớt câu. Mảng rỗng = trạng thái trước Pha 2a. Không lấp độ dài cố định: lấp làm câu lặp liền nhau (3 câu
  vào 10 ô ⇒ câu đầu hiện hai lần liền mỗi vòng).
- **Trang admin** (`NewsMail.tsx`, bản 2 theo khuôn Sun Rồng bản 2): đầu trang xem trước chữ chạy ĐÚNG như người chơi thấy (tên miền đã
  thay, nhịp 5 s mờ vào/ra như client) + số đếm; thẻ Thông báo · Tin tức · Thư · Tự động. Mục Thông báo: nút chèn `DOMAIN.COM`, xem trước
  từng câu, đếm ký tự sau khi thay, bật-tắt, lên-xuống, sửa, xoá có xác nhận.
- Kiểm: `LobbyTickerLinesTests` 4 (luật), `LobbyTickerPumpTests` 3 (PG thật: thứ tự + thay miền + cùng bộ không đẩy; 8 → 2 → 0 câu;
  thiếu miền), `LobbyNotifyAdminTests` 4 (PG thật: thêm/sửa/lên/xoá + kiểm toán; câu 11 / emoji / quá dài / thiếu miền không ghi; CHECK
  giữ cả khi vượt lớp C#; admin không chạm thẳng bảng). Đột biến: bỏ so sánh "đổi" của bơm ⇒ đẩy lại ĐỎ; bỏ `ck_lobby_notify_plain` ⇒
  emoji lọt ĐỎ; bỏ trần 10 ⇒ câu 11 lọt ĐỎ. E2E trình duyệt thật `e2e/newsmail-local.mjs` (+ `newsmail-admin.mjs`) 28/28, ảnh ở 1280 /
  390 / tối.

### 3.5b Thư kết quả nạp/rút (V484, Pha 3, 2026-11-23)

Worker gửi người chơi MỘT thư khi yêu cầu nạp/rút CỦA CHÍNH họ (`game.admin_money_adjust.source = 2`, bảng của làn Nạp/Rút — chỉ ĐỌC, không
đụng mã tiền) kết thúc — kết cục đã `COMMIT` cùng tiền nên thư không bao giờ báo trước tiền (quy tắc 19):

| Kết cục (status, decision) | Thư | Ghi chú |
|---|---|---|
| rút xong (2) | "Rút tiền thành công" — số tiền, mã giao dịch, "Số dư sau giao dịch" | `balance_after` = ví chính đọc dưới khoá trong CHÍNH giao dịch đốt khoản giữ (MoneyAdjustmentStore.cs:332, 341-344) |
| rút bị admin từ chối (3, 2) | "Yêu cầu rút tiền bị từ chối" — lý do admin gõ + "Số tiền đã được hoàn lại" | đúng với MỌI đường: V476 đưa mọi yêu cầu rút về status 1; điều phối :172-176 ⇒ `SettleHoldAsync(giveBack: true)` trả khoản giữ VÀ đặt status 3 trong MỘT giao dịch sổ cái (:322-347); `PostAsync` chỉ biến lỗi thành "từ chối" với `RefusedException` (chỉ nhánh nạp ném); đối soát `MoneyRequestHoldHoldsItsRequest` giữ khoản giữ = 0 |
| nạp bị admin từ chối (3, 2) | "Yêu cầu nạp tiền bị từ chối" — lý do admin gõ | hàm decide đặt thẳng status 3 |
| admin đồng ý mà không thực hiện được (3, 1) | "Yêu cầu … chưa thực hiện được" — câu CHUNG | ghi chú ở đây là của VẬN HÀNH ("Từ chối: ví chính…") — không bao giờ hiện cho người chơi |
| nạp xong (2) · lệnh admin tự cộng/trừ (source 1) · kẹt (4) | — | nạp xong: làn Nạp/Rút gửi trong giao dịch tiền (`CreditMail`) |

- Chữ: không "duyệt", "tiền"/"đ" (không "xu"), số tiền "#,0" vi-VN không dấu âm, mã = `MoneyCode.Of(id)` (không bao giờ "#id") — như `CreditMail`.
- Đúng một lần: dấu `game.lobby_money_mail` (PK `adjust_id`) chèn CÙNG giao dịch với thư và chuông (giao dịch THƯ, không phải giao dịch tiền);
  hai lượt đọc cùng yêu cầu thì lượt sau xung đột dấu ⇒ huỷ. Lượt đọc cũng bỏ qua yêu cầu đã có dấu.
- Không gửi bù: chỉ yêu cầu `done_at >= game.lobby_money_mail_start.since` (lúc migration chạy) — cả hai mốc là đồng hồ DB.
- Worker `LobbyMoneyMailService` mỗi 5 s, ≤ 50 yêu cầu một lượt; không công tắc (kết quả yêu cầu của chính người chơi là việc phải báo).

### 3.5c Bảng vàng mỗi ngày (V485, Pha 2c, 2026-11-23; lead chọn phương án E)

Một TIN TỰ ĐỘNG mỗi ngày nghiệp vụ trong popup tin tức (KHÔNG ở chữ chạy — chủ chốt "chỉ bỏ ở Notify"), công tắc `golden_board_on` của
`game.lobby_auto_news_settings` (V481, mặc định TẮT):

- **Khi nào:** từ 00:05 giờ VN (`BusinessCalendar.StartOf(hôm nay) + 5 phút`) worker đăng bảng của NGÀY TRƯỚC; tin tự thu hồi lúc 00:05 hôm sau
  (`auto_retract_at`) ⇒ mỗi lúc đúng một bảng đang hiện. Lỡ (worker dừng) thì bù trong chính ngày đó; qua ngày thì thôi (không đăng bảng cũ).
  Ngày không ai thắng ⇒ không tin, thử lại thưa (15 phút một lần, nhớ trong tiến trình).
- **Ai lên bảng:** (1) Tài Xỉu — đúng luật bảng xếp hạng ngày của chính nó (MiniGameRanking.cs:146-152, 224-230: đọc theo `sid`, 100 ván một lần,
  cộng theo người, chỉ người lãi; `TaiXiuRankingStore` đã bỏ tài khoản thử và đám đông kind 3, giữ tên đại gia ảo — như bảng trong game hiện).
  (2) Mọi game khác — người thật (`kind = 1 AND NOT is_test_account`), mỗi người quét sổ cái (`GameHistory.ReadRoundsAsync`: ván đã kết có
  bút toán cuối trên ví chính trong ngày, ròng cả ván), bỏ ván Tài Xỉu (tham chiếu 2 — chỉ `TaiXiuRoundStore` ghi; không đếm hai lần), cộng theo
  "Dịch Vụ" của lịch sử chơi, chỉ tổng > 0 — kể cả phần hũ người đó được trả (lịch sử chơi hiện nó thành dòng riêng của game, tham chiếu 24,
  HistoryRounds.cs:886-913), đúng như popup lịch sử của người đó. Gộp hai phần, lớn nhất trước (bằng nhau theo game rồi tên), ≤ 10 dòng.
  Phần hũ Tài Xỉu (100) mang nhãn riêng **"Hũ Tài Xỉu"** (`GoldenBoard.TaiXiuJackpot`, lead chốt 18/12): "Tài Xỉu" là dòng của bảng xếp hạng ⇒
  một người có thể có hai dòng, mỗi dòng đúng bảng của nó, không bao giờ hai dòng "ở Tài Xỉu". Game của Hitclub/Go88 mang tên client của chúng
  hiện cho người chơi (`HistoryWords.ServiceOf`, lead chốt 18/12), không còn "Game bài".
- **Hitclub/Go88 chưa có chỗ đọc** tin và thư: REST đời B chỉ dựng `SimmsJsonApiModule` (`backend/src/Platform.Api/Dialects/RestDialects.cs:39`),
  profile không gửi `inbox` (`SimmsJsonProfile.cs`). Worker vẫn ghi bảng vàng, tin nổ hũ, thư vào bảng; chỉ trang admin thấy. Hộp thư đời B
  (client có sẵn: go88-m1 `T621/PopupMail.ts`, `api_inbox_*`) là phiếu riêng (lead 18/12).
- **Chữ:** tiêu đề "Bảng vàng ngày dd/MM"; nội dung "Những người thắng lớn nhất ngày dd/MM:" rồi mỗi dòng "{n}. {tên} thắng {#,0 vi-VN}đ ở {game}"
  (chữ thuần, "tiền"/"đ", không "xu").
- **Đúng một lần:** dấu `game.lobby_golden_board` (PK `business_day`, V481) chèn CÙNG giao dịch với tin + `TransactionalNotify`; hai lượt đua
  ⇒ lượt sau xung đột dấu, không commit. Tin mang `lobby.news.source = 3` (V485 nới `ck_news_source`), `sent_by` "auto-golden"; trang admin
  gắn nhãn "Bảng vàng".
- **Giới hạn biết trước:** ván tính vào ngày có bút toán cuối trên ví chính; ván THUA kéo qua nửa đêm (vd. vé Lô Đề mua hôm trước cho kỳ hôm
  sau) không bị trừ ở ngày nào — chỉ có thể làm một tổng lớn hơn, không bao giờ tạo dòng người không lãi. Quét theo người: chi phí tỉ lệ số
  người thật (sandbox: vài tài khoản).
- **Tài khoản QA của lead (`leadqa01`–`04`, kind 1) LÊN bảng công khai khi thắng:** không đánh dấu thử được — `ck_player_test_account_is_harness`
  (V011:20) chỉ cho `is_test_account` khi tên khớp `^e2e[0-9]{9}$`. Muốn ẩn chúng thì phải đổi luật đó (chủ quyết).

### 3.5d Thư tự động: chào mừng · trúng hũ · thắng lớn (V487, Pha 3, 2026-11-23)

Worker `LobbyAutoMailService` gửi vào hộp thư người chơi THẬT (kind 1 — kể cả tài khoản thử, đúng lời chủ; không bot, không đám đông). Mỗi thư
một giao dịch THƯ (`LobbyMailbox.SendToPlayerAsync` + chuông) cùng dấu của nó ⇒ đúng một lần; chỉ ĐỌC bảng định danh / hũ / sổ cái, không tiền.

- **Công tắc** `game.lobby_auto_mail_settings` (một dòng, cả ba mặc định TẮT; thẻ "Thư tự động" ở tab Tự động, hàm `admin_set_auto_mail_settings`
  của news_mail_writer + kiểm toán `lobby.auto_mail.settings`). Mỗi công tắc mang **mốc lúc bật** (`*_since`, đồng hồ DB, CHECK `on = (since
  IS NOT NULL)`): bật ⇒ chỉ thư cho việc xảy ra TỪ mốc đó; giữ bật ⇒ mốc giữ nguyên; tắt ⇒ xoá mốc; **bật lại sau khi tắt ⇒ mốc mới — việc
  xảy ra lúc tắt không bao giờ được gửi bù.**
- **Chào mừng** (mỗi 10 s): tài khoản kind 1 TẠO từ `welcome_since` (`identity.player.created_at`) VÀ đã có ít nhất một lần đăng nhập
  (EXISTS `identity.login` theo người, ix_login_player — lọc kind 1 trước, không gom bảng login của bot). KHÔNG dùng "login cũ nhất ≥ mốc":
  IdentityHousekeeping XOÁ login đã kết sau 180 ngày (IdentityHousekeeping.cs:20, :70-77) ⇒ người cũ quay lại sau nửa năm sẽ thành "mới".
  Chữ: "Chào mừng bạn đến với {DOMAIN}" / "Chào {tên}, cảm ơn bạn đã tham gia {DOMAIN}. Chúc bạn chơi vui vẻ!" ({DOMAIN} = host
  `Platform__PublicOrigin` viết hoa như chữ chạy; thiếu cấu hình ⇒ câu không tên miền). Dấu `game.lobby_welcome_mail` (PK player_id).
- **Trúng hũ** (mỗi 10 s): phần ví (`game.jackpot_share.wallet AND won > 0`) của pop đã nổ — **chỉ khi giao dịch trả cho người thật đã COMMIT**
  (`ledger.transaction` tham chiếu 24 `JackpotPop` = pop, JackpotStore.PayWalletSharesAsync; share chèn lúc khoá ván, tiền trả lúc quyết toán ⇒
  quy tắc 19) và giao dịch đó ≥ `jackpot_mail_since`. Tên khách ảo (wallet false) không bao giờ. Chữ: "Chúc mừng bạn trúng hũ" / "Bạn nhận
  {won}đ từ hũ {game} (phiên #{gn}). Tiền đã vào tài khoản." (`JackpotCodes.NameOf(mã hũ)`; mã lạ ⇒ không tên game; hũ của game còn trong
  `game.game_switch` — 100, 601, 602, 2012, 2506 — mang đúng tên game, có bài chặn `LobbyGameNamesTests`). Dấu
  `game.lobby_jackpot_mail` PK (source, source_id, player_id) — source 1 = jackpot_share (pop); nguồn khác (Live RK 34, Bắn Cá, Trên Dưới…)
  thêm sau bằng số source mới, không đổi lược đồ (lead chốt đợt này chỉ jackpot_share).
- **Thắng lớn** (mỗi 60 s): mỗi người kind 1, `GameHistory.ReadRoundsAsync(người, max(big_win_since, bây giờ − 1 h), bây giờ)` — "bây giờ" từ
  TimeProvider, không `clock_timestamp()`; lùi 1 h để bắt ván kết sau bút toán cuối — ván ròng ≥ `big_win_threshold` (mặc định 10.000.000) ⇒
  một thư mỗi ván, dấu `game.lobby_big_win_mail` PK (player_id, ref_kind, ref_id). **Phần hũ đã trả KHÔNG BAO GIỜ là thắng lớn**: lịch sử hiện
  nó thành dòng riêng tham chiếu 24 (không nằm trong ròng của ván nào) và nó đã có thư trúng hũ ⇒ bỏ dòng tham chiếu 24. Lượt slot nổ ≥ ngưỡng
  vẫn có thư thắng lớn (tiền hũ nằm trong giao dịch lượt quay). Chữ: "Chúc mừng bạn thắng lớn" / "Bạn vừa thắng {net}đ ở {Dịch Vụ} lúc HH:mm
  dd/MM." — giờ Asia/Ho_Chi_Minh qua `BusinessCalendar.TimeZone`.
- Một loại thư lỗi không chặn hai loại kia (lượt sau gửi lại, dấu chỉ ghi cùng thư); lỗi vẫn báo ra (không nuốt).

### 3.6 Thứ tự làm sau khi duyệt

1. REST + service + lệnh worker (không đụng lõi) ⇒ test hợp đồng + test PG thật. **ĐÃ LÀM** (§3.7).
2. Lõi 104 theo phương án A ⇒ test GameHost + PG thật. **ĐÃ LÀM** (§3.8).
3. Chữ chạy, sau khi chủ dự án chốt.

### 3.7 Chứng minh (phần 1)

- `Platform.Ledger.Tests.Lobby.LobbyMailTests` (PG thật, vai runtime): thư tới đúng người, từ "Hệ thống", chưa đọc; tên không có ⇒
  không ghi gì; 55 thư ⇒ hộp hiện 50 mới nhất, `unread` đếm cả 52; người khác không đọc/xoá được; đọc lặp giữ giờ đầu, xoá lặp vô
  hại, thư đã xoá không đọc được, DB còn đủ; chữ trống/quá dài bị từ chối trước DB, đúng ở giới hạn thì DB nhận; tin 22 ⇒ 20 mới
  nhất, thu hồi ẩn với mọi người (lặp lại / id lạ ⇒ false); đọc tin ghi đã xem cho riêng người đó; `lobby-mail` / `lobby-news` một
  dòng JSON + mã thoát 0/3/4 với 8 + 8 kiểu tham số xấu.
- `Platform.Identity.Tests.MailEndpointContractTests` (API thật): hộp thư đúng tên trường, mili-giây, mới nhất trước, `unread`;
  người khác hộp rỗng, đọc/xoá thư người khác ⇒ "Không tìm thấy thư."; `{"status":0,"data":{}}` khi đọc/xoá, lặp lại cũng vậy; 11
  kiểu `id` xấu; tin 20/21 mới nhất, mili-giây, `url` rỗng khi không có, ghi đã xem; `type=1` rỗng, không ghi; token sai ⇒ 500 ở
  cả bốn lệnh, không ghi gì. `LobbyEndpointContractTests`: người chơi mới vẫn nhận đúng dạng rỗng cũ.
- `tools/test_worker_commands.py`: hai lệnh mới khớp bảng lệnh, nhãn image, sổ vận hành.

### 3.8 Chứng minh (phần 2)

- `SocketProtocolTests.Badges` (host thật, sổ cái + chuông giả, 10 ca): LogIn ⇒ 104 `(0, 0)` ⇒ 104 với `ur/na` đọc được (một câu cho
  người đó); `(0, false)` ⇒ không 104 thứ hai; chữ chạy đổi ⇒ mỗi sảnh `ur/na` của nó, đúng loại khung (nhị phân / JSON); sự kiện thư
  ⇒ mọi tab của đúng người trên CẢ HAI host, sảnh người khác không gì; sự kiện tin ⇒ `na = 1` mọi sảnh, giữ chuông, tin thứ hai không
  khung; xem tin ⇒ sảnh của người đó nhận `na = 0`, lượt đẩy sau vẫn 0 cho người đó và vẫn 1 cho người khác; resync ⇒ đọc lại
  một câu cả hai người, chỉ sảnh đổi được đẩy; `ur` 25 và 21 đúng số qua LogIn lẫn chữ chạy; lần đọc cũ hơn sự kiện bị bỏ; đọc
  lỗi ⇒ vẫn đăng nhập, một dòng log, sự kiện thư sau vẫn sáng chuông.
- `LobbyPushTests` (+3): resync 1.001 người ⇒ số dư 1.000 rồi chuông 1.000, số dư 1 rồi chuông 1, chỉ 2 sảnh đổi được đẩy; 3 lô
  LogIn chờ + 2 lần nối lại bus ⇒ thứ tự `R1, B1, R2, B2, B3` (resync không chờ hết các lô, lô không chờ resync thứ hai); đọc lỗi ⇒
  một dòng/phút kèm số dòng đã nén. `BadgeQueueTests`: đầy 32.768 ⇒ bỏ, đếm 3, hai dòng Warning cách một phút; lấy đúng thứ tự,
  theo lô, mỗi lần xin mang số sự kiện của sảnh. `TickerBoardTests` (+2): 84 khung dùng chung đúng nội dung, khác nhau từng đôi;
  `ur > 20` mã hoá riêng mỗi lần, khung dùng chung không đổi. `BalanceReaderTests`: số học cửa — 18 + 4 quyền đọc chỗ ngồi + 2 còn
  lại = 24, làn nền 2, và các `CoalescingReader` đúng là `BalanceReader` + `TaiXiuPositionReader` (thêm cái thứ ba ⇒ đỏ).
- `Platform.Ledger.Tests.Lobby.LobbyBadgesTests` (PG thật, vai runtime, một bus thật riêng nghe như tiến trình khác): chuông đếm thư chưa đọc
  chưa xoá; chấm tin theo `news_seen_at` và tin chưa thu hồi; gửi/đọc/xoá/đăng tin/xem tin ⇒ đúng sự kiện, đúng thứ tự; tên không
  có, thư người khác, thư đã xoá, thu hồi ⇒ không sự kiện; NOTIFY trong giao dịch ⇒ chưa tới trước COMMIT, ROLLBACK ⇒ không bao giờ
  tới. `ClusterEventCodecTests` (+1): khứ hồi và dạng dây của hai loại mới.
- Đột biến 12/12 ĐỎ (`lobby/mutate_step3b.py`): ba của lead (chữ chạy đẩy `ur = 0`, thư tới mọi sảnh, resync bỏ chuông) và chín của
  ta (đọc cũ được nhận, khung lặp khi không đổi, resync chờ hết các lô, `na` ngoài khoá cache, `ur` 21 dùng chung, LogIn không xin
  đọc, hàng đầy không đếm, xem tin báo trước khi ghi, sự kiện thư mang id thư thay id người).

## 4. Xác minh số điện thoại qua bot Telegram (làn `account/phone-telegram`, 2026-11-24)

Thiết kế, luồng và lý do: `docs/THIET-KE-XAC-MINH-SDT.md`. Tóm tắt các luật cố định: bot Telegram **riêng cho người chơi** (tách bot báo
admin); người chơi chia sẻ số ⇒ nhận mã 6 số; chỉ số Việt Nam; một số ↔ một tài khoản. Viết tắt ở đây như THIET-KE (KHSP, PP, OTP, GHN,
GCM, LVC, TVC).

### 4.1 Lệnh (`services.paygate`, GET, access token thô trong `Authorization`)

| Lệnh | Client gọi | `status 0` | Từ chối (`status 1`, `data.message` là toast) |
|---|---|---|---|
| `getOTPCode&type=1&phone=<gõ>` | KHSP:42-47. `phone` **không** URL-encode (GHN:28): `+` tới server thành khoảng trắng | `{"message":"Bấm MỞ TELEGRAM (bot @{bot}), chia sẻ số điện thoại rồi nhập mã 6 số bot gửi vào đây.","telegramStart":"<32 ký tự base64url>"}` ⇒ client mở popup OTP (KHSP:75-81). `telegramStart` (V492, §4.2c): mã link của yêu cầu này, mới mỗi lần | đóng ("Xác minh SĐT đang tạm đóng."); số sai; tài khoản đã có số ("…hãy Hủy SĐT trước", chủ Q1 = A); sai quá nhiều; quá 5 lần/10 phút |
| `getOTPCode&type=2` | PP:379-389, không kèm số | "Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây." — **chỉ** khi Telegram trả `ok` | chưa có số; quá 3 mã/giờ; đã chặn bot (403 / chat not found); "chưa chắc mã đã tới" (5xx / không trả lời); "không gửi được" (lỗi chắc chắn khác) |
| `activePhone&otp=<gõ>` | OTP:90-92 (popup tự đóng sau mỗi lần gửi) | `{"message":"Kích hoạt SĐT thành công.","phone":"*****45678"}` ⇒ `phoneNumber = data.phone` (KHSP:56-64) | mã sai/hết hạn (một câu cho mọi ca); yêu cầu hết hạn; số đã của tài khoản khác (chỉ người cầm mã đúng thấy); sai quá nhiều |
| `deactivePhone&otp=<gõ>` | như trên | "Hủy SĐT thành công." ⇒ `phoneNumber = ""` (PP:396-402) | mã sai/hết hạn; chưa có số; sai quá nhiều |
| `getOTPCode` type khác (3 đổi mật khẩu, 6 quên mật khẩu…) | — | — | "Chức năng này chưa được hỗ trợ." |

`status 500` chỉ khi access token sai, trả lời trước mọi việc (§0). `registerEmail` (đi `/id`, không qua paygate): §4.5. `verifyEmail`,
`sendEmailOTP` vẫn "chưa hỗ trợ".

### 4.2 Ô `ph` của cmd 100

`ph` = số đã che (`*****` + 5 số cuối của dạng `0…`), `""` khi chưa có số. Hồ sơ hiện y hệt vì client tự che (PP:432-437).
- Client ghi `phoneNumber` từ `ph` ở LVC:2201-2218 (sảnh) và TVC:463-474 (bàn).
- Mọi khung có `ph` mang **cùng** giá trị: `ServerFrames.UserInfo` (sảnh và trang Live 305/306) và `XocDiaTuLinhFrames.UserInfo`.
- Giá trị được đọc lại ở mỗi LogIn của socket.
- Từ V492, `ServerFrames.UserInfo` có thêm ô `em` ngay sau `ph` (§4.5). `XocDiaTuLinhFrames.UserInfo`, `AviatorSunPhungFrames.UserInfo`,
  `QilinFrames.UserInfo` không có `em`; vá #64 chỉ đọc `em` khi khung có ô đó.

### 4.2b Khoá get-bid `telegramBot` và vá client #63 (Pha 1f, 2026-11-25)

- **Server** (`/gw/acs?command=get-bid`, `ClientConfigEndpoints` + `BootWireModels.BackendConfig`): khoá **cuối cùng** của `data.config`
  là `"telegramBot"`, chuỗi.
  - Khi xác minh SĐT đang mở (đủ bốn điều kiện ở §4.3), giá trị là tên bot, không có `@`. Lúc khác giá trị là `""`.
  - Mọi khoá đứng trước giữ nguyên từng byte. Bài golden chỉ thêm `,"telegramBot":""` vào cuối. Bài PG so bản mở với bản đóng:
    hai bản chỉ khác ở giá trị khoá này.
  - Đây là khoá duy nhất get-bid đọc từ DB. Api đọc qua cổng bot (`TelegramBotGate`), cổng giữ bản sao tối đa 10 s.
  - `GetBidTelegramBot` chờ cổng tối đa 1 s (`Budget`). Mọi trang đều khởi động qua get-bid, còn tên bot chỉ là phần thêm, nên bot không
    bao giờ được làm get-bid hỏng hay phải chờ.
    - Quá hạn, hay cổng ném **bất kỳ** lỗi nào (DB sập; thiếu quyền sau một migration sai, 42501; 42P01…) ⇒ coi như đóng (`""`), get-bid
      vẫn 200. "Đóng" ở đây là đóng **tính năng** (luật 16): popup như cũ, `getOTPCode` tự từ chối; trang vẫn khởi động.
    - Chỉ ném lại khi client đã bỏ đi (`RequestAborted`).
    - Ghi một dòng cảnh báo, tối đa một dòng mỗi phút (`WarnEvery`). Dòng chỉ có loại lỗi và SQLSTATE, không lời của lỗi.
  - get-bid không gọi Telegram: tên bot lấy từ kết quả `getMe` của worker.
- **Client (vá #63, repo `Client`, nhánh `account/client-63`)**:
  - đọc khoá ở BEC:406-410, chỉ nhận khi là chuỗi, ghi vào `GameConfigManager.telegramBot` (GCM:232-234, mặc định `""`);
  - khi tên khác `""`:
    - KHSP:46 mở `https://t.me/<bot>?start=otp` **ngay trong lần bấm**, trước khi gửi `getOTPCode`;
    - KHSP:55-62 cắt `opener`; cửa sổ bị chặn thì không đổi gì;
    - KHSP:103-114 đổi chữ nút thành "LẤY MÃ OTP". Chữ nút là Label con của nút, tìm bằng `getComponentInChildren`, prefab không đổi;
    - câu mặc định đổi thành "Nhập SĐT rồi bấm Lấy mã OTP. Telegram sẽ mở bot để gửi mã cho bạn.";
  - khi tên là `""`, popup y như trước vá.
- Tên bot chỉ đọc lúc khởi động. Sau khi admin bật hoặc đổi bot, trang đã mở phải tải lại mới thấy tên mới. Câu trả lời của `getOTPCode`
  luôn nêu đúng `@bot` hiện tại.
- **Vá client #63b** (THIET-KE §2.7, VA-CLIENT #63b):
  - popup "Xác Thực OTP" của mã SĐT không còn bị sảnh đóng khi socket đăng nhập lại. Trước vá, người chơi quay lại từ app Telegram là
    mất popup;
  - popup có thêm nút "MỞ TELEGRAM" cạnh OK: Kích hoạt mở `t.me/<bot>?start=otp`, Hủy SĐT mở `t.me/<bot>`.
  - Server không đổi gì cho vá này.

### 4.2c Link riêng của mỗi yêu cầu và vá client #64 (V492, 2026-11-25; THIET-KE §2.8)

- **Server**: `getOTPCode` type 1 trả thêm `data.telegramStart` — 24 byte RNG mật mã viết base64url (32 ký tự `A–Z a–z 0–9 _ -`).
  - Mỗi lần gọi là một mã mới, kể cả khi yêu cầu cũ cùng số được giữ.
  - DB chỉ giữ SHA-256 (`phone_request.start_hash`).
  - Mã không vào log.
- **Bot**, `/start <mã>` (deep link `t.me/<bot>?start=<mã>`): bot chào "Xin chào <tên hiển thị>!" + số đã che + nút Chia sẻ số, khi yêu cầu
  còn mở, chưa hết hạn và chưa phát mã qua link; còn không thì "Link này đã hết hạn hoặc đã dùng rồi…".
  - Người mở sau cùng được gắn với yêu cầu; link không bị người khác "đốt".
  - Người đã mở link chia sẻ số khác số trong game ⇒ không phát mã, bot nói rõ hai số (đã che).
  - Mã phát qua link ghi tên tài khoản và làm link hết mở.
  - `/start`, `/start otp`, chữ khác ⇒ lời chào cũ.
- **Client (vá #64)**: "LẤY MÃ OTP" chỉ gửi số (bỏ việc mở Telegram của #63). `GameConfigManager.telegramStart` giữ mã link, chỉ nhận đúng
  dạng 32 ký tự. "MỞ TELEGRAM" mở `?start=<mã>`, hoặc `?start=otp` khi không có mã.
- Thứ tự lên prod: server trước, client sau (client cũ bỏ qua ô mới).

### 4.3 Luật server (chi tiết: THIET-KE §6)

- **Mở** khi đủ bốn điều kiện: admin bật bot ở trang Hệ thống › Bot Telegram; có token; worker đã kiểm token của version hiện tại
  (`getMe`); host giữ khoá `TELEGRAM_BOT_KEY` mở được token. Api đọc lại các điều kiện này tối đa 10 s một lần.
- **Số**: chỉ di động Việt Nam (`84` + 9 số bắt đầu bằng 3/5/7/8/9). Lưu dạng `84…`; số đầy đủ không bao giờ lên dây.
- **Mã**:
  - 6 số, sinh bằng RNG mật mã; chỉ lưu SHA-256 có muối; sống 5 phút; dùng một lần;
  - sai 5 lần thì mã chết; 10 lần sai/giờ thì tài khoản bị khoá nhập tới hết giờ;
  - bot phát tối đa 5 mã gắn/giờ cho mỗi số và mỗi người dùng Telegram, hai mã cách nhau ≥ 30 s.
- **Mã gắn** do bot phát khi chủ số chia sẻ **số của chính mình** (`contact.user_id == from.id`). Mã dùng được ở tài khoản nào đang có
  yêu cầu với số đó; chỉ chủ số thấy mã.
- **Một số ↔ một tài khoản** do `UNIQUE (phone)` quyết. Bot và tên đám đông (kind 2/3) không thể có số: khoá ngoại `(player_id, kind = 1)`.
- **Mã hủy** do Api gửi **sau** COMMIT, không giữ giao dịch hay kết nối DB lúc gọi Telegram. Mã không gửi được bị huỷ.
- **Chống dò**: game trả lời type 1 bằng cùng một câu cho mọi số; bot chỉ nói về số của chính người nhắn.
- **Lời bot** (chủ chọn 25/11, THIET-KE §11): Telegram HTML (`parse_mode` HTML), chỉ hai thẻ `<b>` và `<code>`, mọi phần chèn đều escape. Mã
  nằm trong `<code>` nên chạm là sao chép. HTML hỏng thì Telegram trả 400: mã gắn không tới; mã hủy bị huỷ và game báo "không gửi được".
  Chốt: bài `Every_bot_message_is_html_telegram_parses_…`, và Bot API giả của test cũng từ chối HTML hỏng.

### 4.4 Chứng minh

- **PG thật**:
  - `Platform.Identity.Tests`: `PhoneVerificationTests`, `PhoneRulesTests`, `TelegramBotApiTests`, `TelegramPlayerBotTests`,
    `PhoneEndpointContractTests` (JSON đúng từng byte, gồm cả đường lỗi), `TelegramBotAdminTests`;
  - `Platform.GameHost.Tests`: `RoomLogInTests` (`ph` ở JSON và MessagePack);
  - `Platform.Architecture.Tests`: `DeployConsistencyTests` (khoá chỉ ở admin/api/worker).
- **Đột biến** (đều ĐỎ, NHAT-KY 24/11): bỏ `UNIQUE (phone)`; cho tìm lại mã đã dùng; bỏ trần lần sai; bỏ kiểm `user_id == from.id`; bỏ
  `RemoveAllLoggers` (token lộ ở `System.Net.Http.HttpClient.telegram-player.LogicalHandler`).
- **e2e client thật**: `e2e/phone-local.mjs` (Pha 1e). Từ Pha 1f bài này kiểm thêm get-bid: `""` khi chưa có bot; tên bot khi bot mở,
  mọi byte khác giữ nguyên; get-bid của chính trang lúc khởi động cũng mang tên bot. Bài tự nhận bản build có vá #63 hay chưa:
  - có #63: kiểm chữ nút, câu hướng dẫn, và cửa sổ mở tới `t.me/<bot>?start=otp` sau mỗi lần bấm;
  - chưa có #63: popup phải y như cũ và không mở cửa sổ nào.
  - có #64 (`GameConfigManager.telegramStart`): "LẤY MÃ OTP" không mở cửa sổ; "MỞ TELEGRAM" mở `?start=<mã>`; email lưu không mã và hiện lại
    sau khi tải lại trang (từ `em`).
- **V492** (link + email):
  - PG: `TelegramPlayerBotTests` (phần `.Start`), `PhoneEndpointContractTests` (`telegramStart` đúng từng byte, chỉ lưu băm, không vào log),
    `EmailEndpointTests` (đi thật `/id`, CHECK của DB, không vào log), `PhoneRulesTests` (`PhoneStarts`, `EmailAddresses`);
  - `RoomLogInTests`: `em` ở JSON và MessagePack;
  - đột biến ĐỎ (NHAT-KY 25/11): bỏ điều kiện hết hạn của `/start`; người mở đầu giữ link; link dùng lại sau khi đã cho mã; contact khác số
    vẫn nhận mã; bỏ CHECK email; đổi `em` thành `Em`.

### 4.5 Email (V492, chủ chốt 25/11: lưu thẳng, không xác thực)

| Lệnh | Client gọi | `status 0` | Từ chối (`status 1`) |
|---|---|---|---|
| `POST /id {"command":"registerEmail","email":…}` | `base-popup/…/ActiveEmailPopup.ts:44-57`, `Authorization` = access token (GHN `sendPOST`) | `{"message":"Đã lưu email của bạn."}`; vá #64 ⇒ `GameConfigManager.email = maskEmail(email)`, không mở `OTPMailPopup` | "Địa chỉ email không hợp lệ!" (sai dạng hoặc dài); "Phiên đăng nhập đã hết, vui lòng đăng nhập lại."; tài khoản không phải người ⇒ "Chức năng này chưa được hỗ trợ." |

- Dạng lưu (`EmailAddresses.Normalize` = CHECK `ck_player_email_form`):
  - cắt khoảng trắng, đuôi tên miền viết thường;
  - ≤ 254 ký tự, ≤ 64 ký tự trước `@`, phần trước `@` gồm `A–Z a–z 0–9 . _ % + -`;
  - tên miền gồm các nhãn `a–z 0–9 -` cách nhau một dấu chấm, đuôi ≥ 2 chữ.
- Bảng `identity.player_email`, một dòng mỗi người; nhập lại thì thay.
- cmd 100 `em` = email đã che như `StringUtils.maskEmail` (`N***A@gmail.com`; `""` khi chưa có), đọc ở mỗi LogIn socket.
- Email đầy đủ không lên dây, không vào log.
- Trong client email còn dùng cho "Quên mật khẩu" (`LoginPopup.ts:151-157`, LVC:500-506 ⇒ `forgotPassword` ⇒ OTP email): vẫn chưa hỗ trợ.
  `verifyEmail` / `sendEmailOTP`: "chưa hỗ trợ".

## 5. Banner sảnh và nút chat CSKH (V530, V531; làn Tin Thư, chủ giao 2026-11-27, lead duyệt)

Mục tiêu của chủ: thêm, xoá, sửa banner và link CSKH trên trang admin **"Banner & CSKH"** (nhóm Quản lý), **không build lại client, không vá
client**. Viết tắt thêm: **BV** `lobby/_restored_scripts/r001/BannerView.ts` · **DL** `base/_restored_scripts/r001/Downloader.ts`.

### 5.1 Client làm gì (bằng chứng)

**Lấy danh sách.**
- `getBanner` chỉ chạy **sau khi đăng nhập**: LVC:1721, 1748. Gọi `GET services.sa + "?command=fetchBanner"` (GCM:908-911) qua GHN `sendGET`,
  không overlay, có `Authorization` (GHN:109-157).
- Client đọc `{status:0, data:{items:[{image, url}]}}` (BV:303-338).
- Tên sprite = `url || basename15`. `basename15` = phần sau dấu `/` cuối của `image`, cắt 15 ký tự (BV:312-325).
- **Bỏ** item khi `basename15 == "banner_activate"` VÀ (đã có SĐT HOẶC `gold > 100000`) (BV:322).

**Tải ảnh.**
- `Downloader.loadRemoteSpriteFrame2` (DL:12-22) gọi `assetManager.loadRemote`. Loader chọn trình đọc theo **đuôi URL**, nên URL ảnh phải kết
  thúc `.png` hay `.jpg`.
- Callback **chỉ chạy khi tải được**. `showBanner` chỉ chạy khi đủ cả danh sách (BV:326-330) ⇒ **một ảnh lỗi làm carousel đứng**.
- Ảnh được đẩy vào mảng theo thứ tự **tải xong** ⇒ thứ tự trên trang admin chỉ gần đúng. Trang ghi chú điều này.
- Chuyển banner mỗi 0,5 + 0,5 + 6 s (BV:340-358).

**Khung.**
- Sprite node "banner" 258 × 423, `_sizeMode` 0 (CUSTOM) — `lobby/data/game.prefab` ⇒ ảnh bị **kéo giãn** vào khung.
- Nên dùng ảnh 516 × 846.

**Ảnh mặc định (trước đăng nhập).**
- Chạy khi `IsFirstTime` / `LOGGED_IN_OTHER_DEVICE` (BV:63-65) và khi đăng xuất (LVC:1850).
- URL = `rs_domain` (`./rs/`) + `static/sun_default_banner/` + `banner0.png` (BV:218-256). `banner0.png` vì brand = `sun.win`,
  game.prefab:3543-3551.
- Tên sprite = chính URL ⇒ bấm không làm gì.

**Bấm (BV:83-202). Bẫy độ dài:**
- `"banner_cashout"` (14 ký tự) **không** lọt `length > 14` (:134-138), rơi xuống nhánh `"banner_cash"` (:151-154) ⇒ mở **nạp**.
- `"banner_game_08"` (14 ký tự) ⇒ gid `""` ⇒ `playGame(0)` (:165-169).

**Mở game.**
- `playGame(gid)` (LVC:2465-) chỉ dành cho icon toàn màn hình (`FullScreenGameItemView.ts:61-68`).
- Game mini mở bằng `showMiniGame`: `MiniSlotGameItemView.ts:86-91` (199, 202, 206, 219), `TaiXiuGameItemView.ts:92-97` (100).

**Nút CSKH.**
- `btn_livechat` (LVC:495-525).
- Đã đăng nhập: `GET api100 + "/gameapi/public/user/vip"` (GCM:962-964), đọc `data.result[0].is_vip` ⇒ mở `vipLiveChatURL` hay `liveChatURL`.
- Chưa đăng nhập: mở `liveChatURL`.
- Web: `window.location.href` — rời trang game.
- Hai link lấy từ get-bid `liveChatUrl` / `vipLiveChatUrl` (BEConfigLoaderView.ts:316-317), đọc **một lần lúc boot**.
- Link `""` ⇒ `location.href = ""` ⇒ **tải lại trang**. Đây là hành vi gốc; chủ chấp nhận (Q5), không vá.

### 5.2 Lệnh bấm server dựng (`BannerCommands.CommandOf`; lưu bằng cột có cấu trúc, không lưu chuỗi)

| Trên trang admin | `url` gửi đi | Nhánh client |
|---|---|---|
| Không làm gì | `""` (tên sprite = tên tệp ảnh `<id>-<băm16>…`, không nhánh nào đọc) | không gì |
| Mở link (https, host, ASCII in được, ≤ 500) | `*openurl*` + link | :87-93 |
| Mở game gid 1–99 | `banner_game_NN_` (15 ký tự) | :161-173 |
| Mở game gid 100–999 | `banner_slot_NNN` | :174-186 |
| Mở nạp tiền | `banner_cashin` | :151-154 |
| Mở rút tiền | `banner_cashout_` (15 ký tự) | :134-138 |
| Mở kích hoạt SĐT | `banner_activate`; ảnh tên `banner_activate-<id>-<băm16>.png` để client tự ẩn | :140-145, :322 |

Game được chọn = `BannerCommands.LobbyGames`: icon `FullScreenGameItemView` của `deploy/client/available-games.json`, tức 68 game, bỏ 5 game mini.
Trang chỉ liệt kê game có công tắc (`/api/admin/games`). Game đang đóng thì chỉ cảnh báo trên trang (Q3). Một bản chép từng dòng `clickOnBanner`
(bài `BannerClient`) chứng minh mỗi lệnh rơi đúng nhánh.

### 5.3 Đường server

| Đường | Ai gọi | Trả |
|---|---|---|
| `GET /gw/sa/?command=fetchBanner` (có token) | sảnh sau đăng nhập | banner **đang hiện** (bật + trong khung giờ theo đồng hồ DB), theo thứ tự: `image` = `https://<origin>/api100/gameapi/public/banner/<tên tệp>`, `url` = lệnh §5.2 |
| `GET /api100/gameapi/public/banner/{tên}` (không token: thẻ ảnh không gửi header) | loader của client | id + băm16 phải khớp bảng **lúc này**, đuôi đúng loại ⇒ 200 ảnh, `Cache-Control: public, max-age=31536000, immutable`, ETag = sha256. Sai ⇒ 404 rỗng, không nói gì thêm. Không dò được bằng id. Byte lấy từ bộ đệm RAM `IBannerImageCache` (≤ 16 ảnh, ≤ 32 MB); mỗi lần vẫn hỏi bảng một câu nhỏ (không đọc byte) để ảnh đã thay/xoá là 404 ngay. Câu hỏi đó lỗi tạm (DB chập chờn) mà ảnh đã có trong bộ đệm ⇒ vẫn trả ảnh (một tên không bao giờ đổi byte), carousel không đứng. |
| `GET /rs/static/sun_default_banner/banner[0-6].png` (route Caddy mới tới api) | màn đăng nhập | ảnh của banner **đầu tiên đang hiện** (Q1); không có ⇒ ảnh giữ chỗ 64 × 32 của bản phát hành, đúng từng byte. `Cache-Control: no-cache`, ETag = băm ⇒ trùng thì 304, không đọc byte. Tên khác ⇒ 404. DB không đọc được ⇒ ảnh giữ chỗ với `no-store`, không ETag (màn đăng nhập không bao giờ trống). |
| `GET /api100/gameapi/public/user/vip` (có token) | nút CSKH | `{"status":0,"data":{"result":[{"is_vip":bool}]}}`, `is_vip` = `COALESCE(label, kind) = 7` (nhãn VIP, V034). Token hỏng ⇒ status 500 như mọi lệnh api100 |
| get-bid `liveChatUrl` / `vipLiveChatUrl` | boot | link của V531. VIP trống ⇒ dùng link thường (người VIP không bao giờ nhận `""` khi đã có link). Đọc qua `GetBidSupportLinks`: bản giữ 10 s, ngân sách 1 s, đọc lỗi ⇒ `""` + ≤ 1 dòng cảnh báo/phút — đóng **tính năng**, không đóng get-bid. Chưa đặt ⇒ get-bid giữ đúng từng byte như cũ. |

### 5.4 Luật lưu (V530, V531)

- `game.lobby_banner`:
  - ảnh nằm trong dòng (bytea, `STORAGE EXTERNAL`);
  - `image_hash` = cột GENERATED `sha256(image)` ⇒ URL không bao giờ trỏ byte khác;
  - CHECK: ≤ 2 MB; magic bytes PNG/JPEG đúng loại; cạnh 100–2048; lệnh 0–5; link ⇔ lệnh 1 và game ⇔ lệnh 2 (1–999); khung giờ `ends > starts`;
  - ≤ 10 banner (`BNR01`). Thêm mới thì **tắt** + "không làm gì".
- `game.lobby_support`: một dòng (`id = 1`), hai link NULL hay https theo cùng luật.
- Ghi:
  - qua hàm SECURITY DEFINER của `news_mail_writer` (Q4), một khoá tư vấn tuần tự hoá;
  - kiểm toán `lobby.banner.add|image|update|move|delete`, `lobby.support.links` cùng giao dịch.
- Đọc:
  - trang admin qua hàm của `admin_board_reader`; xem trước ảnh qua admin host (CSP admin không nhận `blob:`/`data:`);
  - Api (`platform_app`) chỉ SELECT.
- Không tiền, không RefKind/AccountKind. Server **không thêm chữ nào** cho người chơi: mọi chữ người chơi thấy là của client gốc.

### 5.5 Chứng minh

- **PG thật:**
  - `LobbyBannerSchemaTests`, 6 bài.
  - Đột biến, đã chạy, ĐỎ hết rồi khôi phục: bỏ CHECK magic bytes · bỏ trần 10 · GRANT INSERT cho backoffice_app.
- **Luật thuần:** `BannerRulesTests`, 7 bài, có bản chép `clickOnBanner`.
  - Đột biến: bỏ `_` của `banner_cashout_` ⇒ ĐỎ.
- **API thật trên DB:** `LobbyBannerEndpointTests` (Identity), 9 bài.
  - Đột biến ĐỎ: bỏ kiểm tên trước bộ đệm · nhãn 6 thay 7 · bỏ 304 · bỏ dự phòng link VIP.
  - Bài cũ `LobbyEndpointContractTests` (fetchBanner rỗng) vẫn xanh.
- **Admin thật:** `LobbyBannerEndpointTests` (Admin), 3 bài: tải ảnh, sửa, chuyển, thay, xoá, link, kiểm toán; từ chối theo tên; không CSRF /
  không superadmin thì không ghi.
  - Đột biến: cho mọi gid ⇒ ĐỎ.
- **Caddy:**
  - `deploy/scripts/caddy-selftest.sh` (CI): đường mặc định giờ được kiểm là tới api (3 phép kiểm; tệp cùng tên trong bản phát hành để làm mồi nhử), bỏ khỏi vòng
    "no-cache" của tệp tĩnh; `expected_checks` 160 → 161.
  - `caddy validate` (caddy:2) ⇒ "Valid configuration".
  - `caddy adapt` cho thấy `/rs/static/sun_default_banner/*` đứng trước handle cuối.
  - `DeployConsistencyTests.The_lobby_banners_pictures_reach_the_api_…`.
- **e2e client thật:** `e2e/banner-local.mjs` + `banner-flow.mjs`, CSP của Caddyfile trên mọi câu trả lời. Admin làm mọi việc trên trang thật: tải 4 ảnh, đặt lệnh,
  khung giờ gõ giờ VN, bật, chuyển, link CSKH. Sảnh hiện ảnh, bấm đúng lệnh (rút / game 422 / link). Banner SĐT bị client ẩn. Nút CSKH mở link thường / VIP.
  Ảnh màn đăng nhập đổi theo thứ tự. 0 vi phạm CSP, 0 lỗi 5xx; đối soát của worker sạch.
- **Soát đối kháng 1 vòng** (agent độc lập, 2026-11-27): 1 cao, 2 vừa, 4 thấp; đã sửa (chi tiết ở `docs/NHAT-KY.md`). Cao: khung giờ gửi `+07:00`
  mà Npgsql chỉ ghi `timestamptz` từ offset 0 ⇒ lưu khung giờ luôn lỗi 500. Đã sửa (`ToUniversalTime`, SPA gửi UTC), có bài + đột biến.
