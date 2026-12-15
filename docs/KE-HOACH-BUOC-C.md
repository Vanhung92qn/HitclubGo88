# Kế hoạch bước C: chia từng họ game về dòng

Ngày: 2026-12-16 · Trạng thái: HIỆN HÀNH — **bản dàn ý, chờ lead gốc duyệt**; kế hoạch chi tiết bước C của
[`KE-HOACH-TAI-CAU-TRUC.md`](KE-HOACH-TAI-CAU-TRUC.md) §4 C.

Mục lục: 0. Cách đọc · 1. Bảng 28 họ · 2. Tệp của từng họ · 3. Phụ thuộc chéo · 4. Việc chung (C0) · 5. Quy ước tên ·
6. Họ hai dòng: chép rồi sửa · 7. Chia làn · 8. Verify mỗi họ · 9. Ước lượng, rủi ro · 10. Câu hỏi cho lead và chủ

## 0. Cách đọc

- Đo ở main `b0dffbbb` (16/12), chưa có B5. Đường dẫn viết theo bảng ánh xạ sau B5 (phiếu chung đợt 2, mục 2):
  `backend/platform/src/Platform.*`, `backend/platform/tests/Platform.*`; `backend/src/Games.*` và `backend/tests/Games.*` ở yên tới bước C.
  B5 chỉ dời, nên số dòng trong `file:dòng` không đổi.
- "Dòng dùng" đọc từ **mã**: dây nào phục vụ game đó. Mở hay đóng là trạng thái database của từng cổng, không có trong mã (mục 1.4).
- Bản dàn ý: mục 1 viết đủ; mục 2–10 là khung và các phát hiện chính, viết đủ sau khi lead duyệt.

## 1. Bảng 28 họ

### 1.1 Nguồn

| Câu hỏi | Nguồn trong mã |
|---|---|
| Dây Sunwin phục vụ gì | `SocketDialects.AddSunwin` (`Platform.GameHost/Realtime/Dialects/SocketDialects.cs:167-193`), `ZoneCommands.ForHost` (`Realtime/ZoneCommands.cs:354-368`), danh sách khối `Platform.GameHost/Program.cs:51-91` |
| Dây đời B phục vụ gì | `SocketDialects.AddSimmsJson` (`:212-265`): bàn bài `SimmsJsonTables` (`:128-137`), slot `SimmsJsonSlots` (`:103-105`), Tài Xỉu, Trên Dưới, Live đời B, MD5, Volta, C5, Bắn Cá; `ZoneCommands.ForGenerationB` (`ZoneCommands.cs:257-317`); C5 đời B `SimmsJsonC5Dialect.WireGameIds` (`Platform.GameHost/Games/Live/C5/SimmsJsonC5Dialect.cs:30-40`) |
| Game chỉ dựng ở cổng đời B | `WireDialects.GamesOf` (`Platform.Infrastructure/Hosting/WireDialect.cs:51-56`): chỉ 2100 |
| Gid ↔ mã chuẩn | `docs/cong/README.md` §5 (bảng đăng ký), hằng `GameId`/`Gid` trong `Games.*` và `Platform.*` |
| Công tắc | mọi `INSERT INTO game.game_switch` trong `Platform.Infrastructure/Persistence/Sql/V*.sql`: 60 hàng `VALUES` + 15 hàng Live (`V356`, `V450`, `V587`, dạng `SELECT`) = **75**, khớp số `GameSwitchTests` đếm |

Lệnh đã chạy (bản đủ ghi nguyên văn ở phụ lục): trích công tắc bằng regex trên `V*.sql`; `grep` hằng `GameId|Gid`; đọc các tệp trên.
Đối chiếu ngược: mọi gid trong 75 công tắc đều rơi vào đúng một họ ở bảng 1.2.

### 1.2 Bảng

Socket: **bàn** = socket game bài (khung `Tables`) · **mini** = socket minigame (`ZoneCommands`) · **Dual** = zone `ShakeDisk` của Sunwin ·
**nhà** = phòng nhà cái `ws_bc` của Sunwin · **cc30** = socket cc30/Mitek của Sunwin · **C5** = socket C5 của trang Live (cả hai dây, qua
`IC5Dialect`) · **gf** = socket Bắn Cá. Mọi công tắc do migration tạo **ĐÓNG**, trừ 100 (V012, mở).

