# Thiết kế và kế hoạch — khung bàn chung đời B, Sâm 2002, Tiến Lên 2001 · 3001

Ngày: 2026-12-14 · Trạng thái: **ĐÃ DUYỆT** (lead cổng 14/12: B1 `acc847c6` và plan B2–B5; quyết định ở mục 8). Làn "Bàn game bài" (`H:\portal-cardtable`, nhánh
`portal/card-table`). Dây: `HOP-DONG-BAN-CHOI.md` (mỗi khung, mỗi ô, `file:dòng` Go88 và Hitclub). Luật các bản:
`../SO-LUAT-NHOM-A.md` §10 (Đếm Lá), §11 (Miền Nam), §12 (Sâm 2002).

Theo định hướng chủ chốt 14/12 (nguyên văn ở phần chung của các làn cổng, mục 9: "không phải bắt buộc gì cũng theo client … theo những
gì mình đã có thì nên theo, có thể cho phép sửa client, còn nào client cùi thì mình có thể nâng cấp"):
- client khác backend ⇒ theo thiết kế backend ĐÃ CÓ, vá client cho khớp;
- client kém ⇒ đề xuất vá qua làn Client, ghi ở mục "người chơi thấy gì khác" của gói gửi soát;
- vẫn hỏi chủ: mức cược bàn.

Và (chủ chốt 14/12, cùng mục): "Luật thì theo ảnh client go88, hitclub, còn nếu trong ảnh luật nó không có thì theo ý của bạn, còn nó có
bắt buộc theo nó không tự sửa". Luật thuần của ba bản là của làn "So luật nhóm A", đã đối chiếu ảnh luật (`../SO-LUAT-NHOM-A.md` §10.1,
§11.1, §12): làn này không đổi luật. Mỗi điểm mà dây của làn này dựa vào ghi nguồn: đoạn chữ của ảnh, hoặc "ảnh không ghi ⇒ lead chốt".

Mục lục: 1 Đường hiện có · 2 Một socket card và slot theo màu (D1) · 3 Phần riêng đời B ở đâu (D2) · 4 Mã chuẩn và migration ·
5 Vào lại giữa ván, không lộ lá · 6 Các bước B1–B5 · 7 Chốt kiểm · 8 Quyết định, câu hỏi, vá client · 9 Nợ ghi rõ

## 1. Đường hiện có (không đổi)

Socket → `ISocketDialect` (chọn một lần, `SocketDialects.AddSocketDialect`) → lệnh zone (`ZoneCommands`) → sảnh bàn (`LobbyTables`,
`TableTileCommand`, `TablePoolsCommand`) → `ITableRooms` / `ITableDoor` (seam 3) → `TableHost` / `TableActor` → `ITableGame` (seam 2).
Lệnh trong phòng đi theo ràng buộc của socket (socket → ràng buộc → bàn → game → cmd, `RoomCommandTable`,
`backend/src/Platform.GameHost/Realtime/SocketSession.Rooms.cs:165-175`). Đây là định tuyến (zone, phòng → game, cmd) của `CLAUDE.md` §8:
704 của Sâm và 704 của Liêng không bao giờ gặp nhau vì bảng lệnh là của game của bàn. Đời B dùng lại nguyên đường này.

Hôm nay host đời B không có bàn: `SocketDialects.AddSimmsJson` truyền `rooms: null`, `houses: null`
(`backend/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs`), `SimmsJsonSocketDialect.SlotOf` trả null, và
`ZoneCommands.ForGenerationB` chỉ có 310 + slot mini + Tài Xỉu + Trên Dưới.

## 2. Một socket card và slot theo màu — quyết định D1 (lead)

**Ràng buộc.** Client đời B có MỘT socket card và không bao giờ đổi socket theo `sid` (`HOP-DONG-BAN-CHOI.md` §5). Bàn của nền tảng sống
trong slot của từng màu gamehost (xanh dương 1, lục 2, `deploy/compose.yml:474,488`). Khi deploy, màu cũ **nghỉ dần** tới 600 s để chơi
hết ván (`deploy/scripts/gamehost.sh:152-170`), và vẫn nằm trong alias `gamehost`. Cửa cổng chia `/ws/card` cho alias đó ngẫu nhiên
(`deploy/portal/Caddyfile`, khối `@genbSockets`). Trong cửa sổ đổi màu, một socket có thể rơi vào màu không giữ ghế của người chơi.

**A (lead chọn 14/12) — socket card là đường slot của chính host; sai slot thì đóng 1012 để client tự nối lại.**
- `SimmsJsonSocketDialect.SlotOf("card")` = slot của host (`TableHostOptions.Slot`). Cửa trả lời như mọi đường slot (`TableHost.AnswerFor`,
  `backend/src/Platform.GameHost/Tables/TableHost.cs:146-168`): slot riêng ⇒ `Serve` kể cả khi đang nghỉ dần, `HoldLogIn` khi còn quét.
  Không đọc DB thêm.
- Sau lần đọc vị thế duy nhất của LogIn (`SocketSession.Rooms.cs`, `StandingAsync`): người chơi có ghế ở slot KHÁC ⇒ đóng 1012
  (`Closing.SeatElsewhere`, lời "seat elsewhere"). Client nối lại ngay, rồi chờ thêm 2 s mỗi lần, trần 15 s (`T642/WSHandlerBase.ts:345-370`), và Caddy chọn lại.
- Yêu cầu ghế mới (300 bấm dòng, 307, 308, khung 3 số bể) trên host không nhận ghế mới (đang nghỉ dần) ⇒ đóng 1012 thay vì trả
  `ri` của slot kia (trang đời B sẽ vào phòng trên chính socket này). Khung 8 không phục vụ (mục 3.4).
- Chỉ đụng đường đời B: Sunwin giữ nguyên `SlotOf` của nó và không có bước đóng sau đọc vị thế (cờ của phương ngữ, mặc định tắt).
- Đánh đổi: trong cửa sổ đổi màu (vài phút mỗi deploy), một người có ghế rơi nhầm màu phải nối lại trung bình hai lần; ngoài cửa sổ đó chỉ
  một màu chạy, không ai bị đóng.

**B — cổng chạy bàn một màu, deploy huỷ-hoàn ván dở.** Đơn giản nhất, nhưng cổng deploy lại sau MỖI lần deploy Sunwin ⇒ ván dở bị huỷ
thường xuyên. Không đề xuất.

