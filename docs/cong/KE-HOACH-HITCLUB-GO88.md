# Kế hoạch cổng Hitclub và Go88

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — kế hoạch dựng hai cổng Hitclub và Go88 trên mã nguồn chung. Chủ dự án duyệt
2026-12-12, kèm ba quyết định (mục 7): chạy chung VPS hiện tại; Hitclub và Go88 đi song song; làm backend trước. Luật nhiều cổng:
`CLAUDE.md` §9; khái niệm: [`README.md`](README.md).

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

  Hitclub và Go88 đi cùng nhau trong từng bước. Backend đi trước (chủ chốt 2026-12-12): phần của backend trong Pha 0, rồi mã của
  Pha 1 và Pha 2. Việc nào cần bản build client thì chờ (mục 5, đầu Pha 0).
- **Chủ đã quyết** câu 1 và câu 7 ở mục 7. Còn câu 2–6 và hai câu mới (8, 9).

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

Phân loại 84 tệp (16 tệp chạm dây): [`hitclub/README.md`](hitclub/README.md) mục 4.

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
- Scene và bundle từng dòng đã xác minh ở 0.3 ([`go88/README.md`](go88/README.md) mục 4); ánh xạ sang họ game của ta còn [SUY]
  tới khi so luật ở Pha 3.

Bốn nhóm:
- **A** — họ đã có luật; dây đời B làm mới.
- **B** — nhà cung cấp mà ta đã làm cho Sunwin; đối chiếu dây trước khi hứa dùng lại.
- **C** — chưa có họ game.
- **D** — logic nằm ở bên thứ ba, ta không thay được.

