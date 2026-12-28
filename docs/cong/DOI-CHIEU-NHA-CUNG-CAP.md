# Đối chiếu nhà cung cấp — cổng Hitclub và Go88

Ngày: 2026-12-13 · Trạng thái: HIỆN HÀNH — đối chiếu bốn nhóm game nhà cung cấp của client đời B (Bắn Cá gf, 8 bàn C5, Volta,
Live Tài Xỉu / Xóc Đĩa) với phần ta đã làm cho Sunwin: giống hay khác từng mục, dẫn `file:dòng` ở cả hai phía, kết luận dùng lại,
sửa hay làm mới, và việc khi nối dây. Kế hoạch: [`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §5, bước 0.4.

Mục lục: 1 Tóm tắt · 2 Nguồn, nhãn, Hitclub so với Go88 · 3 Bắn Cá gf · 4 C5 · 5 Volta · 6 Live Tài Xỉu / Xóc Đĩa ·
7 Câu hỏi và việc phải đo · 8 Ngoài phạm vi · 9 Tài liệu đã sửa theo đối chiếu

## 1. Tóm tắt

| Nhóm (id client) | Game của ta | Kết luận | Việc chính khi nối dây (Pha 3) |
|---|---|---|---|
| Bắn Cá `ktf_1999` | BanCa (400), bản 1993 của Sunwin | **Dùng lại** lõi gf và đường tiền; **sửa** lớp dây cho bản 1999; **làm mới** phòng 4 | khoá `IPMaster1`; 1007/2033, 1008/2036, REST hũ; danh mục và tốc độ cá 1999; 7 mức đạn; tách bản 1993 / 1999 (`CLAUDE.md` §2) — §3 |
| C5 `lctp_*` (8 bàn) | 320 · 321 · 322 · 323 · 324 · 327 · 328 · 435 | **Dùng lại** luật, lớp tiền Live, relay; **sửa** dây socket game và chat (một phương ngữ "C5 đời B"); **làm mới** REST lịch sử và xếp hạng, trang video, khối `c5Config` | xác thực bằng token cổng; bí danh `lctp_*`; mã lỗi 4xx thay `code 1`; `balance` ở 5 bàn; chat trả PONG — §4 |
| Volta `sb_volta` | 313 `Classic` | **Dùng lại** dữ liệu (relay), luật, tiền; **sửa** vỏ 313; **làm mới** dây chat | token sảnh; ô 29/30; trả lời cược; 500 thay 503; bỏ `token` khỏi 302 — §5 |
| Live TX / XĐ `vgmn_110` / `vgmn_109` | chưa có: nguồn HITCLUB 1310 / 1311 chỉ chạy trong live monitor | **Sửa** nguồn (vào worker Sunwin — chạm Sunwin); **dùng lại** lớp tiền Live và relay; **làm mới** luật (TX 2 cửa, XĐ 7 cửa) và dây Live đời B; video chưa có nguồn | đơn vị `time_bet`; danh sách gid Live; luật; dây; profile `configLivestream` — §6 |

- Hitclub và Go88 giống nhau ở cả bốn nhóm, trừ một ô tuỳ chọn của Tài Xỉu Live (§2.2) ⇒ mỗi nhóm làm một lần cho hai cổng.
- Không nhóm nào đổi đường tiền: các chỗ khác đều nằm ở dây (ô, mã lệnh, mã lỗi, xác thực), ở cấu hình, hoặc ở luật của bản mới.
- Câu hỏi cho chủ dự án, việc lead cổng chốt, và các phép đo phải làm trước khi nối dây: §7.

## 2. Nguồn, nhãn, Hitclub so với Go88

### 2.1 Nguồn và nhãn

- Client Go88: mã ở `H:\out\go88_moi_PROJECT` = commit `8b2a3558f` (tag `go88-P9-giao` `b05687e35`). Các bảng dưới đọc clone
  `C:\Hitclubgo88\Client\go88` @ `943b859c0`; commit này và `e50fabe2a` sau nó chỉ thêm tài liệu ⇒ số dòng giống nhau ở mọi commit kể trên.
- Client Hitclub: `H:\out\hitclub_PROJECT`, mã cuối `5cde3ad30` (tài liệu bàn giao `a2227eca9`). Cùng tên tệp, nhưng số thư mục `T…` có
  thể lệch so với Go88 (vd Volta lệch +1: `T755` → `T756`); nội dung so ở §2.2.
- Ta: `main` @ `97592bed`.
- Nhãn: **[ĐỌC]** đọc thẳng trong mã · **[ĐO]** đo bằng lệnh · **[SUY]** suy luận, chưa chạy thử.
- Bí mật gặp khi đọc chỉ ghi vị trí, không chép giá trị (`CLAUDE.md` §1): cấu hình đăng nhập nhà cung cấp của C5 (`C5_ENVS[*].fgConfig`,
  dòng 436-497 mỗi bundle C5; chế độ host không dùng, §4); site key mặc định của Live (`assets/scripts/T606/GameConfigManager.ts:383`);
  DSN Sentry của chủ cũ (`assets/scripts/T256/loadConfigAsync.js:141-155`; trên nhánh vá `portal/go88-m1` là `:126-140`, đã báo làn
  Client đời B).

### 2.2 Hitclub so với Go88

Phép đo [ĐO]: mỗi bundle, trong `assets/subgames/<bundle>` của hai client,
`find . -type f ! -name '*.meta' -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b | sha256sum`. Script so sau khi bỏ số thư mục
`T…` của bản dịch ngược (`sed -E 's|/T[0-9]+/|/T_/|g'`). Đối chứng: phép so có thấy dữ liệu (94 dòng sau khi chuẩn hoá, chuỗi `T_`
có mặt) và hai tệp khác nhau thì báo khác.

| Bundle / script | Go88 | Hitclub | Kết quả |
|---|---|---|---|
| `ktek_fish_1999` | `b4e023d38503`, 1.195 tệp | như Go88 | trùng từng byte |
| 8 bundle `c5_*` | `c5_baccarat` `735586d7d69f` (25) · `c5_baccarat2` `77c52e04b581` (25) · `c5_baucua103` `c8b9138611f8` (23) · `c5_rongho` `7324445789e8` (22) · `c5_roulette` `693a516b3e81` (22) · `c5_sicbobigwin` `1a200e3a816c` (24) · `c5_taixiujackpot` `3b24e89ea494` (25) · `c5_xocdialivebigwin` `c30d34b24f2c` (25) | như Go88 | trùng từng byte |
| `vo` (Volta) | `e6d90e213742`, 93 tệp | `9f2212105e85`, 93 tệp | 74 tệp trùng; 19 script chỉ khác số thư mục `T…` ⇒ 0 khác sau chuẩn hoá. 74 script `Vo*.ts` ở `assets/scripts/`: chỉ `VoUtils.ts` khác, do thứ tự import và tên biến của bộ nén (`s` ↔ `a`) |
| `xocdialive` | `a55a27f801b0`, 17 tệp | `6f4ab559fe0f`, 13 tệp | Go88 thêm 4 tệp spine `Spines/Go anim lobby_cut1/*`; scene `XDLive.fire` và prefab `TipDealer` khác (giao diện). 23 script `XDLive*` (T774, T769): trùng sau chuẩn hoá |
| C5 ở `assets/scripts/` | `T066` (6 lớp lịch sử), `T067/C5GameAdapter.ts`, `T067/C5GameLSCView.ts` | như Go88 | trùng sau chuẩn hoá |
| Tài Xỉu Live | `T099`, `T101`: 10 script | như Go88 | 9 trùng; `T099/TXLiveController.ts` khác thật (bên dưới) |

`TXLiveController.ts` (Go88 1.497 dòng, Hitclub 1.490) [ĐỌC]:
- `END_GAME`: cả hai đọc `wm` và gọi `showMoney` (Go88 `:1041`, Hitclub `:1036`); Go88 thêm chốt "mỗi phiên một lần"
  `static winAnimShownSessionID` (`:33`, `:1046-1047`).
- `SUBSCRIBLE` (ảnh chụp khi vào bàn): chỉ Go88 đọc `wm` tuỳ chọn (`:889-893`) và hiện tiền thắng nếu đang ở pha trả thưởng.
- ⇒ Một dây dùng cho cả hai: server gửi `wm` trong `SUBSCRIBLE` ở pha trả thưởng khi người chơi thắng; Hitclub bỏ qua ô này.

## 3. Bắn Cá gf

Viết tắt. Go88: `F9/` = `assets/subgames/ktek_fish_1999/scripts/` · `G/` = `assets/scripts/` · `SP/` =
`assets/subgames/ktek_fish_1999/Sprites/` · `LD` = `assets/subgames/ktek_fish_1999/KtekGames/cc-release-fish/cc-fish1-new-1999/ktf1999Loading.fire`.
Ta: `BC/` = `backend/src/Platform.Protocol/BanCa/` · `GH/` = `backend/src/Platform.GameHost/Games/BanCa/` · `GB/` =
`backend/src/Games.BanCa/` · `HĐ` = [`../HOP-DONG-BAN-CA.md`](../HOP-DONG-BAN-CA.md) · `TK` = [`../THIET-KE-BAN-CA.md`](../THIET-KE-BAN-CA.md).

Go88 dùng cùng khung gf với Sunwin nhưng chạy một bản game khác: `GameId` "1999" (Sunwin "1993"), và phòng 4 là "Đón Lộc Thần Tiền"
(Thần Tài vàng 79, bạc 39; LangVi1999 `txtGameMode`), không phải Thiềm Thừ (64). Mini boss 33 "Trấn Hải Thần" cùng hộ vệ 34–37 là cá trận
của bản 1999 (ảnh `SP/Info_TranHaiThan_1.png`), không phải phòng 4.

| Mục | Client Go88 | Ta | Giống / khác |
|---|---|---|---|
| **Đường và giao vận** | | | |
| Lối vào từ sảnh | id `ktf_1999` → scene `ktf1999Loading`, loại `Ktek`, không có gid số (`assets/_frompack/configLobby_3b7c5b6e.json:80-83`); `GAMEID.BANCA` chỉ được khai báo (`G/T642/MessageCardGameHandler.ts:159`) [ĐỌC] | gid 400, bundle `cc30-fish4-1993` (HĐ:31-32) | Khác, chỉ ở sảnh |
| Token cho game | sảnh ghi localStorage `user_token` = `GamePlayManager.token` rồi mới nạp scene (`G/T070/BaseScene.ts:561-565, 716-717`); game đọc `__Game_Bridge.getUSS()`, không có thì `user_token` (`F9/T217/gfMainController.js:118-134`) [ĐỌC] | Sunwin: token truy cập `at_…`, kiểm bằng `AuthenticateAccessTokenAsync`. Cổng đời B: `token` mà đăng nhập trả là chữ ký socket `sg_…` (`backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonWireModels.cs:41, 47`), kiểm bằng `AuthenticateSocketAsync` (`backend/src/Platform.GameHost/Realtime/Dialects/SimmsJsonBanCaDialect.cs:24-25`) | **Khác** [ĐỌC]; mỗi host chọn một cửa qua `IBanCaDialect.AdmitLobbyAsync` (B4.1). Bản [SUY] cũ ("giống, `accessToken` ta cấp") sai |
| Khoá địa chỉ sảnh | `IPMaster = config[IPMasterName]`, `IPMasterName = "IPMaster1"` (`F9/T217/gfMainController.js:91`; `G/T231/gfBaseConfig.js:25`), dùng ở `connectMaster` (`F9/T217/gfMainController.js:654` → `new WebSocket`, `F9/T236/gfNetworkParser.js:298`); bản 1999 không ghi đè [ĐO: `git grep IPMaster` trong `F9/` ra 2 dòng] | `IPMaster88` (`BC/BanCaWire.cs:18`) | **Khác** |
| Nguồn cấu hình | `getConfig()` (`F9/T217/gfMainController.js:78`) = `/app-config.json` của cổng; bản đã duyệt không có `IPMaster*` ([`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md):284-289) [ĐỌC] | `/cc30/config.json` dựng theo Host, trả `wss://{host}/ws/banca` (`backend/src/Platform.GameHost/Games/Cc30/Cc30Rest.cs:136, 254`) | **Khác**: thiếu khoá thì `new WebSocket(undefined)` [SUY] |
| Socket bàn | 1006 `{Server, Token}`: `Server` có "wss" thì giữ, không thì thêm `wss://` (`G/T231/gfBaseConfig.js:344-347`) [ĐỌC] | `wss://{Host}/ws/banca` (`GH/BanCaHosting.cs:143`; `BC/BanCaWire.cs:15`) | Giống |
| **Khung và mã hoá** | | | |
| Phong bì | WebSocket nhị phân, msgpack `{requestId, content}` (`F9/T236/gfNetworkParser.js:298-299, 600-609`) [ĐỌC] | `BC/BanCaWire.cs:207-222`; HĐ:38, 48-83 | Giống |
| Ping, nối lại | 3999 mỗi 2 s, chờ 3 s, mỗi lần thử cách 2 s (`F9/T236/gfNetworkParser.js:624-631`) [ĐỌC] | HĐ:48-83 | Giống |
| Mã hoá chiều xuống | chỉ bật khi 2001 có `cpm` / `pek` (`F9/T236/gfNetworkParser.js:415-455`) [ĐỌC] | không bao giờ gửi `cpm` / `pek` (HĐ:176) | Giống (không bật) |
| Bảng khoá rút gọn | 174 khoá (`F9/T236/gfNetworkParser.js:67-243`), thêm `jpifn` (`F9/T337/NetworkParser1999.js:14-16`) và `dur` (`F9/T343/GoldenGodConfig1999.js:144-146`) [ĐỌC] | các khoá ở `BC/BanCaFrames.cs` | Giống [ĐO: mọi khoá ta gửi đều cùng nghĩa ở Go88] |
| **Bắt tay và xác thực** | | | |
| Subprotocol sảnh | `encodeURIComponent` của `token\|5\|1\|1\|1` (`F9/T217/gfMainController.js:93-101, 134-136`; `F9/T236/gfNetworkParser.js:659-663`) [ĐỌC] | lấy phần trước dấu `\|` đầu tiên (`BC/BanCaWire.cs:145-174`) | Giống |
| Subprotocol bàn | token gửi thô (`F9/T236/gfNetworkParser.js:665-669`) [ĐỌC] | vé `bc1` + 32 hex, chỉ lưu SHA-256 (`BC/BanCaWire.cs:136-139, 176-179`) | Giống |
| Đá, đóng | 3000 `{code 1, 2, 503}` đóng hẳn; 2019 đá vì không thao tác (`F9/T236/gfNetworkParser.js:415-467, 564-582`) [ĐỌC] | `BC/BanCaWire.cs:80, 91-104` | Giống |
| Mở sảnh 1031 | `{PromotionCode, Language, GameId: "1999"}` (`F9/T217/gfMainController.js:286-296`; `F9/T336/Config1999.js:27`) [ĐỌC] | không đọc nội dung (`GH/BanCaLobby.cs:163-168`) | **Khác**: Sunwin không gửi `GameId` ⇒ `gmId` là căn cứ chọn bản (lead cổng chốt 14/12, [`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 0, 1.2) |
| **Mã lệnh** | | | |
| Bảng chung | 1001–1010, 1031, 2001–2038, 2042–2054, 2100/2101, 2200, 2500, 2800, 3001/3002, 3999, 3000 (`G/T236/gfNetworkGameEvent.js:7-121`) [ĐỌC] | `BC/BanCaWire.cs:21-92` | Giống ở mọi mã ta phục vụ |
| Mã riêng của 1999 | 1012/2034 hũ Thần (`F9/T337/NetworkParser1999.js:24-27`); 2057 (`F9/T343/GoldenGodConfig1999.js:141-143`); lỗi 9004 khai báo ở `F9/T338/NetworkGameEvent1999.js:12-15` nhưng `lodash.merge` giữ giá trị nền 210 (`:8-17`; `G/T239/gfUtilities.js:98-100`) [ĐỌC; ĐO: không mã 4 chữ số nào khác trong `F9/`] | 1012, 2034 không có (HĐ:142, 578) | **Khác** |
| 🔴 Mã 2057 | chiều xuống: Thần Vàng biến mất ở phòng khác (`F9/T343/GodManager1999.js:45, 65-69`) [ĐỌC] | súng cóc: xuống `{sid: 64, ttl}`, lên là đóng popup (`BC/BanCaWire.cs:68-69`; `GH/BanCaDeskSocket.cs:82-85`) | **Khác**: cùng số, khác nghĩa |
| Tự bắn 2048–2050 | còn dùng: mở popup gửi 2048, bấm Start gửi 2049 (`F9/T334/PopupAutoBotSetting1999.js:267, 356-360`); client tự bắn với `fty` 4 (`F9/T334/ButtonAutoBot1999.js:61-88`) [ĐỌC] | ghi "mã chết" (HĐ:580); lệnh lạ bị bỏ qua (`GH/BanCaDeskSocket.cs:95-97`); `fty` chuyển nguyên (`GH/BanCaSeat.cs:163-188`), HĐ:330 ghi "không bao giờ 4" | 🔴 **Khác**: 2048 im lặng ⇒ màn chờ không hạn, kẹt UI vĩnh viễn (`F9/T334/PopupAutoBotSetting1999.js:244-270, 396-414`; `F9/T229/gfWaitingLayer.js:34-66`) ⇒ server phải trả 2048. `fty` 4 chỉ có ở 2007, 2005 lúc tự bắn mang 0 ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 3.3, 3.4, 9) |
| Hàn Băng 2045–2047, săn nhanh 2200, súng khuyến mãi 2100/2101 | có trong client (`G/T236/gfNetworkGameEvent.js:56-58`; `F9/T341/gfButtonFreeze.js:12-17`; `F9/T338/NetworkGameEvent1999.js:9-11`) [ĐỌC] | chưa làm hoặc đã bỏ (TK:833; HĐ:453) | Giống Sunwin |
| **Cá, đạn, trúng, quyết toán** | | | |
| 2005 bắn | `{BulletMultiple, BulletID: Date.now(), FireType, Angle, DeskStation, isMe, LockedFishID, SkillID?}`, tối đa 20 đạn (`F9/T224/gfGameLayer.js:87-134`; `G/T231/gfBaseConfig.js:55`) [ĐỌC] | `GH/BanCaDeskSocket.cs:46-61`; HĐ:320-338 | Giống |
| 2007 trúng | client tự tính va chạm, gửi `{FishID, Multiple, BulletID, FireType, SkillID?}` (`F9/T217/gfMainController.js:670-674`; `F9/T236/gfNetworkParser.js:938-949`) [ĐỌC] | DB phân xử cá chết, `BulletBook` (`GH/BanCaDeskSocket.cs:63-71`; TK:101-113) | Giống |
| Laser, bom qua 2014 | 27 / `sid` 1 và 43 / `sid` 5 (`G/T231/gfBaseConfig.js:105-111`; `F9/T336/Config1999.js:75-82`) [ĐỌC] | `BC/BanCaWire.cs:42, 75-78` | Giống |
| Danh mục cá | 0–25, 27, 30, 31, 34–37, 43 (`F9/T338/NodePoolConfig1999.js:12-285`); 31 không bao giờ được tạo (`F9/T337/FishManager1999.js:14-18`); mini boss 33 "Trấn Hải Thần" (`F9/T224/gfMiniBoss33.js:439-462`; luật trong ảnh `SP/Info_TranHaiThan_1.png` chữ Việt, `_2.png` chữ Thái); phòng 4 thêm 39, 79 (`F9/T343/GoldenGodConfig1999.js:137-139`) [ĐỌC]; không có 911, 910 [ĐO] | có 31, 911, 90/91/92/96/910, 64 (`GB/FishKinds.cs:90-130`); 33–37 ghi "không có" (HĐ:452) | **Khác** |
| Tốc độ cá | kind 0: 100 · 4: 80 · 6: 40 · 13: 40 · 16: 20 (`F9/T338/NodePoolConfig1999.js:14, 45, 61, 117, 139`) [ĐỌC] | cùng các kind đó: 100,5 · 40,2 · 80,4 · 20,1 · 60,3 (`GB/FishKinds.cs:90, 94, 96, 103, 106`) | **Khác**, không quy về một hệ số chung [ĐO] |
| Hệ số cá | 31 nhãn trong trang thông tin, cùng tập giá trị nền với ta (x2…x300, x20~60, x30~100, x60~200, hai lần x100~500) (`LD:27624-30848`), thêm x5, x20, x40, x80 ở một nhóm nút khác (`LD:30943-31228`); ảnh `SP/Info_HeSoCa.png` [ĐO] | `GB/FishKinds.cs:87-126` | Đã đo 14/12: ô popup tự bắn mang `fishID` + nhãn ⇒ 0–25, 30 trùng ta; x5, x20, x40, x80 là lính mini boss 34–37 ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 4.1) |
| Đàn diễu hành | `pkd` 0..4 → `FishGroup01..05 1999`, lớp riêng của bản (`F9/T336/FishGroupMgr1999.js:13-48`) [ĐỌC] | HĐ:258-274 | **Khác**, đã đo 14/12: chỉ đàn 2 khớp; không 2032, âm dương ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 4.5) |
| Mức đạn | ảnh đạn 0..6 (và 99), loại khác cảnh báo rồi dùng ảnh 0 (`G/T231/gfNodePoolConfig.js:290-316, 340-344`); `TotalGun = 7` (`G/T231/gfBaseConfig.js:54`) [ĐỌC]; bản 1999 không ghi đè [ĐO] | 10 mức mỗi phòng, trần 10 vì Sunwin 1993 có 10 ảnh đạn (`GB/Rooms.cs:30-41`) | **Khác**: `GunValue` chép nguyên `bc` không cắt; súng chỉ có ảnh `gun1..gun7` (`LD:22335-22360`); `TotalGun` không ai đọc ⇒ ≤ 7 mức, cùng số mức mọi phòng ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 3.1) |
| **Tiền** | | | |
| Ví, 2037 | cùng mô hình ví (`G/T221/gfWallet.js:20-77`); 2037 mang số dư tuyệt đối (`F9/T217/gfMainController.js:523-525`) [ĐỌC] | 2037 gửi sau `COMMIT` (HĐ:385-396) | Giống |
| Tiền tệ | VND; đổi `Multiple`, `BulletMultiple`, `Wallet` (`F9/T236/gfNetworkParser.js:837-893`) [ĐỌC] | `toc "VND"`, `cr 1` (`BC/BanCaFrames.cs:93-94`) | Giống |
| Đường tiền server | client không thấy | ký quỹ phiên, lô sổ kép, RTP 96 %, `CatchOdds` dùng RNG mật mã (TK:251-359; `GB/Rooms.cs:34`) | Giống: không phụ thuộc client |
| **Hũ, thông báo, REST** | | | |
| 1007 / 2033 | một đối tượng: client gán `KindID = 32` rồi đọc `amount` (`F9/T337/MainController1999.js:34-38`; đăng ký ở `F9/T217/gfMainController.js:161, 170`) [ĐỌC] | MẢNG `[{kind, am}]` (`BC/BanCaFrames.cs:114-125`; HĐ:125-126) | **Khác** [SUY: nhãn hũ đứng yên] |
| 1012 / 2034, `jpifn` | `{KindID, amount}` cho 79/39 (`F9/T337/MainController1999.js:24-25, 30-33`); `jpifn` là trần hũ 79/39 (`F9/T336/DataStore1999.js:73-82`) [ĐỌC] | không có | **Làm mới** |
| `jpif` | ghi vào `jackpotDragonInfo` (`G/T217/gfDataStore.js:252-253`) [ĐỌC] | `BC/BanCaFrames.cs:95` | Giống |
| 🔴 Thông báo 1008 / 2036 | `data = [tên, tiền, loại]`, loại ∈ {32, 79, 39} (`F9/T336/Config1999.js:85-88`); loại lạ ⇒ chuỗi rỗng ⇒ `JSON.parse("")` lỗi trong `try` ⇒ tin bị bỏ im lặng (`F9/T335/NotifyJackpot1999.js:22-27, 41-52`; `F9/T225/gfNotifyJackpot.js:87-93`) [ĐỌC] | `[tên, 32 \| 64, tiền]` (`BC/BanCaFrames.cs:132-137`; HĐ:544) | **Khác**: dạng hiện tại ⇒ mọi tin bị bỏ; `tên` không phải chuỗi thì ném lỗi ngoài `try` ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 6) |
| REST lịch sử hũ | `GET jackpothistory/fish?serviceId=ktf_1999&from&size&type=GRAND-MAJOR-FORTUNE&betIds&c` (`F9/T335/PopupJackpotHistory1999.js:26`; `F9/T226/gfJackpotHistory.js:54-63, 112-119`) [ĐỌC] | `jackpothistory/fish/v2?…roomType…betIDs` (`GH/BanCaRest.cs:11-20, 39-47`) | **Khác** |
| **Phòng** | | | |
| Phòng | "1" Khám Phá Đại Dương · "3" Săn Hũ Rồng Thần (Rồng 32) · "4" Đón Lộc Thần Tiền (79/39) (LangVi1999 `txtGameMode`; `F9/T336/Config1999.js:70-82`; nút ở `F9/T225/gfLobbyLayer.js:123-176`) [ĐỌC] | 1 Normal · 3 Dragon · 4 Frog (64) (`GB/Rooms.cs:6-16`); cả ba mở cứng (`GH/BanCaLobby.cs:73`) | 1, 3 giống; **4 khác** |
| Rồng (phòng 3) | 2042 `[{Balls, DeskStation}]`; 2043 `{wonJackpot, DeskStation, Result[…]}`; 2044 (`F9/T342/gfDragonManager.js:29-75`) [ĐỌC] | HĐ:455-489 | Giống |
| Thần (phòng 4) | 2042 là mảng `{ItemID 1..7, DeskStation, GoldReward}` (`F9/T343/GodEffectLayer1999.js:87-99`); 2043 có `wonJackpot` thì bắt được, không thì Thần chết (`F9/T343/GodManager1999.js:55-64`); luật chỉ có trong ảnh (`SP/1999_info_huvang.png` "Fortune Caishen Room", `SP/1999_info_hubac.png`) [ĐO] | Thiềm Thừ 64 và súng cóc (HĐ:491-532) | **Làm mới** |

**Kết luận: dùng lại lõi, sửa lớp dây của bản 1999, làm mới phòng 4.**
- **Dùng lại**, không đổi mã: giao vận gf (đường, msgpack, subprotocol, vé bàn, ping, 3000/2019); luồng 1031 → 1001 → 1006 → 3001 →
  2001/2002; 2005, 2007, 2014, 2037; Rồng ở phòng 3; toàn bộ đường tiền server. Lý do: cùng các lớp `gf*`, cùng mã lệnh, mọi ô ta
  đang gửi đều cùng tên; đường tiền không phụ thuộc client.
- **Sửa** dữ liệu và khung theo bản, không đụng đường tiền: khoá `IPMaster1`; 1007/2033 dạng đối tượng; thông báo `[tên, tiền, loại]`;
  REST `jackpothistory/fish` (`type`, `betIds`); danh mục, tốc độ và đàn của 1999; tối đa 7 mức đạn; danh sách phòng mở theo bản.
  Lý do: client tự tính va chạm theo tốc độ của nó, server dùng tốc độ khác thì phân xử "cá còn sống" lệch màn hình [SUY]; banner
  nhận sai dạng thì bỏ tin im lặng.
- **Làm mới** phòng 4 Đón Lộc Thần Tiền (39/79, vật phẩm 2042, 2043, 2057, 1012/2034, `jpifn`, `dur`): luật không có trong mã client, chỉ
  trong ảnh; ta chưa có gì tương ứng. Đề xuất đợt đầu mở phòng 1 và 3; phòng 4 trả 103 (`GH/BanCaLobby.cs:203-206`) tới khi chủ dự án
  duyệt luật Thần (§7.1).
- 🔴 Đây là **bản thứ hai** của họ `BanCa` (`CLAUDE.md` §2): phần riêng của 1993 (Thiềm Thừ, Vua Cá, danh mục và tốc độ,
  `RoomKind.Frog`, `MostBetLevels`, phòng mở, banner, REST v2, `IPMaster88`) chuyển vào thư mục bản ngay trong cùng đợt. Không rẽ
  nhánh theo tên cổng (`CLAUDE.md` §9).

**Việc khi nối dây:**
1. Cấp `IPMaster1` cho cổng (cách cấp: §7.2) → verify: client thật mở socket sảnh và nhận 1001; đột biến: bỏ khoá thì không vào
   được. Lưu ý: tên môi trường chứa `test` / `staging` thì game dùng `appConfig-debug` đóng gói, không đọc `/app-config.json`
   (`G/T589/MiniGameNode.ts:614-623`; `G/T256/loadConfigAsync.js:160-175`).
2. Tách bản 1993 / 1999, tên bản thêm vào [`../THUAT-NGU.md`](../THUAT-NGU.md) cùng commit → verify: Sunwin chạy y nguyên (bộ test Bắn Cá
   và `Platform.Architecture.Tests` xanh).
3. Lớp dây 1999: 1007/2033 là đối tượng `{am}`; 1008/2036 là `[tên, tiền, 32]`; REST `jackpothistory/fish` đọc `type`, `betIds`,
   `serviceId=ktf_1999`; không gửi 2057 nghĩa súng cóc → verify: mỗi khung một bài đi thật đầu–cuối (`CLAUDE.md` §4); đột biến: đổi thứ
   tự `data` ⇒ bài đỏ.
4. Danh mục 1999: tốc độ theo `F9/T338/NodePoolConfig1999.js`; bỏ 31, 911, 90–96, 910, 64; hệ số từ `LD` và `SP/Info_HeSoCa.png`;
   đo lại luật 5 đàn `FishGroup0x1999` như HĐ §5.4 đã làm cho 1993 → verify: bài so bảng tốc độ với tệp client, đủ 31 kind; đột biến:
   sửa một tốc độ ⇒ đỏ.
5. Mức đạn: 7 mức mỗi phòng, trần theo bản → verify: `Rooms.Validate` của bản 1999 từ chối mức thứ 8.
6. Phòng mở theo bản; phòng đóng thì 1006 `{kind: "4"}` trả 103, không mở phiên, không ký quỹ → verify: `COUNT(*)` phiên sau khi thử
   vào phòng 4 không đổi.
7. Lệnh lạ 2049, 2050, 2200, 2045: giữ cách bỏ qua hiện nay; 🔴 **2048 phải được trả** (im lặng kẹt UI, đo 14/12); `fty` 4 chỉ ở 2007
   ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 3.4, 9).
8. Hợp đồng dây Bắn Cá đời B ở `go88/`: chỉ ghi phần khác HĐ, mỗi ô có `file:dòng`.

## 4. C5

Viết tắt. Go88 (đường dẫn tính từ `assets/`): **AD** = `scripts/T067/C5GameAdapter.ts` · **MCGH** = `scripts/T642/MessageCardGameHandler.ts`.
Tám bundle là tám bản biên dịch của CÙNG một khung C5 (`C5_VERSION = "0.1.74"`, dòng 13 cả tám tệp) [ĐỌC]: **BAC**
`subgames/c5_baccarat/scripts/T068/C5BaccaratBuild.ts` · **BAC2** `subgames/c5_baccarat2/scripts/T069/C5Baccarat2Build.ts` · **BC**
`subgames/c5_baucua103/scripts/T069/C5BauCua103Build.ts` · **RH** `subgames/c5_rongho/scripts/T069/C5RongHoBuild.ts` · **RLT**
`subgames/c5_roulette/scripts/T069/C5RouletteBuild.ts` · **SBW** `subgames/c5_sicbobigwin/scripts/T069/C5SicboBigWinBuild.ts` · **TXJ**
`subgames/c5_taixiujackpot/scripts/T069/C5TaiXiuJackpotBuild.ts` · **XD** `subgames/c5_xocdialivebigwin/scripts/T069/C5XocDiaLiveBigWinBuild.ts`.
Ta: **GH/** = `backend/src/Platform.GameHost/Games/` · **IG/** = `backend/src/Platform.Infrastructure/Games/` · **API/** = `backend/src/Platform.Api/`
· **src/** = `backend/src/`.

Ở chế độ host, cấu hình thật đi qua `hostGameConfig` (dòng 540-544 mỗi bundle, đọc `getConfig(cfgKey)` của host); `installC5Envs`,
`c5FgConfigFor`, `c5ConfigFor` không ai gọi [ĐO: `git grep -c -E 'installC5Envs|c5ConfigFor|MainFairyC5' 943b859c0 -- assets/scripts` ⇒ 0].

### 4.1 Vị trí khung chung trong từng bundle [ĐO]

| Bundle | Khoá cấu hình host | `C5Config` · `doGetToken` · `getLiveUrl` | `C5WsGame` | `_loadIframe` | Bộ xử lý khung |
|---|---|---|---|---|---|
| XD | `xocdialbw` (10150) | 7084 · 7150 · 7162 | 7250 | 5418 | 7286-7337 |
| TXJ | `taixiujp` (9789) | 7084 · 7150 · 7162 | 7250 | 5418 | 7330-7391 |
| BC | `bauCua` (9071) | 8517 · 8583 · 8595 | 8683 | 7888 | 8744-8810 |
| RH | `rongHo` (10147) | 9583 · 9649 · 9661 | 9749 | 8954 | 9811-9879 |
| RLT | `rouletteBigWin` (12610) | 10236 · 10302 · 10314 | 10402 | 5500 | 10493-10573 |
| SBW | `sicboBigWin` (10616) | 10113 · 10179 · 10191 | 10355 | 9484 | 10450-10574 |
| BAC | `baccarat` (10591) | 7293 · 7359 · 7371 | 7459 | 5627 | 7504-7552 |
| BAC2 | `baccarat2` (11616) | 7293 · 7359 · 7371 | 7459 | 5627 | 7519-7590 |

### 4.2 Bảng chung

| Mục | Go88 | Ta | Đánh giá |
|---|---|---|---|
| Giao vận game | WebSocket; URL = ô `wsGame` (`…/ws?token={{token}}&tableId={{tableId}}`, AD:58), thay chỗ giữ rồi nối `&gameId=` (XD:7251-7261); mở xong không gửi gì, chờ khung đầu (XD:1372, 1477-1482) [ĐỌC] | `/ws/c5-live` (`IG/Live/Shell/C5BundleCatalog.cs:12`); đọc `gameId`, `token` trên query (`GH/Live/C5/C5LiveHosting.cs:113-127`); gửi 100 ở nhịp đầu (`GH/XocDia/C5/XocDiaC5Seat.cs:45-58, 127`) [ĐỌC] | Giống; đường dẫn chỉ là cấu hình |
| Mã hoá | JSON text; `sendObj` chèn `gameId` vào MỌI lệnh (XD:7268-7277); nhận `JSON.parse`, rẽ theo `code` (XD:7286-7294) [ĐỌC] | JSON phẳng `{code,…}`; không MessagePack, không khung đăng nhập, không ping ([`../HOP-DONG-XOC-DIA-C5.md`](../HOP-DONG-XOC-DIA-C5.md):66-68, 79-84) [ĐỌC] | Giống |
| Nhịp | im 30 s ⇒ nối lại, tối đa 30 lần (XD:1352-1356, 1504-1530); `isConnected` đòi đã nhận một khung có `code` (XD:1410-1412, 7294) [ĐỌC] | nhịp 1 s (`GH/Live/C5/C5LiveSocket.cs:46`) [ĐỌC] | Giống, đủ dùng [SUY] |
| Xác thực game | `token` = localStorage `user_token`, rỗng thì `GamePlayManager.token` (AD:320-344) = token đăng nhập cổng ([`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md):355); 198 ⇒ xin lại host ≤ 3 lần rồi đóng (XD:7150-7161, 7321-7329) [ĐỌC] | `token` phải là vé agent của REST get-token (`API/Live/LiveEndpoints.cs:119-130`; `IG/Live/LiveAgentTickets.cs:30-80`); vé lạ ⇒ nhận socket, gửi `{"code":400,"user":"Anonymous"}` rồi đóng (`GH/Live/C5/C5LiveHosting.cs:127-139`; `C5LiveSocket.cs:55`) [ĐỌC] | **Khác**: Go88 hiện "Lỗi máy chủ" (XD:7312-7314) rồi nối lại cùng token tới 30 lần [SUY] |
| REST phụ | không gọi REST nào của nhà cung cấp [ĐO: `git grep -c -E 'refresh-money\|refreshMoney\|REFRESH_MONEY'` và `'get-token\|/gameapi/\|stream-token\|streamToken'` trên `assets/subgames/c5_*` ⇒ 0] | CONFIG → get-token → refresh-money ([`../HOP-DONG-XOC-DIA-C5.md`](../HOP-DONG-XOC-DIA-C5.md):41-49; `API/Live/LiveEndpoints.cs:38, 119-130`) [ĐỌC] | **Khác**: Go88 bỏ cả chuỗi |
| Định danh bàn | `gameId` dạng `lctp_*` (MCGH:198-205; AD:51-124); riêng Roulette ở FALLBACK là `roulette_77886` (AD:124) [ĐỌC] | id ngắn `bc_77784`, `xd_77786`, `sb_77783`, `sb_77782`, `dt_314`, `bacca_77778`, `bacca_77779`; chỉ Roulette là `lctp_roulette_77886` (`GH/Roulette/Live/RouletteLiveWire.cs:15`); tra đúng từng ký tự, lạ ⇒ 404 (`GH/Live/C5/C5LiveHosting.cs:113-118`); Xóc Đĩa còn bỏ lệnh mang `gameId` khác (`GH/XocDia/C5/XocDiaC5Seat.cs:70`) [ĐỌC] | **Khác** 7/8 bàn |
| Mã lỗi | bộ xử lý không có nhánh `code 1` (vd XD:7294-7335: có 100–104, 108, 400, 408, 409, 416, 198, 199, 413; không `case 1`, không `default`); từ chối 408/409/416 (XD:7315-7320), 413 (7333-7334); hết phiên 198 (7321-7329), thôi nối 199 (7330-7332) [ĐỌC] | từ chối = `code 1` (`GH/XocDia/C5/XocDiaC5Seat.cs:214-295`; `GH/XocDia/C5/XocDiaC5Frames.cs:303`; `GH/TaiXiu/C5Jackpot/TaiXiuC5JackpotFrames.cs:273`); hết vé = 400 Anonymous [ĐỌC] | **Khác**: bị từ chối thì Go88 im lặng [SUY] |
| Số dư | đọc `balance` ở 100 và 102/103 (XD:7305-7307, 11107-11148, 11271-11279), không tự hỏi lại [ĐỌC] | [ĐO: `grep -rn -i '"balance"'` theo bàn] có ở BauCua/Live, XocDia/C5, Roulette/Live; **không** ở Sicbo/Live, Baccarat/Live, Baccarat/LongBao, RongHo/Live, TaiXiu/C5Jackpot (client Sunwin tự gọi refresh-money) | **Khác** ở 5 bàn |
| Chat | `urlSocketChat` = `…/chatroom?access_token={{token}}&room_id=<phòng>` (AD:57, 87); `{type:"PING"}` mỗi 15 s (XD:1653, 1811-1816); im 30 s ⇒ nối lại (XD:1356) [ĐỌC] | `/ws/c5-chat` (`IG/Live/Shell/C5BundleCatalog.cs:15`); đọc `access_token`, vé lạ ⇒ 401 (`GH/Live/C5/C5LiveHosting.cs:177-187`); bỏ mọi khung trừ FRONT_ROOM_DATA / FRONT_MESSAGE, kể cả PING (`GH/Live/C5/C5ChatSocket.cs:254-268`); tự gửi PONG mỗi 30 s (`C5ChatSocket.cs:41, 46`) [ĐỌC] | Giao thức và tên phòng giống; **khác** token; PONG 30 s sát ngưỡng 30 s [SUY] |
| Video | iframe trang player `urlLive + urlLivePath` (`livestream/c5/streamC5_v2.html?gameId=…`, AD:100), thêm `token`, `authLive`, `gameId`… (XD:7162-7209) [ĐỌC]; trang không có trong repo client [ĐO] | V-B: POST `stream-token` ⇒ `{success:1, data:{token, url}}` (`API/Live/LiveEndpoints.Video.cs:58, 83-125`) [ĐỌC] | **Khác**: Go88 không gọi `stream-token` |
| Cấu hình | profile `c5Config` ⇒ `install` (`scripts/T606/GameConfigManager.ts:1302-1307`); có profile thì thay hẳn FALLBACK (AD:305-315); FALLBACK 6 khoá, ghi cứng host nhà vận hành cũ, thiếu `baccarat2`, `taixiujp` (AD:49-134) [ĐỌC] | REST CONFIG theo bundle (`IG/Live/Shell/C5BundleCatalog.cs:75-82`) hoặc ô boot `c5_baucualive_ws_url` (`API/ClientConfig/BootWireModels.cs:110`) [ĐỌC] | **Khác**: Go88 không gọi CONFIG |
| Lịch sử, xếp hạng | qua host: GET `bet_history_url/?from=&size=&game_id=<gameId>` (AD:349-375; `scripts/T075/SlotLSCView.ts:57-76`, dòng `_source{id, game_winlost, game_stake, created_time}` 111-123); `urlRanking + top/\|top-jp/ + gameId + /daily\|/weekly + /win` (`scripts/T611/PopupXepHangGame.ts:410-459`); prefab lịch sử chọn theo chuỗi con của `gameId` (`scripts/T067/C5GameLSCView.ts:6-13, 43-53`) [ĐỌC] | xếp hạng `/api100/gameapi/public/ranking` (`IG/Live/Shell/C5BundleCatalog.cs:21`); lịch sử qua socket 211/219/220 ([`../HOP-DONG-XOC-DIA-C5.md`](../HOP-DONG-XOC-DIA-C5.md):79-84) [ĐỌC] | **Khác** |

### 4.3 Theo bundle

Ghép bàn theo `tableId` / `gameId` ở AD:51-131 và `C5_CONFIGS.stag103` (dòng 135-238 mỗi bundle), tên id ở MCGH:198-205 [ĐỌC]. Tên
phòng chat ở cột "Giống" trùng từng ký tự với hằng của ta [ĐỌC].

| Bundle | Game của ta | Giống | Khác / thiếu | `file:dòng` Go88 · ta |
|---|---|---|---|---|
| `c5_xocdialivebigwin` | **321** Xóc Đĩa C5Live, bàn 77786 | 200 `{code, tableId, bets:[{type, amount}]}`, 201 `{code, tableId, amount}`; cửa `even/odd/0_red…4_red`; tỷ lệ 1.96/14.5/3.7/2.55; 12 mức tip = 12 mức quà; phòng `xocdia_77786` | 100 của ta thiếu `roundId/state/dealerName/tableBets`; 101 không `multipliers` (XC2 = A) ⇒ bảng BigWin (XD:7367-7433) không bao giờ hiện; kết quả khử trùng bằng `result`, mở lại khi `betting` (XD:11184, 11227-11270) [SUY: vẫn chạy] | XD:2182-2237, 7340-7365, 10722-10729, 11107-11279 · `GH/XocDia/C5Live/XocDiaC5LiveHosting.cs:13`; `GH/XocDia/C5/XocDiaC5Wire.cs:13-16, 52-53`; `src/Games.XocDia/C5/XocDiaC5Gates.cs:44-50` |
| `c5_taixiujackpot` | **327** Tài Xỉu JP, bàn 77782 | cửa `small/big/odd/even`; hũ `jackpotAmounts.jackpot` + slot `jackpot`; phòng `sicbo_77782` | Go88 xử 105 `rounds`, ta không gửi [ĐO] — Go88 cũng đọc `history` ở 100 (TXJ:10762) [SUY: đủ]; 100 của ta không `balance`, không `roundId`; host thiếu scene (AD:38; `scripts/T063/GameDefine.ts:138-144`) dù có bundle (`scripts/_bundle/GameBundleConfig.ts:17`) | TXJ:7279-7396, 9789, 10758-10894 · `GH/TaiXiu/C5Jackpot/TaiXiuC5JackpotWire.cs:13, 19, 22-42`; `IG/Live/C5/C5GameOptions.cs:82` |
| `c5_baucua103` | **323** Bầu Cua Live, bàn 77784 | cửa `chicken/deer/gourd/fish/shrimp/crab`; 104 `result` chuỗi thô của Dealer + `win` (Go88 nhận chuỗi lẫn mảng, BC:9997, 10154); có `balance`; phòng `bau_cua_77784` | không `roundId` ⇒ Go88 khoá kết quả theo mặt, mở lại khi `betting` (BC:10067, 10248) [SUY: vẫn chạy]; 4xx lạ rơi vào `default ≥ 400` = báo từ chối (BC:8801-8802) | BC:8721-8810, 9071, 9997, 10248 · `GH/BauCua/Live/BauCuaLiveWire.cs:12, 18, 21-34`; `src/Games.BauCua/Live/BauCuaLiveAnimals.cs:19` |
| `c5_rongho` | **320** Rồng Hổ Live, bàn 314 | cửa và hệ số 2/11/51/2; `suited` lên dây là `suited_tie` (RH:9931-9936); phòng `dragontiger_314` | không `balance`; client khai 102, 105, 107, 109-111, 198, 199, 403, 408, 409, 416 mà ta không gửi; ta gửi 1, 114 (bị bỏ) và 406, 412, 417 (đi qua `default`) | RH:9787-9810, 9855-9871, 9883-9936, 10147 · `GH/RongHo/Live/RongHoLiveWire.cs:13, 23-40`; `src/Games.RongHo/Live/RongHoLiveRules.cs:19-29` |
| `c5_sicbobigwin` | **322** Sicbo Live, bàn 77783 | cửa `odd/small/triple/big/even/s_triple:N/s_pair:N/dice:N/points:4..17/pair:XY`; phòng `sicbo_77783` | 406 của ta là "chữ hiện nguyên văn" (`GH/Sicbo/Live/SicboLiveFrames.cs:220`) nhưng Go88 tra bảng trước `message` ⇒ luôn "Bạn không đủ số dư" (SBW:10570-10573); không `balance`; Go88 chờ 100 tối đa 4 s rồi nối lại (SBW:10452-10474), ta gửi 100 ở nhịp đầu [SUY: kịp] | SBW:10395-10449, 10450-10574, 10616 · `GH/Sicbo/Live/SicboLiveWire.cs:12, 18, 21-33`; `src/Games.Sicbo/Live/SicboLiveGates.cs:75-84` |
| `c5_baccarat` | **328** Baccarat Long Bảo, bàn 77779 | 9 cửa qua `SRV_TO_UI` / `UI_TO_SRV`; ta gửi `multipliers: {}`; phòng `baccarat_77779` | không `balance`; `code 1` bị bỏ (BAC:7504-7552) | BAC:10485-10556, 10591 · `GH/Baccarat/LongBao/BaccaratLongBaoWire.cs:10, 19, 28-40`; `src/Games.Baccarat/LongBao/BaccaratLongBaoGates.cs:53-61` |
| `c5_baccarat2` | **324** Baccarat Live (hũ), bàn 77778 | 5 cửa khi `_plain` (`"baccarat" !== _cfgKey`, BAC2:11711); hũ 117/118; lệnh 219, 220; `jackpotAmounts.jackpot`; phòng `baccarat_77778` | FALLBACK không có `baccarat2` ⇒ bắt buộc profile; không `balance` | BAC2:7500-7590, 9713, 11508-11550, 11616 · `GH/Baccarat/Live/BaccaratLiveWire.cs:12, 21, 30-46`; `IG/Live/C5/C5GameOptions.cs:87` |
| `c5_roulette` | **435** Roulette Live, bàn 77886 | cửa ngoài + cửa ghép `t:i_j`; có `balance`, `roundId`, `multipliers`; 100 có `history` ⇒ Go88 không cần 210 (RLT:13605) | FALLBACK gửi `roulette_77886` (AD:124) mà ta nhận `lctp_roulette_77886` ⇒ 404 nếu chạy FALLBACK; theo profile (MCGH:205) thì khớp | RLT:6828-6839, 12610, 13605 · `GH/Roulette/Live/RouletteLiveWire.cs:15, 21, 24-38`; `src/Games.Roulette/Live/RouletteLiveGates.cs:63-79` |

Bí danh `gameId` (Go88 → ta): `lctp_baucua_77784` → `bc_77784` (323) · `lctp_xocdia_77786` → `xd_77786` (321) · `lctp_baccarat_77779`
→ `bacca_77779` (328) · `lctp_baccarat_77778` → `bacca_77778` (324) · `lctp_dragontiger_314` → `dt_314` (320) · `lctp_sicbo_77783` →
`sb_77783` (322) · `lctp_sicbo_77782` → `sb_77782` (327) · `lctp_roulette_77886` = `lctp_roulette_77886` (435) [ĐỌC: hằng `GameId` ở các
tệp `*Wire.cs` trên; `IG/Live/C5/C5GameOptions.cs:70-92`]. 329 (Xóc Đĩa JP, bàn 77785) không có bundle ở Go88.

Đóng câu hỏi mở 2 của [`go88/README.md`](go88/README.md) §6: #64 = `c5_baccarat2` → 324 (khoá `baccarat2`, bàn 77778 trong
`C5_CONFIGS.stag103`, 5 cửa + hũ); #69 = `c5_taixiujackpot` → 327, cần vá scene; #70 = `c5_roulette` → 435, id `lctp_roulette_77886`.

**Kết luận:**
- **Dùng lại**, không đổi: luật thuần `Games.*` (tên cửa trùng ở cả 8 bundle; tỷ lệ Rồng Hổ, Xóc Đĩa trùng), lớp tiền Live chung
  (`game.live_bet_*`, AK 73 / RK 32), kết quả qua relay (cổng không mở socket nhà cung cấp: kế hoạch bước 1.2; quyết định ở
  [`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) mục 7, câu 4), logic bàn và ghế của 8 bàn. Bàn ↔ gid một–một, không thêm bàn.
- **Sửa** dây socket game và chat, gom thành MỘT phương ngữ "C5 đời B" sau interface của cổng (`CLAUDE.md` §9): (1) xác thực bằng token
  cổng; (2) bí danh `lctp_*` cho 7 bàn, cả ở bộ lọc `XocDiaC5Seat.cs:70`; (3) từ chối = mã 4xx + `message` thay `code 1`, hết phiên =
  198/199 thay 400 Anonymous; (4) đẩy `balance` (102 `BALANCE_UPDATE`, RH:9790) ở Sicbo, Baccarat, Long Bảo, Rồng Hổ, TX JP; (5) chat trả
  PONG cho mỗi PING; (6) nên gửi `roundId` ở 321, 323, 327. Lý do: khung, ô, cửa trùng; chỉ lệch ở rìa (id, token, mã lỗi, số dư, nhịp
  chat).
- **Làm mới** (nhỏ đến vừa): REST lịch sử cược và xếp hạng theo hình host Go88; trang player video cho `urlLivePath` (+ CSP); khối
  `c5Config` 8 khoá trong profile cổng. Lý do: Go88 không gọi CONFIG / get-token / refresh-money / stream-token, và đọc lịch sử, xếp hạng
  qua host.
- **Client**: chỉ vá host `C5GameAdapter` (bỏ host nhà vận hành cũ ở FALLBACK — `CLAUDE.md` §7; thêm `baccarat2`, `taixiujp`; thêm
  `C5TaiXiuJackpotBuild` vào `C5_SCENES` và `GameDefine`). Không đụng 8 bundle.

**Việc khi nối dây:**
1. Interface phương ngữ C5 theo cổng (xác thực, bí danh id, mã lỗi, `balance`, nhịp chat) + bản "đời B" → verify: mỗi bundle một bài
   đi thật đầu–cuối ở JSON: 100 → 200 → 103 → 104 (`CLAUDE.md` §4).
2. Xác thực (§7.2) → verify: token hợp lệ ⇒ 100; token hết hạn ⇒ 198 rồi 199, không vòng nối lại (XD:1355 `MAX_RETRY = 30`); đột
   biến: trả lại 400 Anonymous ⇒ bài đỏ.
3. Bí danh 8 `gameId` ở chỗ tra `ByWireGameId` (`GH/Live/C5/C5LiveHosting.cs:114`) và ở lệnh lên → verify: 8 id `lctp_*` ⇒ 100;
   đột biến: bỏ một dòng ⇒ 404.
4. Ánh xạ `code 1` → mã 4xx theo bảng của từng bundle (XD:7312-7334; SBW:10431-10449; RH:9787-9810) → verify: cược sau giờ đóng hiện
   "Đã ngừng cược"; Sicbo không còn chữ "không đủ số dư" sai.
5. `balance` ở 5 bàn → verify: cược / thắng đổi số dư trong bundle mà không tải lại.
6. Chat: PONG đáp PING → verify: phiên chat giữ hơn 5 phút không nối lại.
7. REST lịch sử (`bet_history_url`, dòng `_source`) và xếp hạng (`top/`, `top-jp/`, `daily` / `weekly`); đọc prefab
   `LSCContent/GameC5/contentLSCC5*` trước → verify: màn lịch sử của host hiện ván vừa chơi.
8. Trang player cho `urlLivePath` + CSP `frame-src` → verify: video chạy trong iframe ở 8 bundle.
9. Profile `c5Config` 8 khoá trỏ host cổng (`wsGame` → `/ws/c5-live?token={{token}}&tableId={{tableId}}`, `urlSocketChat` →
   `/ws/c5-chat`, tên phòng giữ nguyên) + vá adapter / `GameDefine`. Cạm bẫy: `UserInfo.initFromLogin` chỉ vào chế độ thật khi cấu
   hình host có `baccarat` / `bauCua` / `rongHo`, thiếu thì vàng demo 5e7 (XD:1205-1218); XD chạy demo nếu thiếu cấu hình hoặc token
   (`_tryConnectReal`, XD:10305-10335) → verify: ô TX JP mở `c5_taixiujackpot`; cả 8 bundle chạy chế độ thật.

## 5. Volta

Viết tắt. Go88 (từ `assets/scripts/`; riêng `subgames/…` từ `assets/`): VCM `T768/VoConfigManager.ts` · RVC `T607/RMCVoltaConfig.ts` ·
VLS `T765/VoLoginScene.ts` · VHM `T753/VoGameHTTPManager.ts` · VWH `T753/VoWebSocketHandle.ts` · VVC `T762/VoVoltaController.ts` · VUI
`T751/VoUserInfo.ts` · VLV `T759/VoLSCView.ts` · VPL `T125/VoltaPlugin.ts` · MCGH `T642/MessageCardGameHandler.ts`.
Ta (từ `backend/src/Platform.GameHost/Games/Volta/`; `Games.Volta/…`, `Platform.*/…` từ `backend/src/`): VCR
`Classic/VoltaClassicRoutes.cs` · VCB `Classic/VoltaClassicBodies.cs` · VCF `Classic/VoltaClassicFrames.cs` · VPG `VoltaPages.cs`.
Client Sunwin 313: `Client/assets/volta_game/_restored_scripts/` (ghi `SW:`).

| Phần | Go88 (bundle `vo`) | Ta (313 `Classic`) | Giống / khác ⇒ việc |
|---|---|---|---|
| Bản, chế độ | Chỉ một bản: id chuỗi `GAMEID.VOLTA = "sb_volta"` (MCGH:185), không có số trong `GAME` (MCGH:80-125) [ĐO]; scene `VoMainScene` thuộc bundle `vo` (`_bundle/GameBundleConfig.ts:86`); không dấu vết 325 [ĐO] | 313 `Classic` và 325 `Balance`, cả hai trên lớp tiền Live (`Platform.GameHost/Games/Live/LiveGameCatalog.cs:28-29`; `Platform.Infrastructure/Games/Live/Money/LiveRulesCatalog.cs:33-34`) | Go88 ứng với 313; 325 không dùng |
| Nhà cung cấp, dữ liệu | API "gali" của sb21: `…/volta/setting?agentId=1` (VCM:57); chính mã này có sẵn skin `sunwin` (brand `sun`, agent 32) (VCM:95-97, 209-210) [ĐỌC] | worker đọc feed sb21 bằng agent 32, ghi `game.live_round`, `game.volta_match` ([`../THIET-KE-VOLTA.md`](../THIET-KE-VOLTA.md):220); relay mang `volta_match` (có `hash`, `result_code`) và `volta_feed` (`Platform.Infrastructure/Games/Live/Relay/LiveRelayContract.cs:24-25, 73-97`) | Cùng nhà cung cấp, cùng API với 313 [SUY, dựa vào skin agent 32]. Dữ liệu: dùng lại qua relay (bước 1.4) |
| Khởi động | `urlSetting` ghi cứng (prod, staging) (VCM:55-61); khoá localStorage đè được (VLS:102-105); setting hỏng ⇒ tải tệp trên `raw.githubusercontent.com` (VCM:45; VLS:116-142) rồi ghi `urlSetting` mới, giữ cho mọi lần sau (VLS:127-128). `voltaConfig` của profile chỉ có đường tương đối, không có `urlSetting` (RVC:3-21) [ĐO]. Host oauth (VCM:56, 59) là mã chết [ĐO] | vá #54 khoá `getSetting` = `/volta/setting?agentId=` trong endpoints.json ([`../THIET-KE-VOLTA.md`](../THIET-KE-VOLTA.md):727-728); route `/volta/setting` (VCR:38) trả `domains` trỏ về ta (VCB:75-91) | Đường `/volta/setting` đã trùng. Vá client: setting cùng origin; bỏ nhánh GitHub và host oauth (cơ chế dự phòng tên miền của chủ cũ, `CLAUDE.md` §7) |
| Xác thực | Không có vé Volta riêng: mọi REST và socket mang token sảnh `GamePlayManager.token` (VUI:71-73), ở header `token` và query `token` (VHM:195-198, 283-289; RVC:16); `getUserByToken` đọc `localStorage.user_token` (VLS:55-72) [ĐỌC; ĐO: không get-token, không loginAccessToken] | vé agent lấy bằng `?command=get-token` (SW: `r001/VoltaConfig.ts:70`); REST và socket tra vé qua `LiveAgentTickets` (VPG:17-21, 43); socket chat đã xác thực bằng access token sảnh (`VoltaChatSocket.cs:312`) | Sửa: phương ngữ Go88 nhận access token sảnh thay cho vé (§7.2) |
| Mã HTTP lỗi | GET: 500 ⇒ báo lỗi; ≥ 418 (kể cả 503) ⇒ popup bảo trì rồi về sảnh (VHM:155-156, 93-109); 400–417 ⇒ báo lỗi. POST: ≥ 500 ⇒ báo lỗi; 418–499 ⇒ bảo trì (VHM:247-251) [ĐỌC] | 401 khi vé chết; 503 khi không đọc được vé (VPG:26; VCR:66-75); 503 + `{errorCode:418}` cho setting lúc bảo trì (VCR:57-60). Trang Sunwin: phản hồi không 2xx/3xx ⇒ 10 s sau đăng nhập lại toàn phần ([`../HOP-DONG-VOLTA.md`](../HOP-DONG-VOLTA.md):80) | Bảo trì: hiểu như nhau. Sửa: với Go88, 503 cho lỗi tạm đá người chơi về sảnh ⇒ lỗi tạm trả 500 |
| Đường REST | tương đối với `domains.expose` / `betting` (VCM:108-119; RVC:5-15): `/volta?lang=vi&agentId=1`, `/user/getUserByToken`, `/user/getBalanceUser`, `/volta/place-bet`, `/volta/statistics`, `/volta/history`, `/volta/bet/groupReporting`; get-live-link lệch: `/volta/streaming/get-live-link/@event-id?brand=` (RVC:10) [ĐO] | cùng các đường, dưới `/volta` (VCR:37-52); get-live-link ở `/volta/streaming/get-live-link/{eventId}` (VCR:50) | Dùng lại [SUY: ghép URL theo VCM:109-119]; get-live-link dư một đoạn `/volta` ⇒ đè `voltaConfig.urlGetLivestream` (RVC:18-21) |
| Socket | URL = `domains.socket + "/ws?clientId=@client-id&token=@token-id"` (RVC:16; VCM:120-122), nối lại cùng URL (`T753/VoWebSocketConnecter.ts:37-39`). Lên: `"userbal:<tên>"` khi mở (VWH:46-48), `ping_N` mỗi 5 s, N từ 0 (VWH:62-68, 103-110). Xuống: `{pong}`, `{t:"current", d:"<JSON>"}` (VVC:151-171) [ĐỌC] | `/ws/volta?token=` (VCB:27; VCR:273); `current` mỗi 1 s (VCF:20-21); chỉ đáp `ping_N` khi N > 0 (VCF:41-45); chữ khác bỏ qua (`VoltaSocket.cs:158-159`) | Khung giống. Đường lệch ⇒ đè `voltaConfig.urlWebSocket`. `ping_0` không được đáp, client chịu được (VWH:41, 104) [SUY] |
| Trận trong khung | đọc ô `0 1 2 3 7 8 19 20 24 25 29 30` (VVC:268-310); kết quả chỉ hiện khi ô `30` khác rỗng và có ô `25` (`T761/VoDataObject.ts:25-27`; VVC:197-202); ô `29` phải là chuỗi (`""` được); thiếu ô ⇒ `md5Controller.md5 = undefined` (VVC:299-301) ⇒ `showMD5` gặp `undefined.length` ⇒ TypeError (`T762/VoMD5.ts:37, 48`) [ĐỌC] | gửi ô `0 1 2 3 7 8 19 20 24`; có kết quả thêm `25`, `28`; không gửi `29`, `30` (VCF:51-75); feed đã có sẵn ô 29, 30 (`Platform.Infrastructure/Games/Live/Volta/VoltaFeedFrames.cs:168-169`) | Sửa: ô `29` luôn có (`""` khi chưa có mã), ô `30` chỉ khi trận đã có kết quả |
| Kèo, cửa | tách `[7][16][0]` theo dấu cách và `*` (VVC:271-281), thiếu thì 1.98 (`T761/VoDataObject.ts:16-17`); hai cửa Nhà / Khách (VVC:410-416) [ĐỌC] | `"1.98*<trận>h 1.98*<trận>a"` (`Games.Volta/Classic/VoltaClassicMarket.cs:15-16`), trả 19 800 phần vạn (`Games.Volta/Classic/VoltaClassicRules.cs:19`) | Dùng lại |
| Lệnh cược | `POST <betting>/volta/place-bet`, thân `{displayOdds, selectionId, stake, winnings}`, header `token`, `lng: vi` (VVC:408-417); tự khoá khi còn ≤ 3,1 s (VVC:59, 78-81) hoặc trận đang đá (VVC:127-128); phỉnh 1.000 … 10.000.000 [ĐỌC] | cùng thân 4 ô, chỉ đọc `selectionId`, `stake` (VCR:307-326); chỉ nhận cược vào trận của ván đang mở (VCR:157-160); mức 1.000–50.000.000 (`Games.Volta/VoltaRules.cs:18-19`) | Dùng lại. Go88 tự khoá sớm hơn ta: an toàn [SUY] |
| 🔴 Trả lời cược | 2xx có `errorCode` hoặc `status:"BAD_REQUEST"` ⇒ hiện `message`; mọi 2xx khác là THÀNH CÔNG: cộng `stake` cấp gốc vào nhãn, phỉnh bay, âm thanh (VVC:417-433) [ĐỌC] | nhận: `{ticketId, status:"Active", selections:[{stake, winnings}]}`; chưa rõ: `{…, status:"Pending"}`; từ chối: `{}` (VCB:263-282) | Sửa: Go88 coi `{}` là đã nhận, thiếu `stake` cấp gốc ⇒ NaN. Sunwin chỉ xét `ticketId` (SW: `r006/VoltaBetting.ts:122-144`) ⇒ thêm `stake` cấp gốc và cặp `errorCode` + `message` không đổi hành vi Sunwin [SUY] |
| Người chơi, số dư | đọc `cust_login`, `uid`, `balance`; `balance` phải là CHUỖI (client gọi `balance.indexOf`, VUI:47-52, 93-95); làm mới khi sảnh gửi 310 / 317 (VVC:204-209) và sau mỗi cược, đầu pha cược, sau khi thắng (VVC:367, 422, 501) [ĐỌC] | `balance` là số JSON (VCB:107-116); Sunwin gọi `toString()` (SW: `r004/VoltaHttpManager.ts:202`) | Sửa: `balance` dạng chuỗi, hai client đều đọc được [SUY] |
| Thống kê | `[0]` dãy `"H"`/`"A"`; `[1]`/`[2]` là % Nhà / Khách; `[3]`/`[4]` số trận thắng (VVC:313-321) [ĐỌC] | `[1]`/`[2]` số trận, `[3]`/`[4]` % (VCB:133); Sunwin không đọc `[1..4]` ([`../HOP-DONG-VOLTA.md`](../HOP-DONG-VOLTA.md):102) | Sửa: đổi thứ tự `[1..4]` |
| Lịch sử kết quả, lịch sử cược | chung lớp `VoLSCView`: cần `"0"` = tổng số dòng và `"1"` = các dòng, thiếu thì màn chờ không tắt (VLV:42, 59-68, 98); gửi `index` (số trang, từ 0) và `size`: lịch sử cược 5, lịch sử trận 8 (prefab đè mặc định 9 của VLV:24; [`THIET-KE-VOLTA-DOI-B.md`](THIET-KE-VOLTA-DOI-B.md) §9); dòng trận `[1]` = tên giải; dòng vé `[3]` phải là chuỗi (`T763/VoLSCItem.ts:28`), `[4]` chứa `"vs"` [ĐỌC] | kết quả: `Twice({"1":…})`, thiếu `"0"`, `[1]` null (VCB:185-208); cược: JSON thường, thiếu `"0"`, `[3]` null, không đọc `index`/`size` (VCB:219-257) | Sửa. Sunwin nhận cả hai dạng và không đọc ô 1, ô 3 ([`../HOP-DONG-VOLTA.md`](../HOP-DONG-VOLTA.md):105-106) |
| 🔴 Video | gọi get-live-link đúng MỘT lần khi ô `1` bật (`subgames/vo/scripts/T764/VoMatchLiveCurrentInfo.ts:27-31`); iframe = `urlVideoJS + "?link=" + h5Link` + `&skip=`, `&sound=on`, và LUÔN `&token=<token sảnh>` (`subgames/vo/scripts/T760/VoLivestreamUtils.ts:38-50`, `token` ở :46) [ĐỌC] | trả `{h5Link, type:4}` (VCB:293); `/volta/player` chuyển 302 sang trang player của nhà cung cấp mang NGUYÊN query (VCR:247-250); trang Sunwin không gửi `token` ([`../HOP-DONG-VOLTA.md`](../HOP-DONG-VOLTA.md):358-360) | Sửa: token sảnh của Go88 sẽ theo 302 sang nhà cung cấp [SUY] ⇒ bỏ `token` khỏi query. Lúc ô `1` bật mà chưa có link thì trận đó không có video |
| Chat | trên socket MINI: `["6","MiniGame","voltaChatPlugin",{cmd}]` — 1805 đăng ký, 1806 huỷ, 1811 / 1812 gửi `mgs` (VPL:31-82; MCGH:38-43); nhận 1805 `cH[]`, 1811 / 1812 `mgs, fu, c, tst` (`subgames/vo/scripts/T755/VoChatController.ts:402-466`) [ĐỌC; ĐO: không `/ws/sport`] | socket `/ws/sport`, khung `{command}`, phòng `"volta"` của `ILivestreamChat` (`Classic/VoltaClassicHosting.cs:25, 35`) | Làm mới dây (plugin trên socket mini đời B); dùng lại phòng và bot |
| Vào game | ô sảnh `sb_volta` mở `VoMainScene` (`T589/LobbyConstants.ts:71, 134`); sảnh đóng gói không có ô này [ĐO] ⇒ sảnh do server phát phải liệt kê ([`go88/README.md`](go88/README.md) #71) | Sunwin vào từ sảnh Sunwin | Phần sảnh (Pha 2 / 3) |

**Kết luận: dùng lại phần lớn, sửa vỏ 313, làm mới dây chat.**
- **Dùng lại nguyên**: dữ liệu trận và kết quả (feed, `game.volta_match`, gương ván — cổng nhận qua relay của bước 1.4, vốn đã mang
  `volta_match` và `volta_feed`); luật và đường tiền của 313 (`VoltaClassicRules`, `ILiveBetDesk`, AK 73 / RK 32); bàn ảo, top, bot chat,
  `VoltaBoard`, `VoltaMatches`.
- **Sửa** vỏ `Games/Volta/Classic` cho phương ngữ Go88. Sửa chứ không làm mới: đường REST, khung `current`, kèo và mã selection là của
  cùng một API nhà cung cấp; chỗ khác chỉ ở từng ô và ở xác thực. Phần lớn chỗ sửa là THÊM ô mà trang Sunwin không đọc (ô 29/30, `stake`,
  `errorCode`, `"0"`, ô 1 và 3 của dòng) hoặc đổi kiểu mà Sunwin đọc được cả hai (`balance` chuỗi, thứ tự `[1..4]`) ⇒ một bản dùng chung
  được [SUY]; chỉ xác thực và mã HTTP đi theo phương ngữ. Thân dùng chung đổi cả dây của Sunwin ⇒ qua lead + chủ (§7.2).
- **Làm mới**: dây chat — plugin `voltaChatPlugin` trên socket mini đời B thay `/ws/sport`; phòng và bot dùng lại.
- **Không dùng**: 325 `Balance` (Go88 không có client 325).
- **Vá client** (`CLAUDE.md` §7): đường setting cùng origin; bỏ nhánh GitHub và host oauth. Hai đường lệch (socket, get-live-link) chỉnh
  bằng `voltaConfig` của profile, không cần vá.

**Việc khi nối dây:**
1. Vá client: `urlSetting` = `/volta/setting?agentId=` cùng origin (VCM:55-61); bỏ nhánh GitHub và khoá localStorage của nó
   (VLS:101-146); bỏ host oauth (VCM:56, 59) → verify: nhật ký mạng của client thật không có `sb21`, `sportb2`, `githubusercontent`; CSP
   sạch. **Đã làm**: V14 của làn Client (13/12), có trong bản phát hành Hitclub `a4589828e`, chưa có trong bản phát hành Go88 `41bdc9a86`
   ([`THIET-KE-VOLTA-DOI-B.md`](THIET-KE-VOLTA-DOI-B.md) §7 V6, V7).
2. `voltaConfig` của profile (chỉ thêm khi cổng có game, [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md):270-273):
   `urlWebSocket: "?clientId=@client-id&token=@token-id"`; `urlGetLivestream: "/streaming/get-live-link/@event-id?brand=@brand-id"`.
3. Xác thực Go88 bằng access token sảnh (header trước, query sau, như VPG:17-21), qua cùng cửa xác thực socket chat đang dùng → verify:
   token lạ ⇒ 401.
4. Khung `current`: ô `29` luôn là chuỗi; ô `30` chỉ khi trận đã có kết quả → đột biến: gửi `30` trước kết quả (lộ kết quả sớm) ⇒ bài
   đỏ.
5. Thân REST: `balance` chuỗi; thống kê `[dãy, %Nhà, %Khách, thắng Nhà, thắng Khách]`; lịch sử `Twice({"0": tổng, "1": dòng})`, phân
   trang theo `index` / `size`; dòng trận `[1]` = tên giải; dòng vé `[3]` là chuỗi.
6. Trả lời cược: nhận ⇒ thêm `stake` cấp gốc; từ chối ⇒ `errorCode` + `message` "Đặt cược thất bại!"; chưa rõ ⇒ §7.1 → đột biến: trả `{}`
   khi từ chối ⇒ e2e Go88 đỏ (phỉnh hiện như đã cược).
7. Mã HTTP phương ngữ Go88: lỗi tạm trả 500; 503 + `errorCode:418` chỉ cho setting lúc bảo trì.
8. 🔴 `/volta/player`: bỏ `token` khỏi query trước khi chuyển 302 → verify: query có `token` ⇒ `Location` không còn `token`.
9. Chỉ bật ô `1` khi đã có link clip (hoặc get-live-link chờ tới khi có): Go88 không hỏi lại lần hai.
10. Chat: plugin `voltaChatPlugin` (1805/1806/1811/1812) trên socket mini đời B, nối vào phòng `"volta"`; 1805 trả `cH` ≥ 1 dòng.
11. Sảnh: ô `sb_volta` (sceneName `VoMainScene`) trong `configLobby.lobbyInfo`; ánh xạ `sb_volta` ↔ 313 ở tầng cổng (kế hoạch mục
    3.2 A); lịch sử chung có `game_your_bet` (`T625/LSCAllItem.ts:161-165`).
12. Caddy của cổng chuyển `/volta/*` và `/ws/volta` tới gamehost (cổng chỉ chuyển `/ws/card /ws/mini /ws/live`, `deploy/portal/Caddyfile:61`), như ghi chú ở [`../THIET-KE-VOLTA.md`](../THIET-KE-VOLTA.md):510, 621.
13. e2e trên client thật của cả hai cổng: vào game, cược Nhà / Khách, thấy kết quả và MD5, lịch sử, video, chat; đối soát `Livestream*`
    sạch.

## 6. Live Tài Xỉu / Xóc Đĩa (`vgmn_110` / `vgmn_109`)

Viết tắt. Go88 `G:` = `assets/scripts/`. Ta: `Hit/` = `backend/src/Platform.Infrastructure/Games/Live/Hit/` · `Live/` =
`backend/src/Platform.Infrastructure/Games/Live/` · `Sql/` = `backend/src/Platform.Infrastructure/Persistence/Sql/` · `mon/` =
`backend/tools/live-monitor/`.

Ba điều chính:
1. **Hôm nay cổng không phục vụ được `vgmn_110` / `vgmn_109` từ ván HITCLUB 1310 / 1311 qua relay** — thiếu bốn tầng: 1310 / 1311 chỉ
   chạy trong live monitor, trong RAM (`mon/Program.cs:208`; `mon/MonitorStore.cs:9-10`), không vào `game.live_round` của Sunwin, và
   CHECK gid của bảng này không có chúng (`Sql/V450_live_four_more_games.sql:19`); chưa có luật tiền; cổng chưa có server dây Live đời B;
   chưa có video.
2. **Dây Go88 cùng họ với dây upstream HITCLUB** (cùng plugin, số lệnh, tên ô, khung đăng nhập và ping): phía đọc dây này đã có
   (`Hit/HitFeedClient.cs`), dùng làm khuôn khi dựng phía phục vụ.
3. **Dây Go88 khác dây Live Sunwin 305 / 306 gần như toàn bộ** (zone, đăng nhập, plugin; lệnh 15xxx / 14xxx so với 1950–1967; `eid` số
   so với chuỗi; TX 2 cửa so với 4, XĐ 7 cửa so với 6; lịch sử cược qua REST so với lệnh socket) ⇒ không dùng lại khung dây 305 / 306.
   Dùng lại lớp tiền Live chung và relay.

| # | Hạng mục | Client Go88 | Ta | So sánh |
|---|---|---|---|---|
| 1 | Mã game, sảnh | `"vgmn_110"` / `"vgmn_109"` (`G:T642/MessageCardGameHandler.ts:172-173`); số mini 10110 / 10109 (`:111-112`); ô sảnh `qs_txgo-101` / `qs_xocdia-102`, loại `"LiveMini"` (`G:T589/LobbyConstants.ts:53-54`; `assets/_frompack/configLobby_3b7c5b6e.json:751-782`); TX Live không có bundle, chỉ prefab `MiniG/TxGameLive` (`G:T099/TXLiveMinigameNode.ts:75-77`) [ĐỌC] | 1310 / 1311 chỉ khai ở monitor (`mon/Program.cs:208`); Sunwin 305 (`backend/src/Platform.GameHost/Games/TaiXiu/Live/TaiXiuLiveGame.cs:17-22`), 306 (`backend/src/Platform.GameHost/Games/XocDia/Live/XocDiaLiveCommands.cs:17-18`) | Khác: cần mã chuẩn (kế hoạch mục 3.2 A; §7.1) |
| 2 | Socket, zone | `WSLiveGamesHandle` lấy url / zone / subprotocol theo gid từ `configLivestream` (`G:T642/WSLiveGamesHandle.ts:32-73`; `G:T606/LivestreamConfigManager.ts:30-39`); zone mặc định `"MiniGame3"` (`G:T606/GameConfigManager.ts:379-381`) [ĐỌC] | HITCLUB: zone `"MiniGame2"` (`Hit/HitGame.cs:35-40`). Sunwin: `wss://<origin>/ws/tx-live?token`, zone `Livestream` (hợp đồng Tài Xỉu Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):29) | Gần như HITCLUB (zone do profile đặt); khác 305 / 306 |
| 3 | Đăng nhập, ping | `[1,zone,"","",{agentId:"1",accessToken,reconnect:false}]` (`G:T642/WSHandlerBase.ts:528-533`); trả `[1,true]`, 105 = hết token, 104 = bảo trì (`:417-466`); ping `["7",zone,"1",n]` (`G:T642/WSLiveGameHandle.ts:25`) [ĐỌC] | HITCLUB gửi đúng khung này (`Hit/HitFeedClient.cs:9-18`), ping mỗi 1 s (`:181-197`). Sunwin: `[1,"Livestream",username,password,{…}]`, ping mỗi 5 s (hợp đồng Xóc Đĩa Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):45-47) | Giống HITCLUB; khác 305 / 306 |
| 4 | Lệnh TX | plugin `taixiu_live_gateway_plugin` (`G:T099/TXLiveRequestHandle.ts:24`); lệnh 15000–15019 (`G:T099/TXLiveMessage.ts:1-25`); vào bàn: connectWS (`G:T099/TXLiveController.ts:313`), rồi 15012 `{iM:true}` + 15000 (`:299-331`); rời: 15001 + 15013 (`:1341-1361`) [ĐỌC] | HITCLUB cùng plugin, 15000 / 15012, mở ván 15005, kết quả 15006 (`Hit/HitGame.cs:29-36`). Sunwin: `TaiXiuLivestreamPlugin`, 1950–1966 (hợp đồng Tài Xỉu Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):38-58) | Giống HITCLUB; khác 305 |
| 5 | Lệnh XĐ | `xocdia_live_gateway_plugin` (`G:T774/XDLiveWSRequestHandler.ts:19`); 14000–14019 (`G:T774/XDLiveMessage.ts:1-27`); connectWS (`G:T774/XDLiveController.ts:273`), rồi 14000 + 14012 `{iM:false}` (`:381-387`) [ĐỌC] | HITCLUB giống hệt (`Hit/HitGame.cs:39-40`). Sunwin: `ShakeDiskLivestreamPlugin`, 1950–1967 (hợp đồng Xóc Đĩa Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):54-68) | Giống HITCLUB; khác 306 |
| 6 | Ô ván, đếm giờ | 15000 / 14000 có `sid, gS, rmT, tFB, tFP` (ms), `htr`, `bs[{eid,b,bc,v}]`, `wm, dlN, cH, tJpV, errC`; 15005 / 14005 mở ván; 15007 / 14007 tổng từng cửa (`G:T099/TXLiveController.ts:839-1086`; `G:T774/XDLiveController.ts:618-794`) [ĐỌC] | HITCLUB ghi `timeBet` = `tFB` tính bằng **ms** (`Hit/HitFeedClient.cs:330-332`); ở khung đầu `closeAt` = null (`:354`). Cột `time_bet` tính bằng **giây** (`Sql/V352_live_round.sql:23`); lõi tiền tính hạn `LEAST(bet_close_at, first_seen_at + time_bet * 1 s)` (`Live/Money/LiveBetStore.cs:111, 116`) | Đủ ô để đếm giờ. 🔴 Phải SỬA đơn vị: `LEAST` bỏ qua NULL ⇒ ván nối giữa chừng (khung đầu, `closeAt` null) mở cược khoảng 13 giờ (48 000 hiểu là giây) [SUY]. Hôm nay vô hại: `HitFeedClient` chỉ chạy trong monitor [ĐO] |
| 7 | Kết quả TX | 15006 `{d1,d2,d3,wm,jpV,iJp,tJpV,dlN}` (`G:T099/TXLiveController.ts:1036-1066`); `htr` `{d1,d2,d3,sid}` [ĐỌC] | HITCLUB lưu `"d1d2d3"` (`Hit/HitResultParser.cs:24-31`); luật 305 đọc 3 chữ số (`backend/src/Games.TaiXiu/Live/TaiXiuLiveRules.cs:99-111`) | Giống |
| 8 | 🔴 Kết quả XĐ (`d1`) | client vẽ `d1` đồng `chipDo`, còn lại `chipTrang` (`G:T774/XDLiveController.ts:1017-1026`), nhưng sáng cửa `listBtnEntry[d1]` (`:1044-1050`) mà cửa 0 = "4 Đỏ" … 4 = "4 Trắng" (`G:T774/TableCellLSHXocDiaLive.ts:95-111`) ⇒ chỗ sáng cửa coi `d1` là số đồng TRẮNG; cầu lưu `d = 4 − d1` (`:1031`) [ĐỌC]. Màu ảnh: `chipDo` đỏ, `chipTrang` trắng [ĐO] | HITCLUB coi `d1` = số đồng ĐỎ (`Hit/HitResultParser.cs:34-42`) | MỞ: client tự mâu thuẫn (§7.3). Chẵn / Lẻ không bị ảnh hưởng (số đỏ và số trắng cùng chẵn lẻ). Bảng ký hiệu của ảnh luật cũng nghiêng về "trắng"; controller V2 (game khác: `vgmn_111`, lệnh 16xxx) bỏ hẳn hình vẽ `chipDo` (đọc 14/12: `cong/THIET-KE-LIVE-DOI-B.md` §7 đo 1) |
| 9 | Cửa cược | TX `{b,sid,aid:1,eid}`, `eid` 1 = Tài, 2 = Xỉu (`G:T099/TXLiveRequestHandle.ts:20-133`; `G:T606/MiniGameData.ts:72-76`). XĐ `eid` 0..6 = 4Đ, 3Đ1T, 2Đ2T, 1Đ3T, 4T, Chẵn, Lẻ (`G:T774/TableCellLSHXocDiaLive.ts:95-111`) [ĐỌC] | Sunwin: `eid` CHUỖI (hợp đồng Xóc Đĩa Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):61); TX 4 cửa (`backend/src/Games.TaiXiu/Live/TaiXiuLiveGate.cs:8-21`); XĐ 6 cửa, không Sấp Đôi (`backend/src/Games.XocDia/Live/XocDiaLiveGate.cs:3-29`) | **Khác**: TX 2 cửa so với 4; XĐ 7 cửa so với 6 (Go88 thêm 2Đ2T) |
| 10 | Luật, tỷ lệ | TX: client không có tỷ lệ, chỉ hiện `wm` server gửi. XĐ: nhãn trên nút Chẵn / Lẻ 1:2, 2Đ2T 1:2.65, 3-1 1:4, 4-0 1:16 (`assets/subgames/xocdialive/XocDiaLive/XDLive.fire:14398-14524`) [ĐỌC] | `Live/Money/LiveRulesCatalog.cs:12-36` không có 1310 / 1311 [ĐO]; `TaiXiuLiveRules.cs:18` ghi cứng gid 305, trả 19 800; `XocDiaLiveRules.cs:5-27` trả 19 800 / 39 100 / 154 000 | THIẾU: luật mới cho bàn đời B (§7.1) |
| 11 | Danh sách game Live | — | CHECK gid cố định ở `Sql/V450_live_four_more_games.sql:19` (round), `:24` (video), `:29` (bet_round), `:34` (tip), thêm hai CHECK jackpot_pop và guest_close; `Live/LiveFakeFeed.cs:25`; `backend/src/Platform.GameHost/Games/Live/LiveBettingOptions.cs:24`; dòng `game.lease`, `game.game_switch`; phải khớp nhau (`backend/tests/Platform.Ledger.Tests/Live/LiveGameListTests.cs:1-7`) [ĐO: không chỗ nào có 1310 / 1311] | THIẾU: ván gid mới bị CHECK từ chối ở cả Sunwin lẫn cổng [SUY] |
| 12 | Nguồn ván | — | monitor ghi vào `MonitorStore`, "in-memory … no database" (`mon/MonitorStore.cs:9-10`); nền tảng chỉ đăng ký nguồn C5, Sunwin, Volta (`Live/LiveServiceCollectionExtensions.cs:18-54`) [ĐO: ngoài monitor không ai dùng `HitFeedClient` / `HitLiveProvider`] | THIẾU, gốc của mọi thiếu khác |
| 13 | Relay | — | chuyển `live_round`, `live_video_token`, `volta_match`, `volta_feed` (`Live/Relay/LiveRelaySource.cs:39-54`); không lọc theo game (`:98`, `:131-143`) | DÙNG LẠI, khi Sunwin đã có ván (sau dòng 11) |
| 14 | Video | URL = `homeUrl` + `livestreamGames[gid].urlHtml` + `?token&enableSound&authLive&siteKey&effectTip&cmdChatTip=15008&zoneName&jwt` (`G:T099/TXLiveController.ts:1236-1272`; XĐ `G:T774/XDLiveController.ts:1538-1541`); repo client không có trang video (một tệp `.html` duy nhất là `build-templates/web-mobile/index.html`) [ĐO] | vé HITCLUB khoá theo tên miền + IP (`Hit/HitAuthClient.cs:6-13`); monitor chỉ mở được popup vì trang player cấm nhúng (`mon/VideoBroker.cs:59-60, 92-97, 162-166`); V-B khoá theo tên miền operator ([`../THIET-KE-LIVE.md`](../THIET-KE-LIVE.md):1027-1094) | KHÔNG CÓ NGUỒN video cho cổng (§7.1) |
| 15 | Chat, tip, hũ, top | chat 15008 / 14008 (`c` = 0 chat, 999 tip); tip 15017; hũ 15011 / 14011 (`jpl`); 15019 (`iT, tDC`); 14016 (`ps`) (`G:T099/TXLiveController.ts:839-1086`; `G:T774/ChatXDLiveController.ts:78`) [ĐỌC] | HITCLUB chỉ đọc để hiển thị (`Hit/HitFeedClient.cs:317`); lớp tip Live chung AK 74 / RK 33 (`CLAUDE.md` §2) | LÀM MỚI ở server cổng |
| 16 | Lịch sử cược | REST `getSlotsTransactionURL/?from&size&game_id=<gid>` (`G:T075/SlotLSCView.ts:57-76`); chi tiết `<urlTXLive \| urlXDLive>round/info/` lấy `resultImgLink` (`G:T101/TXLiveSlotLSCView.ts:28-39`; `G:T774/XDLiveSlotLSCView.ts:28-39`) [ĐỌC] | Sunwin: lệnh socket 1954 (hợp đồng Xóc Đĩa Live của Sunwin (repo Sunwin; gỡ khỏi repo này ở gói 2G):63) | Khác: Go88 dùng REST |
| 17 | Sảnh | socket mini gửi 10003 / 10004 kèm gid 10110 / 10109 (`G:T642/MessageCardGameHandler.ts:287-288`; `G:T099/TXLiveMinigameNode.ts:163-188`); `errC` 10005 = bảo trì (`G:T589/LobbyViewController.ts:1655-1671`) [ĐỌC] | chưa có | LÀM MỚI (việc nhỏ) |
| 18 | Đường cũ đã chết | socket TechPlay (`G:T606/GameConfigManager.ts:284`) không ai mở; REST gameland (`G:T100/TaiXiuLiveApiRequestHander.ts:13`, `G:T774/XDLiveApiRequestHander.ts:13`) chỉ nhánh TechPlay gọi, trừ `round/info`; `SubscribeTaiXiuLive` / `SubscribeXDLive` không ai gọi [ĐO] | — | KHÔNG làm |

**Kết luận:**

| Phần | Kết luận | Lý do và việc |
|---|---|---|
| Nguồn ván 1310 / 1311 | **SỬA** | Đưa `HitLiveProvider` từ monitor sang worker Sunwin, có công tắc; monitor đọc lại từ DB theo tiền lệ `--sunwin-from-db` (`mon/Program.cs:35-62`). Lý do: mỗi tài khoản chỉ một bên giữ socket ([`../THIET-KE-LIVE.md`](../THIET-KE-LIVE.md):214-240), và cổng không bao giờ mở socket nhà cung cấp (kế hoạch bước 1.2). Kèm sửa đơn vị `time_bet` (dòng 6). Chạm Sunwin ⇒ qua lead + chủ. Đúng quyết định "Có live đầy đủ" (kế hoạch mục 7, câu 4) |
| Danh sách game Live, DB | **SỬA** | Mở rộng 6 CHECK và 2 danh sách trong mã; thêm dòng lease và công tắc (dòng 11); một migration cho mọi cổng |
| Relay | **DÙNG LẠI** | không lọc theo game (dòng 13) |
| Lớp tiền Live chung | **DÙNG LẠI** lớp tiền; **LÀM MỚI** luật | Bộ cửa khác (dòng 9) ⇒ luật là một bản mới trong thư mục họ; phép tính của 305 / 306 dùng lại được nếu chủ giữ cùng tỷ lệ |
| Dây client Live đời B | **LÀM MỚI** | khác 305 / 306 ở mọi tầng (dòng 2–5, 9, 16); khuôn tên ô và lệnh lấy từ `Hit/HitGame.cs`, `Hit/HitFeedClient.cs` |
| Profile `configLivestream` | **LÀM MỚI** | client lấy socket, zone và video từ profile (dòng 2, 14) |
| Video | **KHÔNG CÓ NGUỒN** | vé HITCLUB khoá tên miền + IP, trang cấm nhúng (dòng 14) ⇒ §7.1 |

**Việc khi nối dây:**
1. Worker Sunwin (qua lead + chủ): đăng ký `HitLiveProvider` cho TX / XĐ sau công tắc (`Live/LiveServiceCollectionExtensions.cs:18-54`
   hiện chỉ có C5, Sunwin, Volta); `deploy/live-monitor/hit-keeper.js` đẩy token sang worker; monitor thêm chế độ đọc TX / XĐ HITCLUB
   từ DB. Trước khi làm: đo hai socket trên một tài khoản (§7.3).
2. Sửa đơn vị và hạn cược ở `Hit/HitFeedClient.cs:330-332, 354` (dòng của bản trước L2c; đã sửa, `THIET-KE-LIVE-DOI-B.md` §4 L2c): `time_bet` ghi giây; khung đầu đặt `closeAt` từ `rmT`, chỉ khi `gS`
   đang ở pha cược → verify: test trên PostgreSQL thật; đột biến: ghi ms ⇒ bài hạn cược đỏ (`CLAUDE.md` §3.3).
3. Migration (mốc theo dải lead cấp): gid chuẩn vào 6 CHECK (`Sql/V450_live_four_more_games.sql:19-34`, thêm jackpot_pop và
   guest_close), `Live/LiveFakeFeed.cs:25`, `LiveBettingOptions.cs:24`; dòng `game.lease`, `game.game_switch` (Sunwin TẮT, cổng BẬT) →
   verify: `LiveGameListTests` xanh; backfill thử trên DB có dòng (`CLAUDE.md` §4).
4. Luật: lead cấp gid chuẩn; viết `ILiveRules` của bản trong thư mục họ (`Games.TaiXiu/…`, `Games.XocDia/…`) rồi đưa vào
   `Live/Money/LiveRulesCatalog.cs`; TX 2 cửa, XĐ 7 cửa; tỷ lệ do chủ chốt.
5. GameHost — dây Live đời B: phong bì JSON lên `["6",zone,plugin,{cmd}]`, xuống `[5,{cmd}]`; đăng nhập bằng `accessToken`; ping loại
   7; ảnh chụp 15000 / 14000 (`htr` TX `{d1,d2,d3,sid}`, XĐ `{d1,sid}`); mở ván 15005 / 14005, kết quả 15006 / 14006 (`wm` riêng từng
   người; gửi cả `wm` trong ảnh chụp ở pha trả thưởng, §2.2), tổng cửa 15007 / 14007; trả cược 15002 / 14002, cược lại 15010 / 14010;
   chat 15008 / 14008, hũ 15011 / 14011, vào / ra 15012 / 15013, `ps` 14016, tip 15017, 15019; lỗi `errC` 10005, `c` 3006 / 3007. Chỗ cắm:
   `backend/src/Platform.GameHost/Games/Live/LiveRoutes.cs:8-19` hoặc theo phương ngữ cổng của làn Phương ngữ.
6. Profile `configLivestream`: `urlCustomLiveGames:[{gameIDs:["vgmn_110","vgmn_109"],url,zoneName,isSubProtocol}]`;
   `livestreamGames[gid]` chỉ khi có video; `timeForBetting…` / `timeNgungCuoc…`; đặt `siteKey` riêng (mặc định của client là site key
   HITCLUB, §2.1); KHÔNG đặt `socketTechPlay`; chỉ đặt `urlTXLive` / `urlXDLive` nếu phục vụ `round/info`.
7. Socket mini: 10003 / 10004 kèm gid 10110 / 10109 cho ô sảnh; `errC` 10005 cho danh sách bảo trì; 1511 (`taiXiuLiveTipPlugin`,
   `G:T101/TXLiveChatController.ts:73`) và 7511 / 7611 tuỳ chọn.
8. REST lịch sử cược `getSlotsTransactionURL?game_id=vgmn_110|vgmn_109` (`G:T075/SlotLSCView.ts:57-76`).
9. e2e trên client thật của cả hai cổng, cả hai game; thêm bài relay đưa ván gid mới vào DB cổng (`CLAUDE.md` §4).
10. Vá client (gom gói, ghi vào nhật ký vá client của cổng, `CLAUDE.md` §7): `G:T099/TXLiveController.ts:1239` hỏi `isSubProtocol` bằng gid XĐ trong hàm của TX;
    `onclose` không chạy callback ([`go88/README.md`](go88/README.md) §6 câu 3 — Hitclub đã sửa); chỗ vẽ đồng / sáng cửa XĐ sau khi chốt
    §7.3.

## 7. Câu hỏi và việc phải đo

### 7.1 Cho chủ dự án (luật, tiền, thứ người chơi thấy)

1. ~~Bắn Cá phòng 4~~ Lead cổng chốt 14/12 khi duyệt plan Bắn Cá đời B: phòng 1 và 3 mở, phòng 4 "Đón Lộc Thần Tiền" trả 103 (plan
   riêng sau), 7 mức đạn ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 0). Mini boss 33 "Trấn Hải Thần" + hộ vệ 34–37 và cá may mắn: luật có trong ảnh ⇒ bắt buộc,
   bước B3b trước phòng 4, chủ duyệt bảng số và RTP trước khi viết mã (mục 11 của hợp đồng).
2. **Live TX / XĐ đời B — bộ cửa và tỷ lệ**: TX 2 cửa trả bao nhiêu (client không có tỷ lệ)? XĐ giữ cửa 2Đ2T 1:2.65 không? Nhãn "1 : x"
   hiểu là tổng nhận lại [SUY: Chẵn ghi 1:2 mà 305 / 306 trả 19 800 phần vạn].
3. **Live TX / XĐ đời B — video**: (a) tắt, ẩn TV; (b) dùng V-B của 305 / 306 với trang player tự host, nhưng hình không khớp ván HITCLUB;
   (c) tìm nguồn khác. Vé HITCLUB khoá tên miền + IP nên không chuyển cho cổng được.
4. **Live TX / XĐ đời B — hũ** (`tJpV`, `jpV`, `iJp`, `jpl`): hiện số của upstream hay hũ ảo của cổng?
5. **Mã chuẩn cho Live TX / XĐ đời B** (lead + chủ, kế hoạch mục 3.2 A): dùng 1310 / 1311 (số của monitor) hay cấp số mới?
6. **C5 "Siêu thắng lớn"**: giữ "không Siêu thắng lớn" (XC2 = A, không `multipliers`) cho Go88 thì bảng BigWin của client (XD:7367-7433)
   không bao giờ hiện. Đồng hồ hũ ở sảnh `BCR_BIGWIN_JP_GRAND` (`assets/scripts/T588/JackpotConfigManager.ts:158-161`) lấy từ nguồn nào?
7. **Volta — lệnh cược "chưa rõ"**: client Go88 không có cách hỏi lại vé ⇒ đề xuất trả `errorCode` + `message` kiểu "Lệnh đang xử lý, xem
   lịch sử cược", không báo thành công trước `COMMIT` (`CLAUDE.md` §3.2, quy tắc 10 và 19). Chủ chọn câu chữ.

### 7.2 Lead cổng chốt khi lập plan nối dây (đề xuất kèm theo)

1. **Bắn Cá `IPMaster1`** (đã chọn B: vá V17, có trong bản Hitclub phát hành 14/12, Go88 chờ lần build sau; [`go88/VA-CLIENT.md`](go88/VA-CLIENT.md)): (A) `/app-config.json` ghi URL tương đối `"/ws/banca"` — cần trình duyệt nhận URL tương đối trong
   `new WebSocket`, chưa thử; (B) vá client: giá trị bắt đầu bằng `/` thì dựng `wss://` + `location.host`; (C) phát `/app-config.json`
   động theo Host. Đề xuất **B**: giữ quy tắc "không URL tuyệt đối trong vỏ" ([`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md) mục
   tệp `/app-config.json`), chạy trên mọi trình duyệt; đi chung lần build client sau (bundle cá trùng byte ở hai client ⇒ một vá).
2. **Xác thực đời B cho C5, Volta, Live**: cả ba client đưa token sảnh, không có vé agent. Đề xuất: phương ngữ đời B nhận access token
   sảnh qua đúng cửa xác thực mà socket chat Volta đang dùng (`backend/src/Platform.GameHost/Games/Volta/VoltaChatSocket.cs:312`), không vá client (C5 câu hỏi A/B: A).
   **Đính chính 15/12** ([`THIET-KE-C5-DOI-B.md`](THIET-KE-C5-DOI-B.md) §9): token sảnh đời B là chữ ký socket `sg_…`
   (`backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonWireModels.cs:41, 47`), không phải access token `at_…` mà cửa trên nhận
   (`backend/src/Platform.Infrastructure/Identity/PostgresIdentityService.cs:668-673`) ⇒ cửa đúng là `AuthenticateSocketAsync` (cùng tệp :691-712),
   như socket card đời B. Vẫn không vá client.
3. **Chỗ đặt bí danh `lctp_*`, bảng mã lỗi C5, đẩy `balance`, nhịp PONG**: trong phương ngữ đời B của cổng (`CLAUDE.md` §9), không đổi dây
   Sunwin. Không đổi được profile sang id ngắn vì `scripts/T067/C5GameLSCView.ts:6-13` chọn prefab theo chuỗi con.
4. **Volta thân dùng chung hay tách**: đề xuất ô và thân dùng chung (chỉ THÊM ô Sunwin không đọc); xác thực, mã HTTP và chat tách theo
   phương ngữ. Thân dùng chung đổi dây Sunwin ⇒ qua lead + chủ, kèm e2e Sunwin.
5. ~~Bắn Cá 2048: im lặng như hiện nay~~ Sai: im lặng kẹt UI, server phải trả 2048 ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 9). **Tên hai bản** của họ
   `BanCa`: `ThiemThu` (1993, 400) và `HaiThan` (1999, 2400), lead cổng chốt 14/12; thêm [`../THUAT-NGU.md`](../THUAT-NGU.md) khi tách (B1).

### 7.3 Phải đo trước khi nối dây

1. 🔴 **`d1` của XĐ HITCLUB là số đồng đỏ hay trắng** (§6 dòng 8): so khung 14006 thật với hình video trước khi quyết toán 4 cửa màu.
   Hiểu sai ⇒ trả nhầm 4Đ ↔ 4T và 3Đ1T ↔ 1Đ3T.
2. **Hai socket trên một tài khoản HITCLUB** (worker Sunwin + monitor): có bị đá phiên không.
3. **Chu kỳ ván HITCLUB** (`tFB`, `rmT`): client mặc định cho cược 48 / 44 s, ngừng cược 5 s (`G:T606/GameConfigManager.ts:282-294`); có
   khoá sớm 3 s như 305 không.
4. **Volta**: tỉ lệ trận đã quyết trong `game.volta_match` có `result_code` rỗng — Go88 không hiện kết quả cho các trận đó (tiền vẫn
   quyết toán đúng [SUY]).
5. **Bắn Cá**: ~~luật 5 đàn; nhãn hệ số ↔ kind~~ đã đo 14/12 ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md) mục 4.1, 4.5); còn hình 1012 / 2034 và `jpifn` (chỉ
   khi làm phòng 4).
6. **Token sảnh đời B sống bao lâu, client có làm mới không** (Pha 2): socket Volta dựng URL một lần và nối lại bằng chính URL đó
   (VCM:121-122; `T753/VoWebSocketConnecter.ts:37-39`); Bắn Cá đọc `user_token` một lần lúc vào (`F9/T217/gfMainController.js:128-134`).
   **Đáp 15/12** ([`THIET-KE-VOLTA-DOI-B.md`](THIET-KE-VOLTA-DOI-B.md) §9): token sảnh đời B là chữ ký `sg_`, sống bằng phiên đăng nhập, không có
   hạn riêng (`backend/src/Platform.Infrastructure/Identity/PostgresIdentityService.cs:691-712`) ⇒ URL dựng một lần vẫn dùng được tới khi đăng xuất.

## 8. Ngoài phạm vi

- **Ktek slot và RNG**: đã đối chiếu 2026-12-27 — [`go88/KHAO-SAT-KTEK.md`](go88/KHAO-SAT-KTEK.md) §5. Tóm tắt: dây **trùng** cc30 của
  Sunwin (cùng `GameNetwork`, cùng tập lệnh slot `jg`/`ng`/`fg`/`fo`/`mg`/`rg`), nhưng **không game nào trùng số** với 21 bundle cc30 của
  Sunwin ⇒ mỗi game vẫn là luật mới; chỉ khung và lớp tiền chép được. Riêng Sicbo Dragon 3998 và Sicbo Super 3932 **trùng cả bảng 52 cửa**
  của Sicbo Tài Phú 3979 (mã chuẩn 407). Suy đoán cũ "có thể trùng" ở bản 2026-12-16 nay bỏ.
- **`vgmn_111` / `vgmn_112`** (bundle `xdlivev2` / `txstlive`), **Live của nhà** `vgmn_113` / `vgmn_888` / `vgmn_889` / `vgmn_108`: chưa đối
  chiếu (kế hoạch mục 2.3 ghi nguồn chưa rõ hoặc nhóm D). **Live Casino** `lcvv_10011` không cần nguồn ngoài: ô đó liệt kê mười bàn Live của cổng
  ([`THIET-KE-SANH-DOI-B.md`](THIET-KE-SANH-DOI-B.md) §6); `lcvv_10011_evo` và `_vivo` vẫn giấu.
- **329** (Xóc Đĩa JP, bàn 77785) và **325** (Volta Balance): Go88 không có client.

## 9. Tài liệu đã sửa theo đối chiếu

Cùng commit với tệp này (`CLAUDE.md` §5: mã thắng, sửa tài liệu ngay):
- [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md), mục tệp `/app-config.json`: câu "`IPMaster*` không chỗ nào đọc" sai — Bắn Cá
  đọc `IPMaster1` qua khoá tính (§3).
- [`../HOP-DONG-BAN-CA.md`](../HOP-DONG-BAN-CA.md):45: câu "Server hôm nay không trả `IPMaster88`" đã cũ — server trả từ bước C của Bắn Cá
  (`backend/src/Platform.GameHost/Games/Cc30/Cc30Rest.cs:136, 254`).
- [`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md): dòng `vgmn_*` của bảng game (luật là bản mới, không phải 305 · 306), dòng Ktek
  slot / RNG, bước 0.4 xong, danh sách "Chờ".
- [`go88/README.md`](go88/README.md): các dòng #16, #27, #36, #37, #40, #55, #64, #69, #70, #71 của bảng game và câu hỏi mở 2 của §6.
