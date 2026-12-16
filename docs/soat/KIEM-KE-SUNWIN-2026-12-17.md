# Kiểm kê: phần chỉ Sunwin trong `C:/Hitclubgo88` (main 745c2641, đọc ngày 2026-12-17)

Chỉ đọc. Không sửa, build, test hay commit gì. Đường dẫn tương đối tính từ `C:/Hitclubgo88/`; `src/` nghĩa là `backend/src/`.

**Cách đếm.** Số tệp/dòng đếm theo khớp đường dẫn (scratchpad `buckets.py` → `buckets.txt`), nên là **ước lượng**:
- tệp dùng chung (danh mục, `AdminGameEndpoints.cs`, `Program.cs`…) không được tính;
- số tệp có gồm tài sản tĩnh của admin (`aw-public`, 0 dòng).

**Ký hiệu vùng:**

| Ký hiệu | Đường dẫn |
|---|---|
| rules | `src/Games.<Họ>` |
| gamehost | `src/Platform.GameHost/Games/<Họ>/<Bản>` |
| protocol | `src/Platform.Protocol/<Họ>` |
| infra | `src/Platform.Infrastructure/Games/<Họ>` |
| reconcile | `Reconciliation/LedgerReconciler.<Họ>.cs` |
| backoffice | trang trong `Platform.Infrastructure` cho admin |
| aw-src / aw-public | `src/Platform.Admin/web/src` / `web/public` |
| mig-sql / mig-ef | `Persistence/Sql/V*.sql` / `Persistence/Migrations` |
| GH-T / Id-T / Ledger-T / Arch-T | `backend/tests/Platform.GameHost.Tests` / `.Identity.Tests` / `.Ledger.Tests` / `.Architecture.Tests` |
| e2e, tools, docs | cùng tên ở gốc repo |

**Phân loại:**
- **KEEP**: bản Sunwin mà cổng dùng nguyên.
- **PORTAL-VERSION**: bản riêng của cổng, mã chuẩn 2000/3000 + gid.
- **SUNWIN-ONLY**: chỉ Sunwin dùng.
- **SHARED-BASE**: bản Sunwin mà mã của nó đang làm nền cho bản cổng giữ lại.

Một bản có thể vừa SUNWIN-ONLY vừa SHARED-BASE.

**Công tắc** lấy theo lời giao việc: 80 công tắc trong DB cổng. Đang MỞ: 6 100 199 206 313 320 321 322 323 324 328 435 2004 2005 2007 2008 2009 2100 2202 2204 2303 2422 2506. Không bản SUNWIN-ONLY nào đang mở.

**Ô sảnh** lấy từ hai tệp:
- `src/Platform.Api/Dialects/SimmsJson/Lobby/go88.configLobby.json` (viết tắt `G:`);
- `…/hitclub.configLobby.json` (viết tắt `H:`).

**Tuyến đời B** lấy từ `src/Platform.GameHost/Realtime/Dialects/SocketDialects.cs` (viết tắt `SD:`).

---

## 1. Bảng theo từng bản game

### 1.1 Nhà cái, mini, Lô Đề, Keno

| Họ | gid | Tên | Ô sảnh G / H | Tuyến đời B | Công tắc | Phân loại | Bằng chứng |
|---|---|---|---|---|---|---|---|
| TaiXiu | 100 | Tài Xỉu (Classic) | `vgmn_100` G:313 / H:318 | `TaiXiuClassicSimmsJsonWire` SD:278; `TaiXiuClassicCommands` SD:292 | MỞ | KEEP | docs/README.md:102; V012 |
| TaiXiu | 2100 | Tài Xỉu MD5 | `vgmn_101` G:344 / H:356 | `AddPortalGames` SD:97; `WireDialect.cs:56-62` | MỞ | PORTAL-VERSION | docs/README.md:103; V581 |
| BauCua | 16 | Bầu Cua Lộc Thú | không có (gid 14 ở cổng là FourReels) | không | đóng | SUNWIN-ONLY + SHARED-BASE (xem §6) | docs/README.md:104; V021 |
| BauCua | 12 | Bầu Cua thường (Classic) | không có | không | đóng | SUNWIN-ONLY + SHARED-BASE (xem §6) | docs/README.md:104; V028 |
| BauCua | 2012 | Bầu Cua FourReels | `vgcg_14` G:371 / H:390 | `SimmsJsonHouses` SD:172 | đóng | PORTAL-VERSION | docs/README.md:106; V640 |
| BauCua | 3012 | Bầu Cua Bonus | `vgmn_97`, không có trong configLobby.json; client `BAUCUA_BONUS=97` (docs/cong/go88/README.md:141) | `AddPortalGames` SD:101 | đóng | PORTAL-VERSION | docs/README.md:105; V710 |
| XocDia | 14 | Xóc Đĩa Tứ Linh | không có (ô `vgcg_14` là của 2012) | không | đóng | SUNWIN-ONLY | docs/README.md:107; V023 |
| XocDia | 9 | Xóc Đĩa thường (Classic) | `vgcg_9` G:263 / H:261, nhưng được ánh xạ sang 2009 | không (SD:171 trỏ sang 2009) | đóng | SUNWIN-ONLY + **SHARED-BASE** (2009 dùng kiểu Classic) | docs/README.md:107; V027 |
| XocDia | 2009 | Xóc Đĩa SevenGates | `vgcg_9` | `SimmsJsonHouses` SD:171 | MỞ | PORTAL-VERSION | docs/README.md:108; V585 |
| Sicbo | 407 | Sicbo (cc30) | `vgcg_12` không có ở G và H; Go88 không có scene (docs/cong/go88/README.md:97) | không | đóng | SUNWIN-ONLY (chưa chắc, xem §7) | docs/README.md:109; V014 |
| RongHo | 507 | Rồng Hổ | không có | không | đóng | SUNWIN-ONLY | docs/README.md:110; V100 |
| Baccarat | 420 | Baccarat Kim Tài | không có (ô Ktek `R3997` G:612 không trỏ về 420, xem §7) | không | đóng | SUNWIN-ONLY | docs/README.md:111; V150 |
| Roulette | 427 | Roulette 3D | không có | không | đóng | SUNWIN-ONLY | docs/README.md:112; V190 |
| Xeng | 404 | Xèng | không có | không | đóng | SUNWIN-ONLY | docs/README.md:113; V250 |
| Keno | 415 | Keno (cc30) | không có | không | đóng | SUNWIN-ONLY | docs/README.md:114; V240 |
| Keno | 2415 | Keno 20/80 | `vgkn_1003` G:153 / H:151 | `AddPortalGames` SD:99 | đóng | PORTAL-VERSION | docs/README.md:115; V690 |
| SunRong | 501 | Sun Rồng | không có | không | đóng | SUNWIN-ONLY | docs/README.md:116; V230 |
| Qilin | 508 | Kỳ Lân | không có | không | đóng | SUNWIN-ONLY | docs/README.md:117; V290 |
| Aviator | 506 | Aviator Sun Phụng | không có | không | đóng | SUNWIN-ONLY + **SHARED-BASE** (`AviatorVersions` dùng `SunPhungRules`) | docs/README.md:118; V200 |
| Aviator | 2506 | Aviator Classic | `vgmn_221` G:831 / H:888 | `AddAviatorClassicWire` SD:286 | MỞ | PORTAL-VERSION | docs/README.md:119; V573 |
| LoDe | 302 | Lô Đề (Classic) | `vgld_1005` G:708 / H:754 | **chưa có**: REST `/lotte/*` chưa làm (docs/cong/go88/HOP-DONG-LO-DE.md:500) | đóng | KEEP (đã quyết `vgld_1005` → 302: HOP-DONG-LO-DE.md:507, 522-523) | docs/README.md:120; V130 |
| LoDe | 303 | Lô Đề Nhanh (SieuToc) | không có | không | đóng | SUNWIN-ONLY + **SHARED-BASE** (2303 dùng kiểu SieuToc) | docs/README.md:120; V130, V133 |
| LoDe | 2303 | Lô Đề Siêu Tốc MD5 | `mn_1005` G:880 / H:913 | `AddPortalGames` SD:98 | MỞ | PORTAL-VERSION | docs/README.md:121; V680 |

### 1.2 Game bài và cờ