| gid client | `GAMEID` | Game (đời B) | Họ của ta (mã chuẩn hiện có) | Nhóm |
|---|---|---|---|---|
| 1 · 11 | `vgcg_1` · `vgcg_11` | Tiến Lên (`TIENLEN`), Tiến Lên Miền Nam (`TLMN`); bundle `tldl`, `tlmnremake` | Họ TienLen (1), hai bản mới; không bản nào là luật Sunwin (`LightBombs`) nguyên xi [MÃ, so luật 2026-12-12]. gid 1 = Đếm Lá (`tldl`): bản `HeavyBombs`, đếm lá như Sunwin nhưng hàng phạt nặng, 11 loại ăn trắng ([`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §10). gid 11 = Miền Nam (`tlmnremake`): bản `StakeMultiples`, đánh tới khi đủ hạng, tiền theo hạng bằng bội số cược, mức giữ 16 cược ([`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §11) | A |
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
| 204 | `vgs_204` | Thần Tài | Slots (204) — cùng số, cùng tên; cùng máy hay không: so luật ở Pha 3 | A |
| 10 | `ktcg_100` | Blackjack | Blackjack (13) | A / B |
| 7994 | `ktc_7994` | Xì Dách (bundle `ktek_rng_7994`) | XiDach — Sunwin 422 là client cc30 khác | A / B |
| 221 | `vgmn_221` | Aviator (bundle `r_aviator`) | Aviator (506) — client khác | A |
| 1005 | `vgld_1005` | Lô Đề, Lô Đề siêu tốc (bundle `lode`, `lodest`) | LoDe (302 · 303) | A |
| 129873 | `vgkn_1003` | Keno | Keno (415, client cc30 khác) | A |
| 20 | `vgcg_20` | Chắn (`CHAN_GTS`) | Chan (408) — client không có scene nào của game này (không tệp `.fire`, không dòng trong `scripts/_bundle/GameBundleConfig.ts`) ⇒ không vào được [ĐO] | — |
| — | `lctp_baucua_77784` · `lctp_xocdia_77786` · `lctp_baccarat_77779` · `lctp_baccarat_77778` · `lctp_dragontiger_314` · `lctp_sicbo_77783` · `lctp_sicbo_77782` · `lctp_roulette_77886` | 8 bàn C5 (8 bundle `c5_*`) | Cả 8 bàn là bàn C5 mà cổng Sunwin đang phục vụ: 323 · 321 · 328 · 324 · 320 · 322 · 327 · 435 [ĐO: số bàn trong mã backend]. Mã trang của đời B gói trong một tệp mỗi bundle (vd `subgames/c5_rongho/scripts/T069/C5RongHoBuild.ts`, 13.449 dòng), khác cách chia tệp của Sunwin | B |
| 10109 · 10110 · 10111 · 10112 | `vgmn_109` · `vgmn_110` · `vgmn_111` · `vgmn_112` | Xóc Đĩa, Tài Xỉu livestream và hai bản v2 / ST | Lớp tiền Live chung; luật là bản mới trong họ (TX 2 cửa, XĐ 7 cửa — khác 305 · 306: [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §6). Dữ liệu: live monitor đang đọc chính bàn TX/XĐ của Hitclub (gid 1310 · 1311 — `deploy/live-monitor/hit-keeper.js`, `index.html:235`), nhưng nền tảng chưa ghi luồng này vào `game.live_round` [ĐO: không có trong `backend/src`] | B |
| 113 · 888 · 889 · 108 | `vgmn_113` · `vgmn_888` · `vgmn_889` · `vgmn_108` | Sicbo, Baccarat, Rồng Hổ, Bầu Cua live của nhà | Live — chưa biết nguồn dữ liệu | B / C |
| — | `ktf_1999` | Bắn Cá (`ktek_fish_1999`) | BanCa (400) — cùng phong bì gf (mục 2.2) | B |
| — | `sb_volta` | Volta (bundle `vo`) | Volta (313 · 325) | B |
| 15 | `vgcg_15` | Ba Cây | — (nhóm C: làm sau A và B, câu 3 mục 7) | C |
| 18 · 88 · 89 · 98 · 224 · 230 · 270 | `vgcg_18` · `vgmn_88` · `vgmn_89` · `vgmn_98` · `vgmn_224` · `vgmn_230` · `vgs_270` | Catte · Hắc Hồng · Tam Hoa · Russian Roulette · Mèo Tài Lộc · Đào Vàng · Plinko | — | C |
| — | `vgmn_99` · `vgmn_203` · `vgnb_1002` (gid 129874) | Eight Gates · Long Tu · Number game; thêm bundle `dynastywheel`, `slotcandy` | — | C |
| 205 · 218 | `vgs_205` · `vgs_218` | slot bóng đá · Tây Du Ký slot | — (**Sunwin 205 là Thủy Cung, 218 là Avenger**) | C |
| — | `kts_99xx`, `ktmn_59xx`, `ktrng_39xx` (19 bundle: `ktek_slot_*` 10, `ktek_slotv3_*` 4, `ktek_rng_*` 5 — không tính `ktek_rng_7994` của Xì Dách) [ĐO] | Slot và RNG của Ktek: Sơn Tinh Thủy Tinh, Tứ Linh, Ngũ Long, Sicbo Dragon, Sicbo Super, Roulette, Baccarat, Bầu Cua mini, Phúc Lộc Thọ… | Mã dịch vụ đánh số giống cc30 của Sunwin (39xx RNG, 97xx–99xx slot) nhưng số khác, và không thấy phong bì cc30 (`q52`) trong bundle Ktek [ĐO] ⇒ coi là game mới; 0.4 không đối chiếu nhóm này ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8) | C |
| — | `c6_*`, `sbt_1004`, `sb_cockfight`, `lcvv_10011*`, `vgmn_890` | C6 (Aztec, Capybara, Football) · sportsbook · đá gà live · live casino Evo/Vivo · Idol live | — | D |

## 3. Kiến trúc

> 🔴 Từ 2026-12-15, mục 3.1–3.3 được thay bằng [`../KE-HOACH-TAI-CAU-TRUC.md`](../KE-HOACH-TAI-CAU-TRUC.md) (chủ dự án duyệt): nền tảng
> chung + dòng Sunwin + dòng HitclubGo88, mỗi dòng một phương ngữ, game là khối cắm của dòng, chép rồi sửa. Ba mục dưới đây giữ làm
> hồ sơ nền của cách làm trước đó. Mục 3.4–3.5 vẫn hiện hành.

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

- **A (đã chốt 13/12)**: một `Platform.GameHost` cho mọi phương ngữ, phương ngữ do cấu hình của cổng chọn lúc khởi động.
  - Một image, một CI, một bộ test khung (lease, bus, sổ socket, xả `SIGTERM`).
  - Giá phải trả: lớp dây Sunwin hiện gắn trong `Platform.GameHost/Realtime/` (`SocketSession`, `ServerFrames`) phải tách ra sau
    interface.
- **B**: một host riêng cho đời B.
  - Tách sạch hơn, nhưng nhân đôi phần khung và có hai image phải nuôi.

Lead cổng và lead chung chốt A ở 1.3, sau khi đọc chỗ dây Sunwin dính vào khung. Seam là `ISocketDialect` (GameHost) và
`RestDialects` (Api); lý do và chỗ đã tách: `docs/NHAT-KY.md`, mục bước 1.3 (a).

### 3.4 Mỗi cổng một stack

- **Cụm PostgreSQL riêng.** Vai trò PostgreSQL là toàn cụm.
  - 22 migration tạo 23 vai trò (`CREATE ROLE`); 23 migration có `ALTER ROLE`.
  - Mỗi lần chạy, migrator đặt lại mật khẩu các vai trò runtime (`Platform.Migrator/Program.cs:56-58`).
  - Hai cổng chung một cụm thì migrator của cổng này đổi mật khẩu vai trò của cổng kia, và hai lần migrate song song gặp lỗi đua
    `XX000 tuple concurrently updated` (`CLAUDE.md` §4).
- **Dự án compose theo cổng.** `deploy/compose.yml` đang ghim `name: platform` [ĐO], nên phải tham số hoá: tên dự án, volume, mạng,
  cổng nghe, Caddy. Kịch bản triển khai nhận `--portal`.
- **Chốt "đúng cổng"** (luật 16 — hỏng thì đóng):
  - database mang dấu cổng, ghi một lần trong migration tạo dấu (V570);
  - mọi tiến trình đọc `Platform__Portal` (compose ghi một lần, `x-portal`); khác dấu thì dừng, không ghi gì.
- **Live qua relay** (`../THIET-KE-NGUON-LIVE-CHUNG.md`):
  - mỗi cổng mới là một server nhận, có khoá riêng;
  - không mở thêm một luồng feed thứ hai tới nhà cung cấp.
- **Admin riêng mỗi cổng** (TOTP riêng, tài khoản chủ riêng).
- **Chỗ chạy**: chung VPS hiện tại (chủ duyệt 2026-12-12, câu 1). Máy đang chạy Sunwin, stack casino và các container Live. Tài
  nguyên: mục 3.5.

### 3.5 Tài nguyên trên VPS chung

Máy: 8 vCPU, 16 GB RAM, swap 4 GB, 87 GB đĩa (`../VAN-HANH.md` §1). Số đo ngày 12/12 (`free -m`, `df -h`, `docker stats`; chỉ đọc):
- RAM: dùng 7,3 GB, **còn dùng được 8,7 GB**; swap dùng 1,2 / 4 GB.
- Ổ: 70 / 87 GB, **còn 17 GB** (81 %). Build cache GIỮ (chủ chốt từ 25/11; `docker builder prune` là lệnh toàn daemon, xoá cả cache của
  casino ⇒ cấm).
- Stack Sunwin dùng: `postgres` 4,1 GiB, `gamehost-blue` 0,9 GiB, `worker` 0,13 GiB, `api` 0,09 GiB, `admin` 0,09 GiB, `caddy` 0,05 GiB.
- Container Live ngoài compose: `ae-sexy` 1,75 GB, `sxx-collector` 553 MB, `live-monitor` 100 MB (`../THIET-KE-VONG-DOI-DU-LIEU.md`
  §7.6). Stack casino: không đo — chỉ đọc qua trang Máy chủ, không mở tệp của casino.
- Log container: daemon quay vòng `json-file` 50 MB × 5 tệp ⇒ tối đa 250 MB mỗi container.

**Ngân sách RAM** — trần (`mem_limit`) cho **mỗi** cổng:

| Dịch vụ | Sunwin (trần · đang dùng) | Cổng mới | Vì sao |
|---|---|---|---|
| `postgres` | 6g · 4,1 GiB; `shared_buffers` 1536MB; `max_connections` 200 | 512m; `shared_buffers` 128MB; `max_connections` 100 | sandbox: chỉ tài khoản chủ, database nhỏ; mỗi host 10 kết nối (gamehost thêm 7 của bàn bài), hai màu lúc đổi, admin 10 |
| `gamehost`, mỗi màu | 3g · 0,9 GiB | 2g (1g tới 26/12) | 3g tính cho 25.000 socket; hai màu chỉ cùng chạy lúc đổi màu; dưới trần 1g, go88 hết bộ nhớ ngày 23/12 (`../NHAT-KY.md` 2026-12-26) |
| `api` | 768m · 0,09 GiB | 384m | |
| `worker` | 512m · 0,13 GiB | 384m | đối soát, P7b, nhận relay |
| `admin` | 256m · 0,09 GiB | 256m | |
| `caddy` | 4g, giữ cổng 80/443 | 128m: **cửa** của cổng, không mở cổng host | máy chỉ một tiến trình nghe 80/443 ⇒ Caddy Sunwin là cửa trước chung |
| `migrator` | không đặt | 512m | chạy một mình lúc deploy rồi thoát |

- Tổng trần mỗi cổng 3,6 GB (thêm 0,5 GB khi migrator chạy); 5,6 GB lúc đổi màu gamehost. Hai cổng: 7,2 GB. Không đổi màu hai
  cổng cùng lúc. (Tới 26/12, gamehost trần 1g: 2,6 · 3,6 · 5,2 GB.)
- So với 8,7 GB còn dùng được ngày 12/12: dư 1,5 GB khi cả hai cổng chạm trần. Đo 26/12, hai cổng đang chạy: còn 8,4 GiB dùng được; trần
  mới lấy thêm nhiều nhất 2 GiB, thêm 2 GiB nữa lúc một cổng đổi màu.
- Số đo lúc rảnh [ĐO 12/12 tối, `docker stats` sau khi cả hai cổng lên]: hitclub khoảng 0,61 GiB, go88 khoảng 0,71 GiB.
  - Gamehost 204–293 MiB; postgres khoảng 220 MiB; các dịch vụ còn lại mỗi cái dưới 85 MiB.
  - Gamehost khoảng 0,2 vCPU mỗi cổng.
- Lúc dựng, máy chỉ còn 6,5 GB dùng được, vì có thêm hit-keeper khoảng 0,6 GB; sau khi hai cổng lên còn 7,6 GB. Hai cổng chạm trần vẫn dư khoảng
  1,9 GB. Lead đồng ý giữ trần.

**Ngân sách ổ** — mỗi cổng, tối đa:
- image: 0 khi cổng chạy đúng commit của Sunwin (cùng tên image, tag = commit); tới 1 GB khi chạy commit khác (lớp nền .NET dùng chung,
  chỉ lớp ứng dụng tốn thêm);
- volume `postgres`: 2 GB. Gương ván Live nhận qua relay chỉ gồm các game Live của cổng đó, giữ 30 ngày khi bật lịch dọn dữ liệu
  (`Retention:ScheduleEnabled`);
- log: 1,25 GB (5 container × 250 MB);
- kho client (`/home/deploy/portals/<cổng>/client`): lần phát hành đầu [ĐO 13/12, `du -sh`] go88 1,2 GB, hitclub 1,1 GB. Kho lưu theo
  nội dung: bản sau chỉ thêm các tệp đã đổi; giữ 5 bản gần nhất (`DEFAULT_KEEP`, `tools/client_release.py`).

Tổng tối đa 4,25 GB mỗi cổng, 8,5 GB cho hai cổng trên 17 GB còn trống; tính cả kho client [ĐO 13/12] là 10,8 GB. Sau lần phát hành
đầu (13/12) ổ còn 16 GB. Mỗi tuần đọc trang "Hệ thống › Máy chủ"; vượt ngân sách thì lead đưa chủ quyết.

**Cửa trước (80/443) — phương án A** (lead duyệt 12/12): Caddy của Sunwin thêm khối site cho bốn tên miền, proxy vào stack cổng qua
một mạng Docker dùng chung, `platform-edge`. Điều kiện của lead:
- Mạng do `deploy/compose.yml` của Sunwin khai, có `name:` cố định; service `caddy` nối vào. Stack cổng nối vào mạng đó dạng
  `external: true`.
- Sunwin không bao giờ phụ thuộc stack cổng đang chạy: cổng chết thì chỉ tên miền của cổng đó trả 502.
- `Caddyfile` chỉ lên production qua một lần deploy Sunwin: `rollout.sh` chạy `caddy reload` từ checkout mỗi lần deploy, khối nào
  không có trong repo bị xoá. Reload là nguyên tử: cấu hình hỏng thì cấu hình cũ vẫn chạy.
- Thêm mạng cho `caddy` buộc tạo lại container `platform-caddy-1` (đang chạy 6 tuần; deploy thường không tạo lại nó). **Tạo lại caddy =
  cả site Sunwin gián đoạn vài giây** ⇒ lead xếp giờ yên và xin chủ duyệt; đây là một bước riêng của 1.2.
- Casino: trên VPS chỉ `platform-caddy-1` mở cổng ra ngoài (80/443 tcp + udp); không container casino nào mở cổng host ⇒ đổi
  `Caddyfile` không chạm đường của casino.

Cách làm (bước 1.2):
- Mỗi cổng có một **cửa**: service `caddy` của stack cổng (128m, không mở cổng host), alias `<cổng>-door` trên `platform-edge`, HTTP
  thường — `:8080` trang game, `:8081` admin (`deploy/portal/Caddyfile`). Caddy Sunwin chỉ cấp TLS và proxy (`portal_door`). Cửa đặt mọi
  header của trang cổng (CSP với `wss://<cổng>.<host>`, HSTS), tin dải IP riêng và đưa host đúng IP trình duyệt (một giá trị
  `X-Forwarded-For`; host đọc giá trị phải nhất).
- 🔴 **Trên `platform-edge` chỉ có caddy Sunwin và cửa các cổng** [ĐO 12/12, Docker 29 cục bộ]. Container compose tạo trên hai mạng
  cùng lúc phân giải tên trùng từ mạng có tên xếp trước: `pth-edge` trước `pth_backend` (`-` trước `_`), 6/6 lần trúng `api` của mạng
  edge; `platform-edge` và `platform_backend` cùng kiểu. Một `api` của cổng trên `platform-edge` sẽ nhận toàn bộ API của Sunwin; cửa
  cũng nằm trên hai mạng, nên `api`/`admin` của Sunwin trên đó có thể nhận API của cổng. Vì vậy phía Sunwin cũng chỉ caddy lên edge, và
  khối site cổng trong Caddyfile Sunwin trỏ tới `<cổng>-door` — tên không thể trùng, không bao giờ tên trần như `api` (lead 12/12). Chốt:
  `deploy/scripts/portal-guard.py` (mỗi lần deploy cổng, trên bản `compose config` của stack cổng và của Sunwin cùng checkout: chỉ cửa
  và caddy Sunwin trên edge, tên cửa không trùng tên nào của Sunwin) và `Platform.Architecture.Tests` (phía Sunwin, và staging không
  bao giờ lên edge).
- Chuỗi đã thử bằng container tạm cục bộ: host cổng thấy đúng IP trình duyệt (giả mạo `X-Forwarded-For` bị Caddy Sunwin ghi đè),
  `X-Forwarded-Proto: https`, tên miền giữ nguyên; tắt cửa ⇒ chỉ tên miền cổng trả 502, Sunwin vẫn 200.

Chặn trước khi lên VPS (bước 1.2):
- Mọi container mới có `mem_limit` theo bảng trên; không `prune` toàn cục; không đụng container `platform-*` và `casino-*`.
- Stack cổng thuộc quyền làn (chủ cho toàn quyền trên stack cổng). Mọi thứ chạm stack Sunwin đang chạy đi qua lead + chủ duyệt:
  `Caddyfile` và compose của Sunwin, tạo lại caddy, deploy `main`, khoá relay trên worker Sunwin, ghi database Sunwin.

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

  Đội client trả lời ngày 2026-12-12:
  - `config-enc-v2.json` giữ định dạng mã hoá. Luật của đội client: không giải mã tệp này và không ghi lại nội dung của nó. Backend
    giữ cùng luật: chỉ đọc hàm giải trong mã, khoá cấu hình rút từ mã đọc chúng. Chọn giữ định dạng hay đổi sang cấu hình thường:
    câu 8, mục 7.
  - Công tắc tự huỷ, Firebase, `colectURL` giữ nguyên "như bản gốc", theo quyết định của chủ dự án với đội client. Bàn giao ghi việc
    gỡ là của người nhận (`03_LOP_MANG.md` §1) [BG]. Ai gỡ và lúc nào: câu 9.
  - Chạy cô lập, client gọi `raw.githubusercontent.com` hai lần lúc khởi động; bị chặn thì vẫn tới màn đăng nhập. Trên tên miền của
    ta, CSP `connect-src` phải chặn đường này cho tới khi việc 2 xong [SUY: bị chặn thì client dùng tệp cùng máy, như lúc cô lập].
  - Chạy kiểm ở `localhost`, không ở `127.0.0.1`: ở `127.0.0.1` công tắc phá client 3/3 lượt [BG].
  - Mọi bản build 2.4.15 hiện có (`build/web-mobile_b24*`) đều có khối `RB_INIT` ⇒ không dùng để triển khai hay đo backend. Kho mã
    nguồn thì sạch. Đo lại cuối ngày 12/12: bản Go88 `b24d` ra sau đó không có dấu nào (92 script); `b24a`–`b24c` có.
- **Đề xuất trước khi làm** — người chơi thấy (`CLAUDE.md` §7): thương hiệu, logo, popup "tên miền chính hãng", popup gộp thương hiệu
  của Go88, popup OTP Telegram của Hitclub. Câu 6 đã quyết: giữ nguyên bản gốc, đổi thương hiệu để cuối cùng.
- 🔴 **Khối mã lạ trong bản build.** Từ 2026-12-12, mọi bản build bằng editor 2.4.15 trên máy dựng có thêm `/* RB_INIT_1 */` và một
  dòng mã làm rối 7.129 byte, giống hệt nhau ở hai project, không có trong nguồn [BG: Hitclub `05_DIEU_CON_MO.md` §6].
  - Chưa biết nó từ đâu ⇒ coi máy dựng là có thể đã nhiễm, cho tới khi giải xong.
  - Việc làm: dựng trên một bản cài editor sạch; thêm chốt build `RB_INIT` = 0 (bước 0.1).
  - Chốt ở đầu phát hành (12/12): công cụ phát hành từ chối mọi bản build, của cổng hay của Sunwin, có script mang dấu `RB_INIT`,
    `rbInitialization` hay `RB1003` (`tools/client_release.py`, `FOREIGN_MARKERS`).
- **Phát hành** (12/12): `tools/client_release.py --portal`, qua `tools/vps.sh portal <cổng> client…`, vào kho riêng của cổng
  (`../HUONG-DAN-DEPLOY.md` §14.4).
  - Làn client giao `build/web-mobile/`, `build/sha256.txt`, `build/build-info.json` (`portal`, `commit`, `dirty: false`,
    `sha256Table`).
  - Bản phát hành là bản build y nguyên từng tệp như bảng băm liệt kê; không sinh tệp; không cửa staging.
  - Hiện vật:
    - chạy thử trên bản Go88 `web-mobile_b24d`: 12.303 tệp khớp bảng của làn
      (`a98653eed004c93ef54cc7d62af4c73ace04f866ee45d889c64525dadf234071`);
    - chốt dấu trên bốn bản Go88 thật: `b24a`, `b24b`, `b24c` (dựng trên editor bị chỉnh) bị từ chối, dấu ở `main.<md5>.js`; `b24d`
      qua, 92 script đã đọc.
  - Đột biến: bỏ chốt dấu, bỏ so bảng, bỏ ràng kho ⇒ test đỏ (`../NHAT-KY.md` 12/12).
- **Repo và nhật ký vá.** Mỗi cổng một repo client riêng (chỗ đặt: câu 5, mục 7) và một `docs/cong/<cổng>/VA-CLIENT.md`. Sửa ở
  nguồn, không bao giờ sửa trong bản build.

## 5. Các pha

Mỗi bước theo mẫu `CLAUDE.md` §6: **việc → hiện vật kiểm được + phép đột biến chứng minh chốt kiểm kêu**. Mỗi pha xong ghi
`../NHAT-KY.md`. Pha 3 tách thành nhiều plan ngắn, mỗi đợt chủ dự án duyệt riêng.

**Backend đi trước** (chủ chốt 2026-12-12: "Hiện làm backend trước, chứ Phiên HITCLUB + GO88 Đang dịch ngược gần Xong").
- Backend làm ngay: 0.5 → 0.3 → phần đọc mã của 0.2 → mã của Pha 1 (1.1, 1.2 theo thứ tự lên VPS của nó, 1.3) → mã của
  Pha 2, có test tích hợp trên PostgreSQL thật.
- Chờ: 0.1 (bản build sạch), hiện vật của 0.2 (câu 8), e2e trên client thật của Pha 2 (bản build sạch), mục 4 (câu 9).

### Pha 0 — Trinh sát và công cụ (chưa có mã server)

**0.1 Build tái lập** client Hitclub và Go88 trên bản cài editor sạch.
- Hiện vật: hai bản build kèm bảng `sha256`; `grep -c RB_INIT` = 0; ảnh màn đăng nhập khớp ảnh tham chiếu.
- Đột biến: chèn khối `RB_INIT` vào bản build ⇒ chốt đỏ.

**0.2 Khởi động.** Đọc hàm giải `config-enc-v2.json` trong mã (`T256/loadConfigAsync.js`); không giải tệp của bên thứ ba (mục 4).
Liệt kê mọi khoá cấu hình client đọc (`loginURL`, `urlLoginVerifySession`, `paymentURLs`…), mỗi khoá kèm `file:dòng`.
Phần đọc mã xong 12/12: đăng nhập và sảnh đọc profile ở `/<configName>`, không đọc tệp này (`go88/HOP-DONG-DANG-NHAP.md` mục 1).
- Hiện vật (sau câu 8): một tệp cấu hình do ta tạo; client đọc đúng trong trình duyệt cô lập mạng (đọc lại từng khoá).
- Đột biến: sai một byte ⇒ client báo lỗi.

**0.3 Tài liệu cổng**: thư mục `docs/cong/hitclub/` và `docs/cong/go88/`, mỗi thư mục một `README.md` (khuôn: `README.md` §4).
- Nội dung:
  - bảng game đầy đủ: gid, `GAMEID`, bundle, scene, họ của ta, mỗi dòng có `file:dòng`;
  - phương ngữ đời B và bảng game ghi một lần ở `go88/` (nơi đã có các hợp đồng dây);
  - `hitclub/` chỉ ghi phần khác Go88, gồm 84 tệp đã phân loại.
- Xong 12/12: [`go88/README.md`](go88/README.md), [`hitclub/README.md`](hitclub/README.md).
- Hiện vật: `tools/doc_refs.py` xanh; không dòng nào của bảng thiếu `file:dòng`.

**0.4 Đối chiếu nhà cung cấp** với phần ta đã làm cho Sunwin:
- Bắn Cá gf (`gfNetworkParser.js`) với cổng gf của ta;
- C5: 8 bundle `c5_*` với C5 của ta;
- Volta (`vo`) với Volta của ta;
- `vgmn_109` / `vgmn_110` với nguồn live HITCLUB.

Hiện vật: mỗi cái một bảng giống/khác, dẫn `file:dòng` ở cả hai phía, và kết luận: dùng lại, sửa, hay làm mới.
- Xong 13/12: [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md).

**0.5 Hợp đồng dây đời B**: đăng nhập, sảnh, và game đầu tiên.
- Game đầu đề xuất: Tài Xỉu (100), vì là socket mini dùng chung với Mini Poker, Kim Cương, Trên Dưới.
- Điểm xuất phát: các hợp đồng Go88 của hệ cũ (`_ke-thua/tai-lieu-cu/GO88-*.md`). Chúng lập từ một bản client Go88 khác, tháng
  09/2026 ⇒ phải xác minh lại từng ô trên mã `go88_moi_PROJECT`.
- Hiện vật: mỗi ô có `file:dòng` trên client hiện tại.

**Hết Pha 0**: chủ dự án duyệt phạm vi game của Pha 3 và trả lời mục 7.

### Pha 1 — Hạ tầng cổng (chưa có game)

**1.1 Khái niệm `Portal`**, dấu cổng trong database, chốt khởi động.
- Hiện vật: test trên PostgreSQL thật — tiến trình mang `Platform__Portal` khác dấu thì dừng, `COUNT(*)` các bảng không đổi.
- Đột biến: bỏ chốt ⇒ test đỏ.

**1.2 Stack theo cổng** (cửa trước và ngân sách: mục 3.5).
- Repo:
  - `deploy/compose.portal.yml` phủ lên `deploy/compose.yml`: `caddy` thành cửa của cổng (mục 3.5: chỉ nó lên `platform-edge`, alias
    `<cổng>-door`, không mở cổng host); `mem_limit` và tham số `postgres` theo bảng mục 3.5; `Platform__Portal` và
    `Platform__PublicOrigin` lấy từ `.env` của cổng; mọi công tắc nhà cung cấp Live tắt bằng tên (cổng không bao giờ mở socket của nhà
    cung cấp: một socket thứ hai trên cùng tài khoản đá socket của Sunwin); worker không gắn thư mục seed của live monitor.
  - `deploy/compose.yml` của Sunwin khai mạng `platform-edge` (`name:` cố định), `caddy` nối vào. Sunwin không có service nào khác
    trên mạng đó.
  - `Caddyfile`: bốn khối site, mỗi khối proxy tới `<cổng>-door` trên mạng chung (không bao giờ tới tên trần như `api`).
  - Kịch bản deploy cổng `deploy/scripts/portal.sh` qua `tools/vps.sh portal <cổng> init|deploy|ps` (thư mục
    `/home/deploy/portals/<cổng>` — user `deploy` không có sudo không mật khẩu nên không tạo được `/opt/portals`; dự án compose
    `<cổng>`, `.env` riêng). Từ chối: tên cổng `sunwin`, dự án `platform`, tệp `.env` của Sunwin, checkout `/opt/platform`, khi chưa
    có `platform-edge`. Chốt `deploy/scripts/portal-guard.py` trên bản `compose config` của stack cổng và của Sunwin (cùng checkout,
    không nội suy) trước khi đổi gì.
  - `relay-role.sh` thêm chế độ cổng: stack cổng là server nhận ngay trên máy nguồn. Chốt cũ giữ nguyên cho stack Sunwin (deploy.sh
    và switch.sh gọi như cũ): `.env` của Sunwin có `LIVE_RELAY_URL` vẫn bị từ chối. Test trong `tools/test_relay_role.py`.
  - Tạo tài khoản admin đầu tiên của mỗi cổng (TOTP do chủ giữ).
- Lên VPS, theo thứ tự:
  1. lead gộp; lead xếp giờ yên, chủ duyệt; lead deploy Sunwin có mạng mới (caddy được tạo lại: Sunwin gián đoạn vài giây);
  2. làn dựng stack cổng trong `/home/deploy/portals/<cổng>` (quyền của làn).
- Hiện vật: game-probe Sunwin PASS trước và sau; `/health/version` của mỗi stack đúng commit; đếm dòng database Sunwin trước và sau
  bằng nhau; bốn tên miền trả trang của đúng stack; tắt stack cổng thì chỉ tên miền của nó trả 502; RAM lúc rảnh điền vào mục 3.5.
- Đột biến:
  - kịch bản deploy cổng nhận tên `sunwin` hoặc `.env` của Sunwin ⇒ test đỏ;
  - `relay-role.sh` cho `.env` Sunwin có `LIVE_RELAY_URL` đi qua ⇒ test đỏ;
  - `portal-guard.py` cho một service khác cửa lên `platform-edge` ⇒ test đỏ;
  - `portal-guard.py` cho một service Sunwin khác caddy lên edge, caddy Sunwin mang alias trên edge, hay tên cửa trùng tên của Sunwin
    ⇒ test đỏ.

**1.3 Phương ngữ chọn lúc khởi động**; Sunwin không đổi hành vi (chốt A/B ở mục 3.3).
- Hiện vật:
  - mọi test hiện có xanh;
  - e2e Sunwin xanh;
  - luật mới trong `Platform.Architecture.Tests`: ngoài tầng cổng, mã không nhắc tên cổng.
- Đột biến: thêm một `if` theo tên cổng vào nghiệp vụ ⇒ đỏ.
- Làm 13/12 trên nhánh `portal/dialect`, ba commit; chi tiết, hiện vật và đột biến ở `docs/NHAT-KY.md`, các mục bước 1.3:
  - (a) dây Sunwin vào sau `ISocketDialect` (refactor thuần);
  - (b) chọn phương ngữ theo `Platform:Portal`, dây đời B: phong bì, cửa vào `jwt`, ping, đăng nhập, đăng xuất, đá;
  - (c) luật `PortalNeutralityTests`.
- Khung đời B chưa nói (100, 104, 317, yêu cầu zone loại 6…) và lý do: danh sách ở mục (b) của nhật ký; đó là điều kiện gộp.
  Trước 2.2, client đời B kẹt ở màn tải.

**1.4 Live qua relay**: stack cổng là server nhận; nguồn là Sunwin trên cùng máy (chủ chốt "có live đầy đủ").
- Khoá relay: mỗi cổng một khoá (tên `hitclub`, `go88`). Làn báo lead lúc bắt đầu 1.4; chủ duyệt; lead chạy
  `live-relay-key add <cổng>` trên worker Sunwin. Khoá đi thẳng vào `.env` của cổng trên VPS — không qua chat, log hay repo.
- URL nguồn: tên miền công khai của Sunwin, như server nhận ở xa (`sunwindreamer`). Container gọi được IP công khai của chính máy
  (hairpin NAT) [ĐO 12/12: từ `hitclub_backend` và `go88_backend`, TCP 443 tới 51.79.193.45 nối được]. Không thêm đường mạng nào từ cổng
  vào stack Sunwin.
- Hiện vật: ván Live của cổng có kết quả trùng `game.live_round` của nguồn; worker cổng ở chế độ `Relay`, không mở socket nhà cung cấp
  nào (đếm kết nối ra ngoài của container worker cổng).

### Pha 2 — Đăng nhập và sảnh đời B

**2.1 REST khởi động và đăng nhập** theo client đời B, với cấu hình do ta phát.
- Hiện vật: Playwright trên bản build thật, đăng nhập bằng tài khoản chủ của cổng, tới sảnh; số dư hiện ra bằng số dư trong database.
- Đột biến: đổi tên một ô (`accessToken`) ⇒ bài đỏ.
- Tạm từ 13/12, để chủ thấy client tới màn đăng nhập trước khi có 2.1:
  - cửa cổng (`deploy/portal/Caddyfile`) phát một profile TĨNH ở `/8go88`, `/8go88demo`, `/ahit`, `/ahitdemo`;
  - URL trong profile chỉ giữ chỗ (`/api/user/*`, `/ws/card`, `/ws/mini`);
  - 2.1 thay khối đó bằng proxy sang api.
- Chủ dự án chốt 13/12 (ghi nguyên văn):
  - **Sảnh công khai: KHÔNG bật.** Lần đầu chủ chọn "Bật sảnh công khai", rồi đổi sau khi xem lại bản thật: *"à hình như tôi coi lại
    trang hitclub real nó vào thẳng màn login mà đúng hân"*. Profile không gửi `activePublicLobbyWeb` (mặc định `"false"`,
    `GameConfigManager.ts:251`).
  - **Màn tải**: *"ý tôi là hitclub real giờ vào lại không thấy màn loading bên ngoài , ý nó có mà nhanh quá không thấy , hay do ẩn đi ,
    chứ ngày trước có thấy á ."* Màn "ĐANG TẢI: x%" là splash HTML của vỏ trang (`index.html`, `main.js` của bản build). Bản cổng có
    màn này, chỉ chạy nhanh khi trình duyệt đã cache. Không thuộc 2.1.
  - **Captcha ảnh**: đăng nhập *"Luôn hiện"*; *"Còn capcha các kiểu vẫn làm chứ , ảnh đính kèm là capcha kiểu hitclub để bạn tham
    khảo"*.
    - Ba ảnh mẫu của chủ: 4 ký tự gồm chữ hoa, chữ thường và số; mỗi ký tự một màu, cỡ và độ cao; 1–2 đường cong mảnh; chấm màu;
      nền trong suốt; khoảng 200×50.
    - Bản ghi mạng của chủ: `POST …/verify/index.aspx?register=get-captcha`, thân `{token: "", fg_id: "…"}`.
  - **Đăng ký**: lần đầu chủ chọn "Giữ đóng, form chạy như thật"; sau đó *"cứ làm đăng nhập đăng ký, làm xong mở tạm thời đăng ký để
    tôi test đăng ký thôi, xong tôi test oke thì hẵn đóng lại"*; chốt lần cuối *"Đăng ký đóng luôn cũng được , đăng ký bạn tự test"*.
    - Đăng ký chạy thật trong mã. Production ĐÓNG luôn, không mở tạm.
    - Làn tự kiểm đăng ký: bài PG trên DB fixture, e2e local với công tắc mở trên DB riêng.
