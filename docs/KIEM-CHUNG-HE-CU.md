# Kiểm chứng hệ cũ — đọc trực tiếp mã nguồn, có `file:dòng`

Ngày: 2026-10-05. Người đọc: agent lập kế hoạch nền tảng mới.

Tài liệu `docs/BAI-HOC-TU-HE-CU.md` và `docs/lich-su/BAN-GIAO-CHO-AGENT-MOI.md` là **tóm tắt** của một agent
khác. Tệp này là phần **tự đọc lại mã cũ** để kiểm chứng bốn điểm chủ dự án yêu cầu, kèm những chỗ
tóm tắt nói thiếu hoặc nói sai. Mọi đường dẫn bên dưới là đường dẫn thật trên máy viết code.

Quy ước: **[ĐỌC]** = đã mở tệp và đọc từng dòng · **[ĐẾM]** = đếm bằng `grep`, chưa đọc từng ca.

---

## 1. Đường tiền — hai thế hệ `SP_Transaction_Exchange`

### Bố cục [ĐỌC]

| Thế hệ | DB | Dòng |
|---|---|---|
| **Cũ** | `eCardGame.13ChinesePokerDB`, `eCardGame.BettingGameCore`, `eCardGame.GoOnSouthernDB`, `eCardGame.PokerDB`, `eCardGame.ThreeCardDB` | 74 |
| **Mới** | `eCardGame.CaoRuaDB`, `eCardGame.LiengDB`, `eCardGame.MauBinhDB`, `eCardGame.TienLenDB` | 111 |

Thế hệ mới ra đời cùng đợt dựng lại game bài trên .NET 10 (tháng 9/2026): 4 DB mới phục vụ 4 game
được dựng lại (`C:\Server\CardGame\src\CardGame.Server\Wallet\SqlWallet.cs:21-48`, migration
`2026-09-22_T1_chong_trung_nguyen_tu` được nhắc ở `SqlWallet.cs:77`). 5 DB cũ phục vụ engine
.NET Framework đã chết nên **không ai nâng cấp** — đó là lý do hai thế hệ cùng tồn tại.

### Thế hệ cũ — `C:\Server\Database\eCardGame.PokerDB\StoredProcedures\dbo.SP_Transaction_Exchange.sql` [ĐỌC]

| Dòng | Hành vi | Hệ quả |
|---|---|---|
| 18 | `SET XACT_ABORT ON` nhưng **không có `BEGIN TRANSACTION`** của riêng nó | Không có ranh giới giao dịch nào bao cả "đổi tiền + ghi sổ" |
| 26 | Đọc số dư trước qua hàm **ngoài giao dịch** | `OrgBalance` ghi vào sổ có thể lệch với số dư thật lúc đổi |
| 29-41 | `EXEC` sang SP ở **DB khác** (`BettingGameCore.dbo.Game_Transaction_Exchange` hoặc `EmulatorGame.dbo.CardGame_Transaction_Exchange`), rẽ nhánh theo **dấu** `@_AccountID` | Tiền **commit xong bên trong SP con**, trước khi sổ được ghi |
| 44-61 | `INSERT Transactions` **sau khi tiền đã commit, ngoài giao dịch** | Chết giữa hai việc ⇒ tiền đã đi, sổ không có dòng |
| 44-67 | 🔴 `INSERT Transactions` chạy **VÔ ĐIỀU KIỆN**, kể cả khi SP con trả `-520` (không đủ tiền) | **Sổ ghi một khoản tiền chưa hề dịch chuyển.** Tài liệu tóm tắt KHÔNG nhắc điểm này |
| 70-72 | `CATCH` chỉ đặt `-99` | Nuốt lỗi; nếu lỗi xảy ra SAU khi tiền đã commit, người gọi thấy "-99" và có thể gọi lại ⇒ **trừ hai lần** (không có khoá chống trùng) |

SP con `C:\Server\Database\BettingGameCore\StoredProcedures\dbo.Game_Transaction_Exchange.sql` [ĐỌC]:

