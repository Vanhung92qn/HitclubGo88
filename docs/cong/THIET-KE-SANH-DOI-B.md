# Sảnh đời B giống trang thật — chủ đề mùa, ô game, banner

Ngày: 2026-12-17 · Trạng thái: HIỆN HÀNH — sảnh mà hồ sơ đời B phát cho client Go88 / Hitclub, chép từ trang thật: chủ đề mùa
(`themeConfig`), ô và tab (`configLobby`), `gameremove`, `gameStatusConfig`, banner (`bannerInfo`) và ảnh tự phục vụ; luật chọn ô và
bằng chứng kiểm ảnh. Trước tệp này sảnh là bản đóng gói của client cộng ô C5 (`THIET-KE-C5-DOI-B.md` §2.11).

Mục lục: 1. Chủ đề mùa và link hỗ trợ · 2. Sảnh · 3. Banner và ảnh từ xa · 4. Test và đột biến · 5. Còn để lại · 6. Ô Livestream

Viết tắt: G = client Go88 `6c6370ff7`, H = client Hitclub `7c84fc633` (hai bản đang phát hành, NHAT-KY 17/12); dòng dẫn là của
`assets/scripts/` ở commit đó. LVC = `T589/LobbyViewController.ts`, GCM = `T606/GameConfigManager.ts`. Bản build kiểm ảnh: bản build của
hai commit đó (`C:\Hitclubgo88\Client\_build\go88-1512`, `C:\Hitclubgo88\Client\_build\hitclub-1512`).

Nguồn bản thật: profile mà trang thật Go88 và Hitclub gửi ngày 16/12 (Go88 17:52Z, Hitclub 17:54Z), lead đọc bằng trình duyệt, chưa đăng
nhập (NHAT-KY 17/12, mục "Sảnh khác bản thật"). Không tạo tài khoản, không đăng nhập ở trang thật.

## 1. Chủ đề mùa (`themeConfig`) và link hỗ trợ

- Hai trang thật gửi `themeConfig: {themeType: 3}`. Client trộn khoá đó lên mặc định của nó (`T607/RMCThemeConfig.ts:13-19`); 3 là `NOEL`
  (:7). Sảnh, thanh đầu và nhạc đổi theo mùa: `T606/MusicPlayer.ts:175-180` (cả hai) phát `Sounds/lobby/BGM_Noel_Hitclub`. Tệp nhạc đó có
  trong bundle `resources` của cả hai bản build.
- **Admin đặt** (V830, 27/12; chủ yêu cầu 26/12), trang "Mùa & link sảnh": bảng một dòng `game.lobby_look`, mặc định 3 (Noel). Tám số của client:
  0 mặc định · 1 EURO · 2 Năm mới · 3 Noel · 4 World Cup · 5 lễ 30/4 · 6 Trung thu · 7 Halloween (`T607/RMCThemeConfig.ts:3-12`, hai client như nhau).
  Nhạc riêng có ở 2–7. Trang trí có ở 2–7; EURO chỉ đổi viền avatar ở H, không đổi gì ở G. Không đọc ngày, không tự đổi theo lịch.
- **Link hỗ trợ**, cùng bảng, cùng trang: `live_chat_url`, `hotlines` (1–5 số ngăn bằng dấu phẩy), `support_telegram_url`, `facebook_url`. Link chưa đặt thì
  profile không gửi khoá. Nút ở sảnh: menu ⚙ có live chat, hotline, và "Cộng đồng" mở khung Telegram, Facebook; chưa đặt thì hotline mờ, hai nút kia
  ẩn, live chat mở lại trang game (LVC:1444-1502). `messenger_url` và `viber` không gửi: hai nút đó tắt sẵn trong prefab.
- 🔴 Link không được chứa `[SESSION]`: `onClickLiveChat` thay chỗ đó bằng mã phiên của người chơi (LVC:1499-1500 ở H), tức trao phiên đăng nhập cho bên giữ
  link. Trang admin và `CHECK` của bảng đều từ chối.
- Server: `LobbyLookStore` đọc bảng, `SimmsJsonProfiles` dựng lại profile khi cấu hình đổi (đọc lại sau 5 giây; đọc hỏng thì giữ bản đọc cuối). Client đọc
  profile một lần lúc tải trang, nên người chơi thấy ở lần tải sau.
- Kiểm trên client thật và chụp ảnh tám mùa cho trang admin: `e2e/genb-lobby-look.mjs` (pha `lobby-look` của `genb-local.mjs`).
- `isShowSkinNoel` không gửi: H không đọc khoá đó, G chỉ khai báo.

## 2. Sảnh (`configLobby`)

### 2.1 Tệp

Ở `backend/src/Platform.Api/Dialects/SimmsJson/Lobby/`, tài nguyên nhúng, sha256 ghim trong `SimmsJsonLobby.cs` và bài test. Tệp
nhúng sai sha256 thì API không khởi động.

| Tệp | Là gì | sha256 |
|---|---|---|
| `go88.capturedLobby.json` | `configLobby` của trang thật Go88: 76 ô, sáu tab, `configJackpotsNode` | `14361144d6303089…` |
| `hitclub.capturedLobby.json` | `configLobby` của trang thật Hitclub: 76 ô, sáu tab, `configJackpotsNode`, `mucCuocJackpots` | `84c78dbfaf5d03a5…` |
| `go88.configLobby.json` | sảnh đóng gói của G (ô của ta), giữ từ C7b | `0cdae5a46a8c4344…` |
| `hitclub.configLobby.json` | sảnh đóng gói của H (ô của ta), giữ từ C7b | `a991d3dbf07d5dee…` |

- Hai tệp bắt: giá trị nguyên văn trừ ba ô sửa có chủ đích (bảng dưới), thứ tự khoá như bắt; ghi lại bằng JSON thụt một dấu cách, LF,
  không BOM.
- Hai tệp `configSortLobby.json` của C7b bị bỏ. Thứ tự tab nay lấy từ bản thật.

**Ô sửa có chủ đích — lệch bản thật** (lead chốt 17/12). Client của trang thật là bản 3.27, của ta là 3.26: hai ô của bản thật cần ảnh
hay scene mà bản 3.26 có khác. Sửa ngay trong tệp bắt, cả hai client; bài `The_two_tiles_edited_to_fit_our_art_are_sent_as_pinned` ghim
từng trường bằng tay.

| Ô | Bản thật | Ta gửi | Vì sao |
|---|---|---|---|
| `kts_9710` (Nhịp Điệu Sân Cỏ) | `NodeSpriteMini`, `SingleMini`, `jackPot` G (-58,-43) / H (-60,-51), `jackPotDefault` `["3,000,000,000"]` | `NodeSpriteLarge`, `Mini`, `jackPot` và `jackPotDefault` của `vgmn_224` ngay cạnh: G (-93,-218) / H (-105,-205), `["500,000","5,000,000","50,000,000"]` | frame `icon_ndsc` của 3.26 là thẻ lớn in sẵn khung hũ ba dòng (G 291×439, H 276×433); của 3.27 là thẻ nhỏ (G 213×217, H 212×210). Thẻ lớn trong ô nhỏ tràn sang ô bên — chỗ lệch chủ thấy. Công cụ kiểm ảnh báo MISFIT (§2.4) |
| `ktf_1999` (Bắn Cá) | scene `ktf1999Loading-VI` | scene `ktf1999Loading` | scene của 3.27 không có trong bản build của ta; `ktf1999Loading` là scene mà Bắn Cá 2400 mở hôm nay. Spine `1999_BanCa_Banner` và animation `animation_banca_xmas` có trong cả hai bản build (G 3 animation, H 4) ⇒ ô hiện ảnh thật |

Ô thứ ba, `lctp_xocdia_77786` (Xóc Đĩa BigWin, 321), từ gói client X gửi **nguyên văn**: vá X1 thêm ba frame 3.27 của nó
(`icon_xocdia_bigwin_big`, `icon_xocdia_bigwin_small`, `icon_tp_xocdiaBigwin_small`) vào atlas sảnh của cả hai client (VA-CLIENT.md hai cổng).
Bài `Xoc_dia_bigwin_321_is_sent_as_captured_its_frame_in_our_atlas` ghim ô đó. Commit này đi cùng bản build mang X1, không trước: bản đang
chạy thiếu frame. Trước đó (17/12) ô mang thêm `"urlIconRemote": "/banner/c5_xocdia_bigwin.png"`, ảnh cắt từ atlas sảnh 3.27 (§3.3).