| Họ | gid | Tên | Ô sảnh G / H | Tuyến đời B | Công tắc | Phân loại | Bằng chứng |
|---|---|---|---|---|---|---|---|
| TienLen | 1 | Tiến Lên MN (`LightBombs`) | `vgcg_1` G:206, nhưng ánh xạ sang 2001 | SD:155 ánh xạ 1 → 2001 | đóng | SUNWIN-ONLY + **SHARED-BASE** (bot TienLen dùng `LightBombsRules`) | docs/README.md:127; V013:146 |
| TienLen | 2001 | Tiến Lên Đếm Lá (`HeavyBombs`) | `vgcg_1` G:206 / H:204 | SD:155 | đóng | PORTAL-VERSION | docs/README.md:128; V583 |
| TienLen | 3001 | Tiến Lên MN (`StakeMultiples`) | `vgcg_11` G:192 / H:190 | SD:156 | đóng | PORTAL-VERSION | docs/README.md:129; V584 |
| SamLoc | 2 | Sâm Lốc (`FoursOnly`) | `vgcg_2`, ánh xạ sang 2002 | SD:154 | đóng | SUNWIN-ONLY | docs/README.md:130; V051 |
| SamLoc | 2002 | Sâm Lốc `PairStraights` | `vgcg_2` G:666 / H:712 | SD:154 | đóng | PORTAL-VERSION | docs/README.md:131; V572 |
| MauBinh | 4 | Mậu Binh (`FlatScoops`) | `vgcg_4`, ánh xạ sang 2004 | SD:160 | đóng | SUNWIN-ONLY | docs/README.md:132; V080 |
| MauBinh | 2004 | Mậu Binh `ScaledScoops` | `vgcg_4` G:220 / H:218 | SD:160 | MỞ | PORTAL-VERSION | docs/README.md:133 (ghi "dây đời B chưa làm", đã cũ, xem §6.8); V580 |
| Lieng | 5 | Liêng (`OneBettingRound`) | `vgcg_5`, ánh xạ sang 2005 | SD:158 | đóng | SUNWIN-ONLY | docs/README.md:134; V060 |
| Lieng | 2005 | Liêng `ThreeBettingRounds` | `vgcg_5` G:596 / H:642 | SD:158 | MỞ | PORTAL-VERSION | docs/README.md:135; V604 |
| Phom | 8 | Phỏm (`FlatEats`) | `vgcg_8`, ánh xạ sang 2008 | SD:161 | đóng | SUNWIN-ONLY | docs/README.md:136; V070 |
| Phom | 2008 | Phỏm `RisingEats` | `vgcg_8` G:234 / H:232 | SD:161 | MỞ | PORTAL-VERSION | docs/README.md:137; V579 |
| Poker | 6 | Poker Texas Hold'em | `vgcg_6` G:652 / H:698 | SD:157 (6 → 6) | MỞ | KEEP | docs/README.md:138; V110 |
| XiTo | 7 | Xì Tố (`CappedFourStreets`) | `vgcg_7`, ánh xạ sang 2007 | SD:159 | đóng | SUNWIN-ONLY | docs/README.md:139; V120 |
| XiTo | 2007 | Xì Tố `UncappedThreeStreets` | `vgcg_7` G:638 / H:684 | SD:159 | MỞ | PORTAL-VERSION | docs/README.md:140; V607 |
| Poker | 426 | Poker AOF | không có | không | đóng | SUNWIN-ONLY | docs/README.md:141; V310 |
| Chan | 408 | Chắn | `vgcg_15` G:680 / H:726 là ô comingSoon, không có `.fire` (docs/cong/go88/README.md:98) | không | đóng | SUNWIN-ONLY | docs/README.md:142; V320 |
| CoUp | 402 | Cờ Úp | không có | không | đóng | SUNWIN-ONLY | docs/README.md:143; V330 |
| Blackjack | 13 | Blackjack | `ktcg_100` không có ở G và H (docs/cong/go88/README.md:99) | không | đóng | SUNWIN-ONLY (chưa chắc, xem §7) | docs/README.md:144; V160 |
| XiDach | 422 | Xì Dách Hoàng Gia | không có | không | đóng | SUNWIN-ONLY + **SHARED-BASE** (bảng `xidach_*`, AK 66, RK 23, `XiDach.tsx`) | docs/README.md:145; V260 |
| XiDach | 2422 | Xì Dách AutoDrawTo21 | `R7994` G:626 / H:672; `xidealer` G:624 | `AddPortalGames` SD:100; `SimmsJsonCc30Dialect` SD:281 | MỞ | PORTAL-VERSION | docs/README.md:146; V721 |

Tên bản luật Sunwin theo gid lấy từ các tệp `*Variants.cs`:

| gid | Bản luật | Bằng chứng |
|---|---|---|
| 1 | `LightBombs` | `src/Games.TienLen/TienLenVariants.cs:60,72` |
| 2 | `FoursOnly` | `Games.SamLoc/SamLocVariants.cs:21,30` |
| 4 | `FlatScoops` | `Games.MauBinh/MauBinhVariants.cs:21,33` |
| 5 | `OneBettingRound` | `Games.Lieng/LiengVariants.cs:20,35` |
| 7 | `CappedFourStreets` | `Games.XiTo/XiToVariants.cs:20,35` |
| 8 | `FlatEats` | `Games.Phom/PhomVariants.cs:21,36` |

### 1.3 Slot, game một người, Bắn Cá

| Họ | gid | Tên | Ô sảnh G / H | Tuyến đời B | Công tắc | Phân loại | Bằng chứng |
|---|---|---|---|---|---|---|---|
| Slots | 199 | Mini Poker | `vgmn_199` G:167 / H:165 | `SimmsJsonSlots` SD:125 | MỞ | KEEP | docs/README.md:152; V170 |
| Slots | 202 | Kim Cương (Classic) | `vgmn_202`, ánh xạ sang 2202 | không (`SunwinSlots` SD:112) | đóng | SUNWIN-ONLY | docs/README.md:152; V170 |
| Slots | 2202 | Kim Cương AnyTwo | `vgmn_202` G:128 / H:126 | SD:125 | MỞ | PORTAL-VERSION | docs/README.md:153; V571 |
| Slots | 219 | Dragon Ball | không có | không | đóng | SUNWIN-ONLY | docs/README.md:152; V170 |
| Slots | 204 | Thần Tài (Classic) | `vgs_204`, ánh xạ sang 2204 | không | đóng | SUNWIN-ONLY + SHARED-BASE một phần (AK 62 gamble) | docs/README.md:154; V220 |
| Slots | 2204 | Thần Tài WildPops | `vgs_204` G:445 / H:464 | SD:125 | MỞ | PORTAL-VERSION | docs/README.md:155; V608 |
| Slots | 205 | Thủy Cung | ô `vgs_205` của Go88 là **Bóng Đá**, một game khác (docs/cong/go88/README.md:119,195) | SD:126 (`unwired`) | đóng | SUNWIN-ONLY | docs/README.md:154; V223 |
| Slots | 217 | Hải Tặc | không có | không | đóng | SUNWIN-ONLY | docs/README.md:154; V225 |
| Slots | 218 | Avenger | ô `vgs_218` G:286 / H:291 của Go88 là **Tây Du Ký** (docs/cong/go88/README.md:120,196) | SD:126 (`unwired`) | đóng | SUNWIN-ONLY (chưa chắc, xem §7) | docs/README.md:154; V224 |
| Slots | 421, 418 | Slot cc30 Na Tra, Ông Đồ | không có | không | đóng | SUNWIN-ONLY | docs/README.md:156; V280, V283 |
| Slots | 429, 433, 432 | cc30 respin Bí Ngô, Frankenstein, Momotaro | không có | không | đóng | SUNWIN-ONLY | docs/README.md:157; V392–V394 |
| Slots | 330, 412 | cc30 ways Lân Sinh, Tây Du | không có | không | đóng | SUNWIN-ONLY | docs/README.md:158; V400, V401 |
| Slots | 411, 431 | cc30 cascade Tứ Thần Thú, Santa | không có | không | đóng | SUNWIN-ONLY | docs/README.md:159; V410, V411 |
| Slots | 333 | Lộc Mã Như Ý | không có | không | đóng | SUNWIN-ONLY | docs/README.md:160; V420 |
| TrenDuoi | 206 | Trên Dưới | `vgmn_206` G:103 / H:101 | `TrenDuoiCommands` SD:293 | MỞ | KEEP | docs/README.md:161; V180 |
| BanCa | 400 | Bắn Cá Thiềm Thừ | không có | không (`SunwinBanCaDialect` SD:214) | đóng | SUNWIN-ONLY + **SHARED-BASE** (V590, `BanCaRules`) | docs/README.md:162; V340 |
| BanCa | 2400 | Bắn Cá Hải Thần | `ktf_1999` G:80 / H:77 | `SimmsJsonBanCaDialect` SD:280 | đóng | PORTAL-VERSION | docs/README.md:163; V590 |

