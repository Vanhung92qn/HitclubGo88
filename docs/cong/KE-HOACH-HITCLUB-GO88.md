# Kế hoạch cổng Hitclub và Go88

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — kế hoạch dựng hai cổng Hitclub và Go88 trên mã nguồn chung. Mã chỉ bắt đầu sau khi
chủ dự án duyệt (`CLAUDE.md` §6). Luật nhiều cổng: `CLAUDE.md` §9; khái niệm: [`README.md`](README.md).

Mục lục: 1 Tóm tắt · 2 Hai client đo được gì · 3 Kiến trúc · 4 Client: dọn, build, phát hành · 5 Các pha · 6 Rủi ro ·
7 Cần chủ dự án quyết · 8 Nguồn

Nhãn của từng khẳng định:
- **[ĐO]** — đếm hoặc so trên tệp;
- **[MÃ]** — đọc mã client, kèm `file:dòng`;
- **[SUY]** — rút từ hai loại trên, chưa kiểm;
- **[BG]** — lấy từ tài liệu bàn giao đi kèm client Hitclub (mục 8), chưa đo lại.

Đường dẫn trong client là của Go88 (`H:\out\go88_moi_PROJECT`), trừ khi ghi khác:
- `T###/Tệp.ts` nằm trong `assets/scripts/`;
- `subgames/…` nằm trong `assets/`.

Hitclub có cùng tệp, chỉ khác số thư mục module `T###`.

## 1. Tóm tắt

- **Hitclub và Go88 là một nền tảng client, hai thương hiệu** [ĐO]:
  - cùng engine Cocos Creator 2.4.15;
  - cùng 77 bundle game, trùng tên từng cái;
  - cùng bảng gid (`GAME`: 44 mục giống hệt);
  - 84 trong 5.427 tệp mã chung khác nhau, sau khi bỏ khác biệt số thư mục module.

  ⇒ Làm **một** lớp dây "đời B" dùng chung. Hai cổng chỉ khác cấu hình, bản build client và vài công tắc nhỏ.
- **Dây đời B cùng phong bì "Simms" với Sunwin, nhưng chỉ có JSON** [MÃ].
  - Dùng lại được: khung phong bì và định tuyến zone/phòng của ta — hai đời cùng số loại khung 1–7 (mục 2.2).
  - Phải làm mới: khung đăng nhập, cấu hình khởi động (một tệp mã hoá), REST đăng nhập, khung từng game, và gid.
- **Cùng số gid nhưng khác game** [MÃ]. Ví dụ: 12 là Bầu Cua thường ở Sunwin nhưng là Sicbo ở đời B; tương tự 14, 205, 218 (mục 2.3).
  ⇒ Giữ mã game hiện có làm **mã chuẩn**. Mỗi phương ngữ dây có bảng ánh xạ từ gid của client sang mã chuẩn.
- **Mỗi cổng một stack riêng**: cụm PostgreSQL riêng, dự án compose riêng, tên miền, `.env`, bí mật, tài khoản, admin.
  - Cụm PostgreSQL phải riêng, không chỉ database riêng. Vai trò PostgreSQL là toàn cụm, và migrator của ta đặt lại mật khẩu vai
    trò mỗi lần chạy [ĐO] ⇒ hai cổng chung cụm sẽ đổi mật khẩu của nhau (mục 3.4).
- **Client phải dọn trước khi chạy dưới tên miền của ta**:
  - công tắc tự huỷ khoá tên miền;
  - cấu hình từ xa trỏ về kho GitHub của bên thứ ba;
  - các theo dõi bên thứ ba.

  🔴 Riêng Hitclub: một khối mã lạ bị chèn vào **mọi** bản build làm trên máy dựng [BG]. Phải giải xong chỗ này trước khi phát hành
  bất kỳ bản nào.
- **Thứ tự đề xuất**:
  - Pha 0: trinh sát và công cụ build, chưa có mã server;
  - Pha 1: hạ tầng cổng;
  - Pha 2: đăng nhập và sảnh đời B;
  - Pha 3: game, theo đợt;
  - Pha 4: triển khai.

  Hitclub và Go88 đi cùng nhau trong từng bước.
- **Cần chủ quyết**: 7 câu ở mục 7.

## 2. Hai client đo được gì

### 2.1 Cùng một nền tảng