- Lead cổng trả lời các câu của plan 2.1 + 2.2 (13/12):
  - Q4 (xu của tài khoản đăng ký mới), Q5 (tên hiển thị lúc đăng ký), Q6 (luật mật khẩu): **HOÃN — tạm, chủ chốt khi có ngày mở
    đăng ký.** Mã làm theo đề xuất của plan:
    - Q4: khoản thưởng đăng ký là `Identity:SignupGrant` có sẵn (cổng thừa hưởng giá trị của `deploy/compose.yml`);
    - Q5: client gửi `fullname` = tên đăng nhập, nhưng tên hiển thị phải khác tên đăng nhập (`SignUpAsync`; ràng buộc
      `ck_player_display_name_not_username`). Server tự sinh tên hiển thị: qua được `IsValidDisplayName`, không lấy từ kho tên bot,
      thử lại có giới hạn khi trùng;
    - Q6: giữ luật mật khẩu chung của server (6–30 ký tự, có chữ và số); client đời B chỉ đòi ≥ 6.
  - Q7 (bộ ký tự captcha), Q8 (cách vẽ ảnh): chủ duyệt 13/12, lead cổng chuyển nguyên văn: *"đồng ý duyệt"*. Ảnh kiểu A2 (chữ đặc
    DejaVu Sans, như bảng mẫu đã gửi); 4 ký tự, gõ hoa hay thường đều được; bỏ `0 O o 1 l I i`; bảng gập 31 ký hiệu (23 chữ + số 2–9).
    Chi tiết: [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md) §2.7.
