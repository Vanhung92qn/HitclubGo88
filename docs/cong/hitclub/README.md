# Cổng Hitclub

Ngày: 2026-12-12 · Trạng thái: ĐANG LÀM — giai đoạn 1 cùng Go88 (kế hoạch: [`../KE-HOACH-HITCLUB-GO88.md`](../KE-HOACH-HITCLUB-GO88.md)).

Hitclub và Go88 là cùng một client đời B. Phần chung — phương ngữ dây, bảng game, hợp đồng dây — ghi một lần ở
[`../go88/README.md`](../go88/README.md). Tệp này chỉ ghi phần Hitclub khác Go88.

## 1. Client

- Nguồn đang đọc: `H:\out\hitclub_PROJECT` (HEAD `2652deced2777d40f98ab2e5089623f9a440457f`, cây sạch). Khi phiên dịch ngược bàn giao,
  client về repo `C:\Hitclubgo88\Client\hitclub` (kế hoạch mục 7, câu 5).
- Vá client của cổng (repo `C:\Hitclubgo88\Client\hitclub`, nhánh `portal/hitclub-m1`): [`VA-CLIENT.md`](VA-CLIENT.md).
- Cocos Creator 2.4.15, họ client đời B. 5.432 tệp `*.ts` / `*.js` dưới `assets/`; 161 scene `.fire` (thêm `TestEditbox`, mục 2).
- So với Go88: 5.427 tệp chung, **84 tệp khác nội dung**, 7 tệp chỉ ở Go88, 5 tệp chỉ ở Hitclub. Cách đếm: ghép tệp theo đường dẫn
  sau khi thay mọi thư mục `T###` bằng một dấu chung (không có hai tệp trùng khoá), so nội dung sau khi bỏ số `T###` trong
  `import`. Không chuẩn hoá thì 1.286 tệp khác — gần hết chỉ vì số thư mục.
- Số thư mục `T###` lệch giữa hai client: từ `T624` trở đi phần lớn +1 (`scripts/T624/PopupSupportPreventWithdraw.ts` của Go88 là
  `T625` ở Hitclub); dưới đó có lệch khác (Catte: Go88 `subgames/catte/scripts/T017/`, Hitclub `T016/`). Trong tệp này, `T641→T642`
  nghĩa là thư mục Go88 → thư mục Hitclub; một số nghĩa là hai bên cùng số. Số dòng là của Go88 (G) hoặc Hitclub (H).

## 2. Tên miền và stack

- Game: `hitclub.varder4.online`; admin: `adminhitclub.varder4.online` (chủ chốt 12/12).
- Stack riêng: dự án compose `hitclub`, thư mục `/home/deploy/portals/hitclub` (kế hoạch mục 3.4, 3.5; bước 1.2).
- Live: nhận qua relay từ Sunwin, gồm cả bàn của nguồn live HITCLUB mà worker Sunwin đang nạp (gid 1310/1311; kế hoạch mục 7,
  câu 4; bước 1.4).

## 3. Bảng game khác Go88

| Mục | Go88 | Hitclub |
|---|---|---|
| `enum GAME` | 44 mục (`scripts/T642/MessageCardGameHandler.ts:81-124`) | cùng 44 giá trị, thứ tự khác (`scripts/T643/MessageCardGameHandler.ts:111-124`) |
| `enum GAMEID` | 79 mục (G:127-205) | 77 mục (H:127-203): không có các tên phụ `AnKheTraVang` · `BietDoiMyNu` · `SơnTinh_ThuyTinh` · `PhucLocTho` (G:148-151); có `BIETDOIMYNU` (H:148), `PHUCLOCTHO` (H:149). **Không giá trị nào khác** |
| Ô sảnh đóng gói (`_frompack/configLobby_3b7c5b6e.json`) | 47 ô | 64 ô — thêm 17 ô, sửa 3 id (dưới bảng) |
| `scripts/_bundle/GameBundleConfig.ts` | — | thêm `"TestEditbox": "maubinh"` (H:84) và scene `subgames/maubinh/MauBinh/TestEditbox.fire` |
| `scripts/T063/GameDefine.ts` | — | thêm `SportsbookPortrait = "SbMainScenePortrait"` (H:111) |
| Prefab mini | — | `resources/MiniG/MineSweeperGame.prefab`, không mã nào nạp |