| | Hitclub | Go88 | Cách đo |
|---|---|---|---|
| Nguồn | `H:\out\hitclub_PROJECT` (git, nhánh `cocos-2.4`) | `H:\out\go88_moi_PROJECT` (git) | `git rev-parse` |
| Engine | Cocos Creator 2.4.15, engine tuỳ biến (`engine-patch/`) | như Hitclub | `project.json` [ĐO] |
| Bundle game (`assets/subgames/`) | 77 | 77, trùng tên từng cái | so danh sách [ĐO] |
| Tệp mã `.ts` / `.js` | 5.432 | 5.434 | đếm; 5.427 tệp có ở cả hai [ĐO] |
| Tệp chung mà khác nội dung | 84 | | băm, sau khi thay `T###` trong đường dẫn import [ĐO] |
| Bảng gid `GAME` / `GAMEID` | 44 / 77 mục | 44 mục giống hệt / 79 mục (thêm vài tên gọi khác cho cùng id) | `MessageCardGameHandler.ts` — Hitclub `T643/`, Go88 `T642/`, dòng 80 và 126 [MÃ] |

84 tệp khác nhau gồm:
- Bộ xử lý socket [MÃ]: `WSCardGameHandle`, `WSMiniGamesHandle`, `WSLiveGamesHandle`, `WSTechPlayHandle`. Khác ở vài nhánh nhỏ, ví dụ
  thứ tự xử lý `NICEPAY_SUCCESS`.
- Tài Xỉu, sảnh, các popup (kích hoạt SĐT, rút tiền, đổi tên…).
- Cảnh báo "tên miền chính hãng".

Tệp chỉ một bên có:
- Chỉ Hitclub: `PopupLockGame`, `PopupRewardTeleOTP`, `RewardTeleOTPManager`, `TradingPlugin`, `VLogSecretGesture`.
- Chỉ Go88: `PopupMergeBrand`, `PopupFAQMergeBrand`, `PopupTai1111`, `OpenDomainOnClick`, `ActiveByRUQuery`, `ActiveBySearchQuery`,
  `Ext/c5-transparent.js`.

Phân loại hết 84 tệp là việc 0.3.

### 2.2 Khác Sunwin ở đâu

| | Sunwin (đời A) | Hitclub, Go88 (đời B) |
|---|---|---|
| Engine | Cocos Creator 3.6.3 | 2.4.15, dựng lại từ bản phát hành 2.1.3 [BG] |
| Mã hoá socket chính | MessagePack (mặc định) và JSON | JSON: client gửi `JSON.stringify` của mảng (`T592/LoadingScene.ts:616-621`). Không thư viện MessagePack nào ngoài bộ phân tích gói Bắn Cá [ĐO] |
| Khung đăng nhập | `[1,"Simms","","",{info,signature,pid,subi:true}]` (`../HOP-DONG-DANG-NHAP.md` §4.2) | `[1,"Simms","","",{agentId:"1",accessToken,reconnect:false}]` (`T592/LoadingScene.ts:616-620`) [MÃ] |
| Loại khung, zone | 1 LogIn · 2 LogOut · 3 JoinRoom · 4 LeaveRoom · 5 RoomPlugin · 6 ZonePlugin · 7 Ping (`../HOP-DONG-CLIENT-TONG-QUAN.md`, dòng 88); zone `Simms` (sảnh) và `MiniGame` (`../HOP-DONG-DANG-NHAP.md` §4.2) | cùng 1–7, thêm 8 joinRoomWithGameID (`T642/MessageCardGameHandler.ts:6-15`); zone `"Simms"` (`T064/NetworkConfig.ts:1-2`) [MÃ] |
| Cấu hình khởi động | `endpoints.json` và get-bid do ta phát (`sunwin/README.md`) | `config-enc-v2.json` đã mã hoá, tải lúc chạy (`T583/appConfig.js:19-20`), giải trong `T256/loadConfigAsync.js`. Mọi địa chỉ (`loginURL`, `paymentURLs`…) đến từ tệp này [MÃ] |
| Socket theo nhóm game | socket sảnh và socket minigame | `WSCardGameHandle`, `WSMiniGamesHandle`, `WSLiveGamesHandle`, `WSTechPlayHandle`… trong `T642/`; nền chung `WSHandlerBase.ts` [MÃ] |
| Game nhà cung cấp | cc30 (socket.io), gf (Bắn Cá), C5 (Live) | Ktek: cầu nối sự kiện `T021/KtekEventHandler.ts`, bộ mạng riêng. Bắn Cá: `msgpack-lite` với `requestId` / `content` (`subgames/ktek_fish_1999/scripts/T236/gfNetworkParser.js:246, 360, 451`) — trùng phong bì gf của Bắn Cá Sunwin [MÃ]. C5: 8 bundle tự mở WebSocket. C6, sportsbook, Volta |