- BẮT BUỘC (lead cổng 13/12):
  - profile có khoá `popupFAQRemoteConfig` kiểu object, tối thiểu `{}`. Thiếu nó thì mọi nút trợ giúp ném `TypeError` (đo trên build
    Hitclub; profile tạm c168b0b9). e2e gọi `/8go88` và `/ahit`, đòi khoá có mặt và là object; đột biến bỏ khoá ⇒ đỏ.
    Không tự điền URL FAQ. FAQ có nội dung chuyển sang Pha 3, bước Tài Xỉu (thứ tự đề xuất, mục 1).
  - Profile 2.1 bật `server_vg.card_game.isSubProtocol` và `server_vg.mini_game.isSubProtocol`. Tắt thì bản web mở socket không kèm
    `["jwt", token2]` (`WebSocketConnecter.ts:31`, cờ đọc ở `GameConfigManager.ts:819`, `:827`). Handle khi đó rỗng, mọi socket bị 401
    (phương ngữ đời B không đọc `?token=`). Profile tạm của cửa đang để `false`: vô hại, vì trước 2.1 client không mở socket nào.
  - Đăng nhập REST trả `token2` = handle của socket (`WsToken`), và `token` = thông tin xác thực của khung đăng nhập (client gửi nó làm
    `accessToken`, `LoadingScene.ts:610-620`; host xác thực như `signature` của Sunwin).