Ô Ktek trên Go88 như `kts_9991` (G:4), `ktrng_3998` (G:722)… có giao thức riêng và hiện chỉ là điểm vào (docs/cong/go88/README.md:34). Chúng không trỏ về bản Sunwin nào. Xem §7.

### 1.4 Live

| Họ | gid | Tên | Ô sảnh / tuyến đời B | Công tắc | Phân loại | Bằng chứng |
|---|---|---|---|---|---|---|
| TaiXiu | 305 | Tài Xỉu Live (Sunwin) | không có. Golden hitclub không có zone này nhưng vẫn dựng `IDualGame` | đóng | SUNWIN-ONLY | docs/README.md:169; `backend/tests/Platform.GameHost.Tests/Composition/gamehost.hitclub.txt:225-226, 1097-1098` |
| XocDia | 306 | Xóc Đĩa Live (Sunwin) | không có (như trên) | đóng | SUNWIN-ONLY | docs/README.md:170; gamehost.hitclub.txt:1097-1098 |
| TaiXiu | 2305 | Tài Xỉu Live đời B | `qs_txgo-101` G:751 / H:829 (`jackpotGameID 10110` H:852); `AddLiveGenerationB<TaiXiuLiveBigSmallGame>` SD:284 | đóng | PORTAL-VERSION | docs/README.md:180; docs/cong/go88/README.md:154; V587 |
| XocDia | 2306 | Xóc Đĩa Live đời B | `qs_xocdia-102` G:779 / H:797; SD:285 | đóng | PORTAL-VERSION | docs/cong/go88/README.md:155; V587 |
| Volta | 313 | Bóng Đá Ảo | `sb_volta` H:1017; `VoltaClassicSimmsJsonWire` SD:282-283 | MỞ | KEEP | docs/README.md:179; V450 |
| Volta | 325 | Volta S | không có. "Không làm: 325" (`docs/cong/THIET-KE-VOLTA-DOI-B.md:35`), nhưng host hitclub vẫn phục vụ `/ws/volta-s` (gamehost.hitclub.txt:911-912, 965-976, 1009) | đóng | SUNWIN-ONLY | V450, V459 |
| RongHo | 320 | Rồng Hổ Live (C5) | bàn C5 đời B `src/Platform.Infrastructure/Games/Live/Shell/C5GenerationBTables.cs:32`; ô `SimmsJsonLobby.cs:35-42` | MỞ | KEEP | V356 |
| XocDia | 321 | Xóc Đĩa C5 Techplay | C5GenerationBTables.cs:35 (ô chỉ ở Go88) | MỞ | KEEP | V356 |
| Sicbo | 322 | Sicbo Live (C5) | C5GenerationBTables.cs:34 | MỞ | KEEP | V356 |
| BauCua | 323 | Bầu Cua Live (C5) | C5GenerationBTables.cs:31 (ô chỉ ở Go88) | MỞ | KEEP | V356 |
| Baccarat | 324 | Baccarat Live (C5) | C5GenerationBTables.cs:33 | MỞ | KEEP | V356 |
| TaiXiu | 327 | Tài Xỉu Jackpot (C5) | C5GenerationBTables.cs:37; client chưa có scene, chờ vá C8 (`docs/cong/THIET-KE-C5-DOI-B.md:1000`) | đóng | KEEP | V356 |
| Baccarat | 328 | Baccarat Long Bảo | C5GenerationBTables.cs:30 | MỞ | KEEP | V450 |
| XocDia | 329 | Xóc Đĩa C5 Jackpot | không có trong C5GenerationBTables.cs:30-37; Go88 không có client (`docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md:452-461`; `THIET-KE-C5-DOI-B.md:27, 1062`); host vẫn dựng (gamehost.hitclub.txt:268) | đóng | SUNWIN-ONLY | V356 |
| Roulette | 435 | Roulette C5 | C5GenerationBTables.cs:36 | MỞ | KEEP | V450 |

Các ô Live riêng của Hitclub chưa có backend: `vgmn_108`, `vgmn_111`, `vgmn_112`, `vgmn_113`, `vgmn_888`, `vgmn_889` (H:1127 trở đi) và `lcvv_10011_evo/_vivo` (H:1268, 1283). Đây là ngoài phạm vi phân loại.

---

## 2. Vị trí mã của từng bản SUNWIN-ONLY (tệp/dòng)

### 2.1 Họ đơn bản (bỏ bản là bỏ cả họ)

| Bản | Tổng | Chi tiết theo vùng |
|---|---|---|
| 501 SunRong | **124 / 17 944** | rules 12/780 · rules-tests 10/708 · gamehost 15/3 942 · protocol 2/568 · infra 5/1 941 · reconcile 1/200 (`LedgerReconciler.SunRong`) · backoffice 1/142 · aw-src 2/2 140 (`SunRong.tsx`, `sunrong.css`) · aw-public 41 · mig-sql 6/2 244 (V230, V232…) · mig-ef 12/327 · GH-T 5/1 671 · Id-T 1/167 · Ledger-T 8/2 237 · docs 3/824 |
| 508 Qilin | **102 / 18 043** | rules 12/749 · rules-tests 9/593 · gamehost 15/3 931 · protocol 2/624 · infra 5/1 975 · reconcile 1/223 · backoffice 1/146 · aw-src 2/2 607 · aw-public 23 · mig-sql 5/2 319 (V290, V292) · mig-ef 10/271 · GH-T 5/1 304 · Id-T 1/187 · Ledger-T 8/2 398 · docs 3/680 |
| 404 Xeng | **95 / 17 599** | rules 11/1 250 · rules-tests 8/759 · gamehost 20/4 902 · protocol 2/909 · infra 4/1 737 · reconcile 1/244 · backoffice 1/280 · aw-src 2/501 · aw-public 20 · mig-sql 3/1 475 (V250) · mig-ef 6/164 · GH-T 5/1 594 · Id-T 1/186 · Ledger-T 5/1 646 · e2e 3/1 094 · tools 1/133 · docs 2/695 |
| 408 Chan | **139 / 20 216**, cộng `src/Platform.Admin/AdminChanEndpoints.cs` 200 dòng mà regex bỏ sót | rules 15/3 246 · rules-tests 14/2 049 · gamehost 11/3 060 · protocol 1/255 · infra 4/1 969 · reconcile 1/271 · backoffice 1/469 · aw-src 2/2 540 · aw-public 53 · mig-sql 6/2 288 (V320, V322) · mig-ef 12/329 · GH-T 2/746 · Ledger-T 10/1 219 · worker 2/122 (`src/Platform.Worker/ChanVoidCommand.cs` 99, `ChanWorkerModule.cs` 23; đăng ký ở `Platform.Worker/Program.cs:87`) · e2e 2/671 · docs 3/916 |
| 402 CoUp | **153 / 21 791** | rules 15/2 335 · rules-tests 11/2 826 · gamehost 8/2 327 · protocol 1/243 · infra 9/2 882 · reconcile 1/189 · backoffice 2/512 · admin-cs 2/270 · aw-src 2/3 174 · aw-public 59 · mig-sql 9/2 493 (V330–V336) · mig-ef 18/487 · GH-T 2/512 · Ledger-T 7/1 473 · e2e 3/864 · tools 1/119 · docs 3/1 003 |
| 13 Blackjack | **71 / 21 109** | rules 8/788 · rules-tests 10/7 097 · gamehost 6/1 664 · protocol 2/531 · infra 3/2 295 · reconcile 1/155 · mig-sql 3/994 (V160) · mig-ef 6/163 · GH-T 3/953 · Ledger-T 7/1 753 · e2e 19/4 157 · tools 1/152 · docs 2/407. Không có trang admin riêng |

### 2.2 Bản trong họ còn bản khác giữ lại