### 2.3 Bảng game

Nguồn và độ tin:
- Cột gid (`GAME`) và mã dịch vụ (`GAMEID`) [MÃ]: `T642/MessageCardGameHandler.ts:80-125`, `126-206`.
- Ánh xạ sang họ game của ta [SUY] cho tới khi 0.3 xác minh từng dòng (scene, bundle, luật).

Bốn nhóm:
- **A** — họ đã có luật; dây đời B làm mới.
- **B** — nhà cung cấp mà ta đã làm cho Sunwin; đối chiếu dây trước khi hứa dùng lại.
- **C** — chưa có họ game.
- **D** — logic nằm ở bên thứ ba, ta không thay được.

| gid client | `GAMEID` | Game (đời B) | Họ của ta (mã chuẩn hiện có) | Nhóm |
|---|---|---|---|---|
| 1 · 11 | `vgcg_1` · `vgcg_11` | Tiến Lên (`TIENLEN`), Tiến Lên Miền Nam (`TLMN`); bundle `tldl`, `tlmnremake` | TienLen (1); gid nào là biến thể nào: 0.3 | A |
| 2 | `vgcg_2` | Sâm Lốc | SamLoc (2) | A |
| 4 | `vgcg_4` | Mậu Binh (`BINH`) | MauBinh (4) | A |
| 5 | `vgcg_5` | Liêng | Lieng (5) | A |
| 6 | `vgcg_6` | Poker | Poker (6) | A |
| 7 | `vgcg_7` | Xì Tố | XiTo (7) | A |
| 8 | `vgcg_8` | Phỏm | Phom (8) | A |
| 9 | `vgcg_9` | Xóc Đĩa | XocDia (9 · 14) | A |
| 12 | `vgcg_12` | Sicbo | Sicbo (407) — **Sunwin 12 là Bầu Cua thường** | A |
| 14 | `vgcg_14` | Bầu Cua | BauCua (12 · 16) — **Sunwin 14 là Xóc Đĩa Tứ Linh** | A |
| 97 | `vgmn_97` | Bầu Cua Bonus | BauCua (bản mới) | A |
| 100 · 101 | `vgmn_100` · `vgmn_101` | Tài Xỉu · Tài Xỉu MD5 | TaiXiu (100); MD5 là bản mới | A |
| 199 · 202 · 206 | `vgmn_199` · `vgmn_202` · `vgmn_206` | Mini Poker · Kim Cương · Trên Dưới | Slots (199 · 202) · TrenDuoi (206) | A |
| 204 | `vgs_204` | Thần Tài | Slots (204) — cùng số; cùng máy hay không: 0.3 | A |
| 10 | `ktcg_100` | Blackjack | Blackjack (13) | A / B |
| 7994 | `ktc_7994` | Xì Dách (bundle `ktek_rng_7994`) | XiDach — Sunwin 422 là client cc30 khác | A / B |
| 221 | `vgmn_221` | Aviator (bundle `r_aviator`) | Aviator (506) — client khác | A |
| 1005 | `vgld_1005` | Lô Đề, Lô Đề siêu tốc (bundle `lode`, `lodest`) | LoDe (302 · 303) | A |
| 129873 | `vgkn_1003` | Keno | Keno (415, client cc30 khác) | A |
| 20 | `vgcg_20` | Chắn (`CHAN_GTS`) | Chan (408) — client không có scene nào của game này (không tệp `.fire`, không dòng trong `scripts/_bundle/GameBundleConfig.ts`) ⇒ không vào được [ĐO] | — |
| — | `lctp_baucua_77784` · `lctp_xocdia_77786` · `lctp_baccarat_77779` · `lctp_baccarat_77778` · `lctp_dragontiger_314` · `lctp_sicbo_77783` · `lctp_sicbo_77782` · `lctp_roulette_77886` | 8 bàn C5 (8 bundle `c5_*`) | Cả 8 bàn là bàn C5 mà cổng Sunwin đang phục vụ: 323 · 321 · 328 · 324 · 320 · 322 · 327 · 435 [ĐO: số bàn trong mã backend]. Mã trang của đời B gói trong một tệp mỗi bundle (vd `subgames/c5_rongho/scripts/T069/C5RongHoBuild.ts`, 13.449 dòng), khác cách chia tệp của Sunwin | B |
| 10109 · 10110 · 10111 · 10112 | `vgmn_109` · `vgmn_110` · `vgmn_111` · `vgmn_112` | Xóc Đĩa, Tài Xỉu livestream và hai bản v2 / ST | Luật Live TX/XĐ (305 · 306). Dữ liệu: live monitor đang đọc chính bàn TX/XĐ của Hitclub (gid 1310 · 1311 — `deploy/live-monitor/hit-keeper.js`, `index.html:235`), nhưng nền tảng chưa ghi luồng này vào `game.live_round` [ĐO: không có trong `backend/src`] | B |
| 113 · 888 · 889 · 108 | `vgmn_113` · `vgmn_888` · `vgmn_889` · `vgmn_108` | Sicbo, Baccarat, Rồng Hổ, Bầu Cua live của nhà | Live — chưa biết nguồn dữ liệu | B / C |
| — | `ktf_1999` | Bắn Cá (`ktek_fish_1999`) | BanCa (400) — cùng phong bì gf (mục 2.2) | B |
| — | `sb_volta` | Volta (bundle `vo`) | Volta (313 · 325) | B |
| 15 | `vgcg_15` | Ba Cây | — (chủ dự án để sau) | C |
| 18 · 88 · 89 · 98 · 224 · 230 · 270 | `vgcg_18` · `vgmn_88` · `vgmn_89` · `vgmn_98` · `vgmn_224` · `vgmn_230` · `vgs_270` | Catte · Hắc Hồng · Tam Hoa · Russian Roulette · Mèo Tài Lộc · Đào Vàng · Plinko | — | C |
| — | `vgmn_99` · `vgmn_203` · `vgnb_1002` (gid 129874) | Eight Gates · Long Tu · Number game; thêm bundle `dynastywheel`, `slotcandy` | — | C |
| 205 · 218 | `vgs_205` · `vgs_218` | slot bóng đá · Tây Du Ký slot | — (**Sunwin 205 là Thủy Cung, 218 là Avenger**) | C |
| — | `kts_99xx`, `ktmn_59xx`, `ktrng_39xx` (19 bundle: `ktek_slot_*` 10, `ktek_slotv3_*` 4, `ktek_rng_*` 5 — không tính `ktek_rng_7994` của Xì Dách) [ĐO] | Slot và RNG của Ktek: Sơn Tinh Thủy Tinh, Tứ Linh, Ngũ Long, Sicbo Dragon, Sicbo Super, Roulette, Baccarat, Bầu Cua mini, Phúc Lộc Thọ… | Mã dịch vụ đánh số giống cc30 của Sunwin (39xx RNG, 97xx–99xx slot) nhưng số khác, và không thấy phong bì cc30 (`q52`) trong bundle Ktek [ĐO] ⇒ coi là game mới, trừ khi 0.4 chứng minh trùng | C |
| — | `c6_*`, `sbt_1004`, `sb_cockfight`, `lcvv_10011*`, `vgmn_890` | C6 (Aztec, Capybara, Football) · sportsbook · đá gà live · live casino Evo/Vivo · Idol live | — | D |