| # | Họ | Bản Sunwin: mã chuẩn (socket) | Đời B: mã chuẩn ← gid client | Dây đời B trên main | Công tắc (migration) | Đề xuất cho C |
|---|---|---|---|---|---|---|
| 1 | Aviator | 506 Sun Phụng (Dual) | 2506 Classic ← 221 | **chưa** — luật + host mọi cổng (`Games.Aviator/AviatorVersions.cs`) | 506 V200 · 2506 V573 | hai dòng? (Q2) |
| 2 | Baccarat | 420 Kim Tài (cc30) · 324 Live (C5) · 328 Long Bảo (C5) | 324 ← `lctp_baccarat_77778` · 328 ← `lctp_baccarat_77779` | có (C5) | 420 V150 · 324 V356 · 328 V450 | hai dòng (1.3a) |
| 3 | BanCa | 400 Thiềm Thừ (gf) | 2400 Hải Thần ← sảnh `ktf_1999` | có (gf, `SimmsJsonBanCaDialect`) | 400 V340 · 2400 V590 | hai dòng |
| 4 | BauCua | 16 Lộc Thú (Dual) · 12 Classic · 323 Live (C5) | 323 ← `lctp_baucua_77784`; 2012 `FourReels` và Bầu Cua Bonus (gid 97): chỉ hợp đồng, 0 mã | có (C5) | 16 V021 · 12 V028 · 323 V356 | hai dòng |
| 5 | Blackjack | 13 (nhà) | — | — | 13 V160 | chỉ Sunwin |
| 6 | Chan | 408 (cc30) | — | — | 408 V320 | chỉ Sunwin |
| 7 | CoUp | 402 (cc30) | — | — | 402 V330 | chỉ Sunwin |
| 8 | Keno | 415 (cc30) | hợp đồng nháp `vgkn_1003`, 0 mã | — | 415 V240 | chỉ Sunwin |
| 9 | Lieng | 5 OneBettingRound (bàn) | 2005 ThreeBettingRounds ← 5 | có (bàn) | 5 V060 · 2005 V604 | hai dòng |
| 10 | LoDe | 302 Classic · 303 Siêu Tốc (REST + socket riêng) | 2303 MD5 ← 1005, 302 ← `vgld_1005`: chỉ hợp đồng, 0 mã | — | 302, 303 V130 | chỉ Sunwin |
| 11 | MauBinh | 4 FlatScoops (bàn) | 2004 ScaledScoops ← 4 | **chưa** — luật + host mọi cổng | 4 V080 · 2004 V580 | hai dòng (Q2) |
| 12 | Phom | 8 FlatEats (bàn) | 2008 RisingEats ← 8 | **chưa** — luật + host; dây là WIP ở nhánh làn cũ | 8 V070 · 2008 V579 | hai dòng (Q2) |
| 13 | Poker | 6 (bàn) · 426 AOF (cc30) | 6 ← 6 | có (bàn) | 6 V110 · 426 V310 | hai dòng; AOF chỉ Sunwin |
| 14 | Qilin | 508 (Dual) | — | — | 508 V290 | chỉ Sunwin |
| 15 | RongHo | 507 (Dual) · 320 Live (C5) | 320 ← `lctp_dragontiger_314` | có (C5) | 507 V100 · 320 V356 | hai dòng (1.3a) |
| 16 | Roulette | 427 3D (cc30) · 435 C5 | 435 ← `lctp_roulette_77886` | có (C5) | 427 V190 · 435 V450 | hai dòng (1.3a) |
| 17 | SamLoc | 2 FoursOnly (bàn) | 2002 PairStraights ← 2 | có (bàn) | 2 V051 · 2002 V572 | hai dòng |
| 18 | Sicbo | 407 (cc30) · 322 Live (C5) | 322 ← `lctp_sicbo_77783` | có (C5) | 407 V014 · 322 V356 | hai dòng (1.3a) |
| 19 | Slots | mini 199, 202, 219 · lớn 204, 205, 217, 218 · cc30: 330, 333, 411, 412, 418, 421, 429, 431, 432, 433 | 199 ← 199 · 2202 ← 202 · 2204 ← 204; gid client 205, 218, 224: lời từ chối | có (mini) | 199/202/219 V170 · 204 V220 · 205 V223 · 217 V225 · 218 V224 · cc30 V280–V420 · 2202 V571 · 2204 V608 | hai dòng |
| 20 | SunRong | 501 (Dual) | — | — | 501 V230 | chỉ Sunwin |
| 21 | TaiXiu | 100 (mini) · 305 Live (Dual) · 327 JP (C5) | 100 ← 100 · 2100 MD5 ← 101 (`PortalGames`) · 2305 Live ← 10110 · 327 ← `lctp_sicbo_77782` | có (mini, Live đời B, C5) | 100 V012 (mở) · 305, 327 V356 · 2100 V581 · 2305 V587 | hai dòng |
| 22 | TienLen | 1 LightBombs (bàn) | 2001 HeavyBombs ← 1 · 3001 StakeMultiples ← 11 | có (bàn) | 1 V013 · 2001 V583 · 3001 V584 | hai dòng |
| 23 | TrenDuoi | 206 (mini) | 206 ← 206 | có (mini) | 206 V180 | hai dòng |
| 24 | Volta | 313 Classic · 325 Balance (trang Volta riêng) | 313 ← 313 | có cho 313 (`VoltaClassicSimmsJson*`); 325 không | 313, 325 V450 | hai dòng |
| 25 | Xeng | 404 (cc30) | — | — | 404 V250 | chỉ Sunwin |
| 26 | XiDach | 422 Xì Hoàng Gia (cc30) | 7994 Ktek: WIP ở nhánh laptop A, không trên main | — | 422 V260 | chỉ Sunwin |
| 27 | XiTo | 7 CappedFourStreets (bàn) | 2007 UncappedThreeStreets ← 7 | có (bàn) | 7 V120 · 2007 V607 | hai dòng |
| 28 | XocDia | 14 Tứ Linh (Dual) · 9 Classic (nhà) · 306 Live (Dual) · 321 C5 Live · 329 C5 JP | 2306 Live ← 10109 · 321 ← `lctp_xocdia_77786` · 2009 SevenGates ← 9 | có (Live đời B, C5); 2009 **chưa** (XB không vào main) | 14 V023 · 9 V027 · 306, 321, 329 V356 · 2009 V585 · 2306 V587 | hai dòng |