| Dòng | Hành vi |
|---|---|
| 19-33 | Tự `BEGIN TRAN … COMMIT` trong vòng `WHILE` thử lại |
| 23-25 | Bất biến không âm chỉ là vị từ `WHERE … AND Balance + @_Amount >= 0`, không có `CHECK` |
| 29 | Thất bại đặt `-520`; **thành công không bao giờ đặt `@_ResponseStatus = 0`** — đúng nhờ người gọi tự khởi tạo 0 trước |
| 37-38 | `ROLLBACK` **không tên** khi `@@TRANCOUNT > 0` ⇒ nếu SP này được gọi bên trong một giao dịch của SP cha, nó huỷ luôn giao dịch của cha |
| 39-50 | Khoá chết (1204/1205/1222) ⇒ `WAITFOR` ngẫu nhiên rồi thử lại **trong SQL**: giữ kết nối, giấu vấn đề |

### Thế hệ mới — `C:\Server\Database\eCardGame.LiengDB\StoredProcedures\dbo.SP_Transaction_Exchange.sql` [ĐỌC]

| Dòng | Hành vi | Đánh giá |
|---|---|---|
| 37-99 | **Một** giao dịch bao: đọc số dư trước → kiểm chống trùng → `UPDATE` số dư (chép thẳng vào, không gọi SP con) → ghi sổ → đóng dấu | ✅ Đúng hướng: tiền, sổ, dấu không thể lệch nhau |
| 19-20, 45 | `@_MaBanTin = NULL` ⇒ **bỏ qua chống trùng** ("giữ tương thích ngược") | ❌ Chính là "chế độ tắt" mà hệ mới cấm |
| 45-52 | Chống trùng kiểu `IF EXISTS … ` rồi tới dòng 95-97 mới `INSERT` | ⚠️ Hai lệnh cùng mã chạy song song đều qua `EXISTS`; khoá chính `GhiSoDaXuLy` chặn được kẻ về sau (cả giao dịch bị huỷ vì `XACT_ABORT`) nhưng nó nhận `-99` thay vì "đã ghi rồi". An toàn nhờ khoá chính, không nhờ thiết kế |
| 56-71 | Cập nhật `BettingGameCore.dbo.UserBalance` **hoặc** `EmulatorGame.dbo.BotCardGames` từ trong giao dịch mở ở `eCardGame.LiengDB` | 🔴 **Giao dịch nguyên tử xuyên database** — SQL Server cùng instance làm được, **PostgreSQL không làm được**. Đây là bằng chứng trực tiếp cho quyết định "một database, tách bằng schema" |
| 73-84 | Không đủ tiền ⇒ ghi `ErrorTransactions`, **không** đóng dấu, commit | ✅ Giao lại là đúng |
| 101-109 | Khoá chết ⇒ trả `-99`, để .NET giao lại | ✅ Bỏ vòng thử lại trong SQL |

### Hàm đọc số dư mà CẢ HAI thế hệ cùng dùng [ĐỌC]

`C:\Server\Database\BettingGameCore\Functions\dbo.fn_get_current_balance.sql`:
- dòng 7: `RETURNS float` — số dư tiền bị đổi sang số thực.
- dòng 10: `FROM BettingGameCore.dbo.[UserBalance] with (nolock)` — **đọc bẩn**.

Hàm này **không chỉ để ghi sổ**: .NET 10 dùng nó để đọc lại số dư ở đường lỗi và làm cổng
"đủ tiền mới được chia bài" (`C:\Server\CardGame\src\CardGame.Server\Wallet\SqlWallet.cs:99-111`).
Tức là một số đọc bẩn đi thẳng vào quyết định tiền.

Bảng `C:\Server\Database\BettingGameCore\Tables\dbo.UserBalance.sql` [ĐỌC]: không có `CHECK` nào;
`SafeBalance` cho phép `NULL` và **mặc định `-1`** (giá trị canh gác âm nằm ngay trong cột tiền).

### Đếm trên toàn bộ 69 DB [ĐẾM]