## 3. Kiến trúc

### 3.1 Ba tầng

1. **Lõi chung** — không đổi: luật thuần (`Games.*`), sổ cái và đường tiền (`CLAUDE.md` §3), bàn/ván, worker, admin.
2. **Phương ngữ dây** (`Dialect`) — mọi thứ client nhìn thấy trên dây:
   - phong bì và mã hoá;
   - đăng nhập socket;
   - REST khởi động và đăng nhập;
   - định tuyến zone/phòng → game, theo luật `CLAUDE.md` §8;
   - bảng gid client ↔ mã chuẩn;
   - khung từng game, mỗi tên ô dẫn `file:dòng` của client.

   Có hai phương ngữ:
   - **Sunwin** (đời A) — đang chạy.
   - **Simms JSON** (đời B) — làm mới. Hitclub và Go88 dùng chung; sau này cả Rikvip, Haywin, iWin nếu đo thấy khớp.
3. **Cổng** (`Portal`) — một bản triển khai. Gồm:
   - một phương ngữ;
   - danh mục game bật;
   - tên miền, database, `.env`, bí mật, tài khoản;
   - bản build client;
   - vài công tắc riêng của cổng. Ví dụ: popup OTP Telegram chỉ Hitclub có, popup gộp thương hiệu chỉ Go88 có (mục 2.1).