| Bản | Tổng | Chi tiết theo vùng | Ghi chú |
|---|---|---|---|
| 426 Poker AOF | **152 / 13 198** | rules `Games.Poker/Aof` 7/1 036 · rules-tests 5/600 · gamehost `Poker/Aof` 9/2 789 · protocol 1/198 · infra 7/2 600 (gồm `src/Platform.Infrastructure/Games/Poker/PokerTableStore*.cs`, `PokerTableRecords.cs`) · reconcile 1/137 · backoffice 1/298 · admin-cs 1/233 · aw-src 2/1 818 · aw-public 97 · mig-sql 4/914 (V310, V312, V313) · mig-ef 8/218 · GH-T 4/454 · e2e 3/980 · docs 2/810 | Kho `PokerTableStore` chỉ phục vụ AOF (`PokerTableStore.cs:22`, tham số `gameId` "426 for AOF"). Poker 6 dùng bảng `card_*` |
| 415 Keno cc30 | **87 / 22 565** | rules 13/1 623 · rules-tests 8/889 · gamehost 21/5 923 · protocol 2/1 421 · infra 6/2 609 · reconcile 1/344 · backoffice 1/329 · aw-src 2/526 · mig-sql 4/1 772 (V240, V243) · mig-ef 8/219 · Arch-T 1/87 · GH-T 4/1 520 · Id-T 1/202 · Ledger-T 9/2 448 · e2e 3/1 521 · tools 1/114 · docs 2/1 018 | 2415 (`Keno/TwentyOfEighty`: gamehost 9/2 655, rules 5/577) không dùng kiểu nào của gốc Keno |
| 407 Sicbo cc30 | **160 / 28 442** | rules 10/1 289 · rules-tests 10/1 222 · gamehost 21/5 454 · protocol 1/555 · infra 4/1 961 · reconcile 1/115 · backoffice 1/355 · admin-cs 1/259 · aw-src 2/2 406 · aw-public 57 · mig-sql 5/1 319 (V014, V300) · mig-ef 10/277 · GH-T 12/4 651 · Id-T 1/150 · Ledger-T 7/2 265 · e2e 8/3 815 · tools 1/113 · docs 8/2 171 | Gốc họ có phần Live 322 dùng, xem §6.2 |
| 420 Baccarat Kim Tài | **96 / 17 278** | rules 11/1 211 · rules-tests 12/1 115 · gamehost 20/5 230 · protocol 2/1 163 · infra 4/1 783 · reconcile 1/118 · backoffice 1/147 · aw-src 3/1 590 · aw-public 21 · mig-sql 3/1 165 (V150) · mig-ef 6/165 · GH-T 4/1 511 · Id-T 1/108 · Ledger-T 5/1 253 · docs 2/719 | Gốc họ có phần 324/328 dùng |
| 507 Rồng Hổ | **144 / 16 015** | rules 12/1 007 · rules-tests 12/910 · gamehost 22/5 236 · protocol 2/567 · infra 5/1 946 · reconcile 1/142 · backoffice 1/172 · aw-src 2/714 · aw-public 55 · mig-sql 6/1 553 (V100, V102) · mig-ef 12/333 · GH-T 5/921 · Id-T 1/242 · Ledger-T 6/1 695 · docs 2/577 | Gốc họ có phần 320 dùng |
| 427 Roulette 3D | **77 / 18 565** | rules 9/1 017 · rules-tests 7/606 · gamehost 21/5 810 · protocol 2/1 037 · infra 5/2 152 · reconcile 1/266 · backoffice 1/185 · aw-src 2/425 · mig-sql 4/1 386 (V190) · mig-ef 8/218 · GH-T 4/1 840 · Id-T 1/134 · Ledger-T 7/1 967 · e2e 2/811 · tools 1/85 · docs 2/626 | Gốc họ có phần 435 dùng |
| Slot cc30 (421, 418, 429, 433, 432, 330, 412, 411, 431, 333) | **371 / 53 282** | rules 50/9 750 · rules-tests 31/7 572 · gamehost `Games/Cc30` 16/4 906 · protocol 1/99 · infra 4/1 289 · reconcile 1/170 · backoffice 1/170 · admin-cs 1/161 · aw-src 1/487 · aw-public 135 · mig-sql 14/2 118 · mig-ef 28/762 · GH-T 35/7 354 · Id-T 2/642 · Ledger-T 15/4 018 · e2e 16/7 978 · docs 20/5 591 | Thư mục rules trong `Games.Slots` (tệp/dòng): BiNgo 4/844, Cc30 6/686, Frankenstein 3/708, LanSinh 5/1 009, LocMaNhuY 3/857, Momotaro 4/1 091, NaTra 7/1 133, OngDo 6/1 026, Santa 3/879, TayDu 5/769, TuThanThu 4/748 |
| 205, 217, 218 slot lớn | **77 / 5 474** | rules 3/884 (ThuyCung 210, HaiTac 382, Avenger 292) · rules-tests 6/1 708 · gamehost 3/101 · aw-public 36 · mig-sql 6/313 (V223–V225) · mig-ef 12/325 · GH-T 3/710 · Ledger-T 6/892 · e2e 2/541 | `StoneBonus` (117 dòng) chỉ Avenger dùng; `TreasureBonus` (180) chỉ ThuyCung dùng |
| 219 Dragon Ball | **14 / 209** | rules 1/189 · gamehost 1/20 · aw-public 12 | |
| 202 Kim Cương Classic | **2 / 141** | | |
| 204 Thần Tài Classic | **2 / 163** | | |
| 422 Xì Dách Hoàng Gia | **42 / 13 364** (thổi phồng) | gamehost `XiDach/HoangGia` 9/2 469 · protocol 2/901 · rules-tests 2/1 574 · GH-T 2/1 455 · e2e 3/1 005 · docs 2/1 386 · mig-sql 7/3 546 · mig-ef 14/383 · aw-src 1/645 | aw-src (`XiDach.tsx`) và các migration (bảng `xidach_*`, V260/V262/V264/V720) là **dùng chung** với 2422 |
| 506 Aviator Sun Phụng | **20 / 4 181** | gamehost `Aviator/SunPhung` 13/3 091 · protocol 2/468 · rules `Games.Aviator/SunPhung` 3/251 · rules-tests 2/371 | Bảng `aviator_*` và migration V200 dùng chung |
| 400 Bắn Cá Thiềm Thừ | **2 / 183** | gamehost `BanCa/ThiemThu` 1/62 · rules `Games.BanCa/ThiemThu` 1/121 | Mọi phần còn lại của họ BanCa dùng chung với 2400 |
| 16 Bầu Cua Lộc Thú | **22 / 3 827** | gamehost `BauCua/LocThu` 8/2 062 · protocol 2/474 · GH-T 6/1 291 · aw-public 6 | |
| 12 Bầu Cua Classic | **15 / 2 507** | gamehost `BauCua/Classic` 8/1 570 · protocol 2/399 · GH-T 3/484 · mig-ef 2/54 | |
| 14 Xóc Đĩa Tứ Linh | **40 / 7 514** | gamehost `XocDia/TuLinh` 19/3 292 · protocol 2/501 · GH-T 18/3 617 · docs 1/104 | |
| 9 Xóc Đĩa Classic (SHARED-BASE) | 27 / 5 449 | gamehost `XocDia/Classic` 12/2 449 · protocol 2/490 · GH-T 11/2 455 · mig-ef 2/55 | 2009 dùng kiểu trong đây |
| 303 Lô Đề Nhanh (SHARED-BASE) | 26 / 4 242 | gamehost `LoDe/SieuToc` 9/2 360 · aw-src 1/538 · aw-public 10 · GH-T 6/1 344 | 2303 dùng kiểu trong đây |
| Biến thể bài 1/2/4/5/7/8 | **10 / 2 244** | rules 6/463: `Games.TienLen/LightBombs` 105, `Games.SamLoc/FoursOnly` 170, `Games.MauBinh/FlatScoops` 70, `Games.Lieng/OneBettingRound` 17, `Games.XiTo/CappedFourStreets` 20, `Games.Phom/FlatEats` 81 · rules-tests 4/1 781 (có golden FoursOnly) | Phần khung bàn rẽ nhánh `TableWireKind.Sunwin` nằm trong tệp dùng chung (§6.6) |

### 2.3 Live SUNWIN-ONLY (theo fork Live)