Tổng theo mã: **16 họ có dây đời B trên main**, **3 họ đời B mới có luật + công tắc** (Aviator, MauBinh, Phom), **9 họ chỉ Sunwin** (Blackjack,
Chan, CoUp, Keno, LoDe, Qilin, SunRong, Xeng, XiDach).

### 1.3 Lệch so với danh sách tạm

Danh sách 13 họ "chỉ Sunwin" (`tools/sunwin_frozen.py`, `KE-HOACH-TAI-CAU-TRUC.md` §3.2) lệch với mã ở ba chỗ:

- **(a) RongHo, Sicbo, Baccarat, Roulette có bản chạy trên dây đời B**: bản Live C5 của chúng (320, 322, 324, 328, 435) được
  `SimmsJsonC5Dialect` phục vụ, cùng mã chuẩn với Sunwin. Theo mã, bốn họ này là họ hai dòng. Lệnh gác vẫn coi tệp của chúng là của Sunwin;
  về phía an toàn thì không sai, nhưng phiên bước C cần biết trước.
- **(b) Aviator có bản đời B**: 2506 Classic (luật, host, công tắc V573), chưa có dây. Dời nguyên sang `sunwin/` thì mã chỉ của đời B nằm
  trong Sunwin.
- **(c) BauCua, XiDach** được §3.2 xếp "cả hai dòng". Trên main, phần đời B của BauCua chỉ là bản C5 323; XiDach chưa có gì (7994 là WIP ở
  nhánh). Bảng 1.2 xếp XiDach chỉ Sunwin; bản 7994 sẽ chép ở làn game sau bước D.

### 1.4 Trạng thái công tắc thật: số đo lead chạy

Mã chỉ cho biết công tắc được tạo đóng. Nhật ký chép: 2100 mở ở hai cổng; 2005 và 2007 mở sau deploy 15/12; 2204 và 2009 đóng.
Những công tắc còn lại thì chưa ai đo. Cần lead chạy hai câu chỉ đọc:

- trên database Sunwin, Hitclub và Go88: `SELECT game_id, open, changed_at FROM game.game_switch ORDER BY game_id;`
- chỉ trên database Hitclub và Go88 (nhỏ): `SELECT reference_kind, count(*) FROM ledger.transaction GROUP BY 1 ORDER BY 1;`