Nghiệp vụ không rẽ nhánh theo tên cổng hay tên phương ngữ. Phương ngữ được chọn một lần, ở chỗ dựng ứng dụng (đăng ký DI).

### 3.2 Mã game chuẩn — A/B

- **A (đề xuất)**: giữ gid hiện có (gid của Sunwin) làm mã game chuẩn cho mọi cổng. Phương ngữ ánh xạ gid client ↔ mã chuẩn.
  - `game.game_switch`, tham chiếu sổ cái, admin, đối soát, nhật ký giữ nguyên.
  - Game chỉ đời B có (Catte…) thì xin lead cấp mã chuẩn mới (luật phối hợp).
- **B**: mỗi cổng dùng gid của client làm mã trong database riêng của cổng đó.
  - Bỏ vì: mã đang ghi cứng gid ở các bản game (vd Lộc Thú 16, Bầu Cua Live 323). Ngoài ra cùng một số mà khác game (12, 14, 205, 218)
    sẽ làm admin, nhật ký và tài liệu nói hai nghĩa.

### 3.3 Tiến trình game — A/B

- **A (đề xuất)**: một `Platform.GameHost` cho mọi phương ngữ, phương ngữ do cấu hình của cổng chọn lúc khởi động.
  - Một image, một CI, một bộ test khung (lease, bus, sổ socket, xả `SIGTERM`).
  - Giá phải trả: lớp dây Sunwin hiện gắn trong `Platform.GameHost/Realtime/` (`SocketSession`, `ServerFrames`) phải tách ra sau
    interface.
- **B**: một host riêng cho đời B.
  - Tách sạch hơn, nhưng nhân đôi phần khung và có hai image phải nuôi.

Quyết ở 1.3, sau khi đọc kỹ chỗ dây Sunwin dính vào khung.

### 3.4 Mỗi cổng một stack

- **Cụm PostgreSQL riêng.** Vai trò PostgreSQL là toàn cụm.
  - 22 migration tạo 23 vai trò (`CREATE ROLE`); 23 migration có `ALTER ROLE`.
  - Mỗi lần chạy, migrator đặt lại mật khẩu các vai trò runtime (`Platform.Migrator/Program.cs:56-58`).
  - Hai cổng chung một cụm thì migrator của cổng này đổi mật khẩu vai trò của cổng kia, và hai lần migrate song song gặp lỗi đua
    `XX000 tuple concurrently updated` (`CLAUDE.md` §4).
- **Dự án compose theo cổng.** `deploy/compose.yml` đang ghim `name: platform` [ĐO], nên phải tham số hoá: tên dự án, volume, mạng,
  cổng nghe, Caddy. Kịch bản triển khai nhận `--portal`.
- **Chốt "đúng cổng"** (luật 16 — hỏng thì đóng):
  - database mang dấu cổng, ghi một lần lúc migrate đầu tiên;
  - mọi tiến trình đọc `PORTAL` từ `.env`; khác dấu thì dừng, không ghi gì.
- **Live qua relay** (`../THIET-KE-NGUON-LIVE-CHUNG.md`):
  - mỗi cổng mới là một server nhận, có khoá riêng;
  - không mở thêm một luồng feed thứ hai tới nhà cung cấp.
- **Admin riêng mỗi cổng** (TOTP riêng, tài khoản chủ riêng).
- **Chỗ chạy**: chung VPS hiện tại hay VPS mới — câu 1, mục 7. Máy hiện đã chạy Sunwin và stack casino.

## 4. Client: dọn, build, phát hành

- **Công cụ build mới.** Cocos Creator 2.4.15 với engine tuỳ biến; cách dựng ở `01_DUNG_ENGINE_VA_BUILD.md` trong bàn giao của
  Hitclub (mục 8) [BG]. Quy trình phải tái lập được, có bảng `sha256` như bản web Sunwin
  (`CLAUDE.md` §1). Công cụ build của Sunwin (Cocos 3.6.3) không dùng được cho client này.