17 ô sảnh chỉ Hitclub có (số dòng của tệp CL bên Hitclub): `kts_9831` → g9831 (967), `kts_9848` → g9848 (992), `sb_volta` →
VoMainScene (1017), `ktrng_3932` → R3932 (1033), `vgmn_111` → XDLiveV2 (1047), `vgs_270` → Plinko (1079), `vgmn_112` → TXSTLive (1104),
`vgmn_88` → HacHong (1127), `ktrng_3919` → R3919 (1151), `vgmn_99` "Bát Môn" → EightGate (1165), `sb_cockfight` → DaGaLive (1188),
`vgmn_113` → SicboLive (1203), `vgmn_888` → BaccaratLive (1217), `vgmn_889` → DragonTigerLive (1243), `vgmn_108` → BauCuaLive (1257),
`lcvv_10011_evo` (1268), `lcvv_10011_vivo` (1283). Ở Hitclub, các game này có ô sẵn — dòng "Có\*" tương ứng trong bảng Go88 là "Có".

3 id sửa: `ktrng_3997` (H:656) thay `Baccarat` (G:610); `ktc_7994` (H:670) thay `xidealer` (G:624); `vgmn_230` → DaoVang (H:927) thay
`vgmn_28389` với sceneName rỗng (G:894). `vgs_218` mang type `Ktek` (H:291), Go88 là `Mini` (G:286).

## 4. 84 tệp khác Go88

### 4.1 Chạm dây (16 tệp)

| Tệp | Khác gì | Dòng |
|---|---|---|
| `scripts/T588/BannerActionHandler.ts` | G có action banner `mergebrand`, `newdomain`; ở H hai chuỗi đó rơi vào `openGame` | G118-123 / H118-119 |
| `scripts/T070/BaseScene.ts` | G đọc `As.chip` ở REFRESH_MONEY và USER_INFO; H chỉ đọc `safe` và phát `UPDATE_USER_INFO` | G289-297, G307 / H302-308, H318 |
| `scripts/T641→T642/CommonPrefabsManager.ts` | H mở WebView `homeUrl + urlTemplate + "token=" + token`; G là hàm rỗng. Đường prefab nạp/rút: G `TX/…`, H `NapRut/…` | G1818 / H1927-1949; G948, G1006 / H998, H1034 |
| `scripts/T606/GameConfigManager.ts` | mặc định và khoá profile khác — mục 4.3 | mục 4.3 |
| `scripts/T606/GameConfigObject.ts` | H mặc định URL game yêu thích `https://gw-staging.stgame.win/gwms/v1/game-fav/…`; G rỗng | G8-10 / H8-10 |
| `scripts/T606/GameController.ts` | như `BaseScene`: G đọc `As.chip`, H chỉ `safe` | G283-287, G939-943 / H283-286, H937-940 |
| `scripts/T606/GamePlayManager.ts` | GET log thiết bị: G có token và đòi `logDeviceURL`, H không token. Khung vào phòng `[8, zone, rid, pwd, gid]` giống | G987-996 / H881-891 |
| `scripts/T638→T639/HeaderUi.ts` | tham số OAuth `state`: G có thêm `fg` (fingerprint); G đọc `aff_id` của trả lời | G439-445, G471-477, G499-500 / H389-393 |
| `scripts/T592/LoadingScene.ts` | trả lời đăng nhập: G đọc `show_popup_migrate`, `aff_id`; H đọc `type`. Log thiết bị, `fg` khác | G456-458, G989-994 / H450; G646-649 / H653-655; G280-295 / H285 |
| `scripts/T592/LoadingSceneWebcc.ts` | G đọc `aff_id` của trả lời; H đọc `data[0].type` và tự lập `aff_id` gửi đi (query `aff_id`, hoặc theo bundle) | G179-181, G554-556 / H159-171, H181 |
| `scripts/T615/PopupDangKyFB.ts` | G (native) lấy `aff_id` từ localStorage đưa vào thân POST đăng ký và đọc `data[0].aff_id`; H không | G84-85 → G110 / H103; G141-142 |
| `scripts/T611/PopupXepHangGame.ts` | xếp hạng gửi gid trong đường URL `top/<gid>/daily`: với Xóc Đĩa Live, G gửi `10109`, H gửi `vgmn_109` [SUY: khi popup mở với `GAME.XOCDIA_LIVESTREAM`] | G204-211, G240, G416-425 / H212-213 |
| `scripts/T024/ProfilerService.ts` | URL và tên profile thử: G `102.stgame.win/8go88test`, H `103.stgame.win/ahittest`; `configName` G `ahit`, H `ahittest`; URL dự phòng khác. Dòng 88 và 90: bí mật — chỉ ghi vị trí | G19-23, G83 / H19-23, H83 |
| `scripts/T672→T673/RequestSecV2Interval.ts` | GET định kỳ (5–12 s, chỉ web) tới 12 đường đã mã hoá; danh sách khác nhau ở dòng 36. Dòng 10: khoá — chỉ ghi vị trí, không giải | G36-45 / H36-45 |
| `scripts/T099/TXLiveController.ts` | G đọc `wm` ở khung SUBSCRIBLE; cả hai đọc `wm` ở END_GAME | G889 / —; G1041 / H1035 |
| `scripts/T642→T643/WSTechPlayHandle.ts` | khi techplay nối lại, G gửi lại khung đăng ký Tài Xỉu Live; H không | G93-95 / H90-94 |