Câu thứ hai trả lời câu này: khi host HitclubGo88 thôi đăng ký một bản chỉ của Sunwin, database cổng có còn dữ liệu của bản đó không?
Nếu còn, hai phép kiểm khai nhận của B2 sẽ báo "NOT clean".

## 2. Tệp của từng họ (khung)

Đếm sơ bộ theo tên thư mục và tên tệp, cùng quy tắc với `sunwin_frozen.py` cộng bí danh: Slots gồm `MiniPoker`, `KimCuong`, các slot cc30…;
XiDach gồm `XiHoangGia`. Phạm vi: `backend/src`, `backend/tests`, `e2e/`. Tổng ~3.400 tệp. Lớn nhất: Slots 441, TaiXiu 238, XocDia 213,
BanCa 158. Nhỏ nhất: TrenDuoi 51, Blackjack 55.

Bản đủ sẽ có:
- mỗi họ, số tệp theo vùng: luật, test luật, `Protocol`, `GameHost`, `Infrastructure`, đối soát, `Backoffice`, migration, admin, web admin,
  worker, Api, test trong `Platform.*.Tests`, e2e, tài liệu;
- "tệp lạc": tệp thuộc một họ mà quy tắc tên không bắt, tìm bằng `git grep` namespace và kiểu của họ. Ví dụ `SimmsJsonRest.*.cs`, `CardReplays.cs`;
- lệnh tái lập nguyên văn. Mỗi phiên C chạy lại lệnh đó lúc bắt đầu, vì danh sách tệp đầy đủ (~3.400 dòng) không chép vào tài liệu (Q8).

Phát hiện: **migration đã có không dời**. V001–V609 là lịch sử luồng nền (§2.5 của kế hoạch tổng). `V021_baucua.sql` và các tệp như nó ở lại
platform. Bước C chỉ thêm danh sách khai nhận bảng `game.<họ>_*` của mỗi dòng (B4).

## 3. Phụ thuộc chéo (khung)

- **Giữa các họ, tầng luật**: không có. Cả 28 project `Games.*` chỉ tham chiếu `Platform.Core`.
- **Platform tham chiếu ngược vào họ**: `Platform.Infrastructure` tham chiếu 22 project `Games.*`, `Platform.GameHost` 8, `Platform.Admin` 7,
  `Platform.LoadGen` 1. Ngoài thư mục của họ, còn **46 tệp khung** nhắc namespace của họ. Các cụm:
  - Tài Xỉu lan rộng nhất: bot Crowd, `DatabaseGate`, `RealtimeMetricsLog`, bảng vàng sảnh, `LedgerReconciler.HouseFund`/`Crowd`, `WireDialect.cs`;
  - danh sách Live: `LiveGameCatalog`, `LiveRulesCatalog`, `C5BundleCatalog`, `Platform.Core/Live/ILiveRules.cs`;
  - REST: `Platform.Api/Lobby/*`, `ClientConfig/*`, `SimmsJsonRest.{Boards,C5History,History,Ranking}.cs`;
  - sảnh: `Infrastructure/Lobby/HistoryRounds.cs`;
  - lệnh: `Worker/JackpotPopCommand.cs`;
  - admin: `Admin/AdminGameEndpoints.cs`, `Admin/CardReplays.cs`.

  Bản đủ liệt kê từng tệp kèm `file:dòng`.
- **Khung socket nhiều họ dùng chung**:

  | Khung | Bản dùng |
  |---|---|
  | cc30 (Sunwin) | 420, 408, 402, 415, 426, 427, 407, 404, 422 và 10 slot |
  | Dual (Sunwin) | 506, 16, 508, 507, 501, 305, 306, 14 |
  | nhà (Sunwin) | 13, 9 |
  | C5 (hai dây) | 320–324, 327, 328, 329, 435 |
  | bàn (hai dây, `TableWireKind`) | 7 họ bài |
  | mini (`ZoneCommands`) | TaiXiu, Slots, TrenDuoi, Live đời B, Volta chat |

  Kế hoạch tổng (§3.1) đưa Cc30 và Dual về dòng. Nhưng các bản cc30/Dual nằm cả trong những họ hai dòng (Slots, Poker, Sicbo, Baccarat,
  Roulette, TaiXiu, XocDia, BauCua, RongHo), nên **thứ tự** quan trọng (Q3).

## 4. Việc chung — đề xuất một bước C0 trước các nhóm (khung)