| Phép đếm | Kết quả |
|---|---|
| Tệp `.sql` gọi `fn_get_current_balance` | **64** |
| Tệp `.sql` đọc `UserBalance` kèm `NOLOCK` | **14** |
| Ràng buộc `CHECK` trên bất kỳ cột số dư nào | **0** (chỉ có `CK_led_BalanceSnapshot_Kind` — không liên quan) |

---

## 2. Mẫu đã làm ĐÚNG — `C:\Server\CardGame\src\CardGame.Server\` (.NET 10) [ĐỌC]

| Điều làm đúng | Nơi | Vì sao đúng |
|---|---|---|
| Khoá chống trùng **ổn định qua các lần giao lại** và **duy nhất cho từng khoản** (`game:bàn:ván:ghế:tài khoản`, có chỉ số nồi) | `SoCai/SoCaiVan.cs:67-85` | Sinh lại ra đúng chuỗi cũ ⇒ không trừ hai lần; hai khoản khác nhau không bao giờ trùng mã ⇒ không khoản nào bị nuốt |
| "Đã ghi rồi" được tính **như đã thu** khi cộng dồn | `SoCaiVan.cs:155-172` | Thiếu điều này thì lần giao lại sau khi chết giữa chừng làm người thắng không bao giờ được trả — mất tiền vĩnh viễn |
| Trừ hết người thua trước, cộng người thắng đúng số thật sự thu | `SoCaiVan.cs:129-141, 222-229` | Trường hợp xấu nhất chỉ là người thắng nhận ít hơn, không bao giờ in tiền |
| Đường lỗi **đọc lại số dư thật**, không tin số trong RAM | `SoCaiVan.cs:178-206` | Số dư ghế chỉ được làm mới ở nhánh thành công ⇒ "thua không trừ được, thắng được cộng" = máy in tiền tự duy trì |
| Chia phần dư phép chia vào nồi cuối | `SoCaiVan.cs:235-256` | Không đồng nào bốc hơi theo từng ván |
| Hộp thư đi: **chỉ báo nhận sau khi SQL commit** | `SoCai/ThoGhiSo.cs:7-16, 68-77` | Ba kịch bản chết đều an toàn |
| Phục hồi: đọc phần **chờ-báo-nhận** trước bản tin mới; tên người nhận ổn định | `SoCai/HopThuRedis.cs:30-37, 101-116` | Thiếu thì bản tin dở dang nằm lại vĩnh viễn mà hàng đợi trông vẫn "sạch" |
| Phanh trần lỗ bot **hỏng thì ĐÓNG** | `Bots/BotLossGuard.cs:83-89` | Không đo được thì không thả thêm bot |
| Phanh đo **vế bot**, không đo vế người thật | `Bots/BotLossGuard.cs:38-56` | Vế người thật bị phế tự nới trần, sai số không chặn trên |
| Khai **tường minh** game nào có ví bàn, **ném** với game chưa khai | `Wallet/SqlWallet.cs:113-136` | Mặc định im lặng là trừ thẳng ví thật giữa ván |
| Xáo bài bằng RNG mật mã | `_ke-thua/CardGame-rules/Cards/Card.cs:63-69` | `Random` có hạt giống đoán được |

### Giới hạn CẤU TRÚC mà chính họ không vá được (vì nằm ở móng)

| Giới hạn | Bằng chứng | Hệ mới giải bằng |
|---|---|---|
| Quyết toán một ván = **N giao dịch DB rời** (mỗi khoản một lần gọi SP, lại rải trên nhiều DB) ⇒ có trạng thái "TIỀN ĐANG TREO" | `SoCaiVan.cs:242-246, 276-288` | Một DB ⇒ cả ván là **một** giao dịch nhiều bút toán |
| Hộp thư đi nằm trên **Redis**, không cùng giao dịch với gì cả; lỗi gửi bị **nuốt** ("VÁN NÀY CHƯA VÀO SỔ") | `HopThuRedis.cs:82-99` | Outbox là bảng trong cùng DB, cùng giao dịch |
| Phanh trần lỗ đếm bằng cache 30 giây **trong từng tiến trình** | `BotLossGuard.cs:68-71, 112-138` | Trần = ràng buộc số dư của tài khoản quỹ bot (một dòng, một điểm tuần tự hoá) |
| Phế **không có tài khoản nhận** ⇒ sổ không bao giờ cân | `BotLossGuard.cs:41-43` | Sổ kép, tổng mỗi giao dịch = 0 |
| Mốc ngày lấy theo `GETDATE()` (giờ máy chủ) | `BotLossGuard.cs:123-128` | Múi giờ nghiệp vụ khai báo tường minh |
| `catch` nuốt lỗi trong vòng quyết toán (cố ý, để tiền tiếp tục đi) | `SoCaiVan.cs:209-212, 284-288` | Không còn vòng nhiều bước để mà nuốt |