Chạm nhẹ hoặc gián tiếp:
- `scripts/T024/GameUtils.ts` — G có `getWccBrandUrl` (GET ảnh `/splash/brands/…`, G13-74).
- `scripts/T671→T672/CheckSecurity.ts` — chỉ dòng 16 khác (mảng đã mã hoá, không giải); có thể chạm dây [SUY].
- `scripts/T024/FirebaseAnalytics.ts` — `isTrackingIOS` G `false` / H `true` (dòng 12; chỉ Firebase iOS).
- `scripts/T589/LobbyViewController.ts` — H923, H952-953 kích GET của `RewardTeleOTPManager` (mục 5); G927-937 dùng khoá profile `popup1111`.
- `scripts/T609/PopupSetting.ts` — H118-132 thêm cử chỉ mở VLog.

### 4.2 Không chạm dây (63 tệp)

Đổi giao diện, chữ, âm, kiểm tra null, thứ tự import, log — không đổi khung nào:
- Thương hiệu: `PopupNotiDomainChinhHang.ts` (G26 `GO88.COM` / H26 `HIT.CLUB`), `WarningDomainChinhHang.ts`, `PopupNewUserName.ts`, `PopupBaoMat.ts`.
- Socket, xử lý khác nhưng cùng khung: `WSCardGameHandle.ts` (H thêm `break` cho CODPAY2, H545-550), `WSLiveGamesHandle.ts` (H gọi
  callback `onclose`, H110-114), `WSMiniGamesHandle.ts`, `MessageCardGameHandler.ts` (chỉ tên phụ và thứ tự), `PopupJoinRoom.ts`
  (`serverID` bị bỏ qua), `KenoController.ts`.
- Game: `CardSet.ts`, `TXController.ts` (G chặn lặp kết quả), `TXSTLiveStatistic3.ts`, `TXSTLiveTKPageController.ts`, `TaiXiuDragonTail.ts`,
  `TableNumberGameUI.ts`, `CatteController.ts`, `MauBinhController.ts`, `PhomController.ts` (cùng ô khung), `SamLocRemakeController.ts`,
  `RMCGameYourBetOK.ts`.
- Sảnh, popup, nạp/rút: `CheckActiveController.ts`, `FavoriteGameController.ts`, `JackpotConfigManager.ts`, `LobbyConstants.ts`,
  `LobbyOTheThaoHandler.ts`, `MiniGameNode.ts`, `LSCAllItem.ts`, `LSCOTheThaoView.ts`, `ItemActivePhoneWithSwitchboard.ts`, `ItemPoint.ts`,
  `Popup2Button.ts`, `PopupActivePhone.ts`, `PopupChangeUserName.ts`, `PopupChuyenTien.ts`, `PopupHelpImage.ts`, `PopupRut.ts`,
  `PopupScan.ts`, `NapTienAo.ts`, `PopupSupportPreventWithdraw.ts`, `PopupUserInfo.ts`, `PopupUserTableInfo.ts`, `RoomController.ts`,
  `TableCellRoomBinhThuong.ts`, `TableCellLSCKimCuong.ts`, `TableCellLSH.ts`.