**Phát hiện lớn nhất.** `Platform.GameHost` là exe (Web SDK), có **1.601 kiểu `internal`** và 6 kiểu `public`. `IHostModule` (B1) có
sẵn, nhưng khối game chưa ra khỏi assembly host được: nó dùng `ZoneCommand`, `IZoneCommandHandler`, `ISocketDialect`, khung bàn…, tất cả là
`internal`. `InternalsVisibleTo` sang assembly của dòng thì trái luật "platform không biết dòng" (`KE-HOACH-TAI-CAU-TRUC.md` §2.2). Admin,
Api và Worker cũng vậy, mức nhẹ hơn.

Vì vậy, trước họ đầu tiên phải có:

| # | Việc | Ghi chú |
|---|---|---|
| C0.1 | **Host thành thư viện khung + host mỏng mỗi dòng** (GameHost, Api, Worker, Admin). Host mỏng liệt kê khối của dòng; lúc đầu dựng y hệt host hôm nay | Chồng lên D1 ⇒ Q1, cần thống nhất với phiên PD |
| C0.2 | **Bề mặt công khai của khung**: `internal` → `public` cho thư mục khung (`Realtime`, `Tables`, `CardBots`, `House`, `Dual`, `Cc30`, `Live`, `Bots`); chụp bề mặt (mở rộng FrozenSeams, §2.7) | diff chỉ đổi từ khoá; đột biến: kiểu khung về `internal` ⇒ build dòng đỏ |
| C0.3 | **Khối nộp tuyến zone**: `ZoneCommands.ForHost`/`ForGenerationB`, bảng dây trong `SocketDialects` (bàn, slot, `ITaiXiuWire`, `IC5Dialect`, `IBanCaDialect`, `IVoltaClassicWire`) chuyển thành phần khối nộp; phương ngữ chọn theo dòng | B1 để lại |
| C0.4 | **Danh sách Live theo khối**: `LiveGameCatalog`, `LiveRulesCatalog`, `C5BundleCatalog` | B1 để lại |
| C0.5 | **REST theo khối**: `Platform.Api/Lobby` (slot, Tài Xỉu, Trên Dưới), `ClientConfig`, `PublicJackpots`, `SimmsJsonRest.*` (`/gw/sa/`, xếp hạng, lịch sử đời B) | B1 để lại |
| C0.6 | **Đối soát theo dòng**: `ReconciliationCatalog` thành danh mục của dòng; "bộ bắt buộc của platform"; hằng chung trên `LedgerReconciler`; `ClosedSwitchSql` (19 bảng ván); câu nén biết loại game; `ReconciliationReport` nhắc LoDe/TaiXiu | B2 để lại; đường tiền ⇒ soát 1–2 vòng |
| C0.7 | **Admin**: `gamePages.tsx`, `AutoLose.tsx`, `gameNames.ts`, `cardGames.ts`, `api.ts`, `AdminGameEndpoints.cs`, `CardReplays.cs`; khối nhóm `CardTables` và `Slots` tách hay giữ | B3 để lại; trang web đặt ở đâu ⇒ Q6 |
| C0.8 | **Đồ nghề test**: fixture PG, `RoomHost`, `*World.cs` đang dùng chung bằng `Compile Include … Link`; dòng được link sang platform (R1 cho phép), platform không link sang dòng; project test mỗi dòng; golden thành phần host mỗi dòng | |
| C0.9 | **Danh sách và công cụ**: `Sunwin.slnx`/`HitclubGo88.slnx`, `sunwin_frozen.py` (từ danh sách tạm sang `backend/sunwin/`), `service_tags.py`, Dockerfile | Dockerfile, image: ranh giới với D ⇒ Q1 |
| C0.10 | **46 tệp khung nhắc họ** (mục 3): mỗi tệp thành đường nối ở C0, hoặc giao cho làn của họ đó | |

Mỗi việc ở bản đủ: ai làm, phải xong trước họ nào, verify kèm đột biến.

## 5. Quy ước tên (khung)

Luật R2 (`backend/platform/tests/Platform.Architecture.Tests/LineBoundaryTests.cs:14`, `:51-52`): namespace của dòng phải bắt đầu bằng
`Sunwin` hoặc `HitclubGo88`. Hệ quả: "dời nguyên" ở bước C cũng là **dời + đổi namespace** (`Games.BauCua` → `Sunwin.Games.BauCua`). Diff
không còn chỉ toàn dòng `R`; bản đủ nêu cách soát (mục 8).