**C — vá client để mở socket theo `sid`** (`/ws/card-s1`, `-s2`). Đúng mô hình P6, nhưng client đời B dùng một socket cho cả sảnh lẫn bàn:
tách ra là thay đổi lớn ở cả hai bản build. Không đề xuất.

Kiểm: test host hai slot giả (một nghỉ dần) — người có ghế ở slot kia bị đóng 1012, không đọc DB lần hai; ghế mới trên slot nghỉ dần bị
đóng; Sunwin cùng kịch bản không đổi. Đột biến: bỏ bước đóng ⇒ bài đỏ (socket nhận `ri` của slot kia).

Điều kiện lead đặt khi chọn A (14/12):
- cờ đóng-sau-đọc-vị-thế là của phương ngữ đời B; Sunwin không có cờ đó, và một bài ghim Sunwin KHÔNG đóng ở cùng kịch bản;
- test host hai slot giả, kèm đột biến;
- thêm bài: người có ghế bị đóng 1012, nối lại đúng slot ⇒ vào lại giữa ván đúng mục 5 (không lộ lá, có bài của mình);
- tài liệu vận hành cổng ghi: trong cửa sổ đổi màu (≤ 600 s) người chơi bàn đời B có thể phải nối lại vài lần;
- nợ: Caddy dính màu bằng cookie lúc bắt tay WS (mục 9).

## 3. Phần riêng đời B ở đâu — quyết định D2 (lead)

### 3.1 Một điểm chọn

`SocketDialects` là chỗ DUY NHẤT chọn theo phương ngữ (đã là tầng cổng của `PortalNeutralityTests`). Mỗi khối `AddSunwin` /
`AddSimmsJson` đăng ký cùng lúc:
- `ISocketDialect`, `ZoneCommands` (đã có);
- **`TableWireTable`** (mới, khuôn `SlotWireTable`): các game bàn mà dây phục vụ, mỗi game dưới gid client, và **kiểu dây bàn**
  (`TableWireKind.Sunwin` · `GenerationB`);
- các dây riêng game (`IPokerWire`, `ILiengWire`… của làn "Game bài 2", lead đã duyệt cho Poker) — đăng ký trong CÙNG khối, không có
  điểm chọn thứ hai (làn "Game bài 2" đồng ý 14/12).

Kiểu dây đi vào bàn qua `TableServices` (một thành phần mới, bàn nhận lúc tạo) và vào `TableSnapshot` (thuộc tính mới, mặc định
`Sunwin`). Game đọc nó ở `Snapshot(TableSnapshot)` và `ITableRound.ViewOf(seat, TableSnapshot, …)` — **chữ ký seam không đổi**.

### 3.2 Bảng gid — `TableWireTable`

| Dây | Dòng |
|---|---|
| Sunwin | đồng nhất cho mọi game bàn của Sunwin (danh sách tường minh; một test đòi danh sách = mọi `ITableGame` có mã < 2000) |
| đời B | 1 ⇒ 2001 · 2 ⇒ 2002 · 11 ⇒ 3001 (+ các dòng của làn "Game bài 2") |

Chiều vào (`CanonicalOf`): `gid` của 300, 307, 308, 311. Chiều ra (`ClientOf`): `rs[].gid`, `ri.gid`, `lr.gid`.
gid không có trong bảng ⇒ game không phục vụ trên dây này (câu "game không có bàn" như hôm nay). Áp ở `TableTileCommand`,
`TablePoolsCommand`, `BookRoomCommand` và chỗ phương ngữ viết `lr`. Sunwin: đồng nhất ⇒ không byte nào đổi.

### 3.3 Khung chung theo kiểu dây

Chỉ trong `backend/src/Platform.Protocol/Tables/TableFrames.cs`, nhánh `GenerationB`; nhánh `Sunwin` giữ nguyên từng byte:

| Khung | Đời B thêm / đổi | Nguồn |
|---|---|---|
| dòng ghế (`Seat`, 202 `ps[]`, 200 `p`) | `As:{}`, `pi` (từ `TableSeat.Dealt`); `a` = `""` (client vẽ `Avatar0`) | `HOP-DONG-BAN-CHOI.md` §3.3 |
| 202 `gS` khi ván đang chạy | 4 (Sunwin 3) | §3.2 |
| `[4]` server lấy ghế kèm lời | `t[2] = 2` | §2.9 |
| 102 | thêm `dn` | §3.4 |

Ô `re` của khung vào lại thuộc từng game (`TienLenFrames`, `SamLocFrames`): đời B gửi `true`, Sunwin giữ `1`.

### 3.4 Sảnh bàn đời B — client hỏi gì, server trả gì

`ZoneCommands.ForGenerationB` thêm các lệnh sảnh bàn của Sunwin, qua `TableWireTable`:

| Lệnh | Trả | Nguồn của server |
|---|---|---|
| 300 | `rs` (bể có người, như Sunwin `TableListing.PoolsWithPlayers`) | `TablePoolsCommand` |
| 307 | `ri` hoặc `mgs` (mức cao nhất mà số dư đủ) | `TableTileCommand` |
| 311 (mới) | `b` = các mức cược của game mà số dư đủ ngồi; rỗng ⇒ client nói không đủ tiền | `ITableGame.Rules.Stakes` + `ToSit` |
| 308 | như Sunwin (mật khẩu ⇒ câu f, vá V2 bỏ mật khẩu bắt buộc) | `TableTileCommand` |
| 303 | `us:[]` | `TableFrames.NobodyToInvite` |
| khung 8 | **không phục vụ** (B2): nút gửi nó chỉ hiện khi profile đặt `useButtonJoinRoom`, cổng không đặt ⇒ client không gửi; server bỏ qua kiểu 8 như mọi kiểu lạ (`SocketSession.cs:396-398`) | — |
| cmd 100 | thêm `lr{gid,rid,pwd:""}` khi có ghế ở slot này | `SimmsJsonSocketDialect.LoggedIn` |

**Mức cược** đến hoàn toàn từ server (`rs[].b`, 311 `b[]`); client không có danh sách nào (`HOP-DONG-BAN-CHOI.md` §2). **Q1** — lead chốt
14/12 (mục 8): 15 mức của Tiến Lên Sunwin (`TienLenGame.Stakes`, 100 … 10.000.000) cho cả 2001 và 3001 (mọi mức đều chẵn — Miền
Nam bắt buộc chẵn vì tiền tính theo nửa cược, `StakeMultiplesRules.cs:17-48`), và 2002 giữ 15 mức hiện có của `SamLocGame`.

