# Kế hoạch bước C: chia từng họ game về dòng

Ngày: 2026-12-16 · Trạng thái: HIỆN HÀNH — kế hoạch chi tiết bước C của [`KE-HOACH-TAI-CAU-TRUC.md`](KE-HOACH-TAI-CAU-TRUC.md) §4 C.
Lead gốc duyệt dàn ý ngày 16/12 và trả lời Q1–Q8 (mục 10). Bảng ranh giới với bước D thống nhất với
[`KE-HOACH-BUOC-D.md`](KE-HOACH-BUOC-D.md) (mục 4.2).

Mục lục: 0. Cách đọc · 1. Bảng 28 họ · 2. Tệp của từng họ · 3. Phụ thuộc chéo · 4. Việc chung C0 · 5. Quy ước tên, bố trí project ·
6. Mỗi họ: dời, chép, tỉa · 7. Chia làn · 8. Verify · 9. Ước lượng, rủi ro · 10. Quyết định và câu hỏi còn mở · 11. Công cụ ·
Phụ lục: lệnh tái lập

## 0. Cách đọc

- Số đo lấy ở main `b0dffbbb` (16/12), trước B5. Đường dẫn viết theo bảng ánh xạ sau B5 (phiếu chung đợt 2, mục 2):
  `backend/platform/src/Platform.*`, `backend/platform/tests/Platform.*`. `backend/src/Games.*` và `backend/tests/Games.*` ở yên tới
  bước C. B5 chỉ dời tệp, nên số dòng trong `file:dòng` không đổi.
- "Dòng dùng" đọc từ **mã**, tức là dây nào phục vụ game đó. Mở hay đóng là trạng thái database của từng cổng (mục 1.4).
- **Dời** là chuyển tệp của Sunwin bằng `git mv` và đổi namespace. **Chép** là tạo bản HitclubGo88 từ cùng nguồn. **Tỉa** là xoá khỏi bản
  HitclubGo88 các bản game không có dây đời B (mục 6).
- **Khung** là thư viện platform mà khối game cắm vào (`Platform.GameHost.Frame`…, mục 4.2 dòng 2). **Thư viện dòng** là `<Dòng>.Line`
  (mục 4.2 dòng 5).

## 1. Bảng 28 họ

### 1.1 Nguồn

| Câu hỏi | Nguồn trong mã |
|---|---|
| Dây Sunwin phục vụ gì | `SocketDialects.AddSunwin` (`backend/platform/src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs:167-193`), `ZoneCommands.ForHost` (`Realtime/ZoneCommands.cs:354-368`), danh sách khối `Platform.GameHost/Program.cs:51-91` |
| Dây đời B phục vụ gì | `SocketDialects.AddSimmsJson` (`:212-265`): bàn bài `SimmsJsonTables` (`:128-137`), slot `SimmsJsonSlots` (`:103-105`), Tài Xỉu, Trên Dưới, Live đời B, MD5, Volta, C5, Bắn Cá; `ZoneCommands.ForGenerationB` (`ZoneCommands.cs:257-317`); C5 đời B `SimmsJsonC5Dialect.WireGameIds` (`Platform.GameHost/Games/Live/C5/SimmsJsonC5Dialect.cs:30-40`) |
| Game chỉ dựng ở cổng đời B | `WireDialects.GamesOf` (`Platform.Infrastructure/Hosting/WireDialect.cs:51-56`): chỉ 2100 |
| Gid ↔ mã chuẩn | `docs/cong/README.md` §5 (bảng đăng ký), hằng `GameId`/`Gid` trong `Games.*` và `Platform.*` |
| Công tắc | mọi `INSERT INTO game.game_switch` trong `Platform.Infrastructure/Persistence/Sql/V*.sql`: 60 hàng `VALUES` và 15 hàng Live (`V356`, `V450`, `V587`, dạng `SELECT`), tổng **75**, khớp số `GameSwitchTests` đếm |

Đối chiếu ngược: mọi gid trong 75 công tắc đều rơi vào đúng một họ của bảng 1.2.

### 1.2 Bảng

Socket:
- **bàn**: socket game bài (khung `Tables`);
- **mini**: socket minigame (`ZoneCommands`);
- **Dual**: zone `ShakeDisk` của Sunwin;
- **nhà**: phòng nhà cái `ws_bc` của Sunwin;
- **cc30**: socket cc30/Mitek của Sunwin;
- **C5**: socket C5 của trang Live, cả hai dây, qua `IC5Dialect`;
- **gf**: socket Bắn Cá.

Mọi công tắc do migration tạo đều **ĐÓNG**, trừ 100 (V012, mở).

| # | Họ | Bản Sunwin: mã chuẩn (socket) | Đời B: mã chuẩn ← gid client | Dây đời B trên main | Công tắc (migration) | Cho C |
|---|---|---|---|---|---|---|
| 1 | Aviator | 506 Sun Phụng (Dual) | 2506 Classic ← 221 | **chưa**: luật + host mọi cổng (`Games.Aviator/AviatorVersions.cs`) | 506 V200 · 2506 V573 | hai dòng (Q2) |
| 2 | Baccarat | 420 Kim Tài (cc30) · 324 Live (C5) · 328 Long Bảo (C5) | 324 ← `lctp_baccarat_77778` · 328 ← `lctp_baccarat_77779` | có (C5) | 420 V150 · 324 V356 · 328 V450 | hai dòng (1.3a) |
| 3 | BanCa | 400 Thiềm Thừ (gf) | 2400 Hải Thần ← sảnh `ktf_1999` | có (gf, `SimmsJsonBanCaDialect`) | 400 V340 · 2400 V590 | hai dòng |
| 4 | BauCua | 16 Lộc Thú (Dual) · 12 Classic · 323 Live (C5) | 323 ← `lctp_baucua_77784`; 2012 `FourReels` và Bầu Cua Bonus (gid 97): chỉ hợp đồng, 0 mã | có (C5) | 16 V021 · 12 V028 · 323 V356 | hai dòng |
| 5 | Blackjack | 13 (nhà) | — | — | 13 V160 | chỉ Sunwin |
| 6 | Chan | 408 (cc30) | — | — | 408 V320 | chỉ Sunwin |
| 7 | CoUp | 402 (cc30) | — | — | 402 V330 | chỉ Sunwin |
| 8 | Keno | 415 (cc30) | hợp đồng nháp `vgkn_1003`, 0 mã | — | 415 V240 | chỉ Sunwin |
| 9 | Lieng | 5 OneBettingRound (bàn) | 2005 ThreeBettingRounds ← 5 | có (bàn) | 5 V060 · 2005 V604 | hai dòng |
| 10 | LoDe | 302 Classic · 303 Siêu Tốc (REST + socket riêng) | 2303 MD5 ← 1005, 302 ← `vgld_1005`: chỉ hợp đồng, 0 mã | — | 302, 303 V130 | chỉ Sunwin |
| 11 | MauBinh | 4 FlatScoops (bàn) | 2004 ScaledScoops ← 4 | **chưa**: luật + host mọi cổng | 4 V080 · 2004 V580 | hai dòng (Q2) |
| 12 | Phom | 8 FlatEats (bàn) | 2008 RisingEats ← 8 | **chưa**: luật + host; dây là WIP ở nhánh làn cũ | 8 V070 · 2008 V579 | hai dòng (Q2) |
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
| 26 | XiDach | 422 Xì Hoàng Gia (cc30) | 7994 Ktek: WIP ở nhánh laptop A, không có trên main | — | 422 V260 | chỉ Sunwin |
| 27 | XiTo | 7 CappedFourStreets (bàn) | 2007 UncappedThreeStreets ← 7 | có (bàn) | 7 V120 · 2007 V607 | hai dòng |
| 28 | XocDia | 14 Tứ Linh (Dual) · 9 Classic (nhà) · 306 Live (Dual) · 321 C5 Live · 329 C5 JP | 2306 Live ← 10109 · 321 ← `lctp_xocdia_77786` · 2009 SevenGates ← 9 | có (Live đời B, C5); 2009 **chưa** (XB không vào main) | 14 V023 · 9 V027 · 306, 321, 329 V356 · 2009 V585 · 2306 V587 | hai dòng |

Tổng: **19 họ hai dòng** (16 họ có dây đời B, cộng Aviator, MauBinh, Phom mà lead chốt chép ngay, Q2) và **9 họ chỉ Sunwin** (Blackjack,
Chan, CoUp, Keno, LoDe, Qilin, SunRong, Xeng, XiDach).

### 1.3 Lệch so với danh sách tạm

Danh sách "chỉ Sunwin" gồm 13 họ (`tools/sunwin_frozen.py`, `KE-HOACH-TAI-CAU-TRUC.md` §3.2). Nó lệch với mã ở ba chỗ. Lead đã nhận cả
ba; C0 sửa hai danh sách đó theo bảng 1.2 (mục 4.4, C0.12).

- **(a) RongHo, Sicbo, Baccarat, Roulette có bản chạy trên dây đời B**: bản Live C5 của chúng (320, 322, 324, 328, 435) do
  `SimmsJsonC5Dialect` phục vụ, cùng mã chuẩn với Sunwin. Bốn họ này là họ hai dòng.
- **(b) Aviator có bản đời B**: 2506 Classic (luật, host, công tắc V573), chưa có dây.
- **(c) BauCua, XiDach** được §3.2 xếp "cả hai dòng". Trên main, phần đời B của BauCua chỉ là bản C5 323. XiDach chưa có gì (7994 là WIP ở
  nhánh), nên xếp chỉ Sunwin; bản 7994 chép ở làn game sau bước D.

### 1.4 Công tắc thật: số đo lead chạy ngày 16/12

| | Sunwin | Hitclub | Go88 |
|---|---|---|---|
| `game.game_switch` | 73 dòng, 60 mở: mọi gid Sunwin; mọi 2xxx đóng | 75 dòng, 16 mở | 75 dòng, 16 mở, giống Hitclub |
| Mở ở cổng | — | 6, 100, 199, 206, 313, 320, 321, 322, 323, 324, 328, 435, 2005, 2007, 2100, 2202 | như Hitclub |
| `ledger.transaction` theo `reference_kind` | (không đo) | 1→1, 2→3, 15→31, 16→7, NULL→2 | 1→1, NULL→1 |
| Loại tài khoản có tiền | (không đo) | 1, 20, 28 (2), 29, 31, 40, 90 | 1, 31, 90 |

Hệ quả:
- Database hai cổng gần như không có dữ liệu chơi: chỉ có Tài Xỉu, slot và Trên Dưới, đều là họ hai dòng. Host HitclubGo88 thôi đăng ký các
  bản chỉ Sunwin thì hai phép kiểm khai nhận của B2 vẫn sạch trên prod.
- Vì prod sạch, prod không chứng minh được phép kiểm biết kêu. Bằng chứng "host dòng thiếu khối ⇒ NOT clean" phải làm trên **DB test có
  seed đủ mọi loại** (mục 8).

## 2. Tệp của từng họ

### 2.1 Quy tắc và công cụ

`tools/game_families.py` (commit cùng plan này, test ở `tools/test_game_families.py`) gán mỗi tệp git theo dõi dưới `backend/` và `e2e/`
cho **nhiều nhất một họ**. Mỗi phiên C chạy lại lệnh này lúc bắt đầu (Q8). Danh sách tệp đầy đủ không chép vào tài liệu.