**2.2 Socket đời B**: khung đăng nhập JSON và các socket theo nhóm (game bài, mini, live…).
- Hiện vật: mỗi loại khung có ít nhất một bài đi thật đầu–cuối (`CLAUDE.md` §4); nhật ký CSP sạch.
- BẮT BUỘC, cùng MỘT đợt (lead cổng chốt 13/12; không đợt nào cho client vào sảnh mà 317 còn `null`):
  - cmd 100 (USER_INFO): client chỉ rời màn tải khi nhận nó;
  - cmd 104 (`bcm`, chữ chạy);
  - cmd 317 `As:{vip, gold, chip, safe}`: số dư sổ cái thật, không phải số dựng trong RAM. e2e trên cả hai cổng, kèm đột biến bỏ
    317 ⇒ đỏ.
- Lead cổng trả lời các câu của plan 2.2 (13/12; ô của cmd 100: [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md) §4.2):
  - Q1 `As.vip`, `As.chip`: gửi `0`. Cả hai client chỉ GHI hai ô này (`GamePlayManager.vip`/`.chip`, `PlayerModel.Profile`), không
    chỗ nào đọc; cấp VIP ở sảnh lấy từ REST loyalty (`current_level`), không từ `As.vip`.
  - Q2: `id` = id người chơi (số); `uid` = `u` = id người chơi dạng chữ (như `uid` của Sunwin); `pvr` = có số điện thoại đã xác minh;
    `a` = `""` (client dùng avatar nó tự nhớ, hoặc `"Avatar0"`).
  - Q3 mã 105: cho login hết tuổi (`Expired`) và nhàn rỗi quá hạn (`Idle`), như bản thật (client đăng xuất, popup, về lại trang). Mọi
    lý do khác giữ mã 0 kèm câu chữ riêng.