### 3.5 Seam đông cứng và tầng cổng

- Ba seam (`TableStoreContract.cs`, `TableGame.cs`, `RoomGateway.cs`): **không đụng**. `TableSnapshot`, `TableSeat`, `TableServices`,
  `TableFrames` nằm ngoài ba tệp đó. `FrozenSeamsTests` chạy ở mỗi bước.
- Tên cổng chỉ xuất hiện trong `SocketDialects` / phương ngữ (`PortalNeutralityTests`). Nghiệp vụ (luật, tiền, bàn) chỉ thấy mã chuẩn và
  `TableWireKind` — kiểu dây, không phải tên cổng.

### 3.6 Sunwin không đổi byte

- Golden test sẵn có của mọi khung bàn Sunwin, cả MessagePack lẫn JSON, giữ nguyên và phải xanh ở mỗi bước.
- Thêm bài ghim: `TableSnapshot` không ghi kiểu dây ⇒ `Sunwin`; dây Sunwin không bao giờ có `As`/`pi` ở dòng ghế của Tiến Lên và Sâm,
  `gS` vẫn 3, `re` vẫn 1. Đột biến: đổi mặc định sang `GenerationB` ⇒ golden Sunwin đỏ.
- `SamLocVersionsWireTests` (client Sunwin không bao giờ thấy 2002, cả hai codec) mở rộng cho 2001 và 3001.
- e2e `tools/vps.sh e2e-tienlen` (Sunwin bàn 1 và 2): lead cổng xin khe trên VPS.

## 4. Mã chuẩn và migration

- **2001** (Đếm Lá `HeavyBombs`) và **3001** (Miền Nam `StakeMultiples`): đã tìm trong `backend/src/Platform.Infrastructure/Persistence/Sql/`,
  migrations và `Games.*`: hai số chỉ có mặt như **số lệnh** (Bắn Cá 2001/3001, Poker AOF "3001"), không có `game_id` nào. Theo quy ước
  `../README.md` §5: 2000 + 1 cho bản chỉ có ở cổng, 3000 + 1 cho bản thứ hai của gid 1 ở cổng. **Lead chung xác nhận 14/12**, kèm hai
  điều kiện: hai dòng vào bảng `../README.md` §5 cùng commit với migration; bản Sunwin mang tên bản trong cùng đợt (`CLAUDE.md` §2 — xem B3).
- **V583** = 2001 (mốc EF `20261215100000`–`100959`), **V584** = 3001 (`20261215101000`–`101959`): lead cổng cấp lại 15/12; dải cũ
  `20261214020000`–`025959` bỏ vì xếp trước mốc mới nhất trên main (`20261214061000_BanCaAdminVersions`). Mỗi V có `.sql`, `.cs`, `.Designer.cs`, chép khuôn V572
  (`V572_samloc_pair_straights.sql`, `20261212202000_SamLocPairStraights.cs`).
- 🔴 **Thứ tự chèn**: `game.game_switch` TRƯỚC, rồi `game.card_game` — vì `game.card_game.game_id` tham chiếu `game.game_switch`
  (`backend/src/Platform.Infrastructure/Persistence/Sql/V013_card_tables.sql:143`). V572 ban đầu chèn ngược và chết `23503`, đã sửa ở
  `ec070e8b`. Phiếu làn và mục "Số" của phần chung các làn ghi ngược ("`game.card_game` TRƯỚC `game.game_switch`") ⇒ đề nghị lead sửa
  hai câu đó.
- Công tắc **ĐÓNG** ở mọi DB. Không bản ghi bot. Sửa danh sách ghi cứng: `GameSwitchTests` (đếm tổng dòng công tắc ở 2 chỗ),
  `LiveMigrationTests` (6 danh sách). Thử migration bằng `PostgresFixture.MigrateThroughAsync` (không có backfill).

## 5. Vào lại giữa ván, không lộ lá úp

Ảnh chụp đủ để vẽ lại (`HOP-DONG-BAN-CHOI.md` §4, §9): `[3,true,_,rid]` rồi 202 `gS:4, re:true`:
- bài của mình: `cs` ở dòng của mình;
- ghế khác: `rmC`, `pS`, `pi`;
- lượt: dòng `pS:3`;
- đồng hồ: `rmT` (+ `tft`);
- bàn: `ldc`;
- Sâm: `ib`, `icbs`, `gS:3` khi đang hỏi báo Sâm.

Dòng ghế khác KHÔNG BAO GIỜ có `cs` (hôm nay `TienLenFrames` / `SamLocFrames` dựng `cs` từ `Round.ViewOf(state, seat)` của chính người
nhận). Chốt: test vào lại giữa ván ở cả ba game, quét MỌI khung một socket nhận (không chỉ 202), đòi không có mã lá nào của ghế khác. Bài
phải đếm số khung đã quét > 0 và có mặt bài của chính mình (chứng minh đã nhìn thấy dữ liệu). Đột biến: thêm `cs` vào dòng ghế khác ⇒ đỏ.

## 6. Các bước

Mỗi bước là một chuỗi commit gộp được riêng, rebase lên main mới nhất trước khi gửi (chuỗi So luật A chạm `CardReplays.cs` và host Mậu
Binh, gần chỗ của B3).

### B1 — hợp đồng (xong khi lead duyệt)

`HOP-DONG-BAN-CHOI.md` + tệp này. Đã gửi bản nháp cho làn "Game bài 2" (14/12; họ đối chiếu chín điểm Poker đọc, đủ). Kiểm: `python -B
tools/doc_refs.py` OK; LF, UTF-8 không BOM.

### B2 — khung bàn chung đời B + Sâm 2002

- **Tệp:**
  - `Realtime/Dialects/SocketDialects.cs`, `SimmsJsonSocketDialect.cs` (`SlotOf`, `lr`, cờ đóng-sau-vị-thế);
  - `Realtime/ZoneCommands.cs` (`ForGenerationB`), `TableTileCommand.cs`, `LobbyTables.cs`;
  - mới `Realtime/TableWireTable.cs` + lệnh 311;
  - `SocketSession.cs` / `SocketSession.Rooms.cs` (đóng 1012 theo D1; thông báo đời B không đánh dấu đã xem lúc LogIn);
  - `Platform.Protocol/Tables/TableFrames.cs` (kiểu dây), `Tables/TableServices` (mang kiểu dây);
  - `Platform.Protocol/SamLoc/SamLocFrames.cs` (`re`, `fP.puid`/`fP.lm` cho đời B);
  - `deploy/portal/Caddyfile` không đổi (đường `/ws/card` đã có).