| Vùng | 305 | 306 | 325 | 329 |
|---|---|---|---|---|
| Luật | 3/193 | 3/324 | 1/39 | 1/267 |
| GameHost | 10/3 480 (`TaiXiu/Live`) | 7/3 060 (`XocDia/Live`) | 6/1 073 (`Volta/Balance`) | 1/21 (`XocDia/C5Jackpot`) |
| Infra | crowd 1/37 | crowd 1/43 | nguồn VoltaBalance 4/428 | cấu hình 1/29 |
| Protocol | 2/520 | 2/495 | — | — |
| Test | 11/2 500 | 12/2 300 | 4/785 | 5/869 |
| Docs | 3/1 039 | 3/680 | 1/79 | — |
| e2e | 2/682 | 2/630 | 1/656 | — |
| Riêng | — | — | V459 + EF `20261119150000_VoltaBalanceBots` | `deploy/compose.relay.yml:26` |

Thêm phần chỉ Sunwin của Live:
- feed Sunwin `Sunwin*.cs` 5/813;
- `src/Platform.Protocol/Live/LiveWire.cs` 23 dòng;
- `LiveOptions.cs:113-178`;
- e2e livevideo 2/540.

### 2.4 Mã đăng ký nằm trong tệp dùng chung (không tính vào số trên)

| Tệp | Mục chỉ Sunwin |
|---|---|
| `src/Platform.GameHost/Program.cs:55-104` | Đăng ký mọi module, gồm `SicboModule`, `BaccaratModule`, `RouletteModule`, `XengModule`, `KenoModule`, `XiDachHoangGiaModule`, `CoUpModule`, `Cc30SlotsModule`, `PokerAofModule`, `ChanModule`, `BauCuaLocThuModule`, `BauCuaClassicModule`, `XocDiaTuLinhModule`, `XocDiaClassicModule`, `RongHoModule`, `AviatorModule`, `SunRongModule`, `QilinModule`, `BlackjackModule`, `LoDeSieuTocModule`, `LoDeClassicModule` |
| `src/Platform.Admin/Program.cs:16-37` | 22 module admin |
| `src/Platform.Admin/AdminGameEndpoints.cs` (2 226 dòng) | Các hàm Map: TaiXiu :115, BauCua :127, XocDia :139, RongHo :151, Baccarat :163, Roulette :175, Keno :186, Aviator :200, SunRong :213, Qilin :226, LoDe :239, Xeng :251; các module ở :2133-2226 |
| `src/Platform.Admin/web/src/gamePages.tsx` (264 dòng) | Trang chỉ Sunwin, **không** bị chặn bởi `portalGame`: Sicbo :188, Xì Hoàng Gia :193, AOF :204, Chắn :208, Cờ Úp :212, Baccarat :216, Roulette :220, Xèng :224, Keno :229, Aviator :240, Sun Rồng :251, Kỳ Lân :255, Lô Đề Nhanh :261. Chỉ 2100 :105, 2422 :197, 2415 :232 bị chặn |
| `web/src/XocDia.tsx:25-31` | Phục vụ [14, 9, 2009] |
| `web/src/MiniSlot.tsx` | Liệt kê 202/204/205/217/218/219 |
| `src/Platform.Worker/JackpotPopCommand.cs:41` | Askers: BauCua [16, 12, 2012], XocDia, RongHo, Roulette, Aviator (506), Keno, SunRong, Qilin, TaiXiuClassic |
| `src/Platform.Infrastructure/Reconciliation/ReconciliationCatalog.cs:20-62` | Sicbo, RongHo, Aviator, SunRong, Qilin, Cc30Slot, CoUp, Baccarat, Roulette, Blackjack, Xeng, Keno, PokerAof, Chan |
| `src/Platform.Infrastructure/Ledger/Compaction/LedgerCompactor.cs:54-79` | Loại vòng nén: sicbo, rongho, baccarat, roulette, sunrong, blackjack, xeng, keno, qilin, cc30slot, chan, coup |
| `src/Platform.Infrastructure/Games/GameSwitches.cs:255-283` | Comment nhắc bảng ván từng game |
| `SocketDialects.cs:111-112, 129-139, 206-233` | `SunwinSlots`, `SunwinTables`, `AddSunwin` |

### 2.5 Tổng thô

Bản SUNWIN-ONLY rõ ràng (§2.1, §2.2, trừ 422, 9, 303) cộng bốn bản Live ở §2.3: khoảng **2 060 tệp / 333 000 dòng**.
- Số này có tính tài sản tĩnh và có cả gốc họ 407/420/507/427 (mà Live còn dùng một phần).
- Không cộng §4.

---

## 3. Họ trở nên rỗng khi bỏ các bản SUNWIN-ONLY

Chỉ tính bản cổng đang có mã/tuyến/công tắc. Không có tham chiếu nào tới SunRong, Qilin, Xeng, Chan, CoUp, Blackjack, PokerAof, HoangGia, SunPhung, ThiemThu, LocThu, TuLinh từ `src/Platform.Api/Dialects`, `SimmsJson*` hay `Live/GenerationB`. Chỉ có tên icon `9991_TuLinh_Banner` trong JSON sảnh Hitclub.

| Họ | Sau khi bỏ | Ghi chú |
|---|---|---|
| SunRong | **rỗng** | |
| Qilin | **rỗng** | |
| Xeng | **rỗng** | |
| Chan | **rỗng** | Ô Go88 `vgcg_15` chỉ là comingSoon |
| CoUp | **rỗng** | |
| Blackjack | **rỗng** | Kế hoạch có nhắc `ktcg_100` → 13, xem §7 |
| Keno | gốc **rỗng**, còn `TwentyOfEighty` (2415) | 2415 không dùng kiểu nào của gốc 415. Kho gốc Keno ở Infrastructure chỉ 415 dùng |
| Poker | còn 6 | Bỏ `Aof/*` và kho `Infrastructure/Games/Poker/PokerTableStore*` |
| Sicbo | **không rỗng** | Còn 322 Live, cùng `SicboChatComposer`, `SicboLiveShape`, `SicboVirtualPlan` và gốc luật |
| Baccarat | **không rỗng** | Còn 324, 328 |
| RongHo | **không rỗng** | Còn 320 |
| Roulette | **không rỗng** | Còn 435 |
| Slots | còn | 199, 2202, 2204, cùng `LinePays`, `PickBonus` (dùng bởi `ThanTaiGrid`) |
| XiDach | còn | 2422 |
| Aviator | còn | 2506 |
| BanCa | còn | 2400 |
| LoDe | còn | 302, 2303 |
| TaiXiu | còn | 100, 2100, 327, 2305 |
| XocDia | còn | 2009, 321, 2306 |
| BauCua | còn | 2012, 3012, 323 |
| Volta | còn | 313 |
| Bài TienLen/SamLoc/MauBinh/Lieng/XiTo/Phom | còn | Mỗi họ mất một bản luật |

---

## 4. Hạ tầng chỉ của Sunwin, và cổng vẫn cần gì

### 4.1 Phương ngữ socket

Chỉ Sunwin, chỉ được đăng ký ở `SocketDialects.cs:206-233`:

| Mã | Kích thước |
|---|---|
| `SunwinSocketDialect`, `SunwinCc30Dialect`, `SunwinBanCaDialect` | 3/240 |
| `TaiXiuClassicSunwinWire` | 89 |
| `VoltaClassicSunwinWire` | 51 |
| `SunwinC5Dialect` | 36 |
| `ZoneCommands.ForHost` và `ForHousePath` (`ZoneCommands.cs:362-402`) | — |
| `HouseSocketPaths.From` (:29, tệp 50 dòng) | — |
| `ServerFrames.cs` (phần lớn của Sunwin) | 178 |

Cổng vẫn cần:
- **MessagePack**: Bắn Cá 2400 (`BanCaConnection.cs:122, 254-260`; `HOP-DONG-BAN-CA.md:84-91`) và bot bài (`CardBotSeat.cs:592`);
- 4 chỗ dùng chung trong `ServerFrames.cs`;
- `HouseSocketPaths.None` (SD:304);
- `Games/Dual` (3/257): luôn được đăng ký (`RealtimeEndpoints.cs:105`). Cổng có cần không thì **chưa chắc**; xác nhận bằng mục zones trong gamehost.hitclub.txt:1011.

### 4.2 REST (`src/Platform.Api/Dialects/RestDialects.cs:31-38` cho Sunwin, :39 cho cổng)