- **Sửa thẳng** — kỹ thuật, người chơi không thấy (`CLAUDE.md` §7). Bốn việc, làm trước khi chạy dưới tên miền của ta:
  1. **Gỡ công tắc tự huỷ khoá tên miền** — Hitclub `assets/scripts/T672/`, `T673/`; Go88 `T671/`, `T672/` (cùng các module
     `CheckSecurity`, `SecUtils`, `EventHandlerV2`, `RequestSecV2`, `HandleErrorV2`, `GDataUtils`…) [MÃ].
     - Ở tên máy khác `localhost`, nó ngẫu nhiên phá `cc.director` / `cc.renderer` [BG: đo trên bản 2.1.3, 3/3 lượt].
     - Chuỗi bên trong mã hoá XOR, tìm theo tên miền sẽ không thấy.
  2. **Bỏ cấu hình từ xa của bên thứ ba.** `T583/appConfig.js:19` có URL đầy đủ tới một kho GitHub của bên thứ ba, và
     `T256/loadConfigAsync.js:33-42` ưu tiên URL đó trên trình duyệt [MÃ] ⇒ hiện bên thứ ba quyết client nói chuyện với máy chủ nào.
     Cấu hình phải do ta phát.
  3. **Bỏ theo dõi bên thứ ba**: `T024/FirebaseAnalytics.ts`; `colectURL` (`T592/LoadingScene.ts:631-635`); và những gì 0.2 tìm thêm.
  4. **Giải hoặc thay `config-enc-v2.json`** bằng tệp do ta phát (0.2).
- **Đề xuất trước khi làm** — người chơi thấy (`CLAUDE.md` §7): thương hiệu, logo, popup "tên miền chính hãng", popup gộp thương hiệu
  của Go88, popup OTP Telegram của Hitclub.
- 🔴 **Khối mã lạ trong bản build.** Từ 2026-12-12, mọi bản build bằng editor 2.4.15 trên máy dựng có thêm `/* RB_INIT_1 */` và một
  dòng mã làm rối 7.129 byte, giống hệt nhau ở hai project, không có trong nguồn [BG: Hitclub `05_DIEU_CON_MO.md` §6].
  - Chưa biết nó từ đâu ⇒ coi máy dựng là có thể đã nhiễm, cho tới khi giải xong.
  - Việc làm: dựng trên một bản cài editor sạch; thêm chốt build `RB_INIT` = 0 (bước 0.1).
- **Repo và nhật ký vá.** Mỗi cổng một repo client riêng (chỗ đặt: câu 5, mục 7) và một `docs/cong/<cổng>/VA-CLIENT.md`. Sửa ở
  nguồn, không bao giờ sửa trong bản build.

## 5. Các pha

Mỗi bước theo mẫu `CLAUDE.md` §6: **việc → hiện vật kiểm được + phép đột biến chứng minh chốt kiểm kêu**. Mỗi pha xong ghi
`../NHAT-KY.md`. Pha 3 tách thành nhiều plan ngắn, mỗi đợt chủ dự án duyệt riêng.

### Pha 0 — Trinh sát và công cụ (chưa có mã server)

**0.1 Build tái lập** client Hitclub và Go88 trên bản cài editor sạch.
- Hiện vật: hai bản build kèm bảng `sha256`; `grep -c RB_INIT` = 0; ảnh màn đăng nhập khớp ảnh tham chiếu.
- Đột biến: chèn khối `RB_INIT` vào bản build ⇒ chốt đỏ.

**0.2 Khởi động.** Đọc hàm giải `config-enc-v2.json` (`T256/loadConfigAsync.js`); liệt kê mọi khoá cấu hình client đọc
(`loginURL`, `urlLoginVerifySession`, `paymentURLs`…), mỗi khoá kèm `file:dòng`.
- Hiện vật: một tệp cấu hình do ta tạo; client giải đúng trong trình duyệt cô lập mạng (đọc lại từng khoá).
- Đột biến: sai một byte ⇒ client báo lỗi giải.

**0.3 Tài liệu cổng**: thư mục `docs/cong/hitclub/` và `docs/cong/go88/`, mỗi thư mục một `README.md` (khuôn: `README.md` §4).
- Nội dung:
  - bảng game đầy đủ: gid, `GAMEID`, bundle, scene, họ của ta, mỗi dòng có `file:dòng`;
  - phương ngữ đời B ghi một lần;
  - Go88 chỉ ghi phần khác, gồm 84 tệp đã phân loại.
- Hiện vật: `tools/doc_refs.py` xanh; không dòng nào của bảng thiếu `file:dòng`.

**0.4 Đối chiếu nhà cung cấp** với phần ta đã làm cho Sunwin:
- Bắn Cá gf (`gfNetworkParser.js`) với cổng gf của ta;
- C5: 8 bundle `c5_*` với C5 của ta;
- Volta (`vo`) với Volta của ta;
- `vgmn_109` / `vgmn_110` với nguồn live HITCLUB.