- **Kiểm (hiện vật):**
  - test host đời B (khuôn `SocketGatewayTests.GenerationB*`) đi thật: đăng nhập → 300 → 307 → `[3]` → 202 (dòng có `As`, `pi`) → sẵn
    sàng → bắt đầu 5 → 700 → 705 → 703 → 701, JSON;
  - vào lại giữa ván (cmd 100 có `lr{gid:2}` → `[3,…,true]` → 202 `gS:4`, `re:true`);
  - gid 2 vào 2002, không bao giờ vào 2;
  - Sunwin bàn 2 golden không đổi (MessagePack + JSON);
  - PG thật: quyết toán Sâm 2002 qua đường đời B, đối soát sổ cái sạch;
  - e2e client thật hai cổng (`e2e/genb-*.mjs`): Hitclub qua giao diện, Go88 qua dây (bản Go88 `41bdc9a86` thiếu vá 11).
    Đã làm (14/12): pha `cardswire` (qua dây) ở cả hai cổng; pha `cards` (qua giao diện) trên bản Go88 `b29a73f3` (có vá C2). Hitclub qua
    giao diện chờ bản build có C2: bản `a4589828` không có ô Sâm ở sảnh. Kết quả: mục e2e của B2 trong `NHAT-KY.md`.
- **Đột biến:**
  - bảng gid đời B trả mã chuẩn 2 cho gid 2 ⇒ đỏ;
  - bỏ `As` khỏi dòng ghế đời B ⇒ đỏ;
  - định tuyến theo `cmd` đơn thuần (bỏ kiểm bàn của ràng buộc) ⇒ bài "cùng 704 ở Sâm và ở game khác" đỏ;
  - bỏ bước đóng 1012 (D1) ⇒ đỏ.
- **Seam:** không. **Sunwin:** không đổi byte (3.6).

### B3 — host Tiến Lên theo bản (Sunwin không đổi byte)

- **Tệp:**
  - mới `Games.TienLen/TienLenVariants.cs`, khuôn `SamLocVariants`: `TienLenVariant(GameId, OpeningRound, OtherRounds, RakeBasisPoints)`;
    `All` = 1 `LightBombs` (bàn mở và các ván khác như hôm nay), 2001 `HeavyBombs`, 3001 `StakeMultiples` (mọi ván cùng luật);
    `Of` ném lỗi với mã lạ; bản nào có hai bộ luật thì hai bộ phải cùng `Prices` (cùng mức giữ);
  - `Platform.GameHost/Games/TienLen/TienLenGame.cs`: nhận mã chuẩn; `HoldFor`, phế, ăn trắng, `Rules` lấy từ bản;
  - `TienLenRound.cs`: `Round.Start` với luật của bản; quyết toán qua `TienLenSettlement.Settle(outcome, stake, rake, heldPerSeat)` — số
    đã giữ là `HoldFor` của chính game, tính lúc chia ⇒ giữ theo bản này mà ván chạy bản kia thì `ArgumentException` TRƯỚC khi tiền đi
    (`Games.TienLen/TienLenSettlement.cs:23-35`); tiền đổi một chỗ (`TienLenRules.AmountOf`);
  - `Platform.Admin/CardReplays.cs`: chơi lại theo bản của `game_id`;
  - `Games/CardTableHosting.cs`: một `TienLenGame` cho mỗi bản; `TienLenBotGame` CHỈ cho gid 1 (bot không ngồi bàn 2001/3001 vì director
    bỏ qua game không có `ICardBotGame`, `CardBots/CardBotDirector.cs:329-332`).
- **Kiểm:**
  - golden Sunwin bàn 1 (MessagePack + JSON) không đổi;
  - PG thật: một ván 2001 và một ván 3001 giữ 112× / 16× cược và quyết toán khớp `HeavyBombsRules` / `StakeMultiplesRules`;
  - `CardReplayTienLen` chơi lại đúng bản.
- **Đột biến:**
  - `HoldFor` của 3001 dùng `HeavyBombs` ⇒ quyết toán bị từ chối, không bút toán nào (đếm sổ cái = 0);
  - `TienLenVariants.Of` trả `LightBombs` cho mã lạ ⇒ đỏ;
  - Đếm Lá giữ 100× ⇒ đỏ.
- **Seam:** không. **Sunwin:** gid 1 vẫn `LightBombs` hai bộ luật; byte không đổi.
- **Không đụng** `ExpertBrain.PlayedOutRules` (não bot, chỉ chạy ở gid 1).
- **Tên bản** (điều kiện của lead chung, `CLAUDE.md` §2): tầng luật thuần đã tách sẵn theo bản — `Games.TienLen/LightBombs/` (Sunwin),
  `HeavyBombs/`, `StakeMultiples/`, tên có ở `docs/THUAT-NGU.md`. Tầng host giữ ở họ và nhận bản, như Sâm (`SamLocGame(gameId)` +
  `SamLocVariants`) và Mậu Binh (`MauBinhGame` + `IMauBinhRules`, bước M2). Phần ghi cứng một bản ở tầng họ hôm nay (`LightBombs` và gid 1
  trong `TienLenGame`, `TienLenRound`, `CardReplays`) là đúng thứ B3 bỏ. Không tệp nào chuyển chỗ ⇒ không bài ghim nào đổi. Commit đầu của
  B3 là tái cấu trúc giữ hành vi: golden Sunwin hai codec xanh nguyên, không sửa kỳ vọng. Khung dây riêng của 3001 (252 Miền Nam, ô vòng
  mới) ở B5 đặt trong thư mục con mang tên bản (`Platform.Protocol/TienLen/StakeMultiples/`).

### B4 — Tiến Lên Đếm Lá 2001

- **Tệp:**
  - `V583_tienlen_heavy_bombs.sql` + migration EF + Designer;
  - `Platform.Protocol/TienLen/TienLenFrames.cs` nhánh đời B (`HOP-DONG-BAN-CHOI.md` §9.2): 251 `tP.pS:3`, `tP.uid` không bao giờ `""`,
    chặt thêm `fP.puid` + `fP.lm` (âm); 202 `re:true`;
  - `TableWireTable` dòng 1 ⇒ 2001;
  - `GameSwitchTests`, `LiveMigrationTests`, `docs/cong/README.md` §5, `docs/THUAT-NGU.md`.