Đã kiểm: không cấu hình, kịch bản hay dữ liệu nào tra bằng tên đầy đủ của kiểu. Đã quét `appsettings*.json`, `deploy/`, `tools/`, `e2e/`;
EF không có `DbSet`; `FullName` chỉ dùng cho nhãn log và lời lỗi. Tên lớp giữ nguyên (`CLAUDE.md` §7).

Ba phương án bố trí project (Q5):

| | Project mỗi họ mỗi dòng | Được | Mất |
|---|---|---|---|
| **A** | một: `Sunwin.Games.BauCua` (luật + dây + bàn + kho + đối soát + admin) | ít project | luật thuần không còn được đồ thị tham chiếu canh (`CLAUDE.md` §8) |
| **B** (đề xuất) | hai: `Sunwin.Games.BauCua` (luật thuần, chỉ tham chiếu `Platform.Core`; là `Games.BauCua` dời sang) + `Sunwin.Games.BauCua.Hosting` (phần còn lại; tham chiếu thư viện khung) | giữ luật thuần như hôm nay | ~90 project; phải đo thời gian build |
| **C** | theo tầng mỗi dòng: `Sunwin.Games` chứa phần host của mọi họ | ít project | các làn đụng nhau trong một project; trái "khối cắm" |

Thư mục: `backend/sunwin/src/Sunwin.Games.<Họ>…`, `backend/sunwin/tests/…`; bản game là thư mục con (`LocThu`, `Classic`, `Live`), theo
`CLAUDE.md` §2.

## 6. Họ hai dòng: chép rồi sửa (khung)

Mỗi họ đi ba commit:
1. dời sang `sunwin/` và đổi namespace;
2. chép sang `hitclubgo88/` và đổi namespace;
3. sửa danh sách khối của host mỗi dòng.

Bảng game trong database giữ tên. Bản đủ, cho mỗi họ:
- phần đời B còn nằm trong bản Sunwin, để bước E bỏ: nhánh `TableWireKind.GenerationB`, `SimmsJson*`, các bản 2xxx/3001, phòng thần Bắn Cá…;
- phần chỉ Sunwin mà bản HitclubGo88 không cần: các bản cc30, Dual, nhà (Q3).

Hai câu hỏi đi kèm:
- Host Sunwin có thôi đăng ký các bản đời B (2001, 2002…) ngay ở C, hay giữ tới E (Q4)?
- Host HitclubGo88 chỉ đăng ký bản của dòng, với điều kiện số đo ở 1.4 sạch.

## 7. Chia làn (khung, đề xuất sơ bộ)

C0 làm trước, một phiên. Sau đó bốn nhóm song song, mỗi nhóm một vùng tệp rời nhau:

| Nhóm | Họ (thứ tự đề xuất) | ~Tệp |
|---|---|---|
| **S** chỉ Sunwin | SunRong, Qilin, Xeng, CoUp, Chan, Keno, XiDach, Blackjack, LoDe (+ Aviator nếu Q2 xếp chỉ Sunwin) | ~750 |
| **B** bàn bài | XiTo, Lieng, SamLoc, TienLen, MauBinh, Phom, Poker (cuối vì có AOF cc30) | ~550 |
| **M** mini + Bắn Cá | TrenDuoi, Slots, BanCa, TaiXiu (cuối, dính khung sâu nhất) | ~890 |
| **L** Live/C5 + nhà cái | Volta, RongHo, Roulette, Sicbo, Baccarat, BauCua, XocDia (cuối, lớn nhất) | ~860 |

Cuối C: dời các khung chỉ Sunwin dùng (Cc30, Dual, nhà) sang `sunwin/`, khi mọi bản dùng chúng đã ở `sunwin/` (Q3).

Tệp chung nhiều nhóm cùng sửa:
- `Program.cs` của các host dòng, danh mục đối soát dòng, `gamePages.tsx`, golden, `.slnx`, `sunwin_frozen.py`;
- cách xếp: C0 biến mỗi danh sách thành "một dòng mỗi họ", nên mỗi nhóm chỉ thêm hoặc bớt dòng của mình. Lead gộp lần lượt; nhóm sau rebase
  và sinh lại golden.

Bản đủ chứng minh vùng rời nhau bằng danh sách tệp: giao của các nhóm, trừ các tệp chung đã liệt kê, phải bằng ∅.

## 8. Verify mỗi họ (khung)