Quy tắc, theo thứ tự:
1. **Thư mục project**: `Games.<Họ>`, `Games.<Họ>.Tests`; sau C thêm `Sunwin.`/`HitclubGo88.` và `.Hosting`.
2. **Thư mục con mang tên họ** ở bất kỳ tầng nào (`Platform.GameHost/Games/BauCua/…`, `Platform.Ledger.Tests/Sicbo/…`).
3. **Tên tệp** bắt đầu bằng tên họ hoặc bí danh, tiếp theo là chữ hoa, số, `.` hay `_`. Có thể đứng trước là `Admin`, `No` (`NoXocDia…`),
   hay một tiền tố có dấu chấm (`SocketGatewayTests.BauCuaLive.cs`). `Channel.cs` không phải Chan.
4. **Migration**: theo từ trong tên tệp (`V021_baucua.sql`, `V280_cc30_slot_…`).
5. **e2e**: theo phần đầu tên (`e2e/baucua-*.mjs`).

Bí danh:
- Slots: Slot, MiniSlot, BigSlot, Cc30Slot, MiniPoker, KimCuong, ThanTai, ThuyCung, HaiTac, Avenger, DragonBall, LanSinh, LocMaNhuY,
  TuThanThu, TayDu, OngDo, NaTra, BiNgo, Santa, Momotaro, Frankenstein;
- XiDach: XiHoangGia.

Lệnh:
- `count` in bảng theo vùng;
- `list <Họ>` in danh sách tệp;
- `strays` in tệp platform nhắc namespace của một họ;
- `lanes` kiểm bốn làn rời nhau.

Khi `FAMILIES` thiếu một họ có thư mục trong mã, hay `LANES` không chứa mỗi họ đúng một lần, công cụ thoát mã 2. Đã thử đột biến (mục 11).

### 2.2 Số đếm

Có **3.204** trên 5.880 tệp dưới `backend/` và `e2e/` thuộc một họ. Sau khi trừ phần ở yên, còn **2.476 tệp dời** về dòng. Phần ở yên
gồm 728 tệp:
- migration (Q7);
- web admin (Q6);
- e2e (ngoài `backend/`; bước D quyết).

| Họ | Làn | Dòng | Tệp dời | Ở yên | Dòng mã C# dời |
|---|---|---|---|---|---|
| Aviator | S | hai | 75 | 19 | 14.171 |
| Baccarat | L | hai | 105 | 17 | 23.097 |
| BanCa | M | hai | 97 | 61 | 28.884 |
| BauCua | L | hai | 101 | 33 | 21.280 |
| Blackjack | S | Sunwin | 40 | 15 | 9.151 |
| Chan | S | Sunwin | 62 | 21 | 13.567 |
| CoUp | S | Sunwin | 58 | 28 | 11.910 |
| Keno | S | Sunwin | 66 | 16 | 17.273 |
| Lieng | B | hai | 55 | 10 | 9.874 |
| LoDe | S | Sunwin | 96 | 21 | 18.482 |
| MauBinh | B | hai | 57 | 7 | 9.622 |
| Phom | B | hai | 54 | 11 | 11.751 |
| Poker | B | hai | 86 | 29 | 18.951 |
| Qilin | S | Sunwin | 59 | 16 | 12.094 |
| RongHo | L | hai | 87 | 24 | 16.857 |
| Roulette | L | hai | 80 | 21 | 19.587 |
| SamLoc | B | hai | 70 | 6 | 17.363 |
| Sicbo | L | hai | 89 | 28 | 22.107 |
| Slots | M | hai | 303 | 145 | 60.898 |
| SunRong | S | Sunwin | 60 | 19 | 12.321 |
| TaiXiu | M | hai | 195 | 51 | 49.530 |
| TienLen | B | hai | 93 | 15 | 23.433 |
| TrenDuoi | M | hai | 37 | 16 | 7.191 |
| Volta | L | hai | 85 | 10 | 11.736 |
| Xeng | S | Sunwin | 58 | 13 | 13.472 |
| XiDach | S | Sunwin | 75 | 28 | 17.723 |
| XiTo | B | hai | 52 | 9 | 11.080 |
| XocDia | L | hai | 181 | 39 | 35.530 |

Theo vùng (lệnh `count`):
- tệp dời nằm ở luật và test luật (`backend/src|tests/Games.*`), `Platform.Protocol`, `Platform.GameHost`, `Platform.Infrastructure`
  (kho, `Backoffice`, đối soát), `Platform.Admin`, `Platform.Api`, `Platform.Worker`, `Platform.LoadGen`, và các project
  `Platform.*.Tests`;
- lớn nhất là Slots 448 tệp (303 dời), TaiXiu 246, XocDia 220.

Cỡ bản chép HitclubGo88: 19 họ hai dòng có 1.005 tệp nguồn (223 nghìn dòng) và 822 tệp test (190 nghìn dòng). Phép tỉa (mục 6) bớt đi một
phần. Hôm nay toàn bộ `backend/` có 4.217 tệp C#, 824 nghìn dòng.

### 2.3 Migration ở yên

V001–V609 là lịch sử luồng nền (`KE-HOACH-TAI-CAU-TRUC.md` §2.5). `V021_baucua.sql` và các tệp như nó ở lại platform.

Bước C chỉ thêm **danh sách khai nhận** bảng `game.<họ>_*` của mỗi dòng (mục 4.2 dòng 12). C không có migration luồng dòng. Migration bắt buộc
phải có thì đi luồng nền (Q7, dòng 13).

## 3. Phụ thuộc chéo

Luật đặt ra: một họ chỉ dời được khi **không còn tệp platform nào tham chiếu nó**. R0 cấm platform biết dòng. Một dòng thì được tham chiếu
`backend/src/Games.*` chưa dời, vì `LineBoundaryTests` coi đó là platform tới bước C
(`backend/platform/tests/Platform.Architecture.Tests/LineBoundaryTests.cs:19-20`).

### 3.1 Tầng luật

Không có phụ thuộc giữa các họ. Cả 28 project `Games.*` chỉ tham chiếu `Platform.Core`.

Một số tên kiểu trùng nhau giữa các họ (`IRandomSource`, `BetAdmission`, `RoundRules`…): mỗi họ có bản riêng, không dùng chung. Quét theo tên
kiểu phải bỏ qua chú thích và lấy theo namespace, không thì đếm nhầm.

### 3.2 Khung ván nằm trong thư mục Tài Xỉu (phát hiện của bản đủ)

Tài Xỉu là game đầu tiên. Vài kiểu, vài hằng trong `backend/platform/src/Platform.GameHost/Games/TaiXiu/` thực chất là **khung ván chung**: các
họ khác dùng chúng trong mã. Bảng dưới không tính chú thích, không tính `using`.

| Kiểu hay thành viên (tệp:dòng) | Dùng trong mã ở | C0.5 |
|---|---|---|
| record `LeaseTiming` (`RoundDriver.cs:17-122`) | 17 họ (Aviator Baccarat BauCua Blackjack Chan CoUp Keno LoDe Poker Qilin RongHo Roulette Sicbo SunRong Xeng XiDach XocDia), `Live/LiveHosting.cs`, `Live/LiveRoundDriver.cs` | dời nguyên kiểu |
| hằng tĩnh `RoundDriver.HandOverWait` (32 chỗ), `HandOverGuard` (23), `DisposalWait` (15), `PausedPoll` (13) (`RoundDriver.cs:146-215`) | các họ ván, `Live/LiveRoundDriver.cs` | dời hằng sang một lớp khung; `RoundDriver` tham chiếu lớp đó |
| hằng `RoundDriver.SettleDelay`, `RevealMargin` (`:135-138`) | chỉ Tài Xỉu: `SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin`, tức là luật Tài Xỉu | ở lại |
| lớp `RoundDriver` (driver Tài Xỉu, từ `:123`), `BetWriter`, `BetPlacement` | không họ nào dùng trong mã, chỉ nhắc trong chú thích | ở lại họ Tài Xỉu |
| lớp `TaiXiuMetrics` (không phụ thuộc gì của Tài Xỉu; `MeterName = "Platform.Games"`, `TaiXiuMetrics.cs:13`) | 11 họ, `Realtime/RealtimeMetricsLog.cs`, `Bots/BotBetBudget.cs` | dời nguyên kiểu |
| hằng `TaiXiuBotOptions.DefaultChatPerMinute` (`TaiXiuBotOptions.cs:19`) | 7 họ (vd. `Xeng/XengBotOptions.cs:20`) | dời hằng |
| hằng `TaiXiuPositionReader.ReadsInFlight` (`TaiXiuPositionReader.cs:33`) | `Realtime/DatabaseGate.cs:34` | dời hằng |
| **chính sách dòng chat**: hàm tĩnh `TaiXiuChatCommand.Line`, `Showable`, các hàm riêng và hằng của chúng (`TaiXiuChatCommand.cs:23-61`, `:106-197`; 30 chỗ gọi `Line`) | 13 họ, `Games/CardTableHosting.cs`, `Live/Chat/LivestreamChat.cs` | **hàm, không phải kiểu hay hằng ⇒ Q13** |

Tầng Infrastructure và Protocol của Tài Xỉu chỉ có Slots dùng, cùng làn M: `TaiXiuClassicJackpotHistoryStore`, `TaiXiuLobbyResults`,
`TaiXiuMd5Wire`.

Bộ đồ bot `Games/Bots/` cũng trộn hai phần:
- khung, nhiều họ dùng: `BotAudience`, `BotPresence`, `BotChatTails`, `BotSeats`, `CrowdRace`, `KeptChat`, `BotFund`;
- chỉ Tài Xỉu dùng: `BotPersona`, `BotGames`, `BotBetBudget`, `CrowdPlan`, `CrowdBigPlan`, `CrowdSplit`, cùng
  `Platform.Infrastructure/Games/Crowd/*`. Phần này đi cùng Tài Xỉu ở làn M, dời nguyên kiểu (3.4).

Hệ quả: 17 họ thuộc cả bốn làn dùng khung ván. **Khung ván phải ra khỏi thư mục Tài Xỉu ở C0** (C0.5); không thì làn M không dời được Tài
Xỉu cho tới khi mọi làn khác xong. Danh sách trên đo bằng grep; danh sách đúng đo bằng **trình biên dịch** ở C0.5.

### 3.3 Họ → họ

Chỉ tính mã, không tính chú thích:

| Từ | Tới | Chỗ | Làn | Xử lý |
|---|---|---|---|---|
| CoUp, XiDach (S), Poker AOF (B) | Xeng (S) | `XengSession.ChatLine` (`Platform.GameHost/Games/CoUp/CoUpSession.cs:395`, `XiDach/XiDachSession.cs:480`, `Poker/Aof/PokerAofSession.cs:470`) | khác làn | hàm tĩnh thuần, chỉ dùng `Cc30Wire` và `TaiXiuChatCommand.Line` ⇒ C0.5 dời nguyên vào khung cc30, nếu lead cho (Q13) |
| XocDia (L) | Sicbo (L) | 4 tệp `using Platform.GameHost.Games.Sicbo` (`XocDia/XocDiaVirtualShape.cs:3`, `TuLinh/XocDiaTuLinhVirtualShape.cs:3`, `TuLinh/XocDiaTuLinhChatComposer.cs:3`, `Classic/XocDiaClassicBotChatter.cs:4`) | cùng làn | làn L dời Sicbo trước; tham chiếu họ → họ trong một dòng đi theo danh sách đóng của bài kiến trúc dòng (C0.11) |
| Slots (M) ↔ TrenDuoi (M) | hai chiều | `Slots/LobbyJackpotRows.cs:4` → kho Trên Dưới; `TrenDuoi/Bots/TrenDuoiBotDriver.cs:10` → `Slots.Bots` | cùng làn | **vòng**: hai project `.Hosting` không tham chiếu vòng được ⇒ làn M dời hai họ trong một bước và cắt vòng |
| Baccarat (test) | BauCua | `Platform.Ledger.Tests/Baccarat/BaccaratRoundStoreTests.cs:3` (`Animal`) | cùng làn | làn L |
| TaiXiu (test) | BanCa | `Platform.Ledger.Tests/Compaction/TaiXiuMd5CompactionTests.cs:1` | cùng làn | làn M |