- **Kiểm:**
  - test host đời B đi thật một ván Đếm Lá: chặt, thối, cóng, đút 3♠, ăn trắng (11 loại);
  - mức vào bàn 112× (`TableTileCommand` câu a với số dư 111×);
  - PG thật quyết toán, đối soát;
  - e2e hai cổng.
- **Đột biến:** bỏ `fP.lm` ⇒ bài khung đỏ; mức vào bàn 100× ⇒ đỏ; gid 1 đời B vào mã chuẩn 1 ⇒ đỏ.
- **Seam:** không. **Sunwin:** không (nhánh đời B).

### B5 — Tiến Lên Miền Nam 3001

- **Tệp:**
  - `V584_tienlen_stake_multiples.sql` + EF;
  - `TienLenRound.Told` xử `PlaceTaken` (251 của người về, `dCs` lá cuối), `NeverPlayedOut` (ghế cóng bị loại), `TrickReset`
    (`fP.uid == tP.uid` khi đánh tiếp; vòng mới sau bỏ lượt theo vá V1);
  - 252 riêng của Miền Nam (`fP` = nước kết thúc ván kèm `wI`; mọi dòng `cs`, `dCs` khi `cs` rỗng, `wI`, `lT`);
  - từ chối mở vòng bằng 4 đôi thông: câu riêng `TienLenWords.FourPairStraightMayNotLead` = "4 Đôi Thông không vô vòng tự do." —
    đúng chữ của ảnh luật Miền Nam (`Help/luatCHoiTlmn.png`, `../SO-LUAT-NHOM-A.md` §11.1); client hiện `mgs` nguyên văn;
  - `rfu` không bao giờ gửi;
  - cược phải chẵn: kiểm ở `TienLenVariant` khi dựng (mọi mức của 3001 chẵn, test).
- **Luật:** "Kết thúc ván" và "Chặt nước cuối của người về" — **ảnh không ghi** (`../SO-LUAT-NHOM-A.md` §11.1) ⇒ lead chốt; chủ đã trả
  lời 12–13/12: đánh tới khi đủ hạng, "Được chặt, người về vẫn trả" (`Games.TienLen/Round.cs:613-620`), cóng bị loại ngay. Đề xuất giữ. Client Miền Nam tự đoán vòng mới theo cách khác ở hai chỗ (`HOP-DONG-BAN-CHOI.md`
  §9.3) ⇒ vá client **V1** (mục 8). Ghế cóng: quyết định **D3** (mục 8).
- **Kiểm:**
  - test luật + khung: bàn 4, A nhất, B nhì, C ba, D cóng ("D bét, C ba");
  - người về rồi bị chặt nước cuối;
  - bàn 2 đúng số đo cũ;
  - mức vào bàn 16×;
  - e2e: client không chờ một lần bỏ lượt mà server không bao giờ gửi (đo: sau mỗi `TrickReset` của server, client nhận lượt tự do trong
    một khung) — trên bản build có vá V1.
- **Đột biến:** host ném lỗi lại ở `PlaceTaken` ⇒ đỏ; 252 thiếu `cs` ở dòng đã về ⇒ bài khung đỏ; bỏ khung bỏ lượt thay ghế cóng (nếu
  D3 = b) ⇒ e2e đỏ; mức vào bàn 32× ⇒ đỏ; câu 4 đôi thông về `BadPlay` ⇒ đỏ.
- **Seam:** không. **Sunwin:** không.
- **Phụ thuộc:** e2e B5 cần bản build có vá V1 (làn Client).

## 7. Chốt kiểm riêng của làn (mỗi chốt một test + một đột biến)

| # | Chốt | Test | Đột biến làm đỏ |
|---|---|---|---|
| K1 | cùng `cmd` ở hai game không lẫn | 704 tới bàn Sâm 2002 và 704 tới bàn Liêng của cùng host: mỗi lệnh chỉ tới game của bàn | tra lệnh theo `cmd` toàn host |
| K2 | gid 2 vào 2002, không bao giờ vào 2 | 300/307/311 với gid 2 trên dây đời B | bảng gid đồng nhất |
| K3 | không lộ lá úp | mục 5, cả ba game, mọi khung | thêm `cs` vào dòng ghế khác |
| K4 | mức giữ theo bản | 2001 = 112×, 3001 = 16× trên PG; giữ một bản, ván chạy bản kia ⇒ từ chối trước khi tiền đi | `HoldFor` lệch bản |
| K5 | Miền Nam: đánh tiếp sau người về, cóng bị loại, không chờ bỏ lượt ma | B5 | mục B5 |
| K6 | Sunwin bàn 1, 2 giữ byte | golden MessagePack + JSON | mặc định kiểu dây `GenerationB` |
| K7 | sai slot đóng 1012 | D1 | bỏ bước đóng |
| K8 | `TienLenDealtFromTheWrongScene`: màn Đếm Lá gửi 300 `gid:8` (`HOP-DONG-BAN-CHOI.md` §2.1) | e2e đếm 300 lên: mọi `gid` ∈ {1, 2, 11} ở màn tương ứng | — (đo, không phải chốt mã; nếu đỏ ⇒ vá client V4) |

## 8. Quyết định, câu hỏi, vá client

**Lead quyết (14/12):**
- **D1** — socket card ↔ slot: **A**, kèm điều kiện (mục 2).
- **D2** — một điểm chọn kiểu dây trong `SocketDialects` (mục 3.1): **đồng ý**; `TableWireTable` đăng ký cùng khối với `IPokerWire` /
  `ILiengWire`; ba seam không đụng; `FrozenSeams` + `PortalNeutrality` chạy ở mỗi bước. Làn "Game bài 2" đồng ý.
- **D3** — **(a)**. Ghế cóng ở Miền Nam (client vẫn đếm ghế cóng là còn bài, chờ một lần bỏ lượt không bao giờ tới; chỉ ở bàn 4 có đúng một ghế
  cóng — `HOP-DONG-BAN-CHOI.md` §9.3):
  - (a) **đề xuất**: gộp vào vá V1 — client mở vòng mới khi server nói, không tự đếm;
  - (b) server gửi khung bỏ lượt thay ghế cóng, đếm bám theo bộ đếm của client (`TLMN:981-1002`) — không cần vá, nhưng phải mô phỏng bộ đếm
    của client trên server, và lệch với socket vừa vào lại;
  - (c) gửi lại 202 cho mọi socket lúc loại, ghế cóng `pi:0` — nhãn hạng thành "Bét" thay vì "Ba" (`TLMN:887`), trái "D bét, C ba".