- Khác: `CommonPrefabs.ts`, `DownloadSceneImpl.ts`, `DownloadTextureManager.ts`, `EditBoxCustom.ts`, `EditFormat.ts`, `GameDefine.ts`,
  `GetOTPButton.ts`, `LoadingProgressIcon.ts`, `MessageBus.ts`, `RichTextCustom.ts`, `RotateLoading.ts`, `TaOrientationHelper.ts`,
  `TaUtils.ts`, `TestLayerPopup.ts`, `VoUtils.ts`, `GameBundleConfig.ts`, `scripts/vendor/mobile-detect.js` (G 1.4.5 / H 1.4.3).

### 4.3 `GameConfigManager.ts`

- Mặc định: tên miền G `play.go88q.com` (G53) / H `play.hit21.club` (H342); `enviromentName` G `go88` / H `hit` (G90-91 / H91-92);
  H `taiApp` = `https://gamego88.club/` (H139); H `urlSocketLiveGames` là wss staging (H386); URL đăng nhập/đăng ký G rỗng / H
  `api-staging.sgame.tv` (G537 / H529).
- Khoá profile chỉ G đọc: `popup1111.*` (G754-758), `banks` (G769), `newBrand.*` (G786), `app_info.listDomains` (G787),
  `defauleTabPopupNap` (G921), `urlTXLivestream` / `urlXDLivestream` (G1073).
- Khoá profile chỉ H đọc: `lockGameConfig` (H746), `loginVerifyBanks` (H751), `pay.cfNapNhanh` (H892-893), `configTeleOTPReward`
  (H1157-1158), `urlTemplate` (H1172-1173), `firebaseConfig.byPassTypeTester` (H1305), `saConfig.isHookWs` (H1311).
- Dòng G1410-1411 = H1441-1442 (muối ký): giống nhau — so bằng băm, không mở xem.

Profile của mỗi cổng phải có đủ khoá của chính client đó ([`../go88/HOP-DONG-DANG-NHAP.md`](../go88/HOP-DONG-DANG-NHAP.md) mục 1).

## 5. Tệp chỉ có ở một bên

Chỉ ở Hitclub (5):

| Tệp | Làm gì | Dây |
|---|---|---|
| `scripts/T619/PopupLockGame.ts` | nhập mã khoá game theo `lockGameConfig.codes` trong `activeTime`, giờ server (36-61); gọi từ `LoadingScene.ts` H334-356 | khoá profile `lockGameConfig` |
| `scripts/T624/RewardTeleOTPManager.ts` | GET có token tới `configTeleOTPReward.url` theo `showFrequency`, đọc `code` / `message` (27-61); gọi từ `LobbyViewController.ts` H923, H952-953 | **Có**: một REST mới |
| `scripts/T624/PopupRewardTeleOTP.ts` | thông báo rồi mở PopupBaoMat (17-33) | Không |
| `scripts/T125/TradingPlugin.ts` | cầu nối Trading App; không ai tham chiếu (mã chết) | Không |
| `scripts/T609/VLogSecretGesture.ts` | nhận cử chỉ mở VLog; thêm bởi `PopupSetting.ts` H118-132 | Không |

Chỉ ở Go88 (7): `Ext/c5-transparent.js` (nền canvas trong suốt), `scripts/T022/ActiveByRUQuery.ts` và `ActiveBySearchQuery.ts` (ẩn node
theo query URL), `scripts/T592/OpenDomainOnClick.ts`, `scripts/T616/PopupFAQMergeBrand.ts` (không ai mở), `scripts/T622/PopupMergeBrand.ts`
(hàm mở rỗng), `scripts/T624/PopupTai1111.ts` (mở `popup1111.url` của profile). Không tệp nào mở một khung mới.

## 6. Phải dọn khi lấy client về (kế hoạch mục 4)

- Đường staging ghi cứng: `scripts/T606/GameConfigObject.ts:8-10`, `scripts/T606/GameConfigManager.ts` H386 và H529,
  `scripts/T024/ProfilerService.ts:19`.
- Dấu vết thương hiệu khác: `taiApp` `https://gamego88.club/` (`GameConfigManager.ts` H139), hoạt cảnh `head-yo88` (`scripts/T639/HeaderUi.ts`
  H96), brand yo88 trong `brandNameByEnvironment` (`GameConfigManager.ts` H365-376).
- Scene không tồn tại: `onClickTradingApp` nạp `TaMainScene` (`HeaderUi.ts` H267-269).
- `_waitForWasmAndLogin` không ai gọi, dựa vào biến toàn cục `tokenEnc` không có ở đâu (`scripts/T070/BaseScene.ts` H202-212,
  `scripts/T592/LoadingScene.ts` H401-411).