---

## 3. Vì sao hỏng — giao dịch lồng, `NOLOCK`, `catch` nuốt lỗi

### 3.1 Giao dịch lồng quanh SP tiền

[ĐẾM] **78** tệp SP gọi `Game_Transaction_Exchange` hoặc `SP_Transaction_Exchange`; **65** trong số đó tự có
`BEGIN TRAN` (đếm theo tệp, chưa đọc từng ca xem lời gọi có nằm trong giao dịch không); **21** trong 65 tệp đó có
`CURSOR`. Tài liệu tóm tắt ghi "62 tệp, 21 tệp kèm CURSOR" — con số 21 khớp; 62/65 lệch do cách đếm.

[ĐỌC] Một ca đại diện, đọc trọn: `C:\Server\Database\eBankGame.BaccaratDB\StoredProcedures\dbo.SP_FinishSession.sql`

| Dòng | Hành vi |
|---|---|
| 20 | `SET NOCOUNT, XACT_ABORT ON` |
| 81, 132-286 | `CURSOR` duyệt mọi người cược của phiên — **bên trong** giao dịch |
| 91 | `BEGIN TRANSACTION` của SP cha (bao: đánh dấu phiên xong + toàn bộ trả thưởng + xoá cược) |
| 153, 222 | `EXEC BettingGameCore.dbo.Game_Transaction_Exchange` cho từng người — SP con **tự `BEGIN TRAN`** và trong `CATCH` gọi **`ROLLBACK` không tên** (`dbo.Game_Transaction_Exchange.sql:37-38`) |
| 288-291 | Xoá `User.Bet` của phiên rồi `COMMIT` |
| 294-302 | `CATCH`: `ROLLBACK` nếu còn giao dịch, ghi log, trả `-99` |

**Chuỗi hỏng suy ra từ cấu trúc mã** (phân tích tĩnh — chưa đối chiếu nhật ký vận hành): một khoá chết (1205) khi trả
thưởng cho người thứ *k* ⇒ `ROLLBACK` không tên trong SP con huỷ **giao dịch của SP cha** (phiên chưa đánh dấu xong,
*k−1* khoản trả trước đó bị huỷ) ⇒ SP con thử lại, lần này `BEGIN TRAN … COMMIT` thành giao dịch **cấp cao nhất** ⇒
khoản thứ *k* **commit một mình** ⇒ quay về SP cha với `@@TRANCOUNT` lệch (lỗi 266) ⇒ `CATCH` của cha trả `-99`.
Phiên được chạy lại thì trả **lại từ đầu** — người thứ *k* nhận **hai lần**, vì SP con không có khoá chống trùng.

### 3.2 Đọc số dư bẩn

Xem mục 1: hàm `fn_get_current_balance` (`NOLOCK`, `RETURNS float`) — 64 tệp gọi; 14 tệp đọc `UserBalance` kèm `NOLOCK`
trực tiếp; .NET 10 dùng chính hàm đó làm cổng "đủ tiền mới được chia bài".

### 3.3 Nuốt lỗi

- SQL: `CATCH` chỉ đặt `-99` ở cả hai thế hệ `SP_Transaction_Exchange` (mục 1) và ở `SP_FinishSession` (bảng trên).
- .NET 10 (cố ý, để tiền tiếp tục đi giữa các bước rời): `SoCaiVan.cs:209-212, 284-288`; hộp thư đi Redis nuốt lỗi gửi
  (`HopThuRedis.cs:92-98`).