- Sửa hai câu về thứ tự chèn migration (mục 4): lead đã sửa.
- **Q1** — mức cược bàn đời B. Client không có danh sách (`HOP-DONG-BAN-CHOI.md` §2.2, §2.4). **Lead chốt 14/12: (a)**, không hỏi chủ:
  - (a) 15 mức như Tiến Lên Sunwin (100 … 10.000.000) cho 2001, 3001; 2002 giữ 15 mức hiện có;
  - (b) danh sách khác do chủ đưa;
  - (c) bớt mức cao (vd. tới 1.000.000) cho cổng.

**B2b — mua chip lúc vào bàn (lead duyệt 14/12):** làn này làm; vào bàn 0 chip + câu như 699 rồi đứng dậy theo luật ghế thiếu, không
từ chối vào bàn (client đã chặn ví < `mMBI` ở 315, BS:393-416). Điều kiện:
- 699 tổng hợp đi đúng một đường với 699 của client: cùng khoá chống trùng (số lần mua của lần ngồi), cùng giao dịch, cùng câu; không
  khoá ngẫu nhiên — gói ghi khoá lấy từ đâu;
- hai khung join giống hệt từ một socket ⇒ đúng một lần mua; khung thứ hai đi đường "đã ngồi" (bài PG đếm dòng sổ cái);
- thứ tự `[3,true]` → 202 (chip 0) → 699 `{uid, m}` (số tuyệt đối, GC:291-295), cùng người nhận như Sunwin;
- giữa ván: theo đúng luật 699 hôm nay, không luật riêng cho đường join;
- chỉ đời B (cờ phương ngữ); bài dây Sunwin: khung join 6 phần tử không đọc `{m}`, byte giữ nguyên, MessagePack + JSON;
- bài PG + đột biến: `{m}` hợp lệ (bỏ chuyển 699 ⇒ đỏ); ngoài khoảng / ví thiếu ⇒ 0 chip, câu, 0 dòng sổ; `m` −1, 0, 1.5, chuỗi,
  > 2^53 − 1 ⇒ bỏ, câu "bận"; join trùng ⇒ một lần mua.

**B2b đã làm (14/12):**
- Socket: `SocketSession.BuyAtJoin`. Bàn: `TableActor.OnBuyInAtJoinAsync`. Lệnh nội bộ: `TableCommands.BuyInAtJoin` = −699, có trong
  danh sách "game không được giành", không có trong bảng lệnh. Cờ: `ISocketDialect.BuysInAtJoin`. Hợp đồng: `HOP-DONG-BAN-CHOI.md` §2.5.
- Khoá chống trùng lấy từ số lần mua của lượt ngồi (`seat.BuyIns`), qua `OnBuyInAsync` có sẵn: `tx:card-buyin:{ghế}:{số}`. Không có khoá mới.
- `m` > 2^53 − 1: cả hai bộ giải mã (JSON, MessagePack) đã từ chối khung trước khi tới bàn; cận của bàn là lớp thứ hai, bài đơn vị dựng
  thân khung trực tiếp để chạm tới nó.
- 5 đột biến, đều đỏ (chi tiết ở `NHAT-KY.md`).

**B3 đã làm (14/12):**
- Luật bản Sunwin đã ở `LightBombs/` từ làn So luật A; B3 bỏ gid ghi cứng ở host, không chuyển tệp.
- `Games.TienLen/TienLenVariants.cs`: 1 `LightBombs` (bàn mở và các ván khác), 2001 `HeavyBombs`, 3001 `StakeMultiples`; `Of` ném lỗi với mã
  lạ. `TienLenGame(gameId)` lấy luật, phế, ăn trắng, mức giữ từ bản. `TienLenRound` quyết toán qua
  `TienLenSettlement.Settle(…, heldPerSeat)`. `CardReplays` chơi lại theo bản của `game_id`.
- `CardTableHosting`: mọi host có đủ ba bản; 2001 / 3001 ĐÓNG (chưa có dòng công tắc tới V583 / V584); bot chỉ ở 1.
- Bỏ mặc định dây (góp ý của lead cổng ở B2): `SamLocGame`, `SamLocRound.Dealt` không còn tham số mặc định; `TableServices.Wire` là
  `required`. Host nào quên dây thì không biên dịch được. Bàn lấy dây qua tầng cổng: `configuration.CardTablesWire()`.
- Golden Sunwin bàn 1 (MessagePack + JSON) không sửa kỳ vọng: commit đầu (`refactor`) giữ hành vi.
- Bài mới:
  - `TienLenVariantsTests` (7);
  - `CardReplayTienLenTests`: 1 và 2001 chơi lại được nước bốn đôi thông dẫn, 3001 từ chối;
  - `TableActorOnPostgresTests`, ba bản trên PG thật: giữ 100 000 / 112 000 / 16 000 ở cược 1 000; ghế cóng giữ ba đôi thông trả
    32 000 / 40 000 / 3 500; phế 2 %;
  - `TableHostTests`: mỗi bản một lần trên host;
  - `GenerationBSeatRowsTests`: `sit` là số ghế của ván, kể cả khi ghế giữa trống (điều kiện B3 của lead cổng).
- 5 đột biến, đều đỏ (chi tiết ở `NHAT-KY.md`).

**B4 đã làm (15/12):**
- V583: 2001 vào mọi database, đóng, rồi dòng `game.card_game`. Mốc EF `20261215100000`. `GameSwitchTests` đếm 70 ở cả hai chỗ,
  `LiveMigrationTests` thêm hằng số vào 6 danh sách. `TienLenHeavyBombsMigrationTests` thử V583 trên DB đã có bàn và ván Tiến Lên 1
  ở mọi trạng thái tiền: dòng cũ và số dư y nguyên.
- Dây: `SimmsJsonTables` 1 ⇄ 2001. `TienLenGame(gameId, wire)` → `TienLenRound` → `PlayedFrame` / `PassedFrame` mang dây của host.
  Nhánh đời B ở `TienLenFrames.Played(…, choppedPlayerId, wire)` / `Passed(…, wire)`:
  - `tP.pS: 3`;
  - khi chặt có `fP.puid` + `fP.lm` (âm).