- Mọi khung đời B 1.3 để `null` hay chưa nói: `docs/NHAT-KY.md`, mục bước 1.3 (b).

**2.3 Tài khoản riêng mỗi cổng.** Đăng ký vẫn đóng; tài khoản chủ tạo bằng `create-account --owner-account`.
- Hiện vật: tài khoản Sunwin đăng nhập vào cổng Hitclub ⇒ bị từ chối (database khác).
- Kiểm sau deploy rằng không ai tự tạo được tài khoản (SQL chỉ đọc trên DB của cổng):
  `SELECT id, username, created_at FROM identity.player WHERE kind = 1 ORDER BY created_at;` chỉ ra các tài khoản tạo bằng
  `create-account`.
- **Nếu có ngày mở đăng ký** (chỉ ghi, không làm bây giờ):
  - phải chốt Q4–Q6 trước (mục 2.1);
  - phải đè `Identity__RegistrationOpen` cho MỌI host của stack cổng (api, gamehost, worker, admin); hôm nay giá trị `"false"` ghi cứng
    ở `deploy/compose.yml`, cổng thừa hưởng;
  - mở công tắc là TẮT MỌI cần gạt lab của cổng đó: khoảng 60 chỗ gọi `IdentityOptions.RegistrationClosed` (set kết quả mọi game, chia
    bài, slot, Bắn Cá, bot slot và Trên Dưới, hũ…), vì chúng chỉ chạy khi sandbox kín (fail-closed);
  - tiền đề của hũ: khi hũ một game đang bật, `create-account` chỉ tạo tài khoản kèm `--owner-account`
    (`Platform.Worker/CreateAccountCommand.cs`, `JackpotCommands.RefusesAnAccount`), vì hũ mẫu A coi mọi tài khoản người (kind 1) là của
    chủ ([`../THIET-KE-HU.md`](../THIET-KE-HU.md)). Tài khoản lạ tạo ra trong lúc mở phải được kiểm và khoá TRƯỚC khi đóng lại.