**Ô `vgcg_9` (Xóc Đĩa, 2009 của ta) là ô thật, nguyên văn** từ 26/12 (chủ: ô phải có hũ Phụng): `jackPotType: "SingleLarge"` ⇒ một nhãn hũ
(`setupJackpotForIcon`, LVC G :519-554, H :548-584), và 4 dòng `gameId: "vgcg_9"`, `gameIdJackpot` 9 (một dòng mỗi mức) trong
`configJackpotsNode.mucCuocJackpots`. Số lấy từ `J` của dòng `gid 9` trong khung `10000` (§2.3). Từ 17/12 tới 26/12 ta bỏ nhãn và 4 dòng đó, vì
2009 khi ấy chưa có hũ. Bài `Xoc_dia_s_tile_has_the_jackpot_label_and_the_jackpot_table_a_line_of_it_at_each_level` ghim cả ô bằng tay.

**Ô sửa cho hợp game của ta**, cả hai client, sửa trong tệp bắt:

| Ô | Bản thật | Ta gửi | Vì sao |
|---|---|---|---|
| `vgcg_15` (Cào Rùa, 604; 26/12, R12) | `comingSoon: true`, `name: "Cao Rua"`, không ở tab nào | `comingSoon: false`, `name: "Cào Rùa"`, ngay sau `vgcg_18` (Catte) ở cả sáu tab | 604 chạy ở hai cổng nhưng không có đường vào từ sảnh ([`go88/HOP-DONG-CAO-RUA.md`](go88/HOP-DONG-CAO-RUA.md) §1). Go88 vẽ frame `37`; atlas Hitclub không có ⇒ ô mặc định có tên. Bài `Cao_rua_s_tile_opens_its_game_after_catte_s_in_every_tab` |
| `vgs_218` (Tây Du Ký, 606; 27/12) — **chỉ Hitclub**, bản bắt Go88 đã là `"Mini"` | `type: "Ktek"` | `type: "Mini"` | `"Ktek"` chỉ kiểm mạng rồi vào cảnh; `"Mini"` còn đợi `WSMiniGamesHandle.isSocketOpen` (`T589/LobbyGameLaunchHandler.ts:107-160`). Tây Du Ký chạy trên socket mini (`slotMachinePlugin`) như `vgs_204`, nên vào bằng `"Ktek"` thì 1300 đầu có thể rơi và màn chọn phòng đứng không có hũ ([`go88/HOP-DONG-SLOT-LON.md`](go88/HOP-DONG-SLOT-LON.md) §4). `cayHu` giữ `false` (lead chốt). Bài `Tay_du_ky_s_tile_opens_on_the_mini_socket_in_both_clients` |

### 2.2 Luật dựng (`SimmsJsonLobby.Build`)

Client dựng sảnh từ `lobbyInfo` của server và xếp theo `sortLobby` của server, thay hẳn bản đóng gói (LVC G :327-331 và :546-550,
H :378-382 và :577-581). Sảnh chọn theo configName mà client hỏi (`/8go88`, `/8go88demo` ⇒ Go88; `/ahit`, `/ahitdemo` ⇒ Hitclub), không theo
cổng. configName khác ⇒ `configLobby: {}`, không `bannerInfo`.

1. Mỗi ô của bản bắt lấy nguyên văn, trừ các ô trong `ArtMissing` của client đó. `ArtMissing` là các ô cần frame, spine, animation hay scene mà
   bản build của ta không có, đo bằng `tools/lobby_art_check.py` (§2.4). Lúc khởi động, id nào trong `ArtMissing` không có trong bản bắt ⇒ ném lỗi.
2. Ô trong `ArtMissing`, theo thứ tự:
   1. ô cùng id của sảnh đóng gói, nếu có;
   2. ô bàn C5 của ta (`Tables`), nếu client này vẽ được: có frame trong atlas sảnh, hoặc client vẽ ô mặc định có tên;
   3. không có ⇒ bỏ ô: khỏi `lobbyInfo`, khỏi sáu tab, và bỏ các dòng của game đó trong bảng hũ (`configJackpotsNode.mucCuocJackpots`).
      Trong sảnh, chạm một dòng hũ có `sceneName` là mở ô `gameId` của dòng đó (`T588/JackpotItem.ts:78-104`); ô không có thì client vá báo
      "game không có" (`T589/LobbyGameLaunchHandler.ts:82-88`).
3. `urlIconRemote` của ô ⇒ ảnh của ta trên cùng origin (§3.3).
4. Bàn C5 mà bản thật không có ô: ô của ta, sau một `"line"` ở CUỐI tab `live`, và chỉ tab đó. Đầu mọi tab giữ như bản thật.
5. Game ta không chạy vẫn giữ ô (luật C7b: không ẩn/hiện ô theo công tắc). Trang thật ẩn một số ô bằng `gameremove`; hồ sơ gửi y như họ (§2.5).
6. H vẽ ô mặc định có tên như G từ bản phát hành gói X (`HitclubReleaseDrawsDefaultTile = true`; vá C7b-(c) trong bản build `7800956ec`):
   lật cùng commit đi với lần phát hành đó. Trước đó (`false`), bản H đang chạy để ô thiếu frame trống mà vẫn nhấn được, nên bàn C5 thiếu frame
   bị bỏ (luật 2, bước 3); ô có `urlIconRemote` thì vẽ được dù thiếu frame (321 trước gói client X).
7. (27/12) **Mỗi dòng bảng hũ mượn `sceneName` của ô game ấy.** Trong sảnh, dòng hũ mở game theo ô, nhưng khi bảng hũ mở **trong một game**
   thì dòng mở thẳng `sceneName` của chính nó (`T588/JackpotItem.ts:108` → `T070/BaseScene.ts:486`), và tên không có trong `SCENE_BUNDLE`
   cũng không có trong build thì `BundleLoader.loadScene:91-94` gọi `cc.director.loadScene` hụt ⇒ màn chờ đứng, tên kẹt trong
   `listSceneLoading` nên lần bấm sau chỉ báo "Đang tải game xin vui lòng chờ". Bản thật của **cả hai** trang gửi sai ba game: `ktf_1999`
   `DTGameScene_sd` (4 dòng, game đang mở), `kts_9987` `g9994` (2), `kts_9999` `g9999` (3) — không tên nào có `.fire` ở client nào. Bản
   chụp giữ nguyên văn; sửa khi dựng. Dòng không có `sceneName` thì client mở theo `gameIdJackpot` (`JackpotItem.ts:110-150`), để nguyên.
   Dòng có `sceneName` mà ô của nó không có scene ⇒ ném lỗi lúc khởi động.

### 2.3 Kết quả

Từ gói client X (commit server chờ phát hành cùng bản build mang vá X1: 12 frame 3.27 thêm vào atlas sảnh) không ô nào bị bỏ: 321 và tám ô
chỉ thiếu frame (`tools/lobby_art_check.py` trên `*-1512`: `vgmn_88` `hachong`, `vgmn_99` `batmon`, `vgmn_89` `TQ`, `vgmn_98` `coquay`,
`vgmn_203` `longtu`, `kts_9697` `thoquaduong`, `gp-slot-aztec` `aztec`, `gps_football` `bongdanova`; không ô nào thiếu thêm scene) gửi
nguyên văn. Trước gói X: Go88 phát 74 ô (bỏ 8), Hitclub 74 (bỏ 6), số trong hai bảng dưới là của gói X.

Go88: bắt 76 ô, phát 82 ô = 76 ô của bản bắt + 6 ô C5 thêm. Trong 76 ô: 2 ô thay bằng ô đóng gói, 3 ô sửa có chủ đích (§2.1),
`urlIconRemote` của 328 trỏ ảnh của ta.