- Tiền chặt trên khung = `TienLenSettlement.TransferInUnits` (lượng chuyển lúc chặt): bản 1 bằng giá chặt (byte Sunwin không đổi);
  Đếm Lá mang cả chuỗi khi chặt nối chuyền.
- Pha kết quả: lề 0,5 s (ván thường) và 3 s (ăn trắng) so với lúc client đời B về chờ (`HOP-DONG-BAN-CHOI.md` §9.2). Không đổi đồng hồ.
- `whR`: client đời B và `InstantWinKind` cùng 1–11, cùng thứ tự; không cần bảng đổi.
- Bài:
  - `GenerationBTableFramesTests`: golden 251 hai dây, 1 ⇄ 2001;
  - `GenerationBTablesOnPostgresTests.TienLen.cs`: ba ván Đếm Lá thật trên host Hitclub + PG — chặt nối chuyền + thối; cóng + đút mù 3♠;
    ăn trắng tứ quý heo. Net đúng bảng giá, tiền không sinh không mất, `m` khớp DB.
  - Mức vào bàn: 311 dừng ở 50 000 với quà đăng ký 10 000 000 (112×); 100× sẽ cho 100 000.
- 5 đột biến, đều đỏ (chi tiết ở `NHAT-KY.md`).
- e2e hai cổng (15/12, trên bản client ứng viên Go88 `6c6370ff7` và Hitclub `7c84fc633`; số đếm, băm bảng, cạm bẫy: mục e2e của Bàn game bài
  trong `NHAT-KY.md`): E2 qua dây (`e2e/genb-tienlen-wire.mjs`) và E4 qua trang (`e2e/genb-flow.mjs`, pha `cards`) với gid 1 ĐẠT ở hai cổng.
  Công tắc 2001 vẫn ĐÓNG; mở trên mỗi cổng cùng lúc chủ phát hành bản ứng viên của cổng đó.

**B5 đã làm (15/12; bốn điểm thiết kế lead cổng duyệt 15/12):**
- V584: 3001 vào mọi database, đóng, rồi dòng `game.card_game`. Mốc EF `20261215101000`. `GameSwitchTests` đếm 71 ở cả hai chỗ,
  `LiveMigrationTests` thêm hằng số vào 6 danh sách, `CardTableSchemaTests` thêm `3001:1`. `TienLenStakeMultiplesMigrationTests` thử V584
  trên DB đã có bàn và ván Tiến Lên 1 ở mọi trạng thái tiền và một bàn 2001: dòng cũ và số dư y nguyên; 3001 giữ 16× cược.
- Dây: `SimmsJsonTables` 11 ⇄ 3001 (`StakeMultiplesWire.GameId`); Sunwin không có 11, không có 3001.
- `Games.TienLen`: `RoundOutcome.LastPlay` / `LastPlaySeat` = nước kết thúc ván và ghế đánh nó (bản đánh tới khi đủ hạng: khác nước cuối
  của người nhất; bản người đầu về là hết: trùng; ăn trắng: không có). Thêm thuộc tính, không đổi luật hay tiền.
- Host (`TienLenRound`, chỉ khi `RoundEnding.AllPlaced`):
  - `PlaceTaken`, `NeverPlayedOut` không sinh khung; mọi 251 mang `nR` (`StakeMultiplesFrames.MarkTrick`): `true` khi có `TrickReset`
    trong bước, `false` ở mọi 251 khác; một bước có `nR: true` mà không đúng một khung ⇒ ném lỗi. Trước e2e chỉ gửi `nR: true`; đổi
    sang mọi 251 theo lựa chọn (A) của lead cổng 15/12, vì vá V1 chỉ thôi đoán ở 251 có `nR` (mục 8, V1);
  - 252: `StakeMultiplesFrames.Finished` / `InstantWin` với `LossMark` mỗi ghế, lấy từ quyết toán (`HOP-DONG-BAN-CHOI.md` §9.3);
  - từ chối mở vòng bằng 4 đôi thông: `TienLenWords.FourPairStraightMayNotLead`.
- Mức cược: `TienLenGame` thử `HoldFor` với mọi mức và mọi số người lúc dựng ⇒ một mức lẻ ở 3001 làm game không dựng được.
- Bài:
  - `StakeMultiplesFramesTests`: golden 252 "D bét, C ba", bàn 2, ăn trắng có `lT`, golden `nR` true và false (đánh và bỏ lượt), các
    trường hợp ném lỗi;
  - `StakeMultiplesRoundTests`: một ván bàn 4 qua host không DB — người về rồi nước cuối bị chặt, cóng, `nR` có mặt ở mọi 251 và `true`
    đúng 6 chỗ, 252 golden;
    câu 4 đôi thông; ăn trắng `lT` 2 / 0;
  - `GenerationBTablesOnPostgresTests.MienNam.cs`: bốn người thật, gid 11 trên host Hitclub + PG, quyết toán dưới 3001, tiền không sinh
    không mất, `m` của 252 khớp DB;
  - `StakeMultiplesTests` (luật): `LastPlay` ở bốn trường hợp.
- Đột biến: xem `NHAT-KY.md`.
- e2e hai cổng (15/12, cùng hai bản ứng viên, có vá V1): E2 qua dây (gid 11), E3 bàn bốn qua dây (`e2e/genb-cards-places.mjs`, 20 ván), E4
  qua trang và E4b bàn bốn trang tự tạo (pha `cards4`: người về, ghế cóng) ĐẠT ở hai cổng. E4b thấy vá V1 chỉ thôi đoán ở 251 có `nR` ⇒
  server gửi `nR` trên mọi 251 của 3001 (lựa chọn (A) của lead cổng). (A) lên Sunwin và hai cổng 15/12; chạy lại E2 gid 11, E4 gid 11 và
  E4b ĐẠT ở hai cổng (ca trang chặn nước cuối của người về nay đi với `nR: false`). Công tắc 3001 vẫn ĐÓNG; mở cùng lúc chủ phát hành bản
  ứng viên của cổng.

**Vá client** (lead đồng ý V1–V3 14/12; V4 chỉ khi e2e thấy; làn Client làm; không hỏi chủ từng vá; ghi "người chơi thấy gì khác" trong gói gửi soát):