Hiện vật: mỗi cái một bảng giống/khác, dẫn `file:dòng` ở cả hai phía, và kết luận: dùng lại, sửa, hay làm mới.

**0.5 Hợp đồng dây đời B**: đăng nhập, sảnh, và game đầu tiên.
- Game đầu đề xuất: Tài Xỉu (100), vì là socket mini dùng chung với Mini Poker, Kim Cương, Trên Dưới.
- Điểm xuất phát: các hợp đồng Go88 của hệ cũ (`_ke-thua/tai-lieu-cu/GO88-*.md`). Chúng lập từ một bản client Go88 khác, tháng
  09/2026 ⇒ phải xác minh lại từng ô trên mã `go88_moi_PROJECT`.
- Hiện vật: mỗi ô có `file:dòng` trên client hiện tại.

**Hết Pha 0**: chủ dự án duyệt phạm vi game của Pha 3 và trả lời mục 7.

### Pha 1 — Hạ tầng cổng (chưa có game)

**1.1 Khái niệm `Portal`**, dấu cổng trong database, chốt khởi động.
- Hiện vật: test trên PostgreSQL thật — tiến trình mang `PORTAL` khác dấu thì dừng, `COUNT(*)` các bảng không đổi.
- Đột biến: bỏ chốt ⇒ test đỏ.

**1.2 Stack theo cổng**: compose tham số hoá, `tools/vps.sh … --portal`, Caddy theo tên miền.
- Hiện vật: dựng một stack thử cạnh stack Sunwin trên máy thử. Game-probe Sunwin vẫn PASS; `/health/version` của hai stack đúng
  commit; đếm dòng database Sunwin trước và sau bằng nhau.
- Đột biến: hai stack cùng tên dự án ⇒ kịch bản từ chối.

**1.3 Phương ngữ chọn lúc khởi động**; Sunwin không đổi hành vi (chốt A/B ở mục 3.3).
- Hiện vật:
  - mọi test hiện có xanh;
  - e2e Sunwin xanh;
  - luật mới trong `Platform.Architecture.Tests`: ngoài tầng cổng, mã không nhắc tên cổng.
- Đột biến: thêm một `if` theo tên cổng vào nghiệp vụ ⇒ đỏ.

**1.4 Live qua relay**: cổng mới là server nhận.
- Hiện vật: ván Live của cổng mới có kết quả trùng `game.live_round` của nguồn; khoá relay riêng.

### Pha 2 — Đăng nhập và sảnh đời B

**2.1 REST khởi động và đăng nhập** theo client đời B, với cấu hình do ta phát.
- Hiện vật: Playwright trên bản build thật, đăng nhập bằng tài khoản chủ của cổng, tới sảnh; số dư hiện ra bằng số dư trong database.
- Đột biến: đổi tên một ô (`accessToken`) ⇒ bài đỏ.

**2.2 Socket đời B**: khung đăng nhập JSON và các socket theo nhóm (game bài, mini, live…).
- Hiện vật: mỗi loại khung có ít nhất một bài đi thật đầu–cuối (`CLAUDE.md` §4); nhật ký CSP sạch.

**2.3 Tài khoản riêng mỗi cổng.** Đăng ký vẫn đóng; tài khoản chủ tạo bằng `create-account --owner-account`.
- Hiện vật: tài khoản Sunwin đăng nhập vào cổng Hitclub ⇒ bị từ chối (database khác).

### Pha 3 — Game, theo đợt

Mỗi đợt một plan ngắn. Mỗi game chỉ xong khi:
- e2e trên client thật của **cả hai** cổng;
- đối soát sổ cái sạch;
- cần gạt admin chạy trên cổng mới.

Thứ tự đề xuất:
1. Tài Xỉu (100), Mini Poker, Kim Cương, Trên Dưới — socket mini.
2. Khung chung game bài đời B (làm một lần), rồi từng game: Tiến Lên (1 · 11), Sâm (2), Mậu Binh (4), Liêng (5), Phỏm (8),
   Poker (6), Xì Tố (7).
3. Nhà cái: Bầu Cua (14), Xóc Đĩa (9), Sicbo (12).
4. Nhà cung cấp đã có, theo kết luận của 0.4: C5, Live TX/XĐ, Bắn Cá, Volta.
5. Phần còn lại của nhóm A: Aviator, Lô Đề, Keno, Thần Tài, Blackjack, Xì Dách, Bầu Cua Bonus, Tài Xỉu MD5.
6. Nhóm C: chỉ khi chủ dự án chọn. Nhóm D: ẩn hoặc tắt.