### Pha 3 — Game, theo đợt

Mỗi đợt một plan ngắn. Mỗi game chỉ xong khi:
- e2e trên client thật của **cả hai** cổng;
- đối soát sổ cái sạch;
- cần gạt admin chạy trên cổng mới.

Phần chung cho mọi đợt, ghi từ 1.3 (lead cổng 13/12):
- Phần riêng của đời B nằm trong phương ngữ, đăng ký ở `SocketDialects`; nghiệp vụ không rẽ nhánh theo tên cổng (luật
  `PortalNeutralityTests`).
  - `RefreshMoney` của đời B = khung 317 ([`go88/HOP-DONG-MINI-SLOT.md`](go88/HOP-DONG-MINI-SLOT.md)); slot đời B không hỏi số dư.
  - Có đẩy số dư sau `SlotSpin` hay không là thuộc tính của phương ngữ, không phải nhánh theo cổng ở `LedgerBalancePublisher`.
    Sunwin giữ cách bỏ `SlotSpin`.
  - Bảng slot theo phương ngữ là phần B của lead cổng (`SlotBoard` lọc hũ bằng `SlotWires.Of`).
- REST và socket riêng từng game Sunwin trên GameHost (cc30, C5 live, REST game, Bắn Cá) vẫn map trên host đời B: lập danh mục
  theo cổng ở đợt đầu.
- Bảng gid client ↔ mã chuẩn (mục 3.2): làm ở đợt đầu có khung game đời B mang gid, không viết trước.
- Bảng chữ theo phương ngữ: `MaintenanceWords` đang ghi "Game #2202" (không gấp).
- Game bài đợt 2 (Liêng, Poker, Xì Tố, Phỏm): nguồn [`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §7, §14–§17. Không dùng bản
  1c494742 của nhánh so luật: câu `fP.m` cũ trái quy tắc 12. Hitclub cùng hình ⇒ một bảng dây đời B cho cả hai.
  - Kẹp mức tố (704.b, 757.b, 808.b) là thuộc tính phương ngữ (§14.3, §16): chỉ kẹp phần vượt trần chip, theo hàm trần của
    luật; Sunwin vẫn từ chối. PG test và đột biến hai chiều. Trần Xì Tố chờ A14.
  - Poker: nồi đời B đánh số từ 1, Sunwin từ 0 (§15).
  - Xì Tố A14 b: 802 không có `tP`, 803 có `ps` (§16).
  - Phỏm 853: `fP.m` = số dư sổ thật (quy tắc 12), kèm `fP.lm`; 858 do client tự gửi ⇒ `sMs` từ hàm kiểm ù của luật; `cmc` chỉ
    khi chủ chọn (A15) (§17).
  - Liêng: client gửi THEO hai lần cho một khung 701 ⇒ bỏ im bản trùng, chống trùng theo lượt và vòng. Rủi ro A13: bản thứ hai
    rơi vào lượt mới thì thành Xem (§7, §14.2). Không đặt ở `ISocketDialect`: tầng bàn là seam đông cứng.
- Đợt 3–4: nguồn [`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §7, §18–§27; mỗi mục một dòng:
  - Bầu Cua 14 (§18): ô hũ chỉ trong 1407 sau khoá ván; không khung pha cược nào mang ô slot (lộ cửa nổ).
  - Bầu Cua Bonus 97 (§19): socket mini 23000–23026; chip theo `brandCode` của hồ sơ 2.1.
  - Xóc Đĩa 9 (§20): nếu A17 b, `rsmd5` chứa đúng một nhãn `[xD - yT]`.
  - Aviator 221 (§23): `aviatorPlugin` 100000–100016 trên socket mini; nhịp 100009 theo `timeWaitMoveNextHeSo`; `eI.mOdd` = 1.000: hũ nổ ở 1.000×
    (A20, chủ chốt 2026-12-14; đúng mặc định của client, `T651/AviatorController.ts:140`).
  - Lô Đề 1005 (§24): REST `/lotte/*` và `urlLodeSTMd5`; tiền theo nghìn; `rows.rates` đủ mọi `category_id`.
  - Keno 129873 (§25): server đứng chỗ nhà cung cấp; tỉ lệ client gửi lệch tỉ lệ đang mở ⇒ từ chối.
  - Xì Dách 7994 (§26): dây Ktek, đối chiếu cc30 ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §8); mốc tự rút là
    tham số bản.
  - Sicbo 12, Blackjack 10 (§21, §27): chỉ khi chủ chọn cách 2 hoặc 3 (A18, A23).

Thứ tự đề xuất:
1. Tài Xỉu (100), Mini Poker, Kim Cương, Trên Dưới — socket mini.
   - Hợp đồng dây đời B, cả bốn game: [`go88/HOP-DONG-TAI-XIU.md`](go88/HOP-DONG-TAI-XIU.md),
     [`go88/HOP-DONG-MINI-SLOT.md`](go88/HOP-DONG-MINI-SLOT.md) (199, 202), [`go88/HOP-DONG-TREN-DUOI.md`](go88/HOP-DONG-TREN-DUOI.md) (206).
   - Hitclub dùng chung ba hợp đồng này: dây giống Go88 sau khi bỏ số thư mục `T###`.
   - Plan đợt 1: [`go88/THIET-KE-SOCKET-MINI.md`](go88/THIET-KE-SOCKET-MINI.md); chủ duyệt trước khi viết mã.
   - BẮT BUỘC, chuyển từ 2.1 (lead cổng 13/12): FAQ từ xa (`taixiuBalance`, `taiXiuMD5`, `taiXiuSHA256`, `taiXiuMD5GuideCheck`,
     `updown`) phải có nội dung và ảnh tại chỗ ([`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §18–§27). Lý do chuyển: chỉ nút trợ giúp của
     Tài Xỉu 100 và MD5 mở FAQ từ xa (`SO-LUAT-NHOM-A.md` mục "FAQ từ xa"), mà các game đó thuộc đợt này. Ở 2.1 profile giữ
     `popupFAQRemoteConfig: {}`.
2. Khung chung game bài đời B (làm một lần), rồi từng game: Tiến Lên (1 · 11), Sâm (2), Mậu Binh (4), Liêng (5), Phỏm (8),
   Poker (6), Xì Tố (7).
3. Nhà cái: Bầu Cua (14), Xóc Đĩa (9), Sicbo (12).
4. Nhà cung cấp đã có, theo kết luận của 0.4 ([`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md) §1): C5, Live TX/XĐ, Bắn Cá, Volta.
5. Phần còn lại của nhóm A: Aviator, Lô Đề, Keno, Thần Tài, Blackjack, Xì Dách, Bầu Cua Bonus, Tài Xỉu MD5.
6. Nhóm C: toàn bộ, sau A và B (câu 3, mục 7).
7. Nhóm D: cuối cùng, xét từng game (câu 3, mục 7).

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
| Thêm hai stack trên cùng một máy | máy quá tải, ảnh hưởng Sunwin | chủ chọn chung VPS; chặn ở 1.2 theo số đo mục 3.5; mọi container mới có `mem_limit` |
| Trình duyệt người chơi tải cấu hình từ kho GitHub của bên thứ ba (mục 4, việc 2) | client nói chuyện với máy chủ do bên thứ ba chọn | CSP chặn đường đó cho tới khi gỡ xong |
| e2e cần bản build sạch, mà mọi bản build hiện có đều nhiễm `RB_INIT` | Pha 2 xong mã nhưng chưa chạy thật được | mã và test tích hợp đi trước; e2e chờ bản build sạch; kiểm ở `localhost` |
| Nhầm "cổng Hitclub" (bản triển khai của ta) với "nguồn live HITCLUB" (nơi ta đọc Dealer) | sửa nhầm chỗ | chữ dùng theo `CLAUDE.md` §9 và `README.md` §1 |