| Ô | Phát | Vì sao |
|---|---|---|
| `kts_9967`, `chan` | ô đóng gói | ô thật thiếu frame `55` / scene `ChanScene`. Cả hai bị ẩn (`gameremove`, hoặc không ở tab nào) |
| `kts_9710`, `ktf_1999` | ô thật, sửa có chủ đích | §2.1. Bắn Cá nay hiện spine thật (trước là ô mặc định "Ban Ca": ô đóng gói dùng frame `33`, atlas không có) |
| `lctp_xocdia_77786` (321) | ô thật nguyên văn (gói X) | frame `icon_xocdia_bigwin_big` từ vá X1 (trước: `urlIconRemote` ảnh cắt từ trang 3.27) |
| `vgcg_9` | ô thật | từ 26/12 có nhãn hũ và 4 dòng bảng hũ: Hũ Phụng (§2.1) |
| `lctp_baccarat_77779` (328) | ô thật | `urlIconRemote` đổi sang ảnh của ta |
| `vgmn_88`, `vgmn_99`, `vgmn_89`, `vgmn_98`, `vgmn_203`, `kts_9697`, `gp-slot-aztec`, `gps_football` | ô thật nguyên văn (gói X) | frame `hachong`, `batmon`, `TQ`, `coquay`, `longtu`, `thoquaduong`, `aztec`, `bongdanova` từ vá X1 (trước: bỏ, sảnh đóng gói G không có ô của các game đó) |
| 327, 323, 320, 324, 322, 435 | thêm cuối `live` | `lctp_sicbo_77782`, `lctp_baucua_77784`, `lctp_dragontiger_314` (frame `icon_tp_rongho_big`), `lctp_baccarat_77778`, `lctp_sicbo_77783`, `lctp_roulette_77886`; năm ô không frame là ô mặc định có tên |

Hitclub: bắt 76 ô, phát 82 ô = 76 ô của bản bắt + 6 ô C5 thêm (80 + 4 trước khi lật công tắc). Trong 76 ô: 2 ô thay bằng ô đóng gói, 3 ô sửa có chủ đích,
`urlIconRemote` của 328 trỏ ảnh của ta.

| Ô | Phát | Vì sao |
|---|---|---|
| `vgmn_88`, `vgmn_99` | ô thật nguyên văn (gói X) | frame `hachong` / `batmon` từ vá X1 (trước: ô đóng gói) |
| `kts_9967`, `chan` | ô đóng gói (trùng ô thật hoặc bị ẩn) | ô thật thiếu frame `55` / scene `ChanScene`; cả hai không hiện ở tab nào |
| `vgcg_15` | ô thật, sửa có chủ đích | §2.1: mở 604; thiếu frame `37` ⇒ ô mặc định có tên |
| `kts_9710`, `ktf_1999` | ô thật, sửa có chủ đích | §2.1 |
| `lctp_xocdia_77786` (321) | ô thật nguyên văn (gói X) | frame từ vá X1 (trước: vẽ bằng ảnh từ xa) |
| `vgcg_9` | ô thật | từ 26/12 có nhãn hũ và 4 dòng bảng hũ: Hũ Phụng (§2.1) |
| `lctp_baccarat_77779` (328) | ô thật | `urlIconRemote` đổi sang ảnh của ta |
| `kts_9697`, `vgmn_98`, `vgmn_89`, `vgmn_203`, `gp-slot-aztec`, `gps_football` | ô thật nguyên văn (gói X) | frame từ vá X1 (trước: bỏ — không có ô đóng gói, H không có ô mặc định) |
| 327, 323, 320, 324, 322, 435 | thêm cuối `live` | `lctp_sicbo_77782`, `lctp_baucua_77784`: ô mặc định có tên (`icon` rỗng; vào khi `HitclubReleaseDrawsDefaultTile` thành true). `lctp_dragontiger_314`, `lctp_baccarat_77778`, `lctp_sicbo_77783`, `lctp_roulette_77886`: có frame |

- Đầu `allGame` (cả hai): `vgmn_100, vgmn_101, vgcg_9, qs_txgo-101, qs_xocdia-102`, năm bàn Live của nhà (ẩn bởi `gameremove`),
  `lctp_baccarat_77779`, `lctp_xocdia_77786`, rồi `line`. Đúng như bản thật ở cả hai client.
- Ô nhỏ lẻ (một hàng nhỏ số ô lẻ để trống một chỗ): `vgkn_1003` ở `slots` và `khac`, cả hai client — giống bản thật. Từ 26/12 (R12)
  thêm một chỗ ở cả sáu tab, cả hai client: dãy ô nhỏ có Catte vốn chẵn, thêm Cào Rùa thành lẻ nên cuối dãy trống một chỗ.
- Bảng hũ: bỏ các dòng của game bị bỏ — từ gói X không dòng nào. Trước gói X: Go88 bỏ 11 dòng (`kts_9697` ×3, `vgmn_89` ×4, `vgmn_98` ×4),
  Hitclub bỏ 8 (`vgmn_89` ×4, `vgmn_98` ×4). `mucCuocJackpots` của Hitclub giữ nguyên văn.
- Số hũ tràn khỏi ô (ảnh chủ gửi): ô cũ của ta dùng `jackPotType: "Mini"` có ba nhãn; ô thật dùng `"SingleMini"`, nay lấy theo ô thật —
  trừ `kts_9710` (§2.1).
- Chấm cầu ở ô soi cầu đầu sảnh (cả hai client): server gửi trong khung `10000` của socket mini, mỗi ô một dòng `{gid, b:0, aid:1, J, lRs}`.
  `vgmn_100` (Tài Xỉu 100) và `vgmn_101` (MD5 2100) có từ trước. `vgcg_9` (từ 17/12): dòng `gid 9`, `lRs` = số mặt trắng của các ván đã
  quyết toán ở **phòng Phụng** của Xóc Đĩa 2009 (room 9), cũ trước mới sau, `J` = Hũ Phụng như phòng đã kể; chỉ khi công tắc 2009 mở. Client lấy
  chẵn/lẻ của số đó (`T589/LobbySoiCauManager.ts` `convertXocDiaData`). 2009 có mười phòng độc lập, ô chỉ có một cầu ⇒ cầu của đúng phòng có hũ
  (chủ 26/12; trước đó bàn 100, rồi Long từ 18/12); đổi phòng là đổi hằng `SimmsJsonLobbyJackpotRows.XocDiaRoadTable`. `qs_*` vẫn trống chấm cầu.

### 2.4 Kiểm ảnh — `tools/lobby_art_check.py`

```
python -B tools/lobby_art_check.py --client <repo client> --commit <rev> --build <…/web-mobile> --lobby <tệp JSON> [--label <tên>]
```

- Đọc repo client ở đúng commit: prefab sảnh tham chiếu những asset nào. Tìm từng asset trong bản build theo uuid, rồi tìm từng tên bên trong
  dữ liệu đã build của asset đó.
- Kiểm từng ô: prefab, frame hoặc spine và animation, scene (có trong bundle hoặc `SCENE_BUNDLE`), nhãn, khung hũ.
- Ô thiếu ảnh mà client vẽ ô mặc định (bản build có `addIconDefault` và frame `iconDefault`): DEFAULT, không tính lỗi. Ô sprite thiếu frame
  nhưng có `urlIconRemote` cùng origin: REMOTE, không tính lỗi (ảnh từ xa vào sprite của ô, `restoreTileIcon` cho nó cỡ của ô). Ô không ở tab
  nào sau `gameremove`: HIDDEN.
- Cỡ ảnh so với ô (từ 17/12): frame của ô sprite (cỡ `sourceSize` trong plist của atlas) so với cỡ node mang `cc.Sprite` trong prefab của
  `nodeType` ở đúng commit (G: Large 291×439, Mini 213×221; H: Large 276×444, Mini 213×223). Lệch quá 15% chiều rộng hoặc chiều cao ⇒
  MISFIT, tính lỗi. Ô có ảnh từ xa không bị xét (ảnh lấy cỡ của ô).
  - Vì sao 15%: frame các sảnh đang vẽ lệch ô nhiều nhất 7,9% (G `icon_tp_rongho_big` rộng 314 trong ô 291); frame của loại ô kia lệch ít
    nhất 22,8% chiều rộng (thẻ nhỏ 213 trong ô lớn 276 của H) và khoảng 50% chiều cao. 15% gấp đôi số đầu, còn xa số sau.
  - Thử ngưỡng: 5% ⇒ G báo `icon_tp_rongho_big`, H báo 17 thẻ nhỏ 212×210 (ô 213×223); 30% ⇒ hồ sơ hai client vẫn sạch và `kts_9710` của bản
    thật vẫn MISFIT.