### Pha 4 — Triển khai từng cổng

- Hiện vật:
  - `/health/version` của stack cổng trả đúng commit;
  - game-probe của cổng PASS;
  - Sunwin không gián đoạn (game-probe Sunwin PASS trước và sau).

## 6. Rủi ro

| Rủi ro | Hậu quả | Cách giữ |
|---|---|---|
| Khối mã lạ `RB_INIT` trong bản build (mục 4) | phát hành mã không rõ nguồn | chặn phát hành tới khi giải; chốt build ở 0.1 |
| Client đời B không báo lỗi khi thiếu ô: `WSHandlerBase.onWsReciveMessage` không có `try/catch` (`_ke-thua/tai-lieu-cu/GO88-LIENG-GOI-GUI.md`, mục "Vì sao tệp này tồn tại") | thiếu một ô là treo bàn, không có dòng log nào | hợp đồng từng ô kèm `file:dòng`; e2e trên client thật |
| Bốn không gian tên id — gid trên dây, mã kế toán, mã client, số ghế — từng va nhau ở hệ cũ (`GO88-MAUBINH-HOP-DONG.md` §0) | tiền vào nhầm game | bảng ánh xạ đặt một chỗ, có test (mục 3.2) |
| Engine 2.4.15 khác 2.1.3 ở ba chỗ chưa sửa; ví dụ ô nhập chữ trên di động có thể bị ẩn khi gõ [BG: `05_DIEU_CON_MO.md` §2] | lỗi chỉ hiện khi chạy thật | kiểm trên trình duyệt di động ở Pha 2 |
| Thêm hai stack trên cùng một máy | máy quá tải, ảnh hưởng Sunwin | đo trang Máy chủ trước khi quyết chỗ chạy (câu 1) |
| Nhầm "cổng Hitclub" (bản triển khai của ta) với "nguồn live HITCLUB" (nơi ta đọc Dealer) | sửa nhầm chỗ | chữ dùng theo `CLAUDE.md` §9 và `README.md` §1 |

## 7. Cần chủ dự án quyết

1. **Chỗ chạy.** Chung VPS hiện tại (đang chạy Sunwin và casino) hay VPS mới cho Hitclub và Go88? Đề xuất: đọc trang Máy chủ trước;
   thiếu RAM hoặc CPU thì dùng VPS mới.
2. **Tên miền** cho hai cổng.
3. **Phạm vi game của Pha 3.** Chỉ nhóm A, hay thêm nhóm B, C? Ba Cây vẫn để sau?
4. **Live.** Hai câu:
   - Cho cổng mới nhận 8 bàn C5 qua relay từ nguồn hiện có không?
   - Live TX/XĐ của client đời B cần luồng của nguồn live HITCLUB, mà luồng này hiện chỉ có trong live monitor. Có đưa nó vào
     nền tảng không?
5. **Repo client.** Đặt repo client của hai cổng ở đâu? (Sunwin: `Client/`, một repo git riêng.)
6. **Giao diện.** Giữ nguyên giao diện và thương hiệu như bản gốc, chỉ sửa kỹ thuật; mỗi thay đổi người chơi thấy thì đề xuất riêng
   (`CLAUDE.md` §7) — đúng ý chủ không?
7. **Nhịp làm.** Hitclub và Go88 cùng đi trong từng bước (đề xuất, vì hai client gần như một), hay xong Hitclub rồi mới tới Go88?

## 8. Nguồn

- Client:
  - `H:\out\hitclub_PROJECT` — git, nhánh `cocos-2.4`;
  - `H:\out\go88_moi_PROJECT` — git.
- Bàn giao đi kèm client Hitclub: `H:\out\hitclub_PROJECT\_TAI_LIEU\ban_giao\` (`00_DOC_TRUOC.md` … `05_DIEU_CON_MO.md`). Dùng nhãn
  ĐÃ KIỂM / SUY LUẬN / CHƯA KIỂM; tài liệu này chép lại thành [BG].
- Hợp đồng Go88 của hệ cũ: `_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`, `GO88-LIENG-HOP-DONG.md`, `GO88-LIENG-GOI-GUI.md`,
  `GO88-MAUBINH-HOP-DONG.md`, `GO88-BACAY-HOP-DONG.md`, `PROTOCOL.md`.
- Luật: `CLAUDE.md` §6, §7, §8, §9. Khái niệm cổng: [`README.md`](README.md). Relay: `../THIET-KE-NGUON-LIVE-CHUNG.md`.