- Build `Sunwin.slnx` và `HitclubGo88.slnx`.
- Test của họ xanh ở cả hai dòng, gồm các lớp `RoomHost` (bài học XB 15/12).
- **Đọc diff golden không "ghi lại cho xanh"**:
  - chuẩn hoá tên (namespace cũ → mới của đúng họ đó) rồi diff golden thành phần host và host admin;
  - Sunwin phải ra **0 dòng**;
  - HitclubGo88 chỉ được bớt đúng các bản ghi ở mục 6;
  - đột biến: thêm hoặc bớt một khối ⇒ diff sau chuẩn hoá khác 0.
- Đối soát: đủ bộ của cả hai bản; hai phép kiểm khai nhận cộng "bộ bắt buộc" (C0.6) xanh trên DB test có dữ liệu.
- `LineBoundaryTests`, FrozenSeams và bản chụp bề mặt xanh.
- `sunwin_frozen.py`: exit 1, liệt kê đúng tệp của họ (trình lead).
- game-probe trên cổng thử local (genb-local) với bản HitclubGo88. Sunwin chỉ cần build xanh.

## 9. Ước lượng, rủi ro (khung)

Sơ bộ: C0 ~1 tuần (một phiên); sau đó bốn nhóm song song ~1,5–2 tuần (S nhanh nhất vì cơ khí; M và L lâu nhất). Tổng ~3 tuần, khớp kế
hoạch tổng 2–3 tuần. Bản đủ ước lượng từng họ.

Rủi ro chính:
- C0.2 mở rộng bề mặt platform rất nhiều. Đổi lại: chụp lại bề mặt, và sau này thu hẹp dần.
- Đối soát dòng thiếu bộ ⇒ "sạch giả" (C0.6, đột biến).
- Giữa C, host cũ thiếu họ ⇒ không deploy được (Q1).
- Build ~90 project chậm (Q5, đo).
- Các làn rebase golden nhiều lần.

## 10. Câu hỏi cho lead và chủ

- **Q1 — host mỗi dòng lúc nào?** C0.1 buộc tách host thành thư viện + host mỏng mỗi dòng; Dockerfile và entrypoint đổi theo. Phần đó là
  việc D1.
  - Đề xuất: kéo phần **mã** của D1 (host mỏng mỗi dòng, dựng y hệt hôm nay) lên C0. Nếu được, kéo luôn image mỗi dòng để mỗi bước C vẫn
    deploy được hai cổng.
  - Không kéo thì từ họ đầu tiên dời tới hết D, hai cổng không deploy được main: sửa gấp đi nhánh từ tag, như Sunwin.
  - Cần thống nhất với phiên PD.
- **Q2 — Aviator (2506), MauBinh (2004), Phom (2008)**: đời B mới có luật + công tắc. Chép ngay ở C, hay dời sang Sunwin và chép ở làn
  game sau D? Đề xuất: chép ngay, để mã chỉ của đời B không nằm trong `sunwin/`.
- **Q3 — khung cc30, Dual, nhà**: kế hoạch tổng đưa về dòng. Đề xuất:
  - giữ ở platform suốt C, dời sang `sunwin/` ở cuối C;
  - bản HitclubGo88 của họ hai dòng chép **bản dòng dùng + phần chung của họ**, bỏ các bản cc30/Dual/nhà. Lệch với "chép nguyên khối";
    đổi lại E đỡ việc và không cần khung Sunwin ở HitclubGo88.
- **Q4 — host Sunwin ở C** giữ nguyên tập đăng ký (golden chỉ đổi tên; bỏ bản đời B ở E) hay bỏ ngay? Đề xuất: giữ nguyên.
- **Q5 — bố trí project** (mục 5). Đề xuất: B.
- **Q6 — trang web admin của game**: một ứng dụng Vite chung hay mỗi dòng một bản build? Đặt `.tsx` của họ ở đâu? Gắn với host admin mỗi
  dòng (D).
- **Q7 — migration**: xác nhận C không dời tệp SQL nào. Lịch sử ở lại luồng nền; dòng chỉ khai nhận bảng.
- **Q8 — danh sách tệp mỗi họ**: trong tài liệu chỉ có số đếm + quy tắc + lệnh tái lập (mỗi phiên tự sinh), hay chép trọn danh sách vào phụ
  lục?
- **Số đo cho lead**: hai câu SQL ở mục 1.4.