## 7. Cần chủ dự án quyết

1. ~~**Chỗ chạy.**~~ **Đã quyết 2026-12-12: chung VPS hiện tại.** Điều kiện lên máy: mục 3.5.
2. ~~**Tên miền.**~~ **Đã quyết 2026-12-12:** game `hitclub.varder4.online`, `go88.varder4.online`; admin `adminhitclub.varder4.online`,
   `admingo88.varder4.online`. Cả bốn đã trỏ về VPS (51.79.193.45, cùng IP với `varder4.online`; kiểm ngày 12/12).
3. ~~**Phạm vi game của Pha 3.**~~ **Đã quyết 2026-12-12: làm hết, không bỏ game nào, lần lượt từng nhóm** — A, rồi B, rồi C, rồi D
   (Ba Cây nằm trong C). Nhóm D (logic ở bên thứ ba: C6, sportsbook, đá gà, Evo/Vivo, Idol) xét từng game khi tới lượt: chỉ dựng được
   khi client có giao diện của game và ta có luật hoặc nguồn dữ liệu cho nó; game nào thiếu thì báo chủ kèm bằng chứng, không tự bỏ.
4. ~~**Live.**~~ **Đã quyết 2026-12-12: "Có live đầy đủ"** — cả hai ý: cổng mới nhận 8 bàn C5 qua relay từ nguồn hiện có; luồng của
   nguồn live HITCLUB vào nền tảng cho Live TX/XĐ của client đời B.
5. ~~**Repo client.**~~ **Đã quyết 2026-12-12: chủ để làn chọn.** Mỗi cổng một repo git riêng, như `Client/` của Sunwin: clone từ bản
   bàn giao của phiên dịch ngược vào `H:\clients\hitclub` và `H:\clients\go88`. Tài liệu của mỗi cổng (bước 0.3) ghi đường dẫn và
   HEAD.
6. ~~**Giao diện.**~~ **Đã quyết 2026-12-12: giữ nguyên giao diện và thương hiệu gốc**, chỉ sửa kỹ thuật. Chủ: "thay đổi thương hiệu
   để đến cuối cùng, việc hiện tại là xây dựng" — làm cho đủ và chạy được trước; mỗi thay đổi người chơi thấy vẫn đề xuất riêng
   (`CLAUDE.md` §7).
7. ~~**Nhịp làm.**~~ **Đã quyết 2026-12-12: Hitclub và Go88 đi song song trong từng bước; backend trước** (mục 5, đầu Pha 0).
8. **Cấu hình khởi động.** Đọc mã ngày 12/12 cho thấy đăng nhập và sảnh dùng **profile** mã hoá ở `/<configName>` (Go88 `/8go88`,
   Hitclub `/ahit`), không dùng `config-enc-v2.json`; tệp đó chỉ game nhúng đọc (`go88/HOP-DONG-DANG-NHAP.md` mục 1). Hai cách cho profile:
   - (a) Giữ định dạng mã hoá: server của ta mã hoá profile bằng đúng thuật toán đọc trong mã client (hợp đồng mục 1.2). Client gần như
     không đổi, nhưng cần passphrase mà client đang dùng (vị trí trong mã: hợp đồng mục 1.2); đổi passphrase là vá client. Vẫn phải bỏ
     URL GitHub của bên thứ ba (mục 4, việc 2).
   - (b) Sửa client đọc một profile thường (JSON) do ta phát. Dễ đọc và dễ đổi, nhưng phải vá client ở chỗ nạp profile.

   **Đã quyết 2026-12-12: chủ để làn chọn, "không cấm sửa client". Làn chọn (b)**, vá cùng lượt dọn client (mục 4). Lượt đó đằng nào
   cũng phải sửa trình nạp profile để bỏ lần tải GitHub (hợp đồng mục 1.1). Lý do: bỏ bí mật của chủ cũ khỏi đường chạy
   (`CLAUDE.md` §7); server không phải dựng lại AES, EvpKDF-MD5 và LZString; profile chỉ chứa URL, không chứa bí mật.
9. ~~**Dọn client.**~~ **Đã quyết 2026-12-12:** "Đợi họ xong mình lấy client về làm". Phiên HITCLUB + GO88 chỉ lo dịch ngược cho xong.
   Nhận bàn giao xong, làn này làm lead, chia việc dọn và build cho vài phiên mới. Dọn xong mới chạy dưới tên miền thật.

Quyền (chủ, 2026-12-12): "Nói chung cho bạn thao tác full quyền"; "cứ code xây đi, không cần CI quá kỹ, code lên cho tôi nhìn thấy
trước, tôi sẽ là người test trên web ... chủ yếu code chuẩn và deploy chạy thôi". Mọi câu của mục này đã có quyết định.

## 8. Nguồn

- Client:
  - `H:\out\hitclub_PROJECT` — git, nhánh `cocos-2.4`;
  - `H:\out\go88_moi_PROJECT` — git, nhánh `cocos-2.4`.
- Bàn giao đi kèm client Hitclub: `H:\out\hitclub_PROJECT\_TAI_LIEU\ban_giao\` (`00_DOC_TRUOC.md` … `05_DIEU_CON_MO.md`). Dùng nhãn
  ĐÃ KIỂM / SUY LUẬN / CHƯA KIỂM; tài liệu này chép lại thành [BG].
- Trả lời của đội client ngày 2026-12-12 (phiên "HITCLUB + GO88"): HEAD hai kho — Hitclub `5cde3ad30`, Go88 `8b2a3558f`, cùng nhánh
  `cocos-2.4` — và các điểm ghi ở mục 4.
- Hợp đồng Go88 của hệ cũ: `_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`, `GO88-LIENG-HOP-DONG.md`, `GO88-LIENG-GOI-GUI.md`,
  `GO88-MAUBINH-HOP-DONG.md`, `GO88-BACAY-HOP-DONG.md`, `PROTOCOL.md`.
- Luật: `CLAUDE.md` §6, §7, §8, §9. Khái niệm cổng: [`README.md`](README.md). Relay: `../THIET-KE-NGUON-LIVE-CHUNG.md`.