Họ nào cũng nhắc Tài Xỉu thì đã nói ở 3.2. Qilin, SunRong → RongHo, và Keno → LoDe, Sicbo chỉ là chú thích.

### 3.4 Platform → họ: 44 tệp nguồn

`game_families.py strays` cho 178 tệp platform nhắc namespace của họ: 44 tệp nguồn, 134 tệp test. Luật chia:
- tệp nhắc họ của **nhiều làn** ⇒ C0 làm đường nối;
- tệp nhắc họ của **một làn** ⇒ làn đó cắt, trong commit đường nối riêng trước commit dời. Platform chỉ đổi theo kiểu thêm.

**C0 (nhiều làn, hay khung):**

| Tệp | Họ | C0 làm |
|---|---|---|
| `Platform.GameHost/Program.cs` | 21 họ | host mỏng mỗi dòng (C0.1) |
| `Realtime/Dialects/SocketDialects.cs` | 10 họ | vào `<Dòng>.Line` (C0.3) |
| `Realtime/ZoneCommands.cs` | TaiXiu Slots TrenDuoi Volta XocDia | bảng zone vào `<Dòng>.Line` (C0.3) |
| `Platform.Infrastructure/Hosting/WireDialect.cs` | TaiXiu (MD5) | bỏ hẳn (dòng 5 bảng ranh giới) |
| `Platform.Api/Dialects/SimmsJson/SimmsJsonRest.{Boards,C5History,History,Ranking}.cs` | TaiXiu Slots TrenDuoi XocDia + 5 họ C5 | vào `HitclubGo88.Line` (C0.3) |
| `Platform.Infrastructure/Games/Live/Money/LiveRulesCatalog.cs`, `Live/Shell/C5BundleCatalog.cs`, `LiveGameCatalog` | 8 họ Live | danh sách khung đọc qua DI, mỗi khối họ đăng ký bản của mình (C0.4) |
| `Platform.Infrastructure/Lobby/HistoryRounds.cs` | 10 họ | C0.4 |
| `Platform.Api/ClientConfig/ClientConfigEndpoints.cs`, `PublicJackpots.cs` | 9 họ | C0.4 |
| `Platform.Worker/JackpotPopCommand.cs` | 9 họ | C0.4 |
| `Platform.Infrastructure/Reconciliation/ReconciliationReport.cs` | LoDe TaiXiu | C0.6 |
| `Platform.GameHost/Games/CardTableModules.cs` | 7 họ bài (chỉ làn B) | tách mỗi họ một khối ngay ở C0, vì đây là chỗ B1 để lại (C0.4) |
| `Games/Live/{LiveHosting,LiveRoundDriver}.cs`, `Live/Chat/LivestreamChat.cs`, `Games/CardTableHosting.cs`, `Realtime/DatabaseGate.cs`, `Realtime/RealtimeMetricsLog.cs` | TaiXiu | dùng khung ván (3.2) ⇒ C0.5 đổi tham chiếu sang kiểu, hằng đã dời |

**Làn tự cắt (một làn):**

| Tệp | Làn | Hướng |
|---|---|---|
| `Platform.Admin/AdminGameEndpoints.cs` (Aviator Keno LoDe Xeng) | S | mỗi họ tách phần của mình thành khối admin của họ |
| `Platform.Admin/CardReplays.cs` | B | như trên |
| `Platform.Api/Lobby/{LobbyEndpoints,MiniGameRanking}.cs`, `Platform.Infrastructure/Lobby/{GoldenBoard,LobbyGoldenBoardStore,LobbyAutoNewsService}.cs` | M | bảng vàng, xếp hạng, tin sảnh của Tài Xỉu/slot ⇒ khối của họ nộp qua DI |
| `Platform.Infrastructure/Reconciliation/LedgerReconciler.{Crowd,HouseFund}.cs` | M | bộ phép kiểm của khối Tài Xỉu (B2 để lại) |
| `Platform.GameHost/Games/Bots/{BotPersona,BotGames,BotBetBudget,CrowdPlan,CrowdBigPlan,CrowdSplit}.cs`, `Platform.Infrastructure/Games/Crowd/*` | M | bot đám đông của Tài Xỉu, chỉ Tài Xỉu dùng ⇒ dời nguyên kiểu cùng Tài Xỉu. Biên dịch cho thấy một kiểu khung bot phụ thuộc chúng ⇒ dừng, báo lead |
| `Realtime/Dialects/{Sunwin,SimmsJson}BanCaDialect.cs` | M | đi cùng BanCa; mỗi dòng giữ phương ngữ Bắn Cá của nó |
| `Platform.Infrastructure/Games/Live/Relay/{LiveRelayApplier,LiveRelayClient}.cs`, `Live/LiveServiceCollectionExtensions.cs` | L | relay Live (platform) ghi trận Volta qua `VoltaMatchStore` ⇒ đường nối trước bước Volta |
| `Platform.Infrastructure/Games/Live/C5/C5GameOptions.cs:79` | L | ô hũ của Xóc Đĩa C5 JP ⇒ khối XocDia nộp |
| `Platform.Core/Live/ILiveRules.cs:6-8` | L M | chỉ là chú thích liệt kê thư mục ⇒ sửa chữ ở bước cuối của làn L |

### 3.5 Platform → họ: 134 tệp test

| Project test | Tệp | Chỉ nhắc Tài Xỉu |
|---|---|---|
| `Platform.GameHost.Tests` | 80 | 43 |
| `Platform.Ledger.Tests` | 35 | 14 |
| `Platform.Identity.Tests` | 8 | 2 |
| `Platform.Admin.Tests` | 7 | 1 |
| `Platform.Architecture.Tests` | 3 | — |
| `Platform.Api.Tests` | 1 | 1 |

Hai cụm:
- **Tài Xỉu là game mẫu của khung**: `RoundDriver*`, `BetWriter*`, `SocketProtocolTests`, `DatabaseGate`, `ScriptedGame.cs`, `HookedRounds`,
  `DriverStage`… dựng trên luật và kho Tài Xỉu. Bộ đồ nghề `TaiXiuWorld.cs`, `TaiXiuMd5World.cs`, `SicboWorld.cs`, `BauCuaWorld.cs`,
  `XocDiaWorld.cs` của `Platform.Ledger.Tests` được link sang `Platform.GameHost.Tests` và `Platform.Admin.Tests` bằng `Compile Include …
  Link` (`Platform.GameHost.Tests.csproj:40-46`, `Platform.Admin.Tests.csproj:28-38`).
- **36 tệp test nhắc họ của nhiều làn** (`lanes` liệt kê): `DependencyRulesTests`, `GameRulesPurityTests`, `GameHistoryTests`,
  `SocketGatewayTests.GenerationBLive*`, `Cc30StakeDeclarationTests`, `AdminDefinerTests`…

Quyết định:
- **Bài kiến trúc** (`DependencyRulesTests`, `GameRulesPurityTests`, `WatchedRoundTests`) đổi từ "danh sách họ viết cứng" sang **đọc thư mục**:
  mọi project luật của mọi dòng. Làm ở C0, để không làn nào phải sửa.
- **Tệp test nhiều làn**: C0 tách mỗi họ một tệp (lớp `partial`, như `SocketGatewayTests.*.cs` hôm nay). Sau đó mỗi làn dời phần của mình.
- **Bài khung dùng Tài Xỉu làm mẫu**: dời cùng Tài Xỉu (bước cuối làn M) sang project test của dòng Sunwin. Bản HitclubGo88 chỉ nhận test của
  chính họ (quy tắc tên). Khung vẫn được kiểm ở mỗi lần đổi platform, vì đổi platform ⇒ CI test mọi dòng (4.3). Viết lại bài khung với một game
  mẫu trung lập là việc riêng, không làm ở C.

### 3.6 Khung socket nhiều họ dùng chung

| Khung | Bản dùng | Cuối C |
|---|---|---|
| cc30 (Sunwin) | 420, 408, 402, 415, 426, 427, 407, 404, 422 và 10 slot | dời sang `backend/sunwin/` |
| Dual (Sunwin) | 506, 16, 508, 507, 501, 305, 306, 14 | dời sang `backend/sunwin/` |
| nhà (Sunwin) | 13, 9 | ở platform: bản HitclubGo88 giữ Classic 9 (Q9) |
| C5 (hai dây) | 320–324, 327, 328, 329, 435 | ở platform (Live) |
| bàn (hai dây, `TableWireKind`) | 7 họ bài | ở platform |
| mini (`ZoneCommands`) | TaiXiu, Slots, TrenDuoi, Live đời B, Volta chat | ở platform; bảng zone vào `<Dòng>.Line` |

## 4. Việc chung C0

### 4.1 Vì sao phải có C0

`Platform.GameHost` là exe (Web SDK), có **1.601 kiểu `internal`** và chỉ 6 kiểu `public`. Một khối game không ra khỏi assembly host được: nó
dùng `ZoneCommand`, `IZoneCommandHandler`, `ISocketDialect`, khung bàn…, tất cả đều `internal`. `InternalsVisibleTo` sang assembly dòng thì
trái luật "platform không biết dòng" (`KE-HOACH-TAI-CAU-TRUC.md` §2.2). Admin (22 kiểu internal), Api (46), Worker (32) cũng vậy, mức nhẹ hơn.
Thêm vào đó, khung ván đang nằm trong thư mục Tài Xỉu (3.2).

C0 làm phần **mã** của D1, lead chốt ở Q1. Sau C0, mỗi dòng có host mỏng của mình. Hai cổng deploy được ở mọi bước của C.

### 4.2 Bảng ranh giới C0 / D

Bảng này giống từng chữ với `KE-HOACH-BUOC-D.md` mục 1.3. Lead duyệt ngày 16/12; dòng 3 duyệt kèm bốn điều kiện ở 4.3.