| Thư mục | Tệp / dòng | Cổng còn cần |
|---|---|---|
| ClientConfig | 7/921 | Không |
| Identity | 4/417 | `SignupLimiter.cs` (`SimmsJsonRest.cs:81, 235` dùng) |
| Lobby | 9/1 241 | Không |
| Paygate | 5/789 | Không |
| Live | 5/568 | `LiveRelay*` (mọi cổng) |

- Chỉ Sunwin có: `/gw/*`, `/id`, `/api100/gameapi/public/*`, `/rs/static/sun_default_banner`.
- Chỉ cổng có: `/8go88`, `/ahit`, `/api/user/*`, `/api/history/*`, `/api/pay/safe-load`, `/faq/{name}`, captcha.
- `src/Platform.Infrastructure/Lobby/GameHistory.cs` (370) và `HistoryRounds.cs` (1 680): chỉ `Platform.Api/Lobby` của Sunwin dùng.
- **Chưa chắc**: admin/infra cho giftcode, điện thoại, Telegram, yêu cầu nạp/rút, banner (khoảng 3 750 dòng web + 6 500 dòng infra) vẫn dựng trên cổng. Cần đối chiếu với khoá tính năng của client đời B; chủ quyết.

### 4.3 Cấu hình host và triển khai

| Vùng | Chỉ Sunwin | Cổng dùng / ghi chú |
|---|---|---|
| Portal | `src/Platform.Infrastructure/Hosting/Portal.cs:20` `Original = "sunwin"`, cũng là mặc định (:36-38) | `WireDialect.Of` (`WireDialect.cs:34-44`). Không có appsettings nào được git theo dõi |
| Compose | `deploy/compose.yml` (601 dòng) mang giá trị Sunwin (`x-portal "sunwin"` :17, varder4.online :35, :557); `compose.staging.yml` 117; `compose.bench.yml` 81 | Cổng chạy `-f compose.yml -f compose.portal.yml` ⇒ vẫn cần `compose.yml` làm nền |
| Caddy | `deploy/caddy` 30 tệp (Caddyfile 389) | Cổng dùng `deploy/portal/Caddyfile` (241) |
| Client | `deploy/client` 2/92 | `tools/client_release.py` (1 303 dòng) vẫn dùng ở chế độ `--portal` |
| Tải thử | `src/Platform.LoadGen` 15/6 053 | — |
| `tools/vps.sh` (437) | :228-235 từ chối lệnh stack Sunwin (commit 7fedafa0) ⇒ :241-358 và :385-436 là mã chết | Còn dùng `test` :236 và `portal` :360-384 |
| `deploy/scripts` | 27 tệp / 7 127 dòng (gồm `maintenance.sh`/`.py`); `ci.sh:40` kiểm Caddyfile Sunwin | Đường của cổng: 11/2 474 |
| `tools` | 22/9 341, cộng `test_e2e_*` 4/438 | `game_families.py`, `sunwin_frozen.py`, `LineBoundaryTests` đã bị xoá ở commit 9889123c |

### 4.4 Live phía nguồn (cổng không cần) và phía nhận (cổng cần)

**Phía nguồn, cổng không cần:**

| Mã | Tệp / dòng |
|---|---|
| `backend/tools/live-monitor` (gid 1305/1306/1310/1311/1320/1321/1330–1335/1340) | 8/1 624 |
| `deploy/live-monitor` | 14/1 613 |
| `backend/tools/live-bringup` | 2/273 |
| Feed Sunwin | 5/813 |
| Feed C5 | 7/1 055 |
| Feed Hit/B52 (chỉ `LiveMonitor.csproj:19` dùng) | 6/1 533 |
| Feed Volta | 10/1 222 |
| Lõi nguồn | 10/1 115 |
| Relay PRODUCER (`LiveRelaySource`, `LiveRelayConsumers`, `Api/Live/LiveRelayEndpoints` + Module, `Worker/LiveRelayKeyCommand`) | 5/615 |
| Migration | V355, V552 |

API cổng vẫn phục vụ endpoint nguồn `/gw/live-relay/v1/changes`.

**Phía nhận, cổng cần:**
- `LiveRelayClient`, `Applier`, `Contract`, `Games` (4/852); V553;
- `LiveRoundStore` 570, `LiveTokenVault` 187, `VoltaMatchStore` 336;
- `LiveOptions` 289 (`LiveMode` :245-256, `EffectiveMode` :49);
- `Money/` (14 tệp), `Chat/`, `C5GenerationBTables`;
- Worker `Program.cs:189-191`.

**Chế độ Relay:**
- `compose.portal.yml:111-118` không đặt Mode.
- `portal.sh:132-140` cùng `relay-role.sh` gắn `deploy/compose.relay.yml` (:13-19 `Live__Mode: "Relay"`) khi `.env` có `LIVE_RELAY_URL`.
- `worker.hitclub.txt` được ghi ở chế độ Off (`WorkerCompositionTests.cs:54-57`).
- **Chưa chắc** cổng thật đang chạy Relay. Xác nhận bằng `docker inspect` worker cổng, chỉ đọc tên khoá.

**Khác:**
- 2305/2306 KHÔNG có nguồn ván: `HitLiveProvider` (L3) chưa có trong mã (`docs/cong/THIET-KE-LIVE-DOI-B.md:30, 244`).
- Video đời B đang tắt (`SimmsJsonProfile.cs:167-168`).

### 4.5 Tài liệu và e2e

| Vùng | Tệp / dòng | Ghi chú |
|---|---|---|
| `Client/` và `mock_p7.py` | — | Không có trong repo (`.gitignore:2`) |
| `docs/cong/sunwin/README.md` | 62 dòng | |
| `docs/HOP-DONG-*.md` | 51/19 506 | Thuần Sunwin: DANG-NHAP, CLIENT-TONG-QUAN, DUAL, PHONG-NHA, TAI-KHOAN-SANH. Docs cổng vẫn dẫn về hợp đồng của các họ còn dùng |
| `docs/huong-dan-thu` | 28/2 156 | |
| `docs/VA-CLIENT.md` | 2 054 | |
| `VAN-HANH.md`, `HUONG-DAN-DEPLOY.md` | 3 694, 729 | Phần lớn viết cho Sunwin; **chưa chắc** đoạn nào còn áp cho cổng |
| e2e client Sunwin ở gốc | 122/48 086 | |
| e2e thư mục con | 86/20 959 | `stub/client-front.mjs:24` trỏ C:/SourceCode/Client |
| e2e Live | 29 tệp / 11 071 dòng | Đều chạy client Sunwin |
| e2e admin | 14/2 809 | Chạy dưới cấu hình sunwin |
| e2e đời B `genb-*` | 20/9 327 | Cổng dùng |
| `tools/*-diff` | — | Phần lớn đọc client Sunwin; maubinh/sam đọc cả hai; lieng là đời B |

`docs/_ke-thua` không phải của Sunwin.

---

## 5. Database (chỉ liệt kê)

DB cổng được tạo ngày 2026-12-16 từ **toàn bộ** migration, nên mọi bảng dưới đây có mặt nhưng (theo giả định) rỗng. Ngày tạo và "rỗng" là **chưa chắc**: lấy theo lời giao việc. Xác nhận bằng mốc trong lịch sử migration của DB cổng và `SELECT count(*)` từng bảng.

### 5.1 Bảng schema `game` chỉ bản SUNWIN-ONLY dùng

Danh sách đầy đủ ở scratchpad `tables.txt`.