| Vá | Chỗ | Vì sao | Người chơi thấy gì khác |
|---|---|---|---|
| V1 | Miền Nam: mở vòng mới theo server — bỏ phần tự đoán vòng mới khi có người về (`TLMN:639-650`) và đếm bỏ lượt (`TLMN:981-1002`); server báo vòng mới bằng `nR: true` ở cấp ngoài của 251 (B5 đã gửi; `HOP-DONG-BAN-CHOI.md` §9.3). Bản vá trong hai bản ứng viên (Go88 `6c6370ff7`, Hitclub `7c84fc633`) chỉ thôi đoán ở 251 CÓ `nR`; 251 không có `nR` thì vẫn đoán như cũ ⇒ server cổng nay gửi `nR` (`true`/`false`) trên mọi 251 của 3001 (lead cổng chốt (A) 15/12; không phải vá client) | luật backend: nước cuối của người về chặt được; ghế cóng bị loại | sau người về, người kế còn trong vòng được chặn nước cuối thay vì được đánh tự do |
| V2 | popup tạo bàn: không bắt buộc mật khẩu ở 1/2/11, và ở Mậu Binh 4 + Phỏm 8 của làn "Game bài 2" (cùng nhánh TBV:60; lead 14/12) (`T631/TaoBanViewController.ts:122`) | backend chưa có bàn mật khẩu | tạo được bàn công khai |
| V3 | Sâm: hiện câu từ chối (`SLS:24` ghi đè popup lỗi bằng hàm rỗng) | client kém: nước bị từ chối im lặng | thấy lời từ chối như Tiến Lên |
| V4 | chỉ khi K8 đỏ: màn Đếm Lá đặt `GAME.TIENLEN` (`TLDLS:15`) | lỗi bản dịch ngược | không |

Giữ nguyên, không vá: Sâm `lt` hiện bất kể dấu `mX` (`HOP-DONG-BAN-CHOI.md` §9.1) — nhãn vẫn đúng sự việc (ghế đó đã đền / thối).

## 9. Nợ ghi rõ

- Bot không ngồi bàn 2001 / 3001 (`CardTableHosting` không đăng ký `TienLenBotGame` cho hai bản; não `ExpertBrain` chỉ biết `LightBombs`).
  Bot trên cổng đang tắt. Bản 2002 đã có bot từ V572, vẫn tắt theo cài đặt.
- Bàn có mật khẩu (`hpwd`, `pR` "BÀN RIÊNG") chưa có — chung với Sunwin (`TableTileCommand.PasswordNotServed`).
- Ảnh đại diện đời B — ĐÃ LÀM ở lượt 43: dòng ghế gửi tên khung atlas (`Avatars.NameFor`), trước đó `a:""` nên cả bàn một mặt `Avatar0`.
- Caddy dính màu: cửa cổng chia `/ws/card` ngẫu nhiên giữa hai màu; dính màu bằng cookie lúc bắt tay WS sẽ bỏ phần nối lại trong cửa sổ đổi
  màu (D1).
- Không đá khỏi bàn: client đời B không có đường gửi / nhận (`HOP-DONG-BAN-CHOI.md` §3.4).
- **Mua chip lúc vào bàn ở 5/6/7 — ĐÃ LÀM ở B2b (mục 8).** Còn nợ:
  - ~~dây đời B chưa phục vụ 315 (đặt phòng)~~ — ĐÃ LÀM 15/12 (làn "Game bài 2", P2 Poker): 315 và 316 đăng ký trên dây đời B
    (`HOP-DONG-BAN-CHOI.md` §2.10). ~~Game đóng vẫn đặt được chỗ qua 315 và `[3]`~~ — ĐÃ CHẶN 15/12 (gói A, cả hai dây, `TableRooms`):
    315 ⇒ `cmd 1` câu "game đang đóng", `[3]` vào bể ⇒ `[3,false]` cùng câu; người đã ngồi giữ như cũ;
  - khi 2005 / 2006 / 2007 lên main, e2e thật của họ phải đi qua `BuyInAtJoin`. Bài PG của B2b dùng Liêng Sunwin (5) dưới gid 5, ánh xạ
    chỉ-trong-test.

  Đề xuất ban đầu (làn "Game bài 2" báo 14/12; lead duyệt 14/12 ⇒ bước B2b của làn này, sau B2, trước B3; điều
  kiện ở mục 8): `[3,"Simms",rid,pwd,null,{m}]`
  (GPM:378-386) là lần mua duy nhất của client đời B lúc vào bàn — nó không gửi 699 sau 202. Đề xuất: không làm đường tiền mới. Join
  được nhận ở bàn của game có mua chip, khung có `{m}` ⇒ sau `[3,true,…]` và 202, session chuyển cho bàn một 699 `{m}` của chính ghế đó,
  qua đường lệnh phòng như client Sunwin tự gửi. Bàn xử bằng `OnBuyInAsync` có sẵn (`backend/src/Platform.GameHost/Tables/TableActor.Stack.cs`):
  một giao dịch sổ cái, cùng khoảng `[mMBI, MMBI]`, cùng câu từ chối. ⇒ `m` ngoài khoảng / ví không đủ: ghế vẫn ngồi, 0 chip, popup câu
  từ chối như 699 Sunwin; ghế thiếu chip bị đứng dậy theo luật ghế thiếu (`ShortSince`). `m` không phải số nguyên dương: bỏ, câu "bận"
  như 699. Chỉ đời B (cờ của phương ngữ), Sunwin không đổi byte. Bài: PG, vào bàn Liêng / Poker có `{m}` ⇒ một giao dịch mua, chip đúng;
  `m` dưới mức / trên mức / ví không đủ ⇒ 0 chip, câu đúng; Sunwin 5 phần tử không mua gì.
- Khung 3 với số bể tự chế (B2): số bể mang mã chuẩn, không mang gid client — trang thật chỉ có số bể từ `ri` / `rs` của server, nhưng một
  khung tự viết có thể xin bể của game KHÔNG thuộc dây đời B (vd. mã 2, Sâm Sunwin). Chưa có chặn riêng theo `TableWireTable`; chặn hôm
  nay là công tắc game của cổng (game không phải của cổng thì đóng). Chặn theo bảng gid khi một cổng mở game có cả hai bản.
- Thông báo (bảng `notice`) trên đời B (B2): cmd 100 của đời B không mang thông báo (`TellsNotices` = false) và LogIn không đánh dấu đã
  xem; thông báo đầu tiên hiện ở lần chạm ô kế tiếp (307 / 308 trả câu `mgs` của nó, `TableTileCommand.cs:93-97`) — như Sunwin khi trang
  bỏ qua cmd 100.