| # | Việc | Ở đâu |
|---|---|---|
| 1 | Host mỏng mỗi dòng: backend/<dòng>/src/{Sunwin,HitclubGo88}.{GameHost,Api,Worker,Admin}. AssemblyName giữ Platform.* (Q2), RootNamespace theo dòng | C0 |
| 2 | Thư viện khung ở platform đổi project/thư mục + AssemblyName thành Platform.{GameHost,Api,Worker,Admin}.Frame. Namespace Platform.GameHost.* GIỮ, không sửa dòng mã nào | C0 |
| 3 | Platform.slnx = CHỈ platform, vì một slnx không chứa được hai host trùng AssemblyName. Đổi platform ⇒ build Sunwin.slnx + HitclubGo88.slnx. Lead duyệt 16/12 kèm bốn điều kiện (plan C mục C0); C0 sửa KE-HOACH-TAI-CAU-TRUC §2.6 | C0 |
| 4 | Bài: không hai project trùng AssemblyName trong một .slnx | C0 |
| 5 | Thư viện dòng backend/<dòng>/src/<Dòng>.Line: phương ngữ socket + REST (Dialects), Portals/ (danh sách cổng của dòng; cổng lạ ⇒ từ chối khởi động), PortalGames và BalancePush thành hằng. WireDialect/WireDialects bỏ hẳn | C0 |
| 6 | PortalNeutralityTests → bài ranh giới dòng. Tên cổng chỉ được ở: (a) tầng cổng còn ở platform (Portal, PortalGuard, PortalStamp, PlatformMigrator, Platform.Migrator/Program.cs tới D3); (b) <Dòng>.Line/Portals/** của đúng dòng đó; (c) danh sách nguồn live như nay | C0 |
| 7 | Bài giới hạn tần suất Api đời B | C0 |
| 8 | Golden thành phần host + golden admin tách theo dòng (đổi tên kiểu ở commit riêng); project test mỗi dòng (Sunwin.GameHost.Tests…), đồ nghề test chung của platform link sang | C0 |
| 9 | backend/Dockerfile dựng image cổng từ host HitclubGo88, tên image VẪN platform/* | C0 |
| 10 | service_tags.py sửa tối thiểu: gamehost/api/worker/admin trỏ host HitclubGo88, đầu vào phủ backend/hitclubgo88/** + backend/platform/**; migrator giữ Platform.Migrator. Đột biến: bỏ đường hitclubgo88 ⇒ đỏ | C0 (D4 thay bằng --line) |
| 11 | CHẶN `tools/vps.sh deploy` (Sunwin từ main), có lời nhắn: sau C0 image dựng từ host HitclubGo88, host đó từ chối cổng sunwin ⇒ lỡ deploy Sunwin từ main là Sunwin chết | C0 (D6 thay bằng `sunwin deploy <tag>`) |
| 12 | Danh sách khai nhận game.* của dòng: lớp C# trong <Dòng>.Line, mỗi họ một khối, trả danh sách phẳng `game.<tên>` cho PlatformFootprint.ChangesOfALine (PlatformFootprint.cs:103-119). Mỗi bước họ của C thêm khối của họ | C nộp → D3 dùng |
| 13 | C không có migration luồng dòng; migration buộc phải có thì đi luồng nền | C |
| 14 | Host migrator dòng + SunwinDbContext/HitclubGo88DbContext + design-time factory + EmbeddedSql theo assembly dòng + luồng sunwin/hitclubgo88 + kịch bản bảng lịch sử. Platform.Migrator ở platform tới đó | D3 |
| 15 | Tên image theo dòng sunwin/* + hitclubgo88/* (platform/* giữ làm đích quay lui), Dockerfile Sunwin, dockerignore theo dòng, service_tags --line, CI theo phạm vi | D4 |
| 16 | Admin SPA dựng theo dòng (GAME_BLOCKS, admin_web_snapshot một bản tới đây) | D4 |
| 17 | Compose cổng đứng riêng, kịch bản deploy, DeployConsistencyTests, công cụ lead cổng vào repo | D5 |
| 18 | vps.sh Sunwin từ tag; hai khối aesexy vào repo; cửa ngõ edge; cắt; "cập nhật Sunwin lần đầu" | D6–D9 |

Ghi thêm cho dòng 12 (PD đề xuất): lớp khai nhận có thuộc tính `LineClaims.All` (danh sách phẳng). Nó chỉ khai đối tượng **đã có** do luồng
nền tạo. Bài test của dòng: hai họ của cùng một dòng không khai trùng tên; hai dòng khai trùng thì được.

Plan D dựa vào C0 ở hai chỗ. Ở D3, Platform.Migrator bị xoá; cùng commit đó trỏ tầng migrator của `backend/Dockerfile` và mục migrator của
`service_tags.py` sang `HitclubGo88.Migrator`. Ở D4, `backend/Dockerfile` của C0 bị bỏ khi hai Dockerfile dòng đã dựng xanh.

### 4.3 Platform.slnx và CI: bốn điều kiện của dòng 3

Lead duyệt dòng 3 kèm bốn điều kiện. Cả bốn thuộc C0.

1. **Sửa kế hoạch tổng.**
   - `KE-HOACH-TAI-CAU-TRUC.md` §2.6 bỏ "Platform.slnx = tất cả", ghi lý do: hai host mỗi dòng trùng AssemblyName `Platform.*` (dòng 1, vì
     67 tệp nhắc tên dll).
   - `SolutionMembershipTests` của B5 đổi thành "Platform.slnx chỉ chứa platform, cộng `Games.*` còn ở `backend/src` tới khi họ cuối dời".
   - Thêm bài: mỗi `.csproj` có trong đúng các slnx của khối nó; mỗi project dòng có trong slnx của dòng đó.
2. **CI** (`deploy/scripts/ci.sh`, `deploy/compose.test.yml:43`; hôm nay build và test mỗi `Platform.slnx`).
   - Sau C0:
     - build `Platform.slnx`, `Sunwin.slnx`, `HitclubGo88.slnx`;
     - test platform một lần (`dotnet test --solution Platform.slnx --no-build`), rồi test từng dòng;
     - `deploy/scripts/ci-record.py` đếm số bài định nghĩa ở **mọi** gốc test (`backend/platform/tests`, `backend/sunwin/tests`,
       `backend/hitclubgo88/tests`), không chỉ một (hôm nay `backend_tests` đọc một thư mục, `ci-record.py:148-158`).
   - Đột biến:
     - bỏ một slnx dòng khỏi `ci.sh` ⇒ `ci-record.py` báo thiếu bài, CI đỏ;
     - bỏ một gốc test khỏi `ci-record.py` ⇒ bài của `tools/` đỏ.
3. **Không project nào tham chiếu host của cả hai dòng.**
   - Bài kiến trúc cần cả hai dòng thì đọc nguồn hoặc `.csproj`, không tham chiếu project.
   - Mở rộng bài dòng 4: trong đồ thị tham chiếu của **bất kỳ** project nào, không có hai AssemblyName trùng.
   - Đột biến: một project test tham chiếu cả `Sunwin.GameHost` lẫn `HitclubGo88.GameHost` ⇒ đỏ.
4. **Lệnh "build tất cả" khi gộp** = build `Sunwin.slnx` và `HitclubGo88.slnx`. Bài kiến trúc chạy mỗi lần gộp, nên thực tế lead build cả
   `Platform.slnx`. Lệnh ghi ở 4.6.

### 4.4 Việc C0

Mỗi việc có tiêu chí verify kèm phép đột biến. Thứ tự commit ở 4.5.

| # | Việc | Verify (hiện vật) + đột biến |
|---|---|---|
| C0.1 | **Host thành khung + host mỏng** (dòng 1, 2, 4). `Platform.GameHost` thành thư viện `Platform.GameHost.Frame` (giữ namespace, nên `deploy/scripts/load.sh:918` vẫn grep được `Platform.GameHost.Realtime.RealtimeMetricsLog`). Host mỏng `backend/<dòng>/src/<Dòng>.GameHost` chỉ có `Program.cs`, appsettings và danh sách khối. Api, Worker, Admin làm y hệt. | Golden *.sunwin.txt do host Sunwin sinh, *.hitclub.txt do host HitclubGo88 sinh, đều **0 dòng khác**. Đột biến: host HitclubGo88 bớt một khối ⇒ golden đỏ; đặt trùng AssemblyName vào một slnx ⇒ bài dòng 4 đỏ. |
| C0.2 | **Bề mặt công khai của khung**: `internal` → `public` cho các thư mục khung của bốn host (`Realtime`, `Tables`, `CardBots`, `House`, `Dual`, `Cc30`, `Live`, `Bots`…). Chụp bề mặt mỗi assembly khung (kiểu FrozenSeams, `KE-HOACH-TAI-CAU-TRUC.md` §2.7). **Analyzer**: `backend/Directory.Build.props:7-9` đặt `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`, `EnforceCodeStyleInBuild`; nhiều luật CA chỉ bắn trên API nhìn được từ ngoài (họ CA1002, CA1034, CA1051, CA1062, CA1716, CA1819, CA2227…). Vì vậy: (1) C0a **đo trước** trên nhánh nháp: đổi sang `public`, đếm chẩn đoán theo mã luật; (2) cách sửa được phép: tắt đúng các luật chỉ nói về bề mặt thư viện công khai, **khoanh trong các project `.Frame`** (`NoWarn` trong csproj hoặc `.editorconfig` của thư mục đó), mỗi luật một lý do, **gửi lead duyệt danh sách trước commit**; (3) không sửa mã để chiều analyzer trong C0.2. | Diff chỉ đổi từ khoá truy cập, cộng tệp cấu hình luật đã duyệt (script đếm: mọi dòng `.cs` đổi chỉ khác `internal`/`public`). Đột biến: đưa một kiểu khung về `internal` ⇒ build host dòng đỏ; thêm một kiểu public ⇒ bài chụp bề mặt đỏ; bỏ một luật khỏi danh sách tắt ⇒ build đỏ đúng luật đó. |
| C0.3 | **`<Dòng>.Line`** (dòng 5): phương ngữ socket (`Realtime/Dialects/*`, 6 tệp), REST (`Platform.Api/Dialects/*`, 20 tệp, gồm `configLobby` của hitclub/go88), Live đời B (`Games/Live/GenerationB`, 6 tệp), C5 (`Games/Live/C5/{Sunwin,SimmsJson}C5Dialect`), bảng zone `ZoneCommands.ForHost`/`ForGenerationB`, `Portals/`, `PortalGames`, `BalancePush`. `<Dòng>.Line` nằm **trên** các họ: Line tham chiếu họ của dòng, họ không tham chiếu Line. | Golden 0 dòng khác sau chuẩn hoá tên (dòng 8: đổi tên kiểu ở commit riêng, kèm bảng cũ → mới). Đột biến: host HitclubGo88 nạp phương ngữ Sunwin ⇒ golden đỏ; một họ tham chiếu Line ⇒ bài kiến trúc đỏ. |
| C0.4 | **Danh sách khung đọc qua DI**: `LiveRulesCatalog`, `C5BundleCatalog`, `LiveGameCatalog`, `HistoryRounds`, `ClientConfigEndpoints`, `PublicJackpots`, `JackpotPopCommand`, `LobbyEndpoints`. Mỗi khối họ đăng ký mục của mình; khung đọc `IEnumerable<T>`. `CardTableModules.cs` tách mỗi họ bài một khối. | Golden thành phần host, Api, Worker: thứ tự đăng ký có thể đổi ⇒ so theo tập (đọc diff). Bài đầu–cuối hiện có (lịch sử sảnh, cấu hình client, nổ hũ) xanh. Đột biến: bỏ đăng ký Live của một họ ⇒ bài `LiveGameCatalog` đếm 13 đỏ. |
| C0.5 | **Khung ván rời thư mục Tài Xỉu** (3.2). **Chỉ là DỜI THUẦN**: (1) dời NGUYÊN KIỂU (`LeaseTiming`, `TaiXiuMetrics`); (2) dời các HẰNG TĨNH (`RoundDriver.HandOverWait`, `HandOverGuard`, `DisposalWait`, `PausedPoll`; `TaiXiuBotOptions.DefaultChatPerMinute`; `TaiXiuPositionReader.ReadsInFlight`) sang một lớp khung, kiểu cũ tham chiếu lớp đó; (3) KHÔNG tách thân phương thức, KHÔNG dời logic; lớp `RoundDriver` (driver Tài Xỉu), `BetWriter`, `BetPlacement`, `SettleDelay`, `RevealMargin` ở lại họ Tài Xỉu; (4) hai nhóm hàm tĩnh thuần (chính sách dòng chat của `TaiXiuChatCommand`, `XengSession.ChatLine`) chỉ dời khi lead cho (Q13). Giữ tên kiểu; chỉ đổi thư mục, namespace và tham chiếu. **Danh sách đo bằng trình biên dịch**: dời mã riêng Tài Xỉu sang một project nháp; lỗi biên dịch ở họ khác chính là danh sách. Biên dịch đòi tách logic ngoài danh sách 3.2 ⇒ **DỪNG, báo lead**. | **So byte** qua bảng ánh xạ cho mọi kiểu dời (`family_step_check.py move`). **So IL** bằng ildump của B5 (mục 11): `RoundDriver`, `BetWriter` và mỗi kiểu có tham chiếu đổi, trước/sau chỉ khác ở tham chiếu tới field hay kiểu đã dời. **Giá trị từng hằng giữ nguyên** (bài đọc giá trị trước/sau). Bài `RoundDriver*`, `BetWriter*` xanh trên PG thật. Có bằng chứng máy nên soát đối kháng **một vòng đọc diff**. Đột biến: để `LeaseTiming` lại thư mục Tài Xỉu ⇒ bài "khung không nhắc họ" đỏ; đổi giá trị một hằng ⇒ bài giá trị đỏ. **Tên đầy đủ cũ** (đổi namespace thì đổi category log): `Platform.GameHost.Games.TaiXiu.{LeaseTiming,TaiXiuMetrics,RoundDriver,TaiXiuChatCommand,TaiXiuBotOptions,TaiXiuPositionReader}` và `Platform.GameHost.Games.Xeng.XengSession`. `git grep -F` trong `deploy/`, `tools/`, `e2e/`, `docs/VAN-HANH.md` ra **0 chỗ** cho cả bảy (đo 16/12, lệnh ở phụ lục). |
| C0.6 | **Đối soát theo dòng** (B2 để lại): `ReconciliationCatalog` thành danh mục của dòng; "bộ bắt buộc của platform"; hằng chung trên `LedgerReconciler`; `ClosedSwitchSql` (19 bảng ván); câu nén biết loại game; `ReconciliationReport` hết nhắc LoDe/TaiXiu. | `ReconciliationSnapshotTests` (tên phép kiểm + SQL) **0 dòng khác** cho mỗi dòng. Hai phép kiểm khai nhận trên DB test seed đủ loại: worker HitclubGo88 thiếu một bộ có dữ liệu ⇒ NOT clean. Đường tiền ⇒ soát 1–2 vòng; chạy trọn Ledger `*Reconcil*` (gồm `ReconciliationTimingTests`). |
| C0.7 | **Admin** (B3 để lại): `Platform.Admin.Frame` công khai đủ để khối admin của họ ra khỏi assembly; `AdminGameEndpoints.cs`, `CardReplays.cs` thành đường nối mỗi họ (làn cắt phần của mình). Web admin một app Vite chung suốt C (Q6). | `AdminEndpoints.frozen.txt`, `AdminServices.frozen.txt` tách theo dòng; mỗi bản 0 dòng khác sau chuẩn hoá. `admin_web_snapshot` không đổi. |
| C0.8 | **Test** (dòng 8): project test mỗi dòng theo loại (`<Dòng>.GameHost.Tests`, `.Ledger.Tests`, `.Admin.Tests`, `.Api.Tests`); đồ nghề chung (`PostgresFixture`, `TestDatabase`, `HostComposition`…) link từ platform sang dòng (R1 cho phép); golden thành phần chuyển vào test dòng; thêm golden go88 (hôm nay chưa có): sinh từ host hôm nay **trước khi tách**, host HitclubGo88 phải ra y hệt. Tách 36 tệp test nhiều làn thành mỗi họ một tệp; ba bài kiến trúc đọc thư mục thay danh sách họ. | Số bài định nghĩa (ci-record) trước = sau. Đột biến: xoá một tệp tách ⇒ số bài giảm, ci-record đỏ. |
| C0.9 | **slnx và CI** (dòng 3, 4; bốn điều kiện 4.3). | Như 4.3. |
| C0.10 | **Image và triển khai** (dòng 9, 10, 11): `backend/Dockerfile` dựng image cổng từ host HitclubGo88 (tên image vẫn `platform/*`); `service_tags.py` trỏ host HitclubGo88, đầu vào phủ `backend/hitclubgo88/**` và `backend/platform/**`; chặn `tools/vps.sh deploy`. | Lead deploy thử một cổng, `/health/version` trả đúng commit. Đột biến: bỏ `backend/hitclubgo88/` khỏi đầu vào ⇒ bài `service_tags` đỏ; `vps.sh deploy` ⇒ thoát lỗi kèm lời nhắn. |
| C0.11 | **Bài ranh giới dòng** (dòng 6), **bài giới hạn tần suất Api đời B** (dòng 7); bài "họ → họ trong một dòng chỉ theo danh sách đóng" (mục đầu: XocDia → Sicbo); bài "họ không tham chiếu `<Dòng>.Line`". | Mỗi bài một đột biến đỏ: tên cổng trong khung; tham chiếu họ → họ ngoài danh sách. |
| C0.12 | **Công cụ và danh sách**: `tools/sunwin_frozen.py` và `KE-HOACH-TAI-CAU-TRUC.md` §3.2 theo bảng 1.2; `tools/restructure_map.py` và `tools/family_step_check.py` (mục 11). | Bài và đột biến của từng công cụ (mục 11). |
| C0.13 | **Tài liệu**: §2.6 kế hoạch tổng; `THUAT-NGU.md` thêm khung, thư viện dòng, khối khai nhận; `NHAT-KY.md`. | `python -B tools/doc_refs.py` sạch. |

LoadGen tham chiếu `Games.TienLen` (`Platform.LoadGen.csproj:19`), chứa mã probe Tài Xỉu, nói dây MessagePack của Sunwin. Nó không ở platform
được sau khi TienLen dời. Lead chốt (Q10): sang `backend/sunwin/tools/` ở bước TienLen của làn B, AssemblyName giữ `Platform.LoadGen`.

### 4.5 Thứ tự commit C0, một phiên chính và một phiên phụ

Mỗi bước giữ hai cổng deploy được. Lead deploy main sau mỗi lần gộp (như nay), kiểm `/health/version`.

1. **C0a**:
   - golden go88, sinh từ host hôm nay;
   - **đo analyzer trên nhánh nháp**; lead duyệt danh sách luật tắt trong `.Frame`;
   - C0.2 bề mặt công khai;
   - C0.1 khung + host mỏng;
   - C0.8 project test dòng;
   - C0.9 slnx/CI;
   - C0.10 image.

   Golden không đổi một dòng.
2. **C0b** (phiên chính): C0.3 `<Dòng>.Line`, C0.4 danh sách qua DI, C0.7 admin, C0.11 bài, C0.12 công cụ. Commit đổi tên kiểu trong golden
   đi riêng.
3. **C0c** (phiên phụ, chạy song song với C0b sau C0a; lead đồng ý): C0.5 khung ván (dời thuần, so byte và IL, soát một vòng đọc diff) và C0.6
   đối soát (đường tiền, soát 1–2 vòng). Tách phiên để việc soát không chặn C0b. Hai phiên chạm tệp rời nhau:
   - C0b chạm `Dialects`, `ZoneCommands`, `Lobby`, `ClientConfig`, `Admin`;
   - C0c chạm `Games/TaiXiu`, `Realtime/{DatabaseGate,RealtimeMetricsLog}.cs`, `Games/Live/*`, tệp của các họ có dòng tham chiếu hằng đã dời,
     và `Reconciliation`.
4. **C0d**: tài liệu và `NHAT-KY.md`.

Các làn S, B, M, L mở khi C0 gộp xong. Làn S có thể mở sớm hơn, ngay sau C0a + C0b: nó chỉ cần khung ván của C0c ở bước dời một họ dùng
`RoundDriver`, và những bước đó xếp sau.

### 4.6 Lệnh build khi gộp

```
cd backend
export MSBUILDDISABLENODEREUSE=1
dotnet build Platform.slnx    --no-incremental -nodeReuse:false -m:2 -v q -clp:NoSummary
dotnet build Sunwin.slnx      --no-incremental -nodeReuse:false -m:2 -v q -clp:NoSummary
dotnet build HitclubGo88.slnx --no-incremental -nodeReuse:false -m:2 -v q -clp:NoSummary
```

Theo điều kiện 4, "build tất cả" là hai lệnh dòng. Lệnh `Platform.slnx` dựng test platform, gồm bài kiến trúc. Test: `dotnet test --solution
<slnx> --no-build` cho từng slnx.

## 5. Quy ước tên, bố trí project

### 5.1 Namespace

Luật R2 (`LineBoundaryTests.cs:14-15`, gốc ở `:51-52`): namespace của dòng phải bắt đầu bằng `Sunwin` hoặc `HitclubGo88`. Vì vậy "dời" cũng là
**dời + đổi namespace**. Ánh xạ theo tầng, giữ tên tầng để không trùng:

| Hôm nay | Sau C (dòng `<D>` = `Sunwin` hoặc `HitclubGo88`) |
|---|---|
| `Games.<Họ>[.X]` | `<D>.Games.<Họ>[.X]` (project luật) |
| `Platform.GameHost.Games.<Họ>[.X]` | `<D>.Games.<Họ>.GameHost[.X]` |
| `Platform.Infrastructure.Games.<Họ>[.X]` | `<D>.Games.<Họ>.Infrastructure[.X]` |
| `Platform.Protocol.<Họ>[.X]` | `<D>.Games.<Họ>.Protocol[.X]` |
| tệp của họ trong `Platform.Admin`, `Platform.Api`, `Platform.Worker`, `Infrastructure/Backoffice`, `Infrastructure/Reconciliation` | `<D>.Games.<Họ>.{Admin,Api,Worker,Backoffice,Reconciliation}` |
| `Games.<Họ>.Tests` | `<D>.Games.<Họ>.Tests` |

Bảng ánh xạ này là đầu vào của `tools/restructure_map.py` (mục 11). Cùng một bảng dùng để: so byte bản dời, bản chép; chuẩn hoá golden; tìm chỗ
còn sót tên cũ; viết lại đường trong tài liệu; rebase nhánh WIP.

Đã kiểm, không có gì tra theo tên đầy đủ của kiểu họ:
- không có khoá `Logging:LogLevel:<namespace>` trong `appsettings*.json`, `deploy/*.env.example`, compose; không có biến `Logging__`;
- `AddFilter` chỉ dùng cho `Microsoft.AspNetCore.Hosting.Diagnostics`;
- EF không có `DbSet`; `FullName` chỉ dùng cho nhãn log và lời lỗi;
- chuỗi duy nhất bị tra là category `Platform.GameHost.Realtime.RealtimeMetricsLog` (`deploy/scripts/load.sh:918`,
  `tools/staging_stand_in.py`, `tools/test_load_box.py:368`). Nó là khung, giữ namespace (dòng 2);
- `e2e/bot-admin-local.mjs:228` đọc `entry.Category` chỉ để in;
- `deploy/scripts/game-probe.py:207`, `:396` dùng tên dll `Platform.Worker.dll`, giữ nhờ AssemblyName (dòng 1);
- golden đối soát chỉ ghi tên phép kiểm và SQL, không ghi tên kiểu.

Tên lớp giữ nguyên, kể cả các kiểu mang tên Tài Xỉu hạ xuống khung ở C0.5. Lý do: C chỉ dời, nên giữ diff tối thiểu để so byte, so IL và
so golden được. Đổi tên cho gọn là việc của E.

Đường dẫn tệp của họ trong kịch bản và công cụ: 35 tệp dưới `deploy/`, `tools/`, `e2e/` ghi đường `backend/src|tests/Games.*` hay thư mục họ (đo
16/12). Phần lớn là chú thích hay nguồn trích (vd. `tools/faq-images/txmd5.json`). Một kịch bản sửa tệp theo đường:
`deploy/scripts/taixiu-server-self-test.sh:33-34` (đột biến bằng `sed` trên `backend/src/Games.TaiXiu/RoundRules.cs`). Mỗi bước họ chạy
`restructure_map.py check` trên ba thư mục đó và sửa đường trong cùng commit dời.

### 5.2 Bố trí project (Q5: luật thuần + `.Hosting`)

Mỗi họ, mỗi dòng có ba project:
- `backend/<dòng>/src/<D>.Games.<Họ>/`: luật thuần, chỉ tham chiếu `Platform.Core`; là `Games.<Họ>` dời sang;
- `backend/<dòng>/src/<D>.Games.<Họ>.Hosting/`: mọi phần còn lại, thư mục con theo tầng (`GameHost/`, `Infrastructure/`, `Protocol/`,
  `Admin/`, `Api/`, `Worker/`…). Tham chiếu project luật và các thư viện khung. RootNamespace `<D>.Games.<Họ>`;
- `backend/<dòng>/tests/<D>.Games.<Họ>.Tests/`: test luật.

Bản game là thư mục con theo `CLAUDE.md` §2 (`GameHost/LocThu`, `GameHost/Classic`).

Test của họ trong `Platform.*.Tests` hôm nay dời vào project test dòng theo loại (`<D>.GameHost.Tests/<Họ>/…`, `<D>.Ledger.Tests/<Họ>/…`).
Mỗi họ một thư mục.

`.Hosting` tham chiếu cả bốn thư viện khung, nên assembly khung đi kèm cả host không dùng nó (vd. host Admin mang theo `GameHost.Frame`). DI không
đổi, vì host chỉ đăng ký khối nó liệt kê. Chỉ ảnh publish lớn thêm vài MB. Tách `.Hosting` theo host thì thành tới 6 project mỗi họ, không đáng.

### 5.3 Số project mỗi slnx cuối C

| slnx | Hôm nay | Cuối C | Gồm |
|---|---|---|---|
| `Platform.slnx` | 72 (tất cả) | **15** | 8 nguồn (Core, Protocol, Infrastructure, 4 khung, Migrator), 7 test |
| `Sunwin.slnx` | — | **~101** | 28 họ × 3 = 84, Line, 4 host, 4 test theo loại, LoadGen (`backend/sunwin/tools/`, Q10), 7 nguồn platform được tham chiếu (để mở trong IDE) |
| `HitclubGo88.slnx` | — | **~73** | 19 họ × 3 = 57, Line, 4 host, 4 test theo loại, 7 nguồn platform |

Trong lúc C, `Platform.slnx` còn chứa `Games.*` chưa dời (4.3 điều kiện 1).

### 5.4 Thời gian build

- **Hôm nay** (đo 16/12, worktree này): `dotnet build Platform.slnx --no-incremental -nodeReuse:false -m:2` mất **96 s**, 72 project,
  0 lỗi. Lúc đo, CPU 99%, vì phiên TC đang tạo tải giả cho bài canh giờ. Số này là cận trên.
- **Ước lượng cuối C** cho "build tất cả" (ba slnx, `--no-incremental`):
  - khoảng 180 lượt dựng project (platform dựng lại ở mỗi slnx);
  - mã C# ~1,15 triệu dòng, ~1,4 lần hôm nay (bản chép trừ phần tỉa);
  - nếu thời gian theo khối mã: ~135 s; nếu theo số project: ~230 s.
- **Đo lại** sau C0a (cùng lệnh, ghi kèm tải) và sau họ hai dòng đầu tiên. Ngưỡng là 2 lần hôm nay, tức **192 s** ở tải tương đương.
- **Vượt ngưỡng thì có hai phương án**:
  - (a) `build-all.proj` (traversal) dựng hai slnx dòng trong một lần MSBuild: project platform chung chỉ dựng một lần;
  - (b) gộp luật + `.Hosting` của các họ nhỏ (dưới ~60 tệp) thành một project. Mất đồ thị tham chiếu canh luật thuần, nên phải thêm bài kiến
    trúc đọc nguồn thay thế.

  Đề xuất (a) trước, vì không đổi bố trí.

### 5.5 Thời gian test

Số đã ghi (không chạy lại):

| Bộ | Thời gian | Nguồn |
|---|---|---|
| `SocketGatewayTests.Aviator.cs` (bài gateway Aviator, chạy một mình) | khoảng 40 phút | `docs/NHAT-KY.md:8781` |
| `Platform.GameHost.Tests` lớp BanCa (42–55 bài) | 17–21 phút | `docs/nhat-ky/2026-11.md:10805`, `:10876`, `:10913` |
| `Platform.Ledger.Tests` BanCa + mọi `*Reconcil*` + `LiveMigrationTests` + `TaiXiuMd5*` (519 bài) | 9 phút | `docs/NHAT-KY.md:1334` |
| Ledger `*Reconcil*` trọn (350 bài) | 3 phút | `docs/NHAT-KY.md:2764` |
| năm lớp test sổ cái | ~10 phút | `docs/nhat-ky/2026-11.md:11392` |

Chưa có số ghi cho một lượt CI trọn.

Ước lượng sau C:
- bản chép HitclubGo88 mang 822 tệp test (190 nghìn dòng) của 19 họ hai dòng. Trước khi tỉa, phần test của các họ đó chạy **hai lần**, mỗi dòng
  một lần;
- tỉa bớt nhiều ở đúng các bộ dài nhất: Aviator HitclubGo88 chỉ giữ 2506, nên bài socket của Sun Phụng 506 đi theo bản tỉa; BanCa chỉ giữ Hải
  Thần, nên bài Thiềm Thừ đi theo bản tỉa;
- vì vậy một lượt "test mọi dòng" ước khoảng **1,5–1,8 lần** phần test của 19 họ hôm nay. Phần platform và 9 họ chỉ Sunwin không tăng.

Chính sách:
- **test của bản tỉa đi cùng bản tỉa**: commit tỉa (6.2) xoá luôn test của bản bị tỉa khỏi bản chép HitclubGo88. Bài test không bao giờ ở lại
  để kiểm mã đã xoá;
- **CI theo phạm vi** ở D4 (bảng ranh giới, dòng 15) giới hạn lượt chạy theo dòng: đổi chỉ trong `backend/hitclubgo88/**` thì không chạy test
  Sunwin. Từ C0 tới D4, CI chạy mọi dòng (4.3);
- làn chạy bộ test của họ mình; lead không chạy lại bộ dài làn đã chạy (theo cách làm hiện có). Bộ dài (Aviator, BanCa) chạy một mình với hạn
  thời gian riêng.

## 6. Mỗi họ: dời, chép, tỉa

### 6.1 Họ chỉ Sunwin: một commit

Commit **dời**: `git mv` sang `backend/sunwin/…` theo 5.2, đổi namespace theo 5.1, sửa danh sách khối của host Sunwin. Host HitclubGo88 bỏ
khối đó trong cùng commit, vì nó không tham chiếu được dòng kia.

Golden:
- `*.sunwin.txt` chỉ đổi tên;
- `*.hitclub.txt` chỉ **bớt** dòng của họ (6.3).

### 6.2 Họ hai dòng: ba commit (Q3)

1. **Chép** sang `backend/hitclubgo88/…` từ `backend/src` (nguồn chưa dời), đổi namespace `HitclubGo88.*`, trỏ host HitclubGo88 sang bản chép.
   Chép trước để host HitclubGo88 không lúc nào thiếu họ.
2. **Dời** bản gốc sang `backend/sunwin/…` bằng `git mv` (lịch sử ở lại Sunwin), đổi namespace `Sunwin.*`, trỏ host Sunwin sang.
3. **Tỉa** bản HitclubGo88: chỉ xoá tệp và thư mục của các bản không có dây đời B, sửa chỗ đăng ký; không sửa mã chung. Commit ghi danh sách tệp
   bỏ, kèm lý do. Bản dính lẫn trong tệp chung thì để nguyên, ghi vào danh sách việc của E.

Verify từng commit:
- commit 1 và 2: `tools/family_step_check.py` khẳng định mỗi tệp đích **giống byte** với tệp nguồn sau khi áp bảng ánh xạ namespace (5.1).
  Như vậy được phép khác cả ở tên đầy đủ trong mã (vd. `global::Games.XocDia.C5Jackpot…`, `C5GameOptions.cs:79`), không chỉ ở dòng
  `namespace`/`using`;
- commit 3 xem 6.3.

Host Sunwin giữ nguyên tập đăng ký tới E (Q4). Bản Sunwin còn mã đời B, ghi ở cột cuối bảng 6.4.

### 6.3 Golden HitclubGo88 khi bỏ khối

Lead đặt verify: golden HitclubGo88 không đổi chứng minh không bỏ nhầm thứ đang dùng. Nhưng hôm nay host phục vụ hai cổng **đăng ký mọi khối**,
kể cả cc30, Dual, nhà: 117 dòng của `gamehost.hitclub.txt` nhắc chúng, ví dụ `/socket.io/` cc30 và `GET /cc30/…`. Nên khi bỏ một bản chỉ Sunwin
(6.1, hoặc commit 3 ở 6.2), golden HitclubGo88 **phải** bớt dòng. Phép kiểm thay thế:

- golden HitclubGo88 (thành phần GameHost, Api, Worker, admin) **không thêm dòng nào**;
- mỗi dòng bị bớt phải nhắc một kiểu khai báo trong tệp đã xoá, hoặc một route hay khoá theo gid của bản đã bỏ. `family_step_check.py trim`
  kiểm điều này, in số dòng đã đối chiếu và đòi thấy ít nhất một dòng biết trước;
- **bảng zone và route của phương ngữ SimmsJson không đổi một dòng** (`ZoneCommands.ForGenerationB`, `/gw/…`). Đây là bằng chứng "không bỏ
  thứ đang dùng";
- đột biến: xoá thêm một tệp của bản giữ lại ⇒ bảng zone hoặc golden đổi ngoài tập cho phép ⇒ đỏ.

### 6.4 Bản giữ, bản tỉa của 19 họ hai dòng

| Họ | HitclubGo88 giữ | Tỉa ở commit 3 (không có dây đời B) | Phần đời B còn trong bản Sunwin, bỏ ở E |
|---|---|---|---|
| Aviator | 2506 Classic | 506 Sun Phụng (Dual) | 2506 |
| Baccarat | 324, 328 (C5) | 420 Kim Tài (cc30) | — (dây C5 đời B ở `HitclubGo88.Line`) |
| BanCa | 2400 (`HaiThan`) | 400 (`ThiemThu`), `SunwinBanCaDialect` | `HaiThan`, `SimmsJsonBanCaDialect` |
| BauCua | 323 (C5) | 16 Lộc Thú (Dual), 12 Classic | — |
| Lieng | 2005 | 5, nếu tách được theo tệp (Q11) | 2005 |
| MauBinh | 2004 | 4, nếu tách được theo tệp (Q11) | 2004 |
| Phom | 2008 | 8, nếu tách được theo tệp (Q11) | 2008 |
| Poker | 6 | 426 AOF (cc30) | nhánh `TableWireKind.GenerationB` |
| RongHo | 320 (C5) | 507 (Dual) | — |
| Roulette | 435 (C5) | 427 (cc30) | — |
| SamLoc | 2002 | 2, nếu tách được theo tệp (Q11) | 2002 |
| Sicbo | 322 (C5) | 407 (cc30) | — |
| Slots | 199, 2202, 2204 | 219, 205, 217, 218, 10 slot cc30 | 2202, 2204, dây SimmsJson của slot |
| TaiXiu | 100, 2100 MD5, 2305 Live Lớn Nhỏ, 327 JP (C5) | 305 Live (Dual) | `Md5`, `LiveBigSmall`, dây SimmsJson |
| TienLen | 2001, 3001 | 1, nếu tách được theo tệp (Q11) | 2001, 3001 |
| TrenDuoi | 206 | — | dây đời B |
| Volta | 313 | 325 Balance (không có dây đời B) | `VoltaClassicSimmsJson*` |
| XiTo | 2007 | 7, nếu tách được theo tệp (Q11) | 2007 |
| XocDia | 2306 (Live đời B), 321 (C5), Classic 9 (Q9) | 14 Tứ Linh (Dual), 306 Live (Dual), 329 C5 JP | `LiveSevenGates` 2306 |

XocDia 2009 SevenGates (XB, nhánh `portal/cards2-xocdia-xc`) được dựng trên bàn, mức, lịch và bảng trả của Classic 9 (bản nhà). Lead chốt (Q9):
bản HitclubGo88 giữ Classic 9 nguyên vẹn. Sau D, nhánh XB/XC rebase bằng `restructure_map.py patch`, không phải chép lại. Khung nhà vì vậy ở lại
platform.

**Danh sách việc của E** (bước C ghi, không làm):
- dây phòng nhà `ws_bc` trong host HitclubGo88 là dây chết: client cổng không nối tới;
- phần đời B còn trong bản Sunwin (cột cuối bảng trên);
- bản Sunwin dính trong tệp chung mà commit tỉa không bỏ được (Q11);
- tên kiểu mang tên Tài Xỉu đã hạ xuống khung (5.1).

## 7. Chia làn

### 7.1 Bốn làn

C0 làm trước (4.5). Sau đó bốn làn chạy song song, mỗi làn một phiên, một worktree, một PG test riêng. Lệnh `lanes` chứng minh tệp của các họ
rời nhau: "files in two lanes: 0".

| Làn | Họ, theo thứ tự | Tệp dời | Ghi chú thứ tự |
|---|---|---|---|
| **S** chỉ Sunwin | SunRong, Qilin, Xeng, CoUp, Chan, Keno, XiDach, Blackjack, LoDe, Aviator | 649 | Chan mang khối worker (`Platform.Worker/Program.cs:87`); Blackjack dùng khung nhà; LoDe chạm `ReconciliationReport` (đã nối ở C0.6); Aviator cuối, là họ hai dòng duy nhất của làn |
| **B** bàn bài | XiTo, Lieng, SamLoc, TienLen, MauBinh, Phom, Poker | 467 | TienLen kéo theo LoadGen (Q10); Poker cuối vì có AOF cc30 |
| **M** mini + Bắn Cá | TrenDuoi + Slots (một bước, cắt vòng 3.3), BanCa, TaiXiu | 632 | TaiXiu cuối: nhận các bài khung dùng Tài Xỉu (3.5) |
| **L** Live/C5 + nhà cái | Volta, RongHo, Roulette, Sicbo, Baccarat, BauCua, XocDia | 728 | Volta đầu (đường nối relay Live); Sicbo trước BauCua và XocDia; XocDia cuối, lớn nhất |

**Cuối C**, một commit của lead hoặc làn xong sau cùng:
- dời khung cc30 và Dual sang `backend/sunwin/` khi mọi bản dùng chúng đã ở đó;
- khung nhà ở lại platform, vì bản HitclubGo88 giữ Classic 9 (Q9).

### 7.2 Tệp chung, xếp hàng

C0 đổi mỗi danh sách nhiều họ thành "một dòng mỗi họ". Vì vậy các làn chỉ thêm hoặc bớt dòng của mình ở:
- `Program.cs` của bốn host mỗi dòng;
- `<Dòng>.Line` (phương ngữ, bảng zone, danh sách khai nhận);
- `.slnx`;
- golden thành phần, golden admin;
- danh sách họ → họ của bài kiến trúc.

Lead gộp lần lượt, làn sau rebase và sinh lại golden. Golden sinh lại chỉ được khác đúng phần của họ mình (`family_step_check.py`).

Các tệp platform đang nhắc họ của nhiều làn (`lanes` liệt kê 13 tệp nguồn, 23 tệp test) đều được C0 xử lý (3.4, 3.5). Khi C0 xong, `lanes` in danh
sách đó rỗng. Đây là điều kiện mở bốn làn.

### 7.3 Nhánh WIP đang dừng

Các nhánh này sửa tệp mà C sẽ dời:
- `portal/cards2-xocdia-xc` (XB, XC);
- `portal/slot-lon-2204`;
- `portal/cardtable-db-clock`;
- nhánh Phỏm `8b79d220`;
- `portal/p4b-on-x2` của Bắn Cá.

Chúng rebase sau D bằng `tools/restructure_map.py patch`, công cụ viết lại đường và namespace trong bản vá (mục 11). Phần Sunwin của các nhánh
thì không còn đích nữa: Sunwin đứng yên. Phiên mở lại nhánh chọn chép vào dòng HitclubGo88.

## 8. Verify mỗi họ

Mỗi bước họ, trước khi trình lead:

- **Build** `Sunwin.slnx` và `HitclubGo88.slnx` 0 lỗi, 0 cảnh báo (`TreatWarningsAsErrors`).
- **Test** của họ xanh ở cả hai dòng: luật, `<D>.GameHost.Tests/<Họ>`, `<D>.Ledger.Tests/<Họ>` trên PG thật, gồm các lớp `RoomHost` (bài học XB
  15/12: thiếu gid trong `Versions` làm chết host test).
- **`family_step_check.py`**:
  - `copy`/`move`: so byte qua bảng ánh xạ, in số tệp đã so;
  - `trim`: danh sách tệp bỏ, golden chỉ bớt đúng phần.
- **Golden**: chuẩn hoá tên bằng bảng ánh xạ rồi diff.
  - Sunwin: **0 dòng**.
  - HitclubGo88: theo 6.3.
  - Đột biến: thêm hoặc bớt một khối ⇒ diff sau chuẩn hoá khác 0.
- **Đối soát**: `ReconciliationSnapshotTests` của mỗi dòng 0 dòng khác (không có tên kiểu). Hai phép kiểm khai nhận xanh trên DB test seed đủ
  loại. Đột biến: bỏ bộ của họ khỏi worker dòng ⇒ NOT clean.
- **Khai nhận** (dòng 12): khối của họ có trong `LineClaims.All` của mỗi dòng có họ. Bài "không trùng tên trong một dòng" xanh.
- **Kiến trúc**: `LineBoundaryTests`, FrozenSeams, chụp bề mặt khung, bài họ → họ xanh. `game_families.py strays` không còn tệp platform nhắc
  họ này.
- **`tools/sunwin_frozen.py <từ>..<tới>`** (Q12): exit 1, liệt kê đúng tệp Sunwin của họ. Chủ dự án đã duyệt tái cấu trúc, nên lead không hỏi
  lại từng họ: lead đối chiếu danh sách với `game_families.py list <Họ>` và kết quả `family_step_check.py move` (như đã làm ở B1–B3). Lệch ⇒
  dừng, hỏi chủ.
- **Chạy được**: game-probe trên cổng thử local (genb-local) cho bản HitclubGo88 của họ có dây. Sunwin chỉ cần build xanh (kế hoạch tổng §4 C).
  Họ chỉ Sunwin không cần game-probe.

Chi phí test, theo cách chủ dự án đã chốt: đột biến chỉ làm ở chốt kiểm mới và mã tiền (C0.5, C0.6, các công cụ), không đột biến lại mỗi họ. Làn chạy bộ
test của họ mình; lead không chạy lại bộ dài làn đã chạy.

## 9. Ước lượng, rủi ro

| Phần | Ước lượng | Vì sao |
|---|---|---|
| C0a | 3–4 ngày | khung + host mỏng + bề mặt + test dòng + CI; golden phải 0 dòng khác |
| C0b | 4–5 ngày | Line, danh sách qua DI, admin, bài |
| C0c (song song với C0b) | 3–4 ngày | khung ván (dời thuần, một vòng đọc diff) + đối soát (1–2 vòng) |
| Làn S | 4–5 ngày | 10 họ, 9 họ chỉ dời |
| Làn B | 4–5 ngày | 7 họ bài, cùng khung bàn |
| Làn M | 7–8 ngày | Slots lớn nhất, vòng Slots/TrenDuoi, Tài Xỉu cuối |
| Làn L | 7–8 ngày | XocDia, Live/C5 |
| Cuối C | 1 ngày | dời cc30/Dual, sửa `ILiveRules` |

Tổng khoảng **4 tuần**: C0 ~1,5–2 tuần, bốn làn song song ~1,5–2 tuần. Kế hoạch tổng ước 2–3 tuần. Phần lệch đến từ khung ván trong thư mục Tài
Xỉu (3.2), bề mặt công khai và việc tách test.

Rủi ro:
- **C0.2 mở rộng bề mặt platform rất nhiều** (khoảng 1.600 kiểu). Đổi lại: chụp bề mặt, rồi thu hẹp dần ở E.
- **Analyzer bắn trên bề mặt công khai mới.** `latest-recommended` cộng `TreatWarningsAsErrors` có thể ra cả nghìn lỗi CA khi ~1.600 kiểu thành
  `public`. Đỡ: đo trước ở C0a; chỉ tắt luật về bề mặt thư viện, khoanh trong `.Frame`, lead duyệt danh sách; không sửa mã ở C0.2.
- **C0.5 chạm đường lease.** Đỡ: chỉ dời thuần; so byte, so IL, giữ giá trị hằng; biên dịch đòi tách logic ⇒ dừng, báo lead.
- **Thời gian test tăng** vì bản chép HitclubGo88 mang test của 19 họ (5.5). Đỡ: test của bản tỉa đi cùng bản tỉa; CI theo phạm vi ở D4; bộ dài
  chạy một mình với hạn riêng.
- **Đối soát dòng thiếu bộ ⇒ "sạch giả"**. Phép kiểm khai nhận trên DB seed đủ loại, có đột biến.
- **Golden HitclubGo88 bớt dòng** dễ che một lần bỏ nhầm. Đỡ bằng 6.3 (bảng zone đời B không đổi, mỗi dòng bớt phải truy được về tệp đã xoá).
- **Bản chép tăng thời gian build và test** (5.4). Có ngưỡng, có phương án.
- **Các làn rebase golden nhiều lần**. C0 biến danh sách thành một dòng mỗi họ; công cụ kiểm golden sinh lại chỉ khác phần của họ.
- **Nhánh WIP dừng sẽ xung đột khi mở lại** (7.3). Có `restructure_map.py patch`.

## 10. Quyết định và câu hỏi còn mở

### 10.1 Lead đã trả lời (16/12)

| Q | Quyết định | Ở đâu trong plan |
|---|---|---|
| Q1 | C0 làm phần mã của D1. Bảng ranh giới C0/D thống nhất với PD | 4.2 |
| Q2 | Aviator, MauBinh, Phom chép ngay ở C | 1.2, 6.4 |
| Q3 | Chép nguyên khối + đổi namespace, có script so byte; rồi một commit chỉ xoá các bản không dùng, có danh sách và lý do | 6.2, 6.3 |
| Q4 | Host Sunwin giữ nguyên tập đăng ký tới E | 6.2 |
| Q5 | Luật thuần + `.Hosting`; nêu số project, thời gian build, ngưỡng 2 lần | 5.2–5.4 |
| Q6 | Một app Vite chung suốt C; dựng theo dòng ở D4 | C0.7, dòng 16 |
| Q7 | Không dời SQL; migration mới đi luồng nền tới D3 | 2.3, dòng 13 |
| Q8 | Số đếm + quy tắc + lệnh tái lập, lệnh là script trong `tools/`; quyết `oldpaths.py`/`docpaths.py` | 2.1, 11 |
| Q9 | Bản HitclubGo88 giữ XocDia Classic 9 (XB/XC dựng trên nó); khung nhà ở lại platform; dây `ws_bc` trong host HitclubGo88 vào danh sách E | 3.6, 6.4, 7.1 |
| Q10 | LoadGen sang `backend/sunwin/tools/` ở bước TienLen, AssemblyName giữ | 4.4, 5.3, 7.1 |
| Q11 | Tỉa các bản bàn Sunwin khỏi bản chép HitclubGo88 nếu tách được theo tệp; dính trong tệp chung thì để E | 6.4 |
| Q12 | Lead đối chiếu `sunwin_frozen.py` với `game_families.py list` + `family_step_check.py move`, không hỏi chủ từng họ; lệch ⇒ dừng, hỏi chủ | 8 |
| Q13 | Cho dời **nguyên thành viên tĩnh thuần** (thân không đổi một byte, không đọc trạng thái, không phụ thuộc họ): chính sách dòng chat của `TaiXiuChatCommand` sang lớp khung chat, `XengSession.ChatLine` sang khung cc30; lớp cũ gọi lớp mới. Verify như mọi dời ở C0.5 (so byte từng thành viên, so IL). Thành viên nào đòi sửa thân ⇒ DỪNG, báo lead | 3.2, 3.3, 4.4 (C0.5), 10.2 |

Lead soát bản đủ (16/12) và yêu cầu bốn sửa, đã làm trong plan:
- C0.5 chỉ là dời thuần, có so byte, so IL, giữ giá trị hằng; soát một vòng đọc diff (3.2, 4.4);
- C0.2 đo analyzer trước, chỉ tắt luật bề mặt thư viện trong `.Frame`, lead duyệt danh sách (4.4, 9);
- thời gian test, không chỉ build (5.5, 9);
- lý do giữ tên lớp không phải `CLAUDE.md` §7 (5.1).

### 10.2 Còn mở, cần lead

Không còn câu mở: Q13 lead đã quyết ngày 16/12 (bảng 10.1, cho dời). Phần dưới giữ lại để biết vì sao có quyết định đó.

- **Q13: hai nhóm hàm tĩnh thuần trong khung ván.** Đọc mã để viết C0.5 thì thấy hai thứ không phải "kiểu" hay "hằng":
  - **chính sách dòng chat** của `TaiXiuChatCommand`: `Line`, `Showable`, các hàm riêng `IsFiller`, `IsBidiControl`, `IsDefaultIgnorable` và các
    hằng của chúng (`TaiXiuChatCommand.cs:23-61`, `:106-197`). 13 họ, `CardTableHosting` và `LivestreamChat` gọi `Line` (30 chỗ). Phần thực thể
    của lớp (xử lý lệnh chat Tài Xỉu) phụ thuộc `ITaiXiuChat`, `ITaiXiuWire`, `TaiXiuMessages`, nên lớp không dời nguyên được;
  - **`XengSession.ChatLine`** (`Platform.GameHost/Games/Xeng/XengSession.cs:336-354`): CoUp, XiDach, Poker AOF gọi. Chỉ dùng `Cc30Wire` và
    `TaiXiuChatCommand.Line`.

  Đề xuất: cho phép dời **nguyên thành viên tĩnh thuần**: thân không đổi một byte, không đọc trạng thái, không phụ thuộc gì của họ. Nhóm thứ nhất
  sang một lớp khung chat, nhóm thứ hai sang khung cc30. Lớp cũ gọi lớp mới. Verify như mọi dời ở C0.5: so byte từng thành viên, so IL.

  Không cho thì C0.5 dừng ở hai chỗ này, và hệ quả là:
  - Tài Xỉu không rời platform được, vì khung (`CardTableHosting`, `LivestreamChat`) gọi `TaiXiuChatCommand.Line` mà platform không được tham
    chiếu dòng;
  - nếu Tài Xỉu vẫn dời, 13 họ ở mỗi dòng phải tham chiếu họ Tài Xỉu của dòng đó (họ → họ). Bước Tài Xỉu cuối làn M khi ấy sửa tệp của ba làn kia.

## 11. Công cụ

| Công cụ | Trạng thái | Làm gì | Bài + đột biến |
|---|---|---|---|
| `tools/game_families.py` | **có**, commit cùng plan | `count`, `list`, `strays`, `lanes` (mục 2) | `tools/test_game_families.py`, 14 bài. Đột biến đã chạy trên bản sao, cả ba đỏ đúng bài: bỏ lookahead của quy tắc tên ⇒ `Channel.cs` thành Chan; bỏ bí danh Slots ⇒ MiniSlot rơi khỏi Slots; `missing_families` trả rỗng ⇒ bài danh sách cũ đỏ |
| `tools/restructure_map.py` | C0.12 | đọc **một bảng ánh xạ** (tiền tố đường cũ → mới của B5 và của từng họ; namespace cũ → mới, 5.1; tham chiếu thành viên đã dời ở C0.5, vd. `RoundDriver.HandOverWait` → lớp khung). Lệnh: `check` (còn sót tên hay đường cũ, theo nhóm tệp), `docs` (viết lại đường trong tài liệu sống, bỏ qua lịch sử), `golden` (chuẩn hoá tên), `patch` (viết lại bản vá cho nhánh WIP) | bài nhỏ cho từng lệnh; đột biến: bỏ một dòng khỏi bảng ⇒ `check` còn sót ⇒ đỏ |
| `tools/family_step_check.py` | C0.12 | `copy`, `move`: so byte qua bảng ánh xạ; `trim`: danh sách tệp bỏ, golden chỉ bớt dòng truy được về tệp đã xoá, bảng zone đời B không đổi | đột biến: sửa một ký tự ngoài namespace ở bản chép ⇒ đỏ; xoá thêm tệp của bản giữ ⇒ đỏ |
| ildump (của B5) | bằng chứng của gói B5, không ở repo; trên máy làm việc ở `H:\restructure-b5-tools\`, README trong đó ghi đủ lệnh và cách đọc | chương trình C# đọc assembly bằng `System.Reflection.Metadata` (không dùng ilspycmd: bản đang cài không đọc được .NET 10). Lệnh: `dotnet …/ildump/bin/Release/net10.0/ildump.dll [--values|--pdb] <a.dll> … > dump.txt`; quy trình đóng gói ở `build-release.sh` (Release, `--no-incremental`, tắt SourceLink, `PathMap` đưa cây hai bên về cùng tên) và `compare.sh before.txt after.txt <out>`. C0.5 tự viết `PathMap` cho bố cục của mình. **C0.5 đổi namespace** nên tên kiểu và mọi TypeRef/MemberRef tới kiểu đã dời đều khác trong dump: chuẩn hoá tên bằng bảng ánh xạ của `restructure_map.py` trước khi diff, rồi giải thích mọi dòng còn lại | ba loại khác "không do mã" B5 đã gặp: namespace điểm vào xunit, bộ sinh LoggerMessage không tất định (đối chứng: dựng bản trước hai lần), PDB nhúng mã sinh nên MVID khác |

Về `oldpaths.py` và `docpaths.py` của B5 (Q8). B5 cho biết:
- hai công cụ chỉ **kiểm**, không viết lại;
- regex viết cứng cho B5;
- không có bài test;
- theo lead, chúng là bằng chứng của gói B5, không vào `tools/`.

Quyết định: **không đưa hai tệp đó thành công cụ thường trực**. `restructure_map.py` thay chúng:
- nhận ý của `docpaths.py` (tìm đường treo trong tài liệu sống, bỏ qua lịch sử);
- thay regex viết cứng của `oldpaths.py` bằng bảng ánh xạ, thêm tiền tố của B5 làm dòng đầu.

Công cụ giữ tới hết E, rồi xoá.

## Phụ lục: lệnh tái lập

Từ gốc repo:

```
python -B tools/game_families.py count              # bảng mục 2.2 (cột theo vùng)
python -B tools/game_families.py list XocDia        # tệp của một họ
python -B tools/game_families.py strays             # 178 tệp platform nhắc họ (mục 3.4, 3.5)
python -B tools/game_families.py lanes              # bốn làn rời nhau + tệp xếp hàng (mục 7)
python -B -m unittest tools.test_game_families
```

Số đo prod ở 1.4 do lead chạy, chỉ đọc:

```
SELECT game_id, open, changed_at FROM game.game_switch ORDER BY game_id;                 -- ba database
SELECT reference_kind, count(*) FROM ledger.transaction GROUP BY 1 ORDER BY 1;           -- Hitclub, Go88
```

Thời gian build ở 5.4: lệnh ở 4.6 (chỉ dòng `Platform.slnx`), chạy trong `backend/`, ghi kèm tải CPU lúc bắt đầu.

Tên đầy đủ cũ của các kiểu C0.5 đụng tới (4.4, C0.5), mỗi tên ra 0 chỗ ngày 16/12:

```
for n in Platform.GameHost.Games.TaiXiu.LeaseTiming Platform.GameHost.Games.TaiXiu.TaiXiuMetrics \
         Platform.GameHost.Games.TaiXiu.RoundDriver Platform.GameHost.Games.TaiXiu.TaiXiuChatCommand \
         Platform.GameHost.Games.TaiXiu.TaiXiuBotOptions Platform.GameHost.Games.TaiXiu.TaiXiuPositionReader \
         Platform.GameHost.Games.Xeng.XengSession; do
  printf '%s %s\n' "$(git grep -n -F "$n" -- deploy tools e2e docs/VAN-HANH.md | wc -l)" "$n"
done
```

Đường tệp họ trong kịch bản và công cụ (5.1): `git grep -l -E "backend/(src|tests)/Games\.|backend/src/Platform\.(GameHost|Infrastructure|Protocol)/(Games/)?[A-Z][A-Za-z]+/" -- deploy tools e2e ':!tools/game_families.py' ':!tools/test_game_families.py' | wc -l` (35).