| Bản | Bảng | Migration |
|---|---|---|
| 501 | `sunrong_bet`, `sunrong_result_override`, `sunrong_round`, `sunrong_round_gate`, `sunrong_round_player` | V230, V232 |
| 508 | `qilin_bet`, `qilin_result_override`, `qilin_round`, `qilin_round_gate`, `qilin_round_player` | V290, V292 |
| 404 | `xeng_bet`, `xeng_result_override`, `xeng_round`, `xeng_round_gate`, `xeng_round_player` | V250 |
| 408 | `chan_group`, `chan_hall`, `chan_hall_rule`, `chan_hall_stake`, `chan_hand_order`, `chan_memory`, `chan_move`, `chan_round`, `chan_round_seat`, `chan_seat`, `chan_settings`, `chan_steer`, `chan_table` (13) | V320, V322 |
| 402 | `coup_arrangement_order`, `coup_bias`, `coup_bot_settings`, `coup_move`, `coup_rigging`, `coup_round`, `coup_seat`, `coup_setting`, `coup_table`, `coup_void_order` (10) | V330, V332, V333, V336 |
| 13 | `blackjack_event`, `blackjack_hand`, `blackjack_pair_bet`, `blackjack_room`, `blackjack_round`, `blackjack_round_player`, `blackjack_seat` | V160 |
| 407 | `sicbo_bet`, `sicbo_result_override`, `sicbo_round`, `sicbo_round_gate`, `sicbo_round_player` | V014, V300 |
| 420 | `baccarat_bet`, `baccarat_result_override`, `baccarat_round`, `baccarat_round_gate`, `baccarat_round_player` | V150 |
| 507 | `rongho_bet`, `rongho_result_override`, `rongho_round`, `rongho_round_gate`, `rongho_round_player` | V100, V102 |
| 427 | `roulette_bet`, `roulette_cancel`, `roulette_result_override`, `roulette_round`, `roulette_round_gate`, `roulette_round_player` | V190 |
| 415 | `keno_bet`, `keno_jackpot_round`, `keno_jackpot_ticket`, `keno_result_override`, `keno_round`, `keno_round_gate`, `keno_round_player`, `keno_saved_set`, `keno_ticket` (9) | V240, V243 |
| cc30 | `cc30_slot_carry`, `cc30_slot_force`, `cc30_slot_lever`, `cc30_slot_pool`, `cc30_slot_pop_kept`, `cc30_slot_session`, `cc30_slot_step` | V280, V283, V509 |
| 426 | `poker_action`, `poker_bot_settings`, `poker_deal_bias`, `poker_hand`, `poker_hand_seat`, `poker_hole_order`, `poker_level`, `poker_seat`, `poker_steer`, `poker_table`, `poker_winner_order` (11) | V310, V312, V313 |
| Live Sunwin | `live_sunwin_pop` | V430 |

Không thuộc bản Sunwin: `keno_twenty_of_eighty_*` (4 bảng, V690) là của 2415.

### 5.2 Bảng dùng chung có hàng hoặc cột của bản Sunwin

| Bảng | Hàng/cột của bản Sunwin | Bằng chứng |
|---|---|---|
| `game.game_switch` | Hàng cho mọi gid Sunwin | Migration chèn công tắc: V012…V450 (danh sách gid ở §1) |
| `game.card_game` | Hàng 1, 2, 4, 5, 7, 8 (cổng có 2001, 3001, 2002, 2004, 2005, 2007, 2008) | V013:146, V051:12, V060:15, V070:13, V080:12, V120:16 |
| `xidach_*` | Dùng chung 422/2422; V720 tách theo bản | V260, V262, V264 |
| `aviator_*` (`aviator_version`…) | Dùng chung 506/2506 | V200, V573 |
| `banca_*` | Hàng của 2400 là bản sao hàng 400. Hàm admin bị GHIM vào 400 | `V590_banca_versions.sql:17-30, 169-177`; :22 |
| `banca_*` (cột) | Cột `DEFAULT 400`; bot settings id 1 là của 400 | V590:61, 85, 95, 107, 121, 154, 163; :115 |
| `lode_*` | Dùng chung 302/303/2303 | CHECK ở V130:72/331, V133:28 |
| `slot_*` | Dùng chung 199/202/204/205/217/218/219/2202/2204 | — |
| `xocdia_*` | Dùng chung 14/9/2009 | CHECK ở V027:41/55, V585:45/50 |
| `baucua_*` | Dùng chung 16/12/2012/3012 | — |
| `live_*` | CHECK liệt kê gid Live (gồm 305/306/325/329) | V351, V352, V353, V356, V385, V389, V430, V433–V435, V450, V457, V587 |

Thêm: `jackpot_pool`, `bot_game_settings`, `report.slot_day*` (V472) có thể có hàng cho gid Sunwin. **Chưa đếm**; xác nhận bằng `SELECT game_id, count(*) … GROUP BY` trên DB cổng.

### 5.3 Sổ cái (`src/Platform.Core/Ledger/LedgerPrimitives.cs`)

Dòng 11 ghi rằng enum này được so với database.

**`AccountKind` (dòng 15-106):**
- **Chỉ bản SUNWIN-ONLY dùng:** SicboRoundEscrow 21, BaccaratRoundEscrow 24, RongHoRoundEscrow 25, BlackjackRoundEscrow 27, RouletteRoundEscrow 60, SunRongRoundEscrow 63, KenoRoundEscrow 64 (415), XengRoundEscrow 65, Cc30SlotJackpot 67, QilinRoundEscrow 68, PokerSeatStack 69 (AOF), ChanRoundEscrow 70, CoUpRoundEscrow 71.
- **Dùng chung với bản giữ lại:** RoundEscrow 20, XocDia 22, BauCua 23, LoDeDraw 26, SlotJackpot 28, TrenDuoi 29, Aviator 61, SlotGamble 62 (204/217 và 2204), XiDach 66 (422 và 2422), BanCaSession 72 (400 và 2400), Live 73/74, HouseFund 75, KenoTwentyOfEighty 76 (ghi rõ "never Keno 415's (64)").

**`LedgerReferenceKind` (từ :148):**
- **Chỉ bản SUNWIN-ONLY dùng:** SicboRound 5, BaccaratRound 11, RongHoRound 12, BlackjackRound 14, RouletteRound 17, SunRongRound 20, KenoRound 21, XengRound 22, Cc30SlotSession 25, QilinRound 26, PokerHand 27, ChanRound 28, CoUpRound 29, PokerSeat 31.
- **Dùng chung:** XocDiaRound 6, BauCuaRound 7, LoDeDraw 13, SlotSpin 15, AviatorRound 18, SlotGamble 19, XiDachRound 23, JackpotPop 24, BanCaSession 30, LiveRound 32, LiveTip 33, LiveJackpotPop 34, HouseFundMove 37, KenoTwentyOfEightyRound 38.

### 5.4 Số migration

- `src/Platform.Infrastructure/Persistence/Sql`: 321 tệp.
- `Persistence/Migrations`: 645 tệp EF.
- Phần chỉ Sunwin, theo bucket (cộng các cột mig ở §2.1–2.2): mig-sql khoảng 78 tệp, mig-ef khoảng 156 tệp. Thêm V459 và EF `VoltaBalanceBots` của 325.

---

## 6. Rủi ro và chỗ dính nhau

**6.1 Bản cổng dùng kiểu của bản Sunwin:**
- 2009 dùng `XocDiaClassicAway`, `…Options`, `…BotChatter`, `…Driver`, `…Version`, `…VirtualTable`, `…TableOptions`, `…Tables`. Chỗ dùng: `src/Platform.GameHost/Games/XocDia/SevenGates/XocDiaSevenGatesGame.cs:6, 44-69`, `XocDiaSevenGatesHosting.cs`, `XocDiaSevenGatesNarrator.cs`.
- 2303 dùng `LoDeSieuTocRest`, `LoDeSieuTocAnalytics`, `LoDeRateConverter` (`Games/LoDe/Md5/LoDeMd5Rest.cs:9, 408, 424-425`).
- 2012: `src/Platform.Protocol/BauCua/FourReels/BauCuaFourReelsWire.cs:41` dùng `BauCuaClassicWire.Chips` (bản 12).
- Gốc họ BauCua: `src/Platform.GameHost/Games/BauCua/BauCuaJackpot.cs:129-141` dùng `BauCuaJackpotPopShown` và `BauCuaJackpotWinnerShown`, khai báo ở `Platform.Protocol/BauCua/LocThu/BauCuaLocThuWire.cs:61` (bản 16).
- 2506: `src/Games.Aviator/AviatorVersions.cs:14, 25` dùng `SunPhungRules`.
- 2400: `src/Games.BanCa/BanCaRules.cs` dùng `BanCaThiemThuRules`; `SunwinBanCaDialect` dùng `BanCaThiemThuWire`.
- Bot Tiến Lên của mọi bản dùng luật Sunwin: `src/Games.TienLen/ExpertBrain.cs:34` (`LightBombsRules.OtherRounds`) và `SightSearch.cs:49` (`LightBombsRules.Prices`).
- `Games.Slots/SlotMachine.cs` liệt kê `KimCuongClassicMachine`, `ThanTaiClassicMachine`, `AvengerMachine`, `DragonBallMachine`, `HaiTacMachine`, `ThuyCungMachine`. `PickBonus` dùng chung giữa HaiTac và `ThanTaiGrid`.

**6.2 Gốc họ Sunwin mà Live (KEEP) dùng:**