> Quét diện rộng toàn bộ `C:\Server` (SP + C# gọi SP tiền): xem mục 6.

---

## 4. Luật game — `C:\SourceCode\_ke-thua\` dùng lại được bao nhiêu

### Số dòng thật [ĐẾM]

| | Tổng dòng | Không trống, không comment |
|---|---|---|
| `CardGame-rules/` | 4.435 | 2.171 (đây là con số README ghi) |
| `CardGame-tests/` | 8.749 | — |

### Phân loại

| Phần | Dòng (tổng) | Dùng lại? |
|---|---|---|
| `Cards/` + `*/Rules/` + `*/State/` (luật thuần) | 2.953 | ✅ **Logic** dùng lại được — sau khi đối chiếu với client Sunwin (xem dưới) |
| `BaCay/` toàn bộ | 1.274 | ❌ Client Sunwin **không có bundle Ba Cây** (`Client/assets/` chỉ có `binh, blackjack, lieng, phom, poker, sam, tlmn, xito` + các `cc30-*`) |
| `BaCay/{BaCayModule,BaCayTable}.cs` + `Phases/` + `Commands/` | 883 | ❌ Dính khung cũ (`CardGame.Server.Net`, `Envelope`, `SoCai`, `Table`) |
| Não bot (`*BotBrain.cs`, `TienLenBrainOptions.cs`) | 599 | ⚠️ Logic tham khảo; phải đo lại trên sàn đấu với luật Sunwin |
| Test: 17/42 tệp không dính khung cũ (test luật thuần) | — | ✅ Giữ làm lưới an toàn khi dịch tên |
| Test: 25/42 tệp dính khung cũ (`Simms`, `Net`, `Wallet`, `SoCai`, `Table`…) | — | ❌ Không biên dịch được với kiến trúc mới; **giữ làm danh sách KỊCH BẢN** cần kiểm (giao lại, chết giữa chừng, chống trùng) |

### 🔴 Ba điều kiện trước khi dùng lại bất kỳ luật nào

1. **Luật đã được hiệu chỉnh khớp client Go88, không phải Sunwin.** Ví dụ:
   `Cards/Card.cs:8-9` — mã hoá lá `(rank-1)*4 + suit` "đã đối chiếu khớp với client Go88";
   `TienLen/Rules/TienLenLuat.cs` — chỉ 7 loại bộ vì client **Go88** dừng ở `FOUR_PAIRS_STRAGHT = 7`;
   `MauBinh/Rules/MauBinhChi.cs` — chép thuật toán chấm `MauBinhCheckCard.getMark` của client **Go88**;
   `Lieng/Rules/LiengHand.cs` — mã `rh` là mã dây Go88 (`cmd 702`).
   ⇒ Mỗi game phải đối chiếu lại với bundle Sunwin tương ứng (mã hoá lá, loại bộ, thuật toán chấm,
   mã lệnh) **trước** khi dùng. Lệch một chỗ là nhãn và kết quả trên màn hình tự mâu thuẫn, không lỗi nào bắn ra.
2. **Tên định danh tiếng Việt** (`TienLenLuat`, `NuocDi`, `ChatDuoc`, `MauBinhTuXep`…) trái chuẩn mới ⇒
   phải dịch tên khi mang sang, từng game một, **với bộ test luật làm lưới** (test cũng phải dịch tên song song).
3. **Không bê khung**: bàn, pha, lệnh, ví, hộp thư của hệ cũ viết lại theo kiến trúc mới.

---

## 5. Chỗ tài liệu tóm tắt nói thiếu / nói sai

| Tài liệu nói | Mã nguồn nói | Mức độ |
|---|---|---|
| "Toàn bộ giao thức Simms của hệ cũ đã chết" (chỉ thị trong yêu cầu giao việc) | Client Sunwin **vẫn dùng phong bì Simms**: `[LogIn_Type, "Simms", "", "", {info, signature, pid, subi}]` (`Client/assets/lobby/_restored_scripts/r003/GameNetworkHandler.ts:102`); bảng loại bản tin `Client/assets/base/_restored_scripts/r000/Define.ts:1138-1154`. **Mã nguồn tầng Simms cũ** thì đúng là không mang sang được (gắn số lệnh Go88), nhưng **hình dạng phong bì còn sống** | 🔴 Quyết định kiến trúc |
| Real-time dùng SignalR, giao thức JSON; "client chưa có codec MessagePack dùng được" | Client nói **WebSocket thô** (không có bắt tay SignalR) và **mặc định MessagePack** (`@msgpack/msgpack` đóng gói ở `Client/assets/_restored_scripts/_chunks_common/`); JSON chỉ bật khi URL trang có `?useWSJson=true`/`?useCardGameWSJson=true` và **luôn tắt trên app native** (`Client/assets/base/_restored_scripts/r000/GameConfigManager.ts:326-338`; `GameNetworkHandler.ts:42-45, 107-119`) | 🔴 Quyết định kiến trúc |
| Thế hệ SP cũ: "tiền commit xong rồi mới INSERT sổ, ngoài giao dịch" | Đúng — **và còn tệ hơn**: dòng sổ được ghi **cả khi trừ tiền thất bại** (`eCardGame.PokerDB/.../dbo.SP_Transaction_Exchange.sql:44-67`) | Bổ sung |
| Không nhắc | Hàm đọc số dư `NOLOCK` + `RETURNS float`, dùng làm cổng quyết định ở .NET 10 | Bổ sung |
| "2.171 dòng luật" | 2.171 là số dòng không trống/không comment; tổng là 4.435; và 1.274 dòng trong đó là Ba Cây — game client Sunwin không có | Bổ sung |
| "5.782 dòng kiểm" | Tổng 8.749 dòng; 25/42 tệp dính khung cũ, không chạy được ở kiến trúc mới | Bổ sung |

---

## 6. Quét diện rộng toàn bộ `C:\Server` (agent rà quét, 2026-10-05)

Phạm vi: 1.917 tệp SP + 947 tệp bảng + 63 tệp DAO C# gọi SP tiền. Nhãn của agent: **[R]** đã đọc · **[G]** đếm bằng `grep`
(có nhiễu) · **[I]** suy luận cần kiểm trên DB thật. Hai ca nặng nhất người lập kế hoạch đã **mở tệp kiểm lại** — ghi [ĐỌC].

### 6.1 Giao dịch lồng [G trừ khi ghi khác]
- 399 SP có `BEGIN TRAN`; 109 SP gọi SP khác cũng có `BEGIN TRAN`/`ROLLBACK` (124 cặp gọi); **62 SP gọi
  `Game_Transaction_Exchange` trong giao dịch đang mở**; 32 SP chạy `CURSOR` gọi SP đổi tiền trong một giao dịch.
- 29 SP dùng `SAVE TRAN` nhưng **không SP nào** `ROLLBACK` về điểm lưu — mọi đường lỗi đều `ROLLBACK` không tên.
- [R] Ba tầng lồng: `eBankGame.EventDB/…/dbo.SP_XFinal_Award.sql:39,50` → `SP_Admin_Transfer_To_User_Cskh` (TRAN 99) →
  `SP_User_Transfer_Receive` (TRAN 103).
- [R] `BettingGameCore/…/dbo.SP_Agency_Transfer_To_User.sql`: `RETURN` khi giao dịch còn mở (180-184); `CATCH` không `ROLLBACK` (234-237).
- [R] `BettingGameCore/…/dbo.SP_UserBalance_Trans.sql:20`: `ROLLBACK TRAN` mà chưa từng mở giao dịch.
- [R] Hỏng điển hình (phân tích cấu trúc): khoá chết trong SP con khi trả thưởng ⇒ `ROLLBACK` không tên xoá giao dịch cha ⇒ SP con
  thử lại và **commit một mình** ⇒ lỗi 266 ở cha. Slot `eBankGame.SlotGenieDB/…/dbo.SP_Spins_CreateTransaction.sql`: nếu rơi đúng
  lúc cộng thưởng (618) thì phần trừ cược (274) bị huỷ mà **tiền thưởng vẫn còn** — quay miễn phí mà vẫn ăn.

### 6.2 Đọc bẩn dẫn tới quyết định
- [R] `fn_get_current_balance` (`NOLOCK`, `float`) — 61 SP dùng [G]; 21 SP dùng nó cho phép `IF số tiền > số dư` [G].
  Không làm số dư âm được (câu `UPDATE` vẫn kiểm `Balance + @_Amount >= 0`), nhưng nhận/từ chối sai và **ghi số bẩn vào sổ**.
- [R] Chú thích ở `eCardGame.CaoRuaDB/…/dbo.SP_Transaction_Exchange.sql:39-42` (và bản Liêng dòng 39) nói "đọc trong giao dịch nên
  không lệch" — **sai** vì hàm bên dưới đọc `NOLOCK`; nhánh "đã ghi rồi" trả về đúng số bẩn đó.
- [ĐỌC] **Job hoàn tiền đua với quyết toán muộn** — `eBankGame.SicboDB/StoredProcedures/dbo.SP_Job_Refund.sql`: chọn phiên
  `IsFinish = 0` bằng `NOLOCK` (25-28), rồi `UPDATE Sessions SET IsFinish = 1` **không có `AND IsFinish = 0`, không kiểm
  `@@ROWCOUNT`** (37), rồi hoàn từng cược đọc bằng `NOLOCK` (41-51, 93-103). Nếu quyết toán của engine chạy muộn đúng lúc đó,
  job chờ khoá dòng xong vẫn đặt lại và hoàn tiền ⇒ **người chơi vừa được trả thưởng vừa được hoàn cược**. Cả 6 biến thể
  `SP_Job_Refund` thiếu điều kiện này [G].
- [R] `BettingGameCore/…/dbo.SP_Bot_Balance_Cash_Auto.sql:24-34, 47-58`: chọn chuyển tiền bot↔bot theo số dư đọc `NOLOCK`.

### 6.3 C# nuốt lỗi trên đường tiền
- [G] 63 tệp DAO có 686 khối `catch`; **không khối nào ném lại**; 362 trả mã lỗi/giá trị mặc định, 324 không trả cũng không ném.
- [ĐỌC] 🔴 **Callback nạp trả "Success" khi cộng tiền thất bại** — `WebGame.PortNew/WebGame.Thecao/Controllers/MopayBankController.cs`
  ~264-306: nhánh `Response != 1` chỉ ghi log `MOMODB ERROR` rồi vẫn `return JsonMomoResult(0, "Success")`; DAO
  (`WebGame.CSKH/Database/DAO/USDTDAO.cs` ~700-720) nuốt exception rồi đặt `Response = -99`. Cổng thanh toán tin là đã giao,
  **ngừng gửi lại** ⇒ người chơi đã chuyển tiền mà không được cộng. Agent báo `MomoController.cs` (309-311, 414-415, 507-508) cùng
  hình dạng; `CttController.cs:410-417` làm **đúng** (trả 500 để cổng gửi lại).
- [R] 🔴 **Hộp thư đi ghi sổ game bài mất tác dụng thử lại**: `SoCaiVan.GhiAsync` nuốt lỗi từng khoản (`SoCaiVan.cs:209-212,
  276-288`) rồi **trả về bình thường** ⇒ `ThoGhiSo.cs:72-76` **báo đã nhận** ⇒ bản tin không bao giờ được giao lại, dù khoá chống
  trùng sinh ra chính là để việc giao lại an toàn. Tiền "đang treo" chỉ còn dấu vết là một dòng log.
- [R] `NewGate.Minigames/LuckyDice.Server/…/LuckyDiceDAOImpl.cs:116-119`: quyết toán trả `void`, lỗi bị nuốt ⇒ engine tin là đã quyết toán.
- [R] Hũ Xóc Đĩa: trả hũ lỗi ⇒ bỏ qua người thắng **mà quỹ vẫn bị đặt lại về mức gốc** (`XocDiaHandler.cs:650-664`, `XocDiaDaoImpl.cs:456-460`).
- [R] Quỹ hũ LuckyDice: đọc lỗi trả `0` ⇒ cache `0` ⇒ **ghi đè quỹ thành 0** (`LuckyDiceDAOImpl.cs:518-521`, `LuckyDiceRedisHandler.cs:97-98, 682-683`).
- [R] `SP_LogError.sql:15-20` im lặng bỏ qua ghi log khi giao dịch đã "chết" (`XACT_STATE() = -1`).

### 6.4 Ràng buộc và khoá chính [R]
- Không bảng ví nào có `CHECK` số dư (`UserBalance`, `AgencyWallet` — cho phép `NULL`, `AdminWallet`, `EmulatorGame.BotCardGames` — `Balance` cho phép `NULL`).
- **Bảng tiền không có khoá chính**: `EmulatorGame.BotFundSets`, `BotFundCardGames`; `BettingGameCore.Funds`, `GameSlotJackpots`;
  `GameBank` ở 7 DB game; `RoomFunds` ở 7 DB slot. Chú thích `SP_BotFundSet_Update.sql:26-32` ghi lại một dòng trùng **đã gây cộng tiền hai lần**.
- Ràng buộc tiền duy nhất trong cả 947 bảng: `LiengDB.ChipTrenBan.SoChip >= 0`, `RoomFunds.JackpotFund >= InitJackpot`, số lượt quay `>= 0`.

### 6.5 Chống trùng [R]
- Không có khoá chống trùng: `Game_Transaction_Exchange`, SP thế hệ cũ, `SedieDB.SP_Jackpot_Payout`, mọi `SP_Job_Refund`,
  `SP_User_Transfer_Receive`, `SP_UserBankRequest_Insert` (kiểm trùng bị **comment** ở 49-53, `RequestCode` không có chỉ mục duy nhất).
- [I] `SqlWallet.DbOf` trỏ Ba Cây/Poker/TLMN/Mậu Binh cũ vào DB có SP **không nhận** `@_MaBanTin`, còn Xóc Đĩa vào `SedieDB` không có
  SP này trong bản dump — nếu bản dump khớp production thì mọi lời gọi đó lỗi 8144/2812.
- Làm **đúng**: `SP_Gateway_Deposit_Callback.sql:77-84` — `UPDATE … WHERE Status = 0` có điều kiện trong giao dịch, an toàn khi chạy song song.

### 6.6 Giao dịch xuyên database [R]
`SP_User_Transfer_To_Bot.sql:200-324` (ví người ↔ `EmulatorGame.BotFundSets` trong một giao dịch), `SP_Bot_Transfer_To_Bot.sql:112-265`,
SP tiền game bài thế hệ mới (mục 1), `SP_Chip_MuaVao`/`SP_Chip_RutVe`, phần thưởng sự kiện `EventDB.SP_XFinal_Award.sql:39-86`, và cả
62 SP `eBankGame` gọi `Game_Transaction_Exchange` [G]. Chỉ nguyên tử khi mọi DB nằm trên **cùng một instance** SQL Server.

### 6.7 Bài học rút thêm (đã đưa vào `CLAUDE.md` mục 3.2, quy tắc 18–21)
1. Chuyển trạng thái bằng **cập nhật có điều kiện + kiểm số dòng**, trong cùng giao dịch với tiền (job hoàn tiền đua quyết toán).
2. Chỉ báo "thành công" ra ngoài **sau khi COMMIT**; bộ xử lý không được nuốt lỗi một phần rồi để bên chuyển báo nhận.
3. Đọc lỗi **không bao giờ** trả giá trị mặc định trên đường tiền (quỹ hũ bị ghi đè thành 0).
4. Mọi bảng có khoá chính (dòng trùng trong bảng quỹ đã gây cộng tiền hai lần).