- Kiểm dòng hũ: `gameIcon`, và ô `gameId` của dòng có `sceneName`. Dòng của game trong `gameremove`: SKIPPED.
- Kiểm banner: frame `banner_<namebanner>`, `action.web.gameid` là một `case` của `BannerActionHandler.ts` hoặc một ô; ảnh từ xa phải cùng origin.
- Mã thoát: 0 = không mục nào MISSING hay MISFIT; 1 = có; 2 = sai cách gọi, sảnh rỗng, hoặc bản build không chứa asset của chính sảnh.

Kết quả (dòng tổng của mỗi lần chạy; hồ sơ do chính API dựng, `SimmsJsonProfile.Build`):

| Sảnh kiểm | Bản build | Kết quả |
|---|---|---|
| hồ sơ `/8go88` (17/12, sau bốn ô sửa) | G | exit 0 — `0 items MISSING, 0 MISFIT; 145 OK, 5 DEFAULT, 1 REMOTE, 12 HIDDEN, 9 SKIPPED, 9 NOTE` |
| hồ sơ `/ahit` (17/12, sau bốn ô sửa) | H | exit 0 — `0 items MISSING, 0 MISFIT; 158 OK, 0 DEFAULT, 1 REMOTE, 12 HIDDEN, 9 SKIPPED, 9 NOTE` |
| bản thật Go88, nguyên văn | G | exit 1 — `1 items MISSING, 1 MISFIT; 160 OK, 8 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 10 NOTE` |
| bản thật Hitclub, nguyên văn | H | exit 1 — `9 items MISSING, 1 MISFIT; 165 OK, 0 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 10 NOTE` |
| hồ sơ `/8go88` của nhánh `client/goi-x` (17/12, sau X1) | `go88-1512` (`6c6370ff7`) | exit 0 — `0 items MISSING, 0 MISFIT; 160 OK, 13 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |
| như trên | `go88-1712` (`cea147504`) | exit 0 — `0 items MISSING, 0 MISFIT; 168 OK, 5 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |
| hồ sơ `/ahit` của nhánh `client/goi-x` (17/12, sau X1) | `hitclub-1512` (`7c84fc633`) | exit 1 — `8 items MISSING, 0 MISFIT; 168 OK, 0 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |
| như trên | `hitclub-1712` (`7800956ec`) | exit 0 — `0 items MISSING, 0 MISFIT; 176 OK, 0 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |
| như trên, thử `HitclubReleaseDrawsDefaultTile` = true (tạm) | `hitclub-1512` | exit 1 — `10 items MISSING, 0 MISFIT; 168 OK, 0 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |
| như trên | `hitclub-1712` | exit 0 — `0 items MISSING, 0 MISFIT; 176 OK, 2 DEFAULT, 0 REMOTE, 13 HIDDEN, 9 SKIPPED, 9 NOTE` |

- 5 DEFAULT của Go88: năm ô C5 thêm không có frame (327, 323, 324, 322, 435). REMOTE (cả hai): 321.
- Khi ô `vgcg_9` còn đủ 4 dòng hũ (trước 17/12, và lại từ 26/12): 149 OK (G), 162 OK (H) — bốn dòng hũ của nó; ô `vgcg_9` OK (spine, scene
  `MainXocDia`).
- Hồ sơ của nhánh `client/goi-x` (`1e4df28ef`, `bc74ff49f`) gửi 321 và tám ô thật như bản thật, đợi bản client mang X1. Trên bản build
  cũ (`*-1512`), các ô đó thiếu frame: Go88 vẽ ô mặc định (13 DEFAULT = 321, bảy ô sprite và năm ô C5), Hitclub báo 8 MISSING (321 và bảy
  ô sprite; `bongdanova` thuộc ô bị ẩn). Trên bản build gói X (`*-1712`), chín ô vẽ bằng frame thật: Go88 còn năm ô C5 DEFAULT, Hitclub sạch. Vì vậy
  hai commit server này chỉ phát hành sau, hoặc cùng lúc với, bản client gói X ([`go88/VA-CLIENT.md`](go88/VA-CLIENT.md),
  [`hitclub/VA-CLIENT.md`](hitclub/VA-CLIENT.md), mục "Kết quả build và kiểm").
- Công tắc `HitclubReleaseDrawsDefaultTile` = true thêm cho Hitclub hai ô C5 không có frame (327, 323). Trên `hitclub-1712` chúng là 2
  DEFAULT, vẽ ô mặc định có tên; trên `hitclub-1512` là MISSING. Công tắc lật trong commit riêng trên nhánh `client/goi-x`, lead gốc gộp cùng
  lần phát hành bản Hitclub gói X.
- Bản thật: MISFIT là `kts_9710` ở cả hai (`icon_ndsc` G 291×439 trong ô Mini 213×221, H 276×433 trong 213×223). MISSING của Go88: scene của
  `ktf_1999`; của Hitclub: scene đó và tám frame (`thoquaduong`, `hachong`, `batmon`, `coquay`, `TQ`, `longtu`, `aztec`,
  `icon_xocdia_bigwin_big`). Tám DEFAULT của Go88: bảy frame thiếu đó (trừ `bongdanova`, ô bị ẩn) và 321.
- 9 NOTE (cả hai): scene `DTGameScene_sd`, `g9999`, `g9994` của dòng hũ không có trong bản build. Chỉ mở từ trong một game; bản đóng gói và bản
  thật cũng vậy. NOTE thứ 10 của bản thật: banner `support247` mở một trang khác.
- Đột biến công cụ (trên sảnh Hitclub; mỗi phép một lần, khôi phục sau): bỏ frame, đổi animation, đổi scene, `urlIconRemote` sang origin khác,
  banner sang origin khác, banner `gameid: "nosuchgame"`, dòng hũ trỏ `gameId` không có ô ⇒ đều MISSING, exit 1. Tắt nhận ô mặc định ⇒ Go88
  7 MISSING. Sảnh rỗng ⇒ BROKEN, exit 2.
- Đột biến 17/12 (trên bản sao hồ sơ API dựng, cả hai client):
  - `kts_9710` trả về ô thật ⇒ MISFIT, exit 1 (G `291x439 in a NodeSpriteMini cell (213x221)`, H `276x433 … (213x223)`);
  - `urlIconRemote` của 321 sang origin khác ⇒ MISSING, exit 1;
  - bỏ `urlIconRemote` của 321 ⇒ H MISSING, exit 1; G thành DEFAULT, exit 0 (G vẽ ô mặc định, đúng hành vi client).

### 2.5 `gameremove`, `gameStatusConfig`, khoá không gửi

- `gameremove` như hai trang thật (giống nhau), trừ `kts_9775`: Sư Tử Hộ Vệ là game 634 của ta, mở từ 28/12:
  `kts_9982,kts_9996,kts_9967,vgmn_113,vgmn_112,vgmn_111,vgmn_888,vgmn_889,lcvv_10011_evo,lcvv_10011_vivo,gps_football`.
  - Client tách theo dấu phẩy (GCM H :930-935) rồi bỏ các id đó khỏi mọi tab (LVC H :596-603), khỏi bảng hũ (`T588/JackpotContent.ts:23`) và
    khỏi banner.
  - Danh sách có năm bàn Live của nhà (`vgmn_111`…, `vgmn_888`, `vgmn_889`) ⇒ đầu `allGame` thành đúng bản thật.
  - Không game nào ta chạy nằm trong danh sách: Live đời B là `vgmn_110` / `vgmn_109`. Luật C7b chỉ cấm ẩn ô theo công tắc.
- `listMaintenance` (từ 28/12): các ô không có game nào của ta phía sau, `sb_cockfight,sbt_1004,sbt_1000,bop_1,gp-slot-aztec`. Trang thật không
  gửi khoá này. Chủ dự án: Đá Gà và Sportsbook tạm bảo trì, chưa làm.
  - Client tách theo dấu phẩy (GCM G :1121-1127, H :1136-1141). Chạm ô thì hiện "Game đang bảo trì" và không mở gì (`checkLaunchGuards`,
    `T589/LobbyGameLaunchHandler.ts:120-123`); kiểm này chạy sau kiểm đăng nhập. Ô vẫn đứng đúng chỗ, hình không đổi.
  - Trước đó mỗi ô đi tìm nhà vận hành cũ: Đá Gà đứng ở màn chờ, Sportsbook báo không kết nối được, Thể thao A mở tab mới có token đăng nhập
    trên địa chỉ, Thể thao O báo lỗi chuyển tiền.
  - Game nào có rồi thì bỏ ô của nó khỏi danh sách trong cùng commit: `GenerationBLobbyTests.Every_tile_of_a_tab_opens_a_game_of_ours_or_is_under_maintenance`
    đỏ nếu quên, cả hai chiều.
- `gameStatusConfig: {lsHot:{}, lsNew:{}, lsCommingSoon:{vgmn_890:1}, lsBaoTri:{}}` như trang thật. Idol Live (`vgmn_890`) "sắp có" ⇒ sảnh
  ẩn nút của nó (LVC H :298-299, G :282-283).
  - Không gửi `urlAPIMaintenance`: client khi đó không hỏi danh sách bảo trì (GCM H :484, G :489).
- `comingsoon: "logdevice"` (từ 17/12), chỉ một mục: công tắc của chính client tắt nhật ký thiết bị.
  - Profile không có `logDeviceURL` (dịch vụ của nhà vận hành cũ) ⇒ khoá giữ `""` (GCM G :57, H :112). Bốn chỗ gọi:
    - G `T592/LoadingScene.ts:642-644` — chỉ kiểm `null`/`undefined` ⇒ GET `"?fg=…"` trên chính origin sau mỗi USER_INFO, nhận `index.html`,
      `JSON.parse` ném lỗi (lỗi console thấy ở đợt 2);
    - H `T606/GamePlayManager.ts:881-884` (`getDeviceInfo`, gọi ở `T619/PopupDangNhap.ts:678` sau khi đăng nhập ở popup) — không kiểm URL ⇒ cũng
      gọi;
    - G `T606/GamePlayManager.ts:988` và H `T592/LoadingScene.ts:648` kiểm `""` trước ⇒ không gọi.
  - Cả bốn bỏ qua khi danh sách có `"logdevice"`; client tách khoá theo dấu phẩy (GCM G :897-902, H :913-918). Danh sách còn được so với id ô
    (LVC G :399, H :428), dòng hũ (`T588/JackpotContent.ts:23`), banner (`T588/BannerController.ts:139`): không id nào tên `logdevice`.
  - Môi trường có chữ `pre` thì client xoá danh sách (GCM G :903-906); hai bản build là `go88` / `hit` ⇒ không ảnh hưởng.
- Không gửi:
  - các mục khác của `comingsoon` trang thật (`caorua,ktrng_3999,onepay,blackjack,vip,onedevice,dangkyfb,popuprewardteleotp`): khoá tính
    năng ngoài sảnh (VIP, nạp, thiết bị);
  - `favoriteGameConfig`, `logDeviceURL`: trỏ dịch vụ của bên thứ ba.

## 3. Banner và ảnh từ xa

### 3.1 Client đọc banner thế nào

- `T588/BannerController.ts`:
  - cần cả `bannerInfo.config` và `bannerInfo.configBanner`, thiếu thì dùng bản đóng gói (:66);
  - trên web chỉ hiện banner có `action.web.enable === true`, và `timeConfig` (nếu có) phải đúng giờ (:78-79);
  - hiện frame `banner_<namebanner>` (:36) tới khi tải xong `urlBannerRemote`. Đường không có scheme được nối sau `homeUrl` (:119-125). Hồ sơ của
    ta không đặt `homeUrl` ⇒ ảnh tải từ chính origin của trang.
- Chạm banner: `T588/BannerActionHandler.ts` chạy `action.web.gameid`. `"none"` là case của chính client, không làm gì (:100); `default` = mở game.

### 3.2 Danh sách

Trang thật (16/12) có 7 banner, hai client cùng danh sách (thứ tự hai banner bóng đá khác nhau). Hồ sơ phát 4, theo thứ tự của trang thật,
`config: {defineMoneyOfUserVip: 1000000}` như họ:

| `namebanner` | Ảnh | Nội dung | Trang thật | Ta |
|---|---|---|---|---|
| `support247` | `banner_install_1111.png` (mỗi client một bản) | "Cài 1.1.1.1 truy cập HIT.CLUB / GO88.COM…" | `url` mở trang 1.1.1.1 | `none` |
| `banner_carlos_0406` | `banner_daisuthuonghieu.png` (mỗi client một bản) | đại sứ thương hiệu (Hitclub: Luís Figo, Go88: Roberto Carlos) | `sbt_1004` (Sportsbook) | `none` |
| `banner_passcode_2705` | `banner_passcode_2705.png` (chung) | "Giấu app game thành máy tính" | web tắt; điện thoại `openPopupSetting`, `settingKey: "passcode"` | như trang thật |
| `banner_eventjp` | `banner_eventjp.jpg` (chung) | "Thể thao siêu hũ… Thử ngay" | `sbt_1004` | `none` |
| ba trận bóng (`parissaintgermainmamelodisundowns`, `liverpooltottenham`, `arsenalmanchesterunited`) | — | trận có ngày | `sbt_1004` + `sbConfig`, `timeConfig` tới 17–21/12 | bỏ |

- Đích của ba banner hiện trên web là trang 1.1.1.1 và Sportsbook hai lần. Không game nào của ta hợp nội dung đó ⇒ dùng `"none"`, cách tắt
  của chính client: banner vẫn hiện, chạm không làm gì.
- Không gửi `timeConfig`. Không còn `sbt_1004`, không còn URL tuyệt đối (bài test khẳng định).

### 3.3 Ảnh phục vụ ở đâu

- API nhúng ảnh (`Dialects/SimmsJson/Banner/`, khai báo tài nguyên trong `Platform.Api.csproj`) và phục vụ ở
  `GET /banner/<ảnh>-<sha8>.<png|jpg>`. `sha8` là 8 chữ số hex đầu của sha256 chính tệp đó: đổi ảnh là đổi tên. Cache-Control như ảnh FAQ:
  `public, max-age=31536000, immutable`.
  - Tên khác dưới `/banner/` ⇒ 404; không liệt kê; chỉ GET.
  - Chỉ có ở dây đời B (`RestDialects`); API Sunwin không có đường này.
- Cửa cổng: `deploy/portal/Caddyfile` thêm `/banner/*` vào `@genbRest` ⇒ chuyển tới api. `DeployConsistencyTests` giữ `BannerPath` trong
  matcher đó.
- CSP không đổi: `img-src 'self' data:` (`deploy/portal/Caddyfile:39`). Trang không tải gì từ origin khác.
- Ảnh tải một lần (16/12) từ đường `/banner/` công khai của hai trang thật, không đăng nhập. Tệp có thương hiệu riêng thì nhúng tên
  `<client>.<ảnh>`, tệp hai trang trùng từng byte thì nhúng một bản:

  | Tệp nhúng | Cỡ | sha8 |
  |---|---|---|
  | `go88.banner_install_1111.png` · `hitclub.banner_install_1111.png` | 256×402 | `bbe8c737` · `4522a4e3` |
  | `go88.banner_daisuthuonghieu.png` · `hitclub.banner_daisuthuonghieu.png` | 512×804 · 256×402 | `592df801` · `08f4befc` |
  | `banner_passcode_2705.png` | 256×402 | `ce2796e9` |
  | `banner_eventjp.jpg` | 256×402 | `f6884df5` |
  | `c5_longbao.png` (ảnh ô `lctp_baccarat_77779`) | 278×446 | `ffe33c34` |

- Hai ảnh thêm 28/12 không lấy từ trang thật: `room_xocdia_bigwin.png` và `room_taixiu_jackpot.png`, ảnh hai phòng của ô Livestream (§6.3).

- Ảnh ô từ xa: `urlIconRemote` của `lctp_baccarat_77779` (bản thật `/banner/c5_longbao.png`) ⇒ `/banner/c5_longbao-ffe33c34.png` ở cả hai client.
  LVC H :507-523 tải ảnh đó đè lên frame của ô.
- Ảnh Xóc Đĩa BigWin (17/12, **bỏ từ gói client X**: vá X1 đưa frame vào atlas, hai ảnh `c5_xocdia_bigwin` không còn nhúng): ô thật dùng
  frame `icon_xocdia_bigwin_big` của atlas sảnh 3.27, không có ảnh từ xa. Lấy từ bản web công khai của trang thật, không đăng nhập, chỉ tệp tĩnh:
  - `settings.js` của bản build (Cocos 2.x, gói kiểu cũ) ⇒ gói import chứa atlas sảnh (G `gameIcon`, H `Hit_IconGame`) ⇒ khung frame
    (`rect`, `offset`, `originalSize`, `rotated`) ⇒ texture `res/raw-assets/…`. Texture cùng uuid với atlas của ta (G `b5fe3530-…`,
    H `40dda3cb-…`), nội dung là bản 3.27.
  - Cắt theo `rect` (G [319,2,314,453], H [2,2,279,446]; cả hai không xoay, offset 0) ra PNG cỡ `originalSize`; xem bằng mắt đúng ảnh.
  - Mỗi client một bản (hai trang vẽ khác nhau) ⇒ G `/banner/c5_xocdia_bigwin-937ed526.png`, H `/banner/c5_xocdia_bigwin-5f069b0e.png`.
- Kiểm trên mã H (bản phát hành không vẽ ô mặc định): `initGameIcons` đặt `spriteFrame = getSpriteFrame(icon)` = null khi thiếu frame
  (LVC H :410), rồi `applyRemoteTileIcons` (:265 → :507-523) tải ảnh vào đúng sprite đó và `restoreTileIcon` (:526) bật node, lấy cỡ và vị trí
  của prefab. G: `addIconDefault` vẽ ô mặc định trước, `restoreTileIcon` xoá các node con không có trong prefab ⇒ chỉ còn ảnh.
- Vì sao API mà không phải tệp tĩnh trong bản build client: tên ảnh sinh cùng chỗ với hồ sơ (một commit đổi cả hai), kiểm được qua HTTP, không
  cần build client.

### 3.4 Popup sự kiện — chỗ duy nhất hiện được "tin tức" (V834)

Phiếu đợt 4 chat 01 việc 5 hỏi "tin tức". Đọc mã client thì **nút Tin tức ở đầu sảnh và trong bàn đã chết ở cả hai cổng**, không hồ sơ nào bật
lại được:

| Chỗ bấm | Hitclub | Go88 | Việc nó làm |
|---|---|---|---|
| Nút trên cùng sảnh | `T639/HeaderUi.ts:258-266` | `T638/HeaderUi.ts:310-318` | cả nhánh `if` lẫn `else` đều `showPopupMessageUtil("Tính năng sắp ra mắt !")` |
| Nút trong bàn | `T639/RoomController.ts:217` | `T638/RoomController.ts:227` | cùng một câu |

Hai chỗ client **thật sự** vẽ được tin của nhà vận hành:

1. **Popup sự kiện** — tab "Sự kiện" của popup Nhiệm vụ (`OnClickNhiemVu(3)`, `T589/LobbyViewController.ts:1632-1647`; banner `"events"` cũng
   mở đúng tab này, `T588/BannerActionHandler.ts:70-72`). Nó đọc `profile.popupEventConfig.lsEvents` (`T607/RMCPopupEventConfig.ts:14-16`,
   `T587/TabEventController.ts:37-56`) ⇒ **ảnh + nút**. Đây là chỗ phiếu chốt cho tin có ảnh.
2. **Hộp thư, tab `system`** — `GET /api/inbox/system` (xem §3.5): tin **chỉ có chữ**.

Hình dạng một mục `lsEvents[i]` (tên ô **bất di bất dịch**, chép từ mã client):

| Ô | Client đọc ở đâu | Ta gửi gì |
|---|---|---|
| `title` | `T587/ItemEventTitleData.ts` `init` → `lblTitle.string` | tên tin, 1–30 ký tự (cột trái của popup) |
| `url` | `T587/ItemEventMainContentController.ts:20-24` → `cc.loader.load(getImageURLConfig() + url)` | tên tệp ảnh `<id>-<băm16>.<png\|jpg>` |
| `images_url` (khoá gốc) | `getImageURLConfig()` = `getConfig("images_url")` | `https://<tên miền>/banner/` — **phải có**, thiếu thì client tải `"null<tên>"` rồi hiện "Chi tiết sẽ được cập nhật sớm." |
| `isEnable` | `TabEventController.initEventButton` :57-74 | luôn `true` (tin tắt hoặc chưa tới giờ thì không gửi) |
| `interactable` | `setupCurrentEvent` :129-139 → `btnContent.interactable` | `false` khi lệnh bấm là "không làm gì" (nút xám, bấm không được) |
| `indexPrefab` | :62-71 (đổi prefab bố cục) | `-1` — bố cục mặc định; prefab tuỳ biến là của chính client |
| `eventType` · `gameid` | `onClickedContentBtn` :75-128 | `""` / `"nap"` / `"game"` và id ô sảnh |

- **Chỉ ba lệnh bấm**: không làm gì (0), mở Nạp (3), mở ô sảnh (2). `switch` của client còn `rut`, `codepay`, `thecao`, `vidientu`,
  `giftcode`, `p2p`, `bannerfull` nhưng chúng đòi thêm cấu hình dây này không gửi (`indexNapTab`, `sbConfig`) ⇒ CHECK của bảng chặn.
- **Ảnh vẽ RAW**: `assets/_frompack/PopupEventsDaily.prefab` node 58 `content_event` 706 × 441 với `cc.Sprite _sizeMode: 2` ⇒ ảnh **không bị kéo
  giãn**; lớn hơn khung thì tràn ra ngoài popup. Nên trang admin **từ chối ảnh quá 706 × 441** (`past_event_frame`), còn nhỏ hơn thì nhận (vẽ
  giữa khung, thừa viền). Khác hẳn banner sảnh (CUSTOM, luôn kéo giãn). Hai cổng prefab giống hệt nhau.
- **Lưu ở đâu**: cùng bảng `game.lobby_banner`, thêm cột `spot` (0 băng banner, 1 popup sự kiện) và `title` (V834) — cùng một thứ "ảnh admin
  tải lên, có thứ tự, bật/tắt, cửa sổ giờ, lệnh bấm", nên dùng lại tuyến ảnh `/banner/<tên>`, `BannerPictureReader`, và `admin_lobby_banners()`.
  Mỗi danh sách đánh số và đếm trần (10) **riêng**; mọi hàm ghi của một danh sách đều có `AND spot = …` nên lệnh của danh sách này không bao giờ
  chạm hàng của danh sách kia.

### 3.5 Tin chữ vào hộp thư, tab `system` (V833)

- Hộp thư của client **không có tab system nhìn thấy được**: `T621/PopupMail.ts:64-109` gọi `api_inbox_user` rồi `api_inbox_system` và nối hai
  câu trả lời thành **một** danh sách (`n = n.concat(e.data)`), sắp theo `id` giảm dần (:110-128). `type` chỉ quyết định bộ đếm nào giảm khi đọc
  (`T621/ItemMail.ts`). Nên tin của admin phục vụ như thư người gửi `SYSTEM`, và **id tin = `news.id + 1e15`** để không bao giờ đụng id thư
  (đọc/xoá định tuyến theo ngưỡng đó; tổng vẫn dưới 2^53 − 1 của JavaScript, CLAUDE.md §3.2 điều 13). Id lớn hơn ⇒ tin luôn nằm **trên** thư
  riêng, như tin ghim.
- Chỉ tin **của admin** (`lobby.news.source = 0`) vào hộp thư; tin tự sinh (nổ hũ, bảng vàng) để nguyên cho danh sách tin của Sunwin, nếu không
  thì hộp thư ngập.
- `lobby.news` là MỘT hàng cho mọi người ⇒ trạng thái đọc/xoá theo từng người ở bảng `lobby.news_state` (khoá chính `(news_id, player_id)`);
  "xoá" là **ẩn riêng người đó**, tin vẫn còn với người khác.
- Chuông: mỗi lần đăng tin, `LobbyMember.OfferNewNews` tăng `NewsPublishes` và gọi `ILobbyListener.NewsPublished()`; dây nào tự đếm hộp thư
  bằng lời gọi riêng (`ISocketDialect.CountsInboxByItself`, đúng dây đời B) thì được huých `cmd 7 t=3` ⇒ client hỏi lại `inbox/count`. Dấu
  `NewNews` của cmd 104 chỉ bật được **một lần** nên không nói gì về tin thứ hai; dây Sunwin không đổi một byte.
- Mốc "đã kể tới đâu" lấy **lúc đăng nhập**, không phải lúc đẩy lần đầu: tin đăng sau khi đăng nhập vẫn được huých, kể cả khi cú huých đó là
  lần đẩy đầu tiên của socket (`SocketSession._newsAtJoin`).

## 4. Test và đột biến

- `GenerationBLobbyTests` (25 bài; giá trị viết TAY từ client và bản bắt):
  - từng ô so với bản bắt; ô thay đúng nguồn; `urlIconRemote` trỏ ảnh của client đó trong thư mục Banner (bản riêng nếu có, không thì bản chung);
  - hai ô sửa có chủ đích (§2.1), từng trường viết tay: `kts_9710` bằng `jackPot`/`jackPotDefault` của `vgmn_224`; `ktf_1999` mở
    `ktf1999Loading`;
  - (gói X) 321 nguyên văn bản thật, không `urlIconRemote`, frame có trong atlas của ta (X1), hai đường ảnh cũ `c5_xocdia_bigwin-*` trả 404;
  - (gói X) tám ô frame X1 (`The_tiles_patch_x1_draws_are_sent_as_captured`): mỗi ô nguyên văn bản bắt, frame đúng tên, có mặt ở đúng các tab
    của bản thật; bảng hũ phát đủ dòng của chúng (G 11, H 16);
  - sáu tab = bản thật trừ ô bỏ; đầu `allGame` đúng danh sách; ô C5 thêm chỉ ở cuối `live`;
  - bảng hũ = bản thật trừ dòng của ô bỏ, và ba game sửa `sceneName` (luật 7: 9 dòng mỗi client); thứ tự khoá; `mucCuocJackpots` nguyên văn;
  - (27/12) `Every_jackpot_line_and_every_tile_of_a_tab_opens_a_scene_the_clients_have`: mọi dòng hũ có `sceneName` mang đúng scene của ô
    mình và là khoá `SCENE_BUNDLE` của cả hai client; mọi ô nằm trong tab cũng vậy. Quét đủ: G 90 dòng / H 95, 70 ô mỗi sảnh. Hai ô có
    scene không tồn tại (`kts_9967` `g9967`, `chan` `ChanScene`) không nằm trong tab nào nên không hại.
  - một ô Volta mỗi sảnh; configName lạ ⇒ `{}` và không `bannerInfo`;
  - ô `vgcg_9` viết tay cả ô mỗi client (`jackPotType: "SingleLarge"`), bảng hũ đủ 4 mức, mức nào cũng có đúng một dòng của nó;
    `mucCuocJackpots` ngoài cùng của Hitclub cũng có `vgcg_9` ở 4 mức.
- Hũ và chấm cầu `vgcg_9` (dòng `gid 9` của `10000`): `XocDiaLobbyResultsTests` (Ledger, PG thật: công tắc đóng ⇒ không dòng; chỉ một phòng của game
  2009, chỉ ván đã quyết toán, đúng thứ tự, đúng giới hạn; ván nổ chưa quyết toán ⇒ vẫn số đã nổ) và bài socket `A_generation_b_lobby_tells_xoc_dia_s_tile_…` (GameHost, JSON đầu–cuối).
- `GenerationBBannerTests` (7 bài):
  - chín ảnh qua HTTP (bảy từ gói X, thêm hai ảnh phòng 28/12): đúng byte, đúng loại, đúng Cache-Control; tên lạ 404;
    HEAD/POST/PUT/DELETE 405;
  - cổng Sunwin không phục vụ ảnh nào;
  - `bannerInfo` mỗi client: đúng khoá, bốn banner đúng thứ tự, `action` đúng từng ký tự, GET ảnh của từng banner ra đúng tệp của client.
- `GenerationBRestTests`: thêm khoá mới vào danh sách khác biệt có chủ đích (từ 17/12 có `comingsoon: "logdevice"`; bài đổi tên
  `…_in_exactly_twenty_one_keys`); đếm ô theo configName (G 74, H 74; từ gói X G 82, H 80).
- `DeployConsistencyTests` (Architecture): `BannerPath` có trong `@genbRest`.
- Golden `api.hitclub.txt`: thêm đúng một dòng `GET /banner/{name}`. Ghi bằng `HOST_COMPOSITION_RECORD`, trùng từng byte; commit riêng.
- Đột biến C# (một lần build, khôi phục bằng ghi tệp mới, build lại `--no-incremental`):

  | Đột biến | Đỏ |
  |---|---|
  | không đổi `urlIconRemote` | bài ô |
  | ô C5 thêm vào mọi tab | bài tab |
  | `banner_eventjp` trỏ `sbt_1004` | bài banner |
  | Caddy thiếu `/banner/*` | bài cửa của `DeployConsistencyTests` |
  | giữ dòng hũ của ô bỏ | bài bảng hũ |
  | (27/12) bỏ phép mượn `sceneName` của luật 7 | `Every_jackpot_line…` 4/4 và `The_jackpot_table…` 4/4; 33 bài khác xanh |
  | (17/12) `kts_9710` trả về ô thật trong tệp bắt, sha256 ghim lại | `The_three_tiles…`, 4/4 trường hợp; 41 bài khác xanh |
  | (17/12) `ktf_1999` trả về scene `ktf1999Loading-VI` | `The_three_tiles…`, 4/4 |
  | (17/12) bỏ `urlIconRemote` của 321 | `The_three_tiles…`, 4/4 |
  | (gói X) mã nguồn về trước gói X (321 còn `urlIconRemote`, hai ảnh còn nhúng), test giữ bản mới | `Xoc_dia_bigwin_321…` 4/4 ở dòng so ô; cùng đỏ: hai bài ảnh (đếm 9 ≠ 7) và các bài ghim sha256 |
  | (gói X) `vgmn_99` trả về `ArtMissing` của Go88 | `The_tiles_patch_x1…` 2/2 trường hợp Go88; cùng đỏ: bài ô, bài tab, bài đếm ô của `GenerationBRestTests` |
  | (17/12) không gửi `comingsoon` | `…_in_exactly_twenty_one_keys`, 8/8 |

## 5. Còn để lại

- Hitclub 327, 323: về sảnh khi bật `HitclubReleaseDrawsDefaultTile`. Commit lật đã có trên nhánh `client/goi-x` (17/12), đi cùng lần phát
  hành bản build `7800956ec` (mang vá C7b-(c)); chưa phát hành.
- Ô bị bỏ (Go88 8, Hitclub 6) cần ảnh thật mà bản build không có; toàn game ta không chạy ⇒ không xếp vá client.
- Ảnh 3.27 thêm so với 3.26 (atlas sảnh, đọc từ bản web công khai 17/12): G `gameIcon` 66 frame (ta 54), H `Hit_IconGame` 74 (ta 62). Thêm
  ở cả hai: `TQ`, `aztec`, `batmon`, `bongdanova`, `capybara`, `coquay`, `hachong`, `icon_tp_xocdiaBigwin_small`, `icon_xocdia_bigwin_big`,
  `icon_xocdia_bigwin_small`, `longtu`, `thoquaduong` — ảnh của các ô đang bỏ, Xóc Đĩa BigWin, và `capybara` (game mới). `icon_ndsc` đổi từ
  thẻ lớn sang thẻ nhỏ. Không frame nào bị bớt.
- Ô sảnh của các bàn C5 còn lại trong atlas 3.27: G có `icon_tp_rongho_big/_small`, `icon_tp_baccaratLongBao_big/_small` (đã có ở 3.26) và ba
  frame Xóc Đĩa BigWin; không có frame ô cho 327, 323, 324, 322, 435 (chỉ biểu tượng nhỏ của bảng hũ: `Small_Icon_baccaratbigwin`,
  `Small_Icon_baucua`, `Small_Icon_taixiu`, `icon_RussianRoulette`). H có các `icon_tp_*` của 324, 328, 322, 435, 320 (đã có ở 3.26) và ba frame
  Xóc Đĩa BigWin; 327 và 323 không có. Chưa nối ô nào trong số đó (lead chốt 17/12).
- Ngoài phạm vi: số hũ thật và luồng số liệu hũ, chấm cầu của `qs_*`.
- Chữ chạy thắng lớn ở thanh trái đầu sảnh (phiếu A F4, 17/12): làm cho Tài Xỉu 100 — `cmd 10` trên socket mini, hợp đồng
  `go88/HOP-DONG-TAI-XIU.md` §3.10. MD5 (17/12, sau phiếu B): `go88/HOP-DONG-TAI-XIU-MD5.md` §3.11, kể cả khách bàn ảo thắng.
  Thanh phải (`bcm` của `cmd 104`) vẫn trống, chờ chủ duyệt chữ.
- Đổi mùa (`Season`), đổi banner hay bắt lại sảnh thật: một commit. Bắt lại ⇒ chạy `tools/lobby_art_check.py` trên bản bắt mới, cập nhật
  `ArtMissing` và sha256.

## 6. Ô Livestream (`lcvv_10011`): mười bàn Live của cổng (28/12)

Dòng dẫn trong mục này là của G; H có cùng tệp cùng dòng, trừ chỗ ghi riêng.

### 6.1 Vì sao ô này từng treo

- Cảnh `LiveStream` bật màn chờ ngay khi mở (`assets/subgames/livestream/scripts/T585/LiveStreamRoom.ts:78`) rồi đọc `liveCasinoData.list` để
  hỏi danh sách phòng (:95), không kiểm `liveCasinoData` có hay không.
- `liveCasinoData` lấy từ `server_vg.live_casino` của hồ sơ (`T606/GameConfigManager.ts` G :863-864, H :878-879). Hồ sơ của ta không gửi khoá đó
  ⇒ `null.list` ném lỗi, màn chờ đứng mãi, người chơi phải tải lại trang.

### 6.2 Máy chủ trả gì

- Hồ sơ: `server_vg.live_casino = {"list": "https://<tên miền>/api/live-casino/list"}`. Không gửi `launch`: client chỉ hỏi nó cho phòng của hãng
  khác (`T585/RoomItem.ts:215`), ta không có phòng nào như vậy.
- `GET /api/live-casino/list` (`SimmsJsonRest.LiveCasino.cs`) ⇒ `{"status":"OK","code":…,"message":"","data":[…]}`. Không đòi phiên: câu trả lời như
  nhau với mọi người. `status` khác `"OK"` thì client hiện `message` với nút hỏi lại (`LiveStreamRoom.ts:103-107`).

| Ô của một phòng | Client dùng ở đâu | Ta gửi |
|---|---|---|
| `game_id` | `RoomItem.ts:163-200`: tìm ô sảnh cùng id, mở `sceneName` của ô đó. Ô không có scene thì chỉ `qs_txgo-101` mở được (cửa sổ Tài Xỉu Live) | id ô sảnh của bàn |
| `provider` | :183: `inhouse` và `Techplay` thì cảnh tự mở; hãng khác thì hỏi `launch` | `inhouse` cho 2305, 2306; `Techplay` cho tám bàn C5 |
| `group` | tab bên trái (`LiveStreamRoom.ts:303-322`) | `baccarat`, `roulette`, `sicbo`, `other` |
| `icon` | :75-92: tên frame trong hai atlas của cảnh, hoặc đường bắt đầu bằng `/` ⇒ tải ảnh | tám frame, hai ảnh (§6.3) |
| `game_name` | chỉ hiện khi không vẽ được `icon` (:93-96) | tên bàn |
| `is_hot` | tab HOT (:310-313); thẻ của cảnh không có dấu HOT | ba bàn ở tab `gameHot` của trang thật: 2305, 2306, 328 |
| `index` | thứ tự (`LiveStreamRoom.ts:269-271`) | 1–10 |
| `status` | :182, :203: 2 thì chỉ báo "Game đang bảo trì, vui lòng thử lại sau!" | 1 khi công tắc mở, 2 khi đóng |

- **Mười phòng, đủ cả khi công tắc đóng** (cùng luật với ô sảnh, §2.2 điều 5): Tài Xỉu Live, Xóc Đĩa Live, Xóc Đĩa BigWin, Tài Xỉu Jackpot, Bầu Cua
  Live, Rồng Hổ Live, Baccarat BigWin, Baccarat Long Bảo, Sicbo BigWin, Roulette. Bàn Volta 313 không có trong đó: nó là trận bóng, cảnh không có hình
  hay tab cho nó. Bàn C5 mới thêm vào `C5GenerationBTables` mà quên ở đây thì `GenerationBLiveCasinoTests` đỏ.
- Công tắc đọc lại ở mỗi lần hỏi (`GameSwitchStore.OpenAmongAsync`, một câu), client hỏi mỗi lần mở cảnh.
- Danh sách của trang thật cần đăng nhập nên không có bản bắt. Ở đó ô này là các bàn của hãng ngoài (Evolution, Vivo…); ở đây là các bàn cổng tự chạy.
  Hai ô `lcvv_10011_evo`, `lcvv_10011_vivo` vẫn bị giấu (§2.5).
- Nút hãng trên cảnh: chỉ nút nào có phòng mới hiện (`refreshTogglesVisibility` :149-166), nên còn `ALL` và Techplay. Cảnh không có nút cho `inhouse`:
  Tài Xỉu Live và Xóc Đĩa Live nằm dưới `ALL` và dưới tab của chúng.

### 6.3 Hai ảnh của ta

Atlas của cảnh có thẻ cho tám bàn, thiếu Xóc Đĩa BigWin (321) và Tài Xỉu Jackpot (327):

| Tệp | Cỡ | Làm từ đâu |
|---|---|---|
| `room_xocdia_bigwin.png` | 259×256 | frame `icon_tp_xocdiaBigwin_small` của atlas sảnh, cắt nguyên hình; hai client trùng từng byte |
| `room_taixiu_jackpot.png` | 256×256 | ghép từ hình có sẵn của client: khung thẻ `iconDefault` và logo `logo_techplay` của cảnh, xúc xắc của `c5_taixiujackpot`, xu và pháo hoa trong spine của game; chữ bằng phông MyriadPro-Bold của client |

Cảnh tải ảnh bắt đầu bằng `/` từ chính trang (`homeUrl` của ta trống) rồi co cho vừa thẻ (:100-130).

### 6.4 Kiểm

- `GenerationBLiveCasinoTests`: mỗi phòng có ô trong sảnh hai client, có hình, HOT đúng tab `gameHot`, trạng thái theo công tắc. `GenBLiveCasinoTests`
  (Identity, PostgreSQL thật): hỏi đúng URL hồ sơ đưa, mở rồi đóng công tắc thì câu trả lời đổi theo, hai ảnh tải được.
- `e2e/genb-livecasino-flow.mjs` (pha `livecasino-flow` của `genb-local.mjs`), chạm thật trên client: mười phòng có hình, từng tab, phòng đang bảo trì, mở
  Rồng Hổ Live, Xóc Đĩa Live và cửa sổ Tài Xỉu Live.