| Kiểu | Khai báo | Dùng bởi |
|---|---|---|
| `SicboChatComposer` | `Sicbo/SicboChatComposer.cs:21` | `Sicbo/Live/SicboLiveChat.cs` |
| `SicboLiveShape`, `GateFamily`, `SicboVirtualPlan` | `Sicbo/SicboLiveShape.cs:6, 24`; `SicboVirtualPlan.cs:46` | `XocDia/XocDiaVirtualPlan.cs`, `XocDiaVirtualShape.cs` |
| `BaccaratChatComposer` | `Baccarat/BaccaratChatComposer.cs:20` | Baccarat Live |
| `RongHoChatComposer`, `RongHoLiveShape` | :23; `RongHo/RongHoLiveShape.cs:9` | RongHo Live |
| `RouletteChatComposer`, `RouletteGateFamily` | :20; `RouletteVirtualShape.cs:6` | Roulette Live |

Gốc luật dùng chung với Live:
- `Games.Sicbo`: GateKind, Gates, Gate, Dice, Paytable.
- `Games.Baccarat`: Gate, Winner, Coup, Suit, Card, ThirdCardRule, Gates, OutcomeClass.
- `Games.RongHo`: Gate, Suit, Paytable, Gates.
- `Games.Roulette`: GateGroup, PocketColor, Wheel, GateInfo, Gates, Paytable.

Live SUNWIN-ONLY dính với Live KEEP:
- 329 dùng nền `XocDia/C5` của 321 (9/2 607; `XocDiaC5JackpotRules : XocDiaC5Rules` :132).
- 325 dùng gốc Volta của 313 (`VoltaPages` nhận `LiveAgentTickets` :17, 47).

**6.3 Danh mục Live liệt kê 305/306/325/329:**
- `LiveRulesCatalog.cs:23-38`, `LiveBettingOptions.LiveGames:25`, `LiveHosting.cs:31-32`, `LiveGameCatalog.cs:17-31`, `LiveFakeFeed.Games:28`, `LiveRelayGames.Undeclared:34`.
- `LiveJackpotStore.Games = {305, 306, 324, 327, 329}` (`Money/LiveJackpotStore.cs:89`) điều khiển `LiveJackpotIcons`. Đây là đồng hồ ô 324 đời B, đăng ký ở SD:273. Nó cũng điều khiển `LedgerReconciler.LiveJackpot` (:210/261/362).
- Các CHECK trong DB (§5.2).

**6.4 Host cổng vẫn dựng driver của mọi game Sunwin:**
- `gamehost.hitclub.txt` đăng ký driver Blackjack :176, Chan :218, CoUp :221, Keno :245, PokerAof :330, Qilin :339, SunRong :433, Xeng :507.
- Registry `ICc30Game` #0-19 (:1077-1096), `IDualGame` 306/305/16/14/507/506/501/508 (:1097-1104), `IHouseRoomGame` 12/2012/9/2009/13 (:1105-1109).
- Khác Sunwin chỉ ở zone/dây.
- `SimmsJsonCc30Dialect.cs:7-25` chỉ phục vụ game của cổng, và tự ghi chú: "a newly built database may have their switches open".

**6.5 Chốt kiểm khoá hình dạng hiện tại (đổi gì cũng đỏ):**
- Golden composition: `backend/tests/Platform.GameHost.Tests/Composition/gamehost.hitclub.txt` (1 151 dòng) và `gamehost.sunwin.txt` (1 099); `GameHostCompositionTests.cs:30`, `ApiCompositionTests.cs:19`, `WorkerCompositionTests.cs:24`.
- `PortalNeutralityTests.cs:48, 91, 109`.
- `DeployConsistencyTests.cs:18-19, 34, 55, 76, 89, 116, 239-247, 246-260, 357, 412`, cùng `.PortalVolta` và `.PortalDoor:237-239`.
- `tools/doc_refs.py:22-25, 76`: bảng game trong docs/README phải khớp migration công tắc.
- `tools/protected_paths.py:32-33` bảo vệ `Realtime` và `WireCodec.cs`.
- Test Live: `LiveGameListTests`, `LiveGenBGamesMigrationTests`, `LiveRegistrationTests`, `LiveRelayGamesTests`, `GameSwitchTests`, `MaintenanceWordsTests`, `JackpotEndpointContractTests`, `LiveRecordTests`.
- `LiveLightningTests` và `RongHoResultFormTests` dùng parser của feed.
- 92 tệp test nhắc dây Sunwin; chỉ 41 tệp đặt `Platform:Portal`.
- Không có `.github`; `deploy/scripts/ci.sh` chạy mọi `tools/test_*.py` (40 tệp) và kiểm Caddyfile Sunwin (:40).

**6.6 Khung bàn bài rẽ nhánh `TableWireKind.Sunwin` / `GenerationB` trong tệp dùng chung:**
- `TableFrames.cs` 9 chỗ, `PhomFrames` 8, `PokerFrames` 6, `XiToFrames` 5, `LiengFrames` 5, `TienLenFrames` 4, `SamLocFrames` 2, `MauBinhFrames` 2.
- Cùng `LobbyTables`, `LiengRound`, `PhomRound`, `MauBinhRound`.
- `SocketDialects.cs:184-197` (`TablesOf`, `CardTablesWire`).

**6.7 Admin web:** các trang chỉ Sunwin không bị chặn bởi `portalGame` (gamePages.tsx, §2.4). Trên cổng chúng vẫn hiện và gọi tuyến `/api/admin/games/{id}` dùng chung.

**6.8 Tài liệu đã cũ so với mã (mã thắng):**
- docs/README.md:133, 135, 137, 140 ghi 2004/2005/2008/2007 "dây đời B chưa làm/chưa nối".
- Nhưng `SimmsJsonTables` (SD:158-161) đã ánh xạ chúng, và công tắc đang MỞ.

**6.9 `portal-guard.py`** đọc phía Sunwin của platform-edge từ `compose.yml`. **Chưa chắc** giả định này còn đúng sau khi edge tách sang `/opt/edge`; xác nhận bằng đọc `deploy/scripts/portal-guard.py:129-130` và cấu hình edge thật.

---

## 7. Các điểm chưa chắc

1. **Ktek RNG/slot của Go88** (`ktrng_3998` G:722, `ktrng_3932`, `ktrng_3997`, `ktrng_3919`, `kts_*`):
   - kế hoạch xếp vào nhóm C, game mới (`docs/cong/KE-HOACH-HITCLUB-GO88.md:139`);
   - `docs/cong/DOI-CHIEU-NHA-CUNG-CAP.md:452-461` [SUY] cho rằng có thể trùng slot cc30 của Sunwin.
   - Nếu trùng, một phần slot cc30 (421…333) sẽ thành SHARED-BASE.
   - Xác nhận: so dây/bảng trả của bundle Ktek với `Games.Slots/<cc30>`.
2. **407 và 13:**
   - `KE-HOACH-HITCLUB-GO88.md:118` ghi `vgcg_12` → 407, và :124 ghi `ktcg_100` → 13;
   - nhưng client Go88 không có scene/ô cho hai game này (docs/cong/go88/README.md:97, 99; không có trong G/H).
   - Ở đây chúng được xếp SUNWIN-ONLY. Xác nhận: chủ quyết có làm hai game này cho cổng không.
3. **218 Avenger**: ô Go88 `vgs_218` là Tây Du Ký, controller `AVGController` "có thể là Avenger đổi hình [SUY]" (docs/cong/go88/README.md:120). Xác nhận: đọc dây và bảng trả trong bundle Go88.
4. **Baccarat Ktek `R3997`** (G:612 / H:658) và Sicbo Ktek (docs/cong/go88/README.md:131-134): chưa nối backend. **Chưa chắc** chúng sẽ dùng 420/407 hay là game mới.
5. **Cổng có đang chạy Live ở chế độ Relay không:** xem §4.4.
6. **Ngày tạo DB cổng và các bảng còn rỗng:** xem §5.
7. **Admin/infra giftcode, điện thoại, Telegram, nạp/rút, banner** trên cổng: xem §4.2.
8. Số tệp/dòng là ước lượng theo đường dẫn (xem đầu tệp):
   - bucket 407/420/507/427 tính cả gốc họ, mà một phần gốc họ Live còn dùng;
   - bucket 422 tính cả `XiDach.tsx` và migration `xidach_*` dùng chung.
